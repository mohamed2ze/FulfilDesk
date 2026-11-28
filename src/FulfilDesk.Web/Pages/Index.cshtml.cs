using FulfilDesk.Web.Data;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace FulfilDesk.Web.Pages;

public sealed class IndexModel(DeskQueries queries, WorkflowService workflow, RefreshService refresh, CurrentSession session, TimeProvider clock, DeskSettings settings) : DeskPage
{
    [BindProperty(SupportsGet = true)] public DateOnly? Date { get; set; }
    [BindProperty(SupportsGet = true)] public int BacklogPage { get; set; } = 1;
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public string? SourceStatus { get; set; }
    [BindProperty(SupportsGet = true)] public string? LocalState { get; set; }
    [BindProperty(SupportsGet = true)] public int? Owner { get; set; }
    [BindProperty(SupportsGet = true)] public bool BlockedOnly { get; set; }
    public string? Confirmation => settings.IsDemo ? null : TempData[nameof(Confirmation)] as string;
    public BoardView Board { get; private set; } = null!;
    public BoardFilter Filter => new(Search, SourceStatus, LocalState, Owner, BlockedOnly);
    public bool Connected => session.Value.Connected;
    public DateOnly WorkDate => Date ?? settings.DefaultDate(clock);
    public string DateValue => FormDate(WorkDate);

    public Dictionary<string, string> Routes(int page)
    {
        var routes = new Dictionary<string, string> { ["Date"] = DateValue };
        if (page > 1) routes["BacklogPage"] = page.ToString();
        if (!string.IsNullOrWhiteSpace(Search)) routes["Search"] = Search;
        if (!string.IsNullOrWhiteSpace(SourceStatus)) routes["SourceStatus"] = SourceStatus;
        if (!string.IsNullOrWhiteSpace(LocalState)) routes["LocalState"] = LocalState;
        if (Owner.HasValue) routes["Owner"] = Owner.Value.ToString();
        if (BlockedOnly) routes["BlockedOnly"] = "true";
        return routes;
    }

    public Task OnGetAsync(CancellationToken ct) => Load(ct);
    public Task<IActionResult> OnPostOpenAsync(CancellationToken ct) =>
        Act(() => workflow.OpenBatch(WorkDate, ct), ct);
    public Task<IActionResult> OnPostAvailabilityAsync(int employeeId, bool available, long version, CancellationToken ct) =>
        Act(() => workflow.SetAvailability(employeeId, WorkDate, available, version, ct), ct);
    public Task<IActionResult> OnPostRefreshAsync(CancellationToken ct) =>
        Act(() => refresh.Refresh(session.Value, ct), ct);
    public Task<IActionResult> OnPostAssignAsync(Guid orderId, long version, int employeeId, CancellationToken ct) =>
        Act(() => workflow.Change(new(orderId, version, WorkAction.Assign, employeeId, WorkDate), session.Value, ct), ct);

    public Task<IActionResult> OnPostBatchAssignAsync(string[]? selection, int employeeId, CancellationToken ct) =>
        Act(async () =>
        {
            selection ??= [];
            if (Date == null) throw new DeskException("Choose a work date on the board first.");
            if (selection.Length > WorkflowService.MaxBatchAssign)
                throw new DeskException($"Select at most {WorkflowService.MaxBatchAssign} orders.");
            var items = new List<BatchAssignItem>(selection.Length);
            foreach (var value in selection)
            {
                var parts = value?.Split(':', 2);
                if (parts is not { Length: 2 } || !Guid.TryParseExact(parts[0], "D", out var id) ||
                    !long.TryParse(parts[1], out var version) || version < 0)
                    throw new DeskException("One or more selections are invalid. Reload the board and select orders again.");
                items.Add(new(id, version));
            }
            var count = await workflow.BatchAssign(items, employeeId, WorkDate, session.Value, ct);
            TempData[nameof(Confirmation)] = $"Assigned {count} {(count == 1 ? "order" : "orders")} for {DateValue}.";
        }, ct);

    private async Task<IActionResult> Act(Func<Task> action, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            try
            {
                await action();
                return RedirectToPage("/Index", new RouteValueDictionary(Routes(BacklogPage).Select(pair => new KeyValuePair<string, string?>(pair.Key, pair.Value))));
            }
            catch (Exception ex) when (SafeError(ex)) { }
        }
        await Load(ct);
        return Page();
    }

    private async Task Load(CancellationToken ct)
    {
        Date ??= WorkDate;
        Board = await queries.Board(WorkDate, BacklogPage, Filter, ct);
    }
}
