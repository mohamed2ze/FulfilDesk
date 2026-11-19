using FulfilDesk.Web.Data;
using FulfilDesk.Web.Domain;
using Microsoft.EntityFrameworkCore;

namespace FulfilDesk.Web.Services;

public sealed record EmployeeView(int Id, string Number, string Name, string Department, string Position, string Status, bool Current,
    bool Eligible, bool Available, long AvailabilityVersion, int Orders, long Units, int Packed);
public sealed record AvailableEmployee(int Id, string Number, string Name);
public sealed record LineView(int Id, string Sku, string Name, int Quantity, bool Checked);
public sealed record OrderView(Guid Id, long Version, string SourceStatus, string? Blocked, DateTime CheckedAtUtc, LocalState State,
    int? EmployeeId, string? EmployeeNumber, string? EmployeeName, DateOnly? WorkDate, DateTime? PackedAtUtc, LineView[] Lines)
{
    public long Units => Lines.Aggregate(0L, (sum, line) => checked(sum + line.Quantity));
    public bool SourceEligible => Rules.Eligible(SourceStatus) && Blocked == null && Lines.Length > 0;
}
public sealed record BoardView(DateOnly Date, bool BatchOpen, EmployeeView[] Employees, OrderView[] Backlog, OrderView[] Assigned,
    int TotalBacklog, int BacklogPage, int BacklogPages, DateTime? RosterAtUtc, DateTime? LastRefreshUtc, RefreshAttempt? LastAttempt);
public sealed record HandoffOrder(Guid Id, string? EmployeeNumber, string? EmployeeName, LocalState State, DateTime? PackedAtUtc,
    string SourceStatus, DateTime CheckedAtUtc, string? Blocked, bool Included);

public sealed class DeskQueries(DeskDb db, ExportService exports)
{
    public async Task<BoardView> Board(DateOnly date, int backlogPage, CancellationToken ct)
    {
        const int pageSize = 50;
        var employees = await db.Employees.AsNoTracking().OrderBy(x => x.Name).ThenBy(x => x.Id).ToArrayAsync(ct);
        var plans = await db.Availability.AsNoTracking().Where(x => x.WorkDate == date).ToDictionaryAsync(x => x.EmployeeId, ct);
        var assigned = await Views(db.Orders.Where(x => x.Batch!.WorkDate == date).OrderBy(x => x.Id)).ToArrayAsync(ct);
        var workloads = assigned.ToLookup(x => x.EmployeeId);
        var backlog = db.Orders.Where(x => x.State == LocalState.Unassigned);
        var total = await backlog.CountAsync(ct);
        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        backlogPage = Math.Clamp(backlogPage, 1, pages);
        var backlogRows = await Views(backlog.OrderBy(x => x.Id).Skip((backlogPage - 1) * pageSize).Take(pageSize)).ToArrayAsync(ct);
        var ev = employees.Where(x => x.IsCurrent || workloads.Contains(x.Id)).Select(e =>
        {
            plans.TryGetValue(e.Id, out var plan);
            var work = workloads[e.Id];
            return new EmployeeView(e.Id, e.Number, e.Name, e.Department, e.Position, e.Status, e.IsCurrent, e.IsEligible,
                plan?.Available ?? false, plan?.Version ?? 0, work.Count(), work.Sum(x => x.Units), work.Count(x => x.State == LocalState.Packed));
        }).ToArray();
        var meta = await db.Metadata.AsNoTracking().SingleAsync(ct);
        return new(date, await db.Batches.AnyAsync(x => x.WorkDate == date, ct), ev, backlogRows, assigned, total, backlogPage, pages,
            await db.Imports.OrderByDescending(x => x.Id).Select(x => (DateTime?)x.ImportedAtUtc).FirstOrDefaultAsync(ct), meta.LastRefreshUtc,
            await db.RefreshAttempts.AsNoTracking().OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct));
    }

    public async Task<OrderView> Order(Guid id, CancellationToken ct) =>
        await Views(db.Orders.Where(x => x.Id == id)).SingleOrDefaultAsync(ct)
            ?? throw new DeskException("Order not found.");

    public Task<AvailableEmployee[]> AvailableEmployees(DateOnly date, CancellationToken ct) => AvailableOn(date)
        .OrderBy(x => x.Employee.Name).ThenBy(x => x.EmployeeId)
        .Select(x => new AvailableEmployee(x.EmployeeId, x.Employee.Number, x.Employee.Name)).ToArrayAsync(ct);

    public Task<bool> OwnerEligible(int employeeId, DateOnly date, CancellationToken ct) =>
        AvailableOn(date).AnyAsync(x => x.EmployeeId == employeeId, ct);

    public Task<HandoffOrder[]> Handoff(DateOnly date, CancellationToken ct)
    {
        var qualifying = exports.Qualifying(date);
        return db.Orders.AsNoTracking().Where(x => x.Batch!.WorkDate == date).OrderBy(x => x.Id)
            .Select(x => new HandoffOrder(x.Id, x.AssignedNumber, x.AssignedName, x.State, x.PackedAtUtc, x.SourceStatus,
                x.SourceCheckedAtUtc, db.SourceProblems.Where(p => p.OrderId == x.Id).Select(p => p.Reason).FirstOrDefault() ?? x.BlockReason,
                qualifying.Any(q => q.Id == x.Id))).ToArrayAsync(ct);
    }

    private IQueryable<Availability> AvailableOn(DateOnly date) => db.Availability.AsNoTracking()
        .Where(x => x.WorkDate == date && x.Available && x.Employee.IsCurrent && x.Employee.Status == "Active");

    private IQueryable<OrderView> Views(IQueryable<OrderWork> orders) => orders.AsNoTracking()
        .Select(o => new OrderView(o.Id, o.Version, o.SourceStatus,
            db.SourceProblems.Where(p => p.OrderId == o.Id).Select(p => p.Reason).FirstOrDefault() ?? o.BlockReason,
            o.SourceCheckedAtUtc, o.State, o.EmployeeId, o.AssignedNumber, o.AssignedName, o.Batch == null ? null : o.Batch.WorkDate,
            o.PackedAtUtc, o.Lines.OrderBy(x => x.Sku).Select(x => new LineView(x.Id, x.Sku, x.Name, x.Quantity, x.IsChecked)).ToArray()));
}
