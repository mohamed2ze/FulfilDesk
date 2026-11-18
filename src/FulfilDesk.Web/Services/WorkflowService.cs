using FulfilDesk.Web.Data;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Integrations;
using Microsoft.EntityFrameworkCore;

namespace FulfilDesk.Web.Services;

public enum WorkAction { Assign, Start, Check, Pack }
public sealed record WorkChange(Guid OrderId, long Version, WorkAction Action, int? EmployeeId = null,
    DateOnly? Date = null, string? Reason = null, int? LineId = null, bool Checked = false);

public sealed class WorkflowService(DeskDb db, DeskWriter writer, NexaCartClient source, RefreshService refresh, TimeProvider clock, DeskSettings settings)
{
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
                    order.EmployeeId = employee.Id; order.AssignedName = employee.Name; order.AssignedNumber = employee.Number;
                    order.Batch = await BatchFor(input.Date.Value, ct);
                    if (order.State == LocalState.Unassigned) order.State = LocalState.Assigned;
                    writer.Event("Ownership assigned/moved", order.Id, $"{previous} → {employee.Number} / {employee.Name} / {input.Date.Value:yyyy-MM-dd}. Reason: {input.Reason ?? "Initial assignment"}. Checklist retained.");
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
