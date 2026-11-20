using FulfilDesk.Web.Services;
using FulfilDesk.Web.Data;
using Microsoft.AspNetCore.Mvc;

namespace FulfilDesk.Web.Pages;

public sealed class IndexModel(DeskQueries queries, WorkflowService workflow, RefreshService refresh, CurrentSession session, TimeProvider clock, DeskSettings settings) : DeskPage
{
    [BindProperty(SupportsGet = true)] public DateOnly? Date { get; set; }
    [BindProperty(SupportsGet = true)] public int BacklogPage { get; set; } = 1;
    public BoardView Board { get; private set; } = null!;
    public bool Connected => session.Value.Connected;
    public DateOnly WorkDate => Date ?? settings.DefaultDate(clock);
    public async Task OnGetAsync(CancellationToken ct) => await Load(ct);
    public async Task<IActionResult> OnPostOpenAsync(CancellationToken ct) => await Act(() => workflow.OpenBatch(WorkDate, ct), ct);
    public async Task<IActionResult> OnPostAvailabilityAsync(int employeeId, bool available, long version, CancellationToken ct) =>
        await Act(() => workflow.SetAvailability(employeeId, WorkDate, available, version, ct), ct);
    public async Task<IActionResult> OnPostRefreshAsync(CancellationToken ct) => await Act(() => refresh.Refresh(session.Value, ct), ct);
    public async Task<IActionResult> OnPostAssignAsync(Guid orderId, long version, int employeeId, CancellationToken ct) =>
        await Act(async () => { await workflow.Change(new(orderId, version, WorkAction.Assign, employeeId, WorkDate), session.Value, ct); return true; }, ct);
    private async Task<IActionResult> Act<T>(Func<Task<T>> action, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            try { await action(); return RedirectToPage(new { Date = WorkDate.ToString("yyyy-MM-dd"), BacklogPage = BacklogPage > 1 ? BacklogPage : (int?)null }); }
            catch (Exception ex) when (SafeError(ex)) { }
        }
        await Load(ct); return Page();
    }
    private async Task Load(CancellationToken ct) { Date ??= WorkDate; Board = await queries.Board(WorkDate, BacklogPage, ct); }
}
