using FulfilDesk.Web.Data;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Integrations;
using Microsoft.EntityFrameworkCore;

namespace FulfilDesk.Web.Services;

public enum WorkAction { Assign, Start, Check, CheckAll, Pack }
public sealed record WorkChange(Guid OrderId, long Version, WorkAction Action, int? EmployeeId = null,
    DateOnly? Date = null, string? Reason = null, int? LineId = null, bool Checked = false);
public sealed record BatchAssignItem(Guid OrderId, long Version);

public sealed class WorkflowService(DeskDb db, DeskWriter writer, NexaCartClient source, RefreshService refresh, TimeProvider clock, DeskSettings settings)
{
    public const int MaxBatchAssign = 50;
    private sealed record AssignmentRead(BatchAssignItem Item, SourceOrder? Detail, DateTime StartedUtc, DateTime CheckedUtc);

    public Task<bool> OpenBatch(DateOnly date, CancellationToken ct) => writer.Run(async _ =>
    {
        await BatchFor(date, ct);
        return true;
    }, ct: ct);

    public Task<bool> SetAvailability(int employeeId, DateOnly date, bool available, long version, CancellationToken ct) => writer.Run(async _ =>
    {
        var employee = await db.Employees.FindAsync([employeeId], ct) ?? throw new DeskException("Employee not found.");
        if (available && !employee.IsEligible) throw new DeskException("Only current-import Active staff may be marked available.");
        var record = await db.Availability.SingleOrDefaultAsync(x => x.EmployeeId == employeeId && x.WorkDate == date, ct);
        if ((record?.Version ?? 0) != version) throw new DeskException(Rules.Stale);
        if (record == null) { record = new Availability { EmployeeId = employeeId, WorkDate = date }; db.Availability.Add(record); }
        else record.Version++;
        record.Available = available; record.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;
        await BatchFor(date, ct);
        writer.Event("Manual availability", null, $"Employee #{employee.Id}; {date:yyyy-MM-dd}; {(available ? "available" : "unavailable")}. Not a live HR presence check.");
        return true;
    }, ct: ct);

    public async Task Change(WorkChange input, LocalSession session, CancellationToken ct)
    {
        settings.RequireOperational();
        var initial = await db.Orders.AsNoTracking().Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == input.OrderId, ct)
            ?? throw new DeskException("Order not found; refresh the backlog first.");
        if (initial.Version != input.Version) throw new DeskException(Rules.Stale);
        if (initial.State == LocalState.Packed) throw new DeskException("Packed work is final locally; it cannot be repacked, reassigned or edited.");
        SourceOrder? detail;
        var readStartedUtc = clock.GetUtcNow().UtcDateTime;
        try
        {
            detail = await source.Detail(input.OrderId, session, ct); // Never inside a SQLite transaction.
            OrderSnapshots.Validate(initial, detail);
        }
        catch (SourceFailure ex) when (ex.Compatibility)
        {
            await writer.Run(async _ =>
            {
                await refresh.RecordProblem(input.OrderId, input.Version, readStartedUtc, ex.Message, ct);
                return true;
            }, ct: ct);
            throw;
        }
        var blocked = await writer.Run(async _ =>
        {
            var order = await db.Orders.Include(x => x.Lines).Include(x => x.Batch).SingleAsync(x => x.Id == input.OrderId, ct);
            if (order.Version != input.Version) throw new DeskException(Rules.Stale);
            var problem = await db.SourceProblems.FindAsync([order.Id], ct);
            if (problem?.AtUtc > readStartedUtc) throw new DeskException(Rules.Stale);
            OrderSnapshots.Validate(order, detail);
            OrderSnapshots.Apply(order, detail, clock.GetUtcNow().UtcDateTime, writer);
            if (problem != null) db.SourceProblems.Remove(problem);
            if (order.BlockReason != null) return order.BlockReason;
            if (!Rules.Eligible(order.SourceStatus) || order.Lines.Count == 0) return "Order is not eligible or has no supported item details.";
            switch (input.Action)
            {
                case WorkAction.Assign:
                    if (!input.EmployeeId.HasValue || !input.Date.HasValue) throw new DeskException("Choose an employee and explicit work date.");
                    var employee = await EligibleEmployee(input.EmployeeId.Value, input.Date.Value, ct);
                    if (order.State != LocalState.Unassigned && string.IsNullOrWhiteSpace(input.Reason)) throw new DeskException("A reason is required when reassigning or moving unfinished work. Checked items carry over.");
                    if (input.Reason?.Length > 500) throw new DeskException("Reassignment reason must be at most 500 characters.");
                    var previous = order.State == LocalState.Unassigned ? "Unassigned" : $"{order.AssignedNumber} / {order.AssignedName} / {order.Batch!.WorkDate:yyyy-MM-dd}";
                    ApplyAssignment(order, employee, await BatchFor(input.Date.Value, ct), previous, input.Reason ?? "Initial assignment");
                    break;
                case WorkAction.Start:
                    await RequireOwner(order, ct);
                    if (order.State != LocalState.Assigned) throw new DeskException("Only Assigned work can start picking.");
                    order.State = LocalState.Picking;
                    writer.Event("Picking started", order.Id, "All checks confirm the full required line quantity.");
                    break;
                case WorkAction.Check:
                    await RequireOwner(order, ct);
                    if (order.State != LocalState.Picking) throw new DeskException("Start picking before changing checks.");
                    var line = order.Lines.SingleOrDefault(x => x.Id == input.LineId) ?? throw new DeskException("The selected line does not belong to this order.");
                    line.IsChecked = input.Checked; line.CheckedAtUtc = input.Checked ? clock.GetUtcNow().UtcDateTime : null;
                    writer.Event("Pick check changed", order.Id, $"Line #{line.Id}: {(input.Checked ? "full required quantity checked" : "unchecked")}.");
                    break;
                case WorkAction.CheckAll:
                    await RequireOwner(order, ct);
                    if (order.State != LocalState.Picking) throw new DeskException("Start picking before checking lines.");
                    var remaining = order.Lines.Where(x => !x.IsChecked).ToArray();
                    if (remaining.Length == 0) throw new DeskException("All lines are already checked.");
                    var checkedAt = clock.GetUtcNow().UtcDateTime;
                    foreach (var item in remaining)
                    {
                        item.IsChecked = true;
                        item.CheckedAtUtc = checkedAt;
                    }
                    writer.Event("All remaining lines checked", order.Id, $"{remaining.Length} remaining line(s) confirmed for full required quantity.");
                    break;
                case WorkAction.Pack:
                    await RequireOwner(order, ct);
                    if (order.State != LocalState.Picking || order.Lines.Any(x => !x.IsChecked)) throw new DeskException("Packing requires Picking state and every line's full quantity checked.");
                    order.State = LocalState.Packed; order.PackedAtUtc = clock.GetUtcNow().UtcDateTime;
                    writer.Event("Packed locally", order.Id, "Packed in FulfilDesk; NexaCart unchanged. No shipment, payment or inventory write was sent.");
                    break;
                default: throw new DeskException("Unsupported work action.");
            }
            return (string?)null;
        }, ct: ct);
        if (blocked != null) throw new DeskException(blocked); // Observation committed; requested forward action was not.
    }

    public async Task<int> BatchAssign(IReadOnlyList<BatchAssignItem> items, int employeeId, DateOnly date, LocalSession session, CancellationToken ct)
    {
        settings.RequireOperational();
        if (items.Count == 0) throw new DeskException("Select at least one unassigned order to batch-assign.");
        if (items.Count > MaxBatchAssign) throw new DeskException($"Batch assignment is limited to {MaxBatchAssign} orders per request.");
        var ids = items.Select(x => x.OrderId).ToArray();
        if (ids.Distinct().Count() != items.Count)
            throw new DeskException("Duplicate order selections are not allowed in a batch assignment.");

        await EligibleEmployee(employeeId, date, ct);
        var initial = await db.Orders.AsNoTracking().Include(x => x.Lines)
            .Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        foreach (var item in items) RequireUnassignedVersion(initial, item);

        // Every detail GET finishes before the single assignment transaction opens.
        var reads = new List<AssignmentRead>(items.Count);
        var blockers = new List<(BatchAssignItem Item, DateTime StartedUtc, string Reason)>();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(120));
        try
        {
            foreach (var item in items)
            {
                var startedUtc = clock.GetUtcNow().UtcDateTime;
                try
                {
                    var detail = await source.Detail(item.OrderId, session, deadline.Token);
                    OrderSnapshots.Validate(initial[item.OrderId], detail);
                    reads.Add(new(item, detail, startedUtc, clock.GetUtcNow().UtcDateTime));
                    if (OrderSnapshots.BlockReason(detail) is { } reason) blockers.Add((item, startedUtc, reason));
                }
                catch (SourceFailure ex) when (ex.Compatibility)
                {
                    blockers.Add((item, startedUtc, ex.Message));
                    throw;
                }
            }
        }
        catch (Exception ex) when (blockers.Count > 0 && ex is SourceFailure or DeskException or OperationCanceledException)
        {
            await writer.Run(async _ =>
            {
                foreach (var (item, startedUtc, reason) in blockers)
                    await refresh.RecordProblem(item.OrderId, item.Version, startedUtc, reason, CancellationToken.None);
                return true;
            });
            throw;
        }

        var firstBlocked = await writer.Run(async _ =>
        {
            var employee = await EligibleEmployee(employeeId, date, ct);
            var current = await db.Orders.Include(x => x.Lines).Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
            var problems = await db.SourceProblems.Where(x => ids.Contains(x.OrderId)).ToDictionaryAsync(x => x.OrderId, ct);
            foreach (var read in reads)
            {
                var order = RequireUnassignedVersion(current, read.Item);
                if (problems.TryGetValue(order.Id, out var problem) && problem.AtUtc > read.StartedUtc)
                    throw new DeskException(Rules.Stale);
                OrderSnapshots.Validate(order, read.Detail);
                OrderSnapshots.Apply(order, read.Detail, read.CheckedUtc, writer);
                if (problem != null) db.SourceProblems.Remove(problem);
            }
            if (blockers.Count > 0) return (Guid?)blockers[0].Item.OrderId;

            var batch = await BatchFor(date, ct);
            foreach (var item in items)
                ApplyAssignment(current[item.OrderId], employee, batch, "Unassigned", "Batch assignment");
            return null;
        }, ct: ct);

        if (firstBlocked is { } id)
            throw new DeskException($"Batch assignment stopped. {blockers.Count} selected order(s) failed the source check, starting with {id:D}. Resolve the blockers and select orders again.");
        return items.Count;
    }

    private static OrderWork RequireUnassignedVersion(Dictionary<Guid, OrderWork> orders, BatchAssignItem item)
    {
        if (!orders.TryGetValue(item.OrderId, out var order) || order.State != LocalState.Unassigned || order.Version != item.Version)
            throw new DeskException(Rules.Stale);
        return order;
    }

    private void ApplyAssignment(OrderWork order, Employee employee, Batch batch, string previous, string reason)
    {
        order.EmployeeId = employee.Id;
        order.AssignedName = employee.Name;
        order.AssignedNumber = employee.Number;
        order.Batch = batch;
        if (order.State == LocalState.Unassigned) order.State = LocalState.Assigned;
        writer.Event("Ownership assigned/moved", order.Id, $"{previous} → {employee.Number} / {employee.Name} / {batch.WorkDate:yyyy-MM-dd}. Reason: {reason}. Checklist retained.");
    }

    private async Task<Employee> EligibleEmployee(int id, DateOnly date, CancellationToken ct)
    {
        var employee = await db.Employees.FindAsync([id], ct) ?? throw new DeskException("Employee not found.");
        if (!employee.IsEligible || !await db.Availability.AnyAsync(x => x.EmployeeId == id && x.WorkDate == date && x.Available, ct))
            throw new DeskException("Employee must be current-import Active and manually available for this work date. Restore availability or reassign unfinished work.");
        return employee;
    }
    private async Task RequireOwner(OrderWork order, CancellationToken ct)
    {
        if (order.EmployeeId == null || order.Batch == null) throw new DeskException("Assign this order before starting work.");
        await EligibleEmployee(order.EmployeeId.Value, order.Batch.WorkDate, ct);
    }
    private async Task<Batch> BatchFor(DateOnly date, CancellationToken ct)
    {
        var batch = await db.Batches.SingleOrDefaultAsync(x => x.WorkDate == date, ct);
        if (batch != null) return batch;
        batch = new Batch { WorkDate = date }; db.Batches.Add(batch); return batch;
    }
}
