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
public sealed record BlockedOrderSummary(Guid Id, LocalState State, string SourceStatus, DateOnly? WorkDate, string? EmployeeName, string Reason);
public sealed record BoardFilter(string? Query = null, string? SourceStatus = null, string? LocalState = null, int? EmployeeId = null, bool BlockedOnly = false)
{
    public bool HasAny => !string.IsNullOrWhiteSpace(Query) || !string.IsNullOrWhiteSpace(SourceStatus) ||
        !string.IsNullOrWhiteSpace(LocalState) || EmployeeId.HasValue || BlockedOnly;
}
public sealed record BoardView(DateOnly Date, bool BatchOpen, EmployeeView[] Employees, OrderView[] Backlog, OrderView[] Assigned,
    int TotalBacklog, int FilteredBacklog, int BacklogPage, int BacklogPages, int TotalAssigned, long TotalAssignedUnits, int TotalPacked,
    BlockedOrderSummary[] BlockedOrders, int TotalBlockedCount, DateTime? RosterAtUtc, DateTime? LastRefreshUtc, RefreshAttempt? LastAttempt);
public sealed record HandoffOrder(Guid Id, string? EmployeeNumber, string? EmployeeName, LocalState State, DateTime? PackedAtUtc,
    string SourceStatus, DateTime CheckedAtUtc, string? Blocked, bool Included);

public sealed record ShiftPickOrder(OrderView Order, string? HoldReason);
public sealed record BatchPrintView(ShiftPickOrder[] Orders, int TotalLines, long TotalUnits);
public sealed record RosterEmployee(string Number, string Name, string Department, string Position, string Status, bool Current);
public sealed record RosterFilter(string? Search = null, string? Status = null, string? Membership = null, int Page = 1)
{
    public bool HasAny => !string.IsNullOrWhiteSpace(Search) || !string.IsNullOrWhiteSpace(Status) || !string.IsNullOrWhiteSpace(Membership);
}
public sealed record RosterListView(RosterEmployee[] Items, int TotalCount, int CurrentCount, int ActiveCount, int FilteredCount,
    int Page, int Pages, DateTime? ImportedAtUtc);
public sealed record HistoryFilter(string? OrderSearch = null, string? Eligibility = null, int OrderPage = 1,
    string? EventSearch = null, string? EventAction = null, DateOnly? EventFrom = null, DateOnly? EventTo = null, int EventPage = 1)
{
    public bool HasOrderFilter => !string.IsNullOrWhiteSpace(OrderSearch) || !string.IsNullOrWhiteSpace(Eligibility);
    public bool HasEventFilter => !string.IsNullOrWhiteSpace(EventSearch) || !string.IsNullOrWhiteSpace(EventAction) ||
        EventFrom.HasValue || EventTo.HasValue;
}
public sealed record HistoryView(DateOnly Date, HandoffOrder[] Orders, int QualifyingCount, int TotalDateOrders, int FilteredDateOrders,
    int OrderPage, int OrderPages, Activity[] Events, int EventPage, int EventPages, string[] AvailableActions);
public sealed record DiagnosticsView(string SourceUrl, long Revision, DateTime? LastRefreshUtc, int TrackedOrders, int UnassignedOrders,
    int BlockedOrders, int CurrentEmployees, int ActiveEmployees, int BatchesCount, long ActivityCount, RefreshAttempt[] RecentAttempts,
    string[] AppliedMigrations);

public sealed class DeskQueries(DeskDb db, ExportService exports)
{
    private const int PageSize = 50;

    public Task<BoardView> Board(DateOnly date, int backlogPage, CancellationToken ct) =>
        Board(date, backlogPage, null, ct);

    public async Task<BoardView> Board(DateOnly date, int backlogPage, BoardFilter? filter, CancellationToken ct)
    {
        var queryTerm = NormalizeTerm(filter?.Query);
        var sourceStatus = NormalizeSourceStatus(filter?.SourceStatus);
        var localState = NormalizeLocalState(filter?.LocalState);
        var employeeFilter = filter?.EmployeeId;
        var blockedOnly = filter?.BlockedOnly ?? false;

        var employees = await db.Employees.AsNoTracking().OrderBy(x => x.Name).ThenBy(x => x.Id).ToArrayAsync(ct);
        var plans = await db.Availability.AsNoTracking().Where(x => x.WorkDate == date).ToDictionaryAsync(x => x.EmployeeId, ct);
        var assigned = db.Orders.Where(x => x.Batch!.WorkDate == date);
        var allAssigned = await assigned.Select(x => new
        {
            x.EmployeeId, x.State, Units = x.Lines.Sum(line => (long)line.Quantity)
        }).ToArrayAsync(ct);
        var workloads = allAssigned.ToLookup(x => x.EmployeeId);

        var matching = db.Orders.AsQueryable();
        if (sourceStatus != null) matching = matching.Where(x => x.SourceStatus == sourceStatus);
        if (localState != null) matching = matching.Where(x => x.State == localState);
        if (employeeFilter.HasValue) matching = matching.Where(x => x.EmployeeId == employeeFilter.Value);
        if (queryTerm != null)
        {
            var pattern = LikePattern(queryTerm);
            matching = matching.Where(x => EF.Functions.Like(x.Id.ToString(), pattern, "\\") ||
                x.Lines.Any(l => EF.Functions.Like(l.Sku, pattern, "\\") || EF.Functions.Like(l.Name, pattern, "\\")));
        }

        var blockedQuery = BoardBlocks(date);
        if (blockedOnly) matching = matching.Where(x => blockedQuery.Any(b => b.Id == x.Id));
        var assignedRows = await Views(matching.Where(x => x.Batch!.WorkDate == date).OrderBy(x => x.Id)).ToArrayAsync(ct);
        var totalBacklog = await db.Orders.CountAsync(x => x.State == LocalState.Unassigned, ct);
        var backlogQuery = matching.Where(x => x.State == LocalState.Unassigned);
        var filteredBacklog = await backlogQuery.CountAsync(ct);
        var pages = PageCount(filteredBacklog);
        backlogPage = Math.Clamp(backlogPage, 1, pages);
        var backlogRows = await Views(backlogQuery.OrderBy(x => x.Id).Skip((backlogPage - 1) * PageSize).Take(PageSize)).ToArrayAsync(ct);

        var totalBlockedCount = await blockedQuery.CountAsync(ct);
        var blockedOrders = await blockedQuery
            .OrderBy(x => x.Batch!.WorkDate == date ? 0 : x.Batch == null ? 1 : 2)
            .ThenBy(x => x.Id)
            .Take(25)
            .GroupJoin(db.SourceProblems, x => x.Id, p => p.OrderId, (o, problems) => new { o, problems })
            .SelectMany(x => x.problems.DefaultIfEmpty(), (x, sp) => new BlockedOrderSummary(
                x.o.Id, x.o.State, x.o.SourceStatus, x.o.Batch == null ? null : x.o.Batch.WorkDate, x.o.AssignedName,
                (sp == null ? x.o.BlockReason : sp.Reason ?? x.o.BlockReason) ??
                    "Assigned employee is unavailable for this work date."))
            .ToArrayAsync(ct);

        var ev = employees.Where(x => x.IsCurrent || workloads.Contains(x.Id)).Select(e =>
        {
            plans.TryGetValue(e.Id, out var plan);
            var work = workloads[e.Id];
            return new EmployeeView(e.Id, e.Number, e.Name, e.Department, e.Position, e.Status, e.IsCurrent, e.IsEligible,
                plan?.Available ?? false, plan?.Version ?? 0, work.Count(), work.Sum(x => x.Units), work.Count(x => x.State == LocalState.Packed));
        }).ToArray();

        var meta = await db.Metadata.AsNoTracking().SingleAsync(ct);
        return new(date, await db.Batches.AnyAsync(x => x.WorkDate == date, ct), ev, backlogRows, assignedRows,
            totalBacklog, filteredBacklog, backlogPage, pages,
            allAssigned.Length, allAssigned.Sum(x => x.Units), allAssigned.Count(x => x.State == LocalState.Packed),
            blockedOrders, totalBlockedCount,
            await db.Imports.OrderByDescending(x => x.Id).Select(x => (DateTime?)x.ImportedAtUtc).FirstOrDefaultAsync(ct),
            meta.LastRefreshUtc,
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

    public async Task<BatchPrintView> BatchPrint(DateOnly date, int? employeeId, CancellationToken ct)
    {
        var query = db.Orders.Where(x => x.Batch!.WorkDate == date &&
            (x.State == LocalState.Assigned || x.State == LocalState.Picking));
        if (employeeId.HasValue) query = query.Where(x => x.EmployeeId == employeeId.Value);
        var orders = await Views(query.OrderBy(x => x.AssignedName).ThenBy(x => x.EmployeeId).ThenBy(x => x.Id)).ToArrayAsync(ct);
        var available = (await AvailableOn(date).Select(x => x.EmployeeId).ToArrayAsync(ct)).ToHashSet();
        var pickLists = orders.Select(o => new ShiftPickOrder(o, o.Blocked ??
            (!o.SourceEligible ? "Source order is ineligible for picking." :
                o.EmployeeId is { } owner && available.Contains(owner) ? null : "Assigned employee is unavailable for this work date."))).ToArray();
        return new(pickLists, orders.Sum(x => x.Lines.Length), orders.Sum(x => x.Units));
    }

    public Task<AvailableEmployee[]> ShiftOwners(DateOnly date, CancellationToken ct) =>
        db.Employees.AsNoTracking()
            .Where(e => db.Orders.Any(o => o.EmployeeId == e.Id && o.Batch!.WorkDate == date &&
                (o.State == LocalState.Assigned || o.State == LocalState.Picking)))
            .OrderBy(e => e.Name).ThenBy(e => e.Id)
            .Select(e => new AvailableEmployee(e.Id, e.Number, e.Name))
            .ToArrayAsync(ct);

    public async Task<RosterListView> Roster(RosterFilter filter, CancellationToken ct)
    {
        var totalCount = await db.Employees.CountAsync(ct);
        var currentCount = await db.Employees.CountAsync(x => x.IsCurrent, ct);
        var activeCount = await db.Employees.CountAsync(x => x.IsCurrent && x.Status == "Active", ct);
        var query = db.Employees.AsNoTracking();
        var search = NormalizeTerm(filter.Search);
        if (search != null)
        {
            var pattern = LikePattern(search);
            query = query.Where(x =>
                EF.Functions.Like(x.Number, pattern, "\\") ||
                EF.Functions.Like(x.Name, pattern, "\\") ||
                EF.Functions.Like(x.Department, pattern, "\\") ||
                EF.Functions.Like(x.Position, pattern, "\\"));
        }
        var status = Rules.EmploymentStatuses.Contains(filter.Status) ? filter.Status : null;
        if (status != null) query = query.Where(x => x.Status == status);
        if (filter.Membership == "current") query = query.Where(x => x.IsCurrent);
        else if (filter.Membership == "missing") query = query.Where(x => !x.IsCurrent);

        var filteredCount = await query.CountAsync(ct);
        var pages = PageCount(filteredCount);
        var page = Math.Clamp(filter.Page, 1, pages);
        var items = await query.OrderBy(x => x.Number).ThenBy(x => x.Id)
            .Skip((page - 1) * PageSize).Take(PageSize)
            .Select(x => new RosterEmployee(x.Number, x.Name, x.Department, x.Position, x.Status, x.IsCurrent))
            .ToArrayAsync(ct);
        var importedAt = await db.Imports.OrderByDescending(x => x.Id).Select(x => (DateTime?)x.ImportedAtUtc).FirstOrDefaultAsync(ct);
        return new(items, totalCount, currentCount, activeCount, filteredCount, page, pages, importedAt);
    }

    public async Task<HistoryView> History(DateOnly date, HistoryFilter filter, CancellationToken ct)
    {
        var qualifying = exports.Qualifying(date);
        var totalDateOrders = await db.Orders.CountAsync(x => x.Batch!.WorkDate == date, ct);
        var qualifyingCount = await qualifying.CountAsync(ct);

        var orderQuery = db.Orders.AsNoTracking().Where(x => x.Batch!.WorkDate == date);
        var orderSearch = NormalizeTerm(filter.OrderSearch);
        if (orderSearch != null)
        {
            var pattern = LikePattern(orderSearch);
            orderQuery = orderQuery.Where(x =>
                EF.Functions.Like(x.Id.ToString(), pattern, "\\") ||
                (x.AssignedNumber != null && EF.Functions.Like(x.AssignedNumber, pattern, "\\")) ||
                (x.AssignedName != null && EF.Functions.Like(x.AssignedName, pattern, "\\")));
        }
        if (filter.Eligibility == "included")
            orderQuery = orderQuery.Where(x => qualifying.Any(q => q.Id == x.Id));
        else if (filter.Eligibility == "excluded")
            orderQuery = orderQuery.Where(x => x.BlockReason != null || db.SourceProblems.Any(p => p.OrderId == x.Id));
        else if (filter.Eligibility == "pending")
            orderQuery = orderQuery.Where(x => x.State != LocalState.Packed && x.BlockReason == null && !db.SourceProblems.Any(p => p.OrderId == x.Id));

        var filteredDateOrders = await orderQuery.CountAsync(ct);
        var orderPages = PageCount(filteredDateOrders);
        var orderPage = Math.Clamp(filter.OrderPage, 1, orderPages);
        var orders = await orderQuery.OrderBy(x => x.Id)
            .Skip((orderPage - 1) * PageSize).Take(PageSize)
            .GroupJoin(db.SourceProblems, x => x.Id, p => p.OrderId, (o, problems) => new { o, problems })
            .SelectMany(x => x.problems.DefaultIfEmpty(), (x, sp) => new HandoffOrder(
                x.o.Id, x.o.AssignedNumber, x.o.AssignedName, x.o.State, x.o.PackedAtUtc, x.o.SourceStatus,
                x.o.SourceCheckedAtUtc, sp == null ? x.o.BlockReason : sp.Reason,
                qualifying.Any(q => q.Id == x.o.Id)))
            .ToArrayAsync(ct);

        var eventQuery = db.Activities.AsNoTracking();
        var eventSearch = NormalizeTerm(filter.EventSearch);
        if (eventSearch != null)
        {
            var pattern = LikePattern(eventSearch);
            eventQuery = Guid.TryParse(eventSearch, out var orderId)
                ? eventQuery.Where(x => x.OrderId == orderId)
                : eventQuery.Where(x =>
                EF.Functions.Like(x.Action, pattern, "\\") ||
                EF.Functions.Like(x.Detail, pattern, "\\") ||
                (x.OrderId != null && EF.Functions.Like(x.OrderId.Value.ToString(), pattern, "\\")));
        }
        var action = NormalizeTerm(filter.EventAction);
        if (action != null) eventQuery = eventQuery.Where(x => x.Action == action);
        if (filter.EventFrom.HasValue)
        {
            var fromUtc = filter.EventFrom.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            eventQuery = eventQuery.Where(x => x.AtUtc >= fromUtc);
        }
        if (filter.EventTo is { } to && to < DateOnly.MaxValue)
        {
            var toExclusiveUtc = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            eventQuery = eventQuery.Where(x => x.AtUtc < toExclusiveUtc);
        }

        var eventPages = PageCount(await eventQuery.CountAsync(ct));
        var eventPage = Math.Clamp(filter.EventPage, 1, eventPages);
        var events = await eventQuery.OrderByDescending(x => x.Id)
            .Skip((eventPage - 1) * PageSize).Take(PageSize).ToArrayAsync(ct);
        var availableActions = await db.Activities.AsNoTracking().Select(x => x.Action).Distinct().OrderBy(x => x).ToArrayAsync(ct);
        return new(date, orders, qualifyingCount, totalDateOrders, filteredDateOrders, orderPage, orderPages,
            events, eventPage, eventPages, availableActions);
    }

    public async Task<DiagnosticsView> Diagnostics(CancellationToken ct)
    {
        var meta = await db.Metadata.AsNoTracking().SingleAsync(ct);
        var trackedOrders = await db.Orders.CountAsync(ct);
        var unassignedOrders = await db.Orders.CountAsync(x => x.State == LocalState.Unassigned, ct);
        var blockedOrders = await db.Orders.CountAsync(x => x.BlockReason != null || db.SourceProblems.Any(p => p.OrderId == x.Id), ct);
        var currentEmployees = await db.Employees.CountAsync(x => x.IsCurrent, ct);
        var activeEmployees = await db.Employees.CountAsync(x => x.IsCurrent && x.Status == "Active", ct);
        var batchesCount = await db.Batches.CountAsync(ct);
        var activityCount = await db.Activities.LongCountAsync(ct);
        var recentAttempts = await db.RefreshAttempts.AsNoTracking().OrderByDescending(x => x.AtUtc).ThenByDescending(x => x.Id).Take(8).ToArrayAsync(ct);
        var appliedMigrations = (await db.Database.GetAppliedMigrationsAsync(ct)).ToArray();
        return new(meta.SourceUrl, meta.Revision, meta.LastRefreshUtc, trackedOrders, unassignedOrders, blockedOrders,
            currentEmployees, activeEmployees, batchesCount, activityCount, recentAttempts, appliedMigrations);
    }

    private IQueryable<Availability> AvailableOn(DateOnly date) => db.Availability.AsNoTracking()
        .Where(x => x.WorkDate == date && x.Available && x.Employee.IsCurrent && x.Employee.Status == "Active");

    private IQueryable<OrderView> Views(IQueryable<OrderWork> orders) =>
        orders.AsNoTracking()
            .Include(x => x.Lines)
            .GroupJoin(db.SourceProblems.AsNoTracking(), o => o.Id, sp => sp.OrderId, (o, problems) => new { o, problems })
            .SelectMany(x => x.problems.DefaultIfEmpty(), (x, sp) => new OrderView(
                x.o.Id, x.o.Version, x.o.SourceStatus,
                sp == null ? x.o.BlockReason : sp.Reason,
                x.o.SourceCheckedAtUtc, x.o.State, x.o.EmployeeId, x.o.AssignedNumber, x.o.AssignedName,
                x.o.Batch == null ? null : x.o.Batch.WorkDate,
                x.o.PackedAtUtc, x.o.Lines.OrderBy(l => l.Sku).Select(l => new LineView(l.Id, l.Sku, l.Name, l.Quantity, l.IsChecked)).ToArray()));

    private static string? NormalizeTerm(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length <= 100 ? trimmed : trimmed[..100];
    }

    private static string? NormalizeSourceStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var upper = value.Trim().ToUpperInvariant();
        return Rules.SourceStatuses.Contains(upper) || upper == "UNAVAILABLE" ? upper : null;
    }

    private IQueryable<OrderWork> BoardBlocks(DateOnly date) => db.Orders.Where(x =>
        x.BlockReason != null || db.SourceProblems.Any(p => p.OrderId == x.Id) ||
        (x.Batch!.WorkDate == date && (x.State == LocalState.Assigned || x.State == LocalState.Picking) &&
            !db.Availability.Any(a => a.EmployeeId == x.EmployeeId && a.WorkDate == date && a.Available &&
                a.Employee.IsCurrent && a.Employee.Status == "Active")));

    private static int PageCount(int total) => Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));

    private static LocalState? NormalizeLocalState(string? value) => value?.Trim() switch
    {
        nameof(LocalState.Unassigned) => LocalState.Unassigned,
        nameof(LocalState.Assigned) => LocalState.Assigned,
        nameof(LocalState.Picking) => LocalState.Picking,
        nameof(LocalState.Packed) => LocalState.Packed,
        _ => null
    };

    private static string LikePattern(string term) =>
        "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

}
