using FulfilDesk.Web.Services;
using FulfilDesk.Web.Data;
using Microsoft.AspNetCore.Mvc;

namespace FulfilDesk.Web.Pages;

public sealed class OrderModel(DeskQueries queries, WorkflowService workflow, CurrentSession session, TimeProvider clock, DeskSettings settings) : DeskPage
{
    [BindProperty(SupportsGet = true)] public Guid Id { get; set; }
    public OrderView Work { get; private set; } = null!;
    public AvailableEmployee[] Employees { get; private set; } = [];
    public DateOnly Destination { get; private set; }
    public bool OwnerEligible { get; private set; }
    public async Task<IActionResult> OnGetAsync(DateOnly? destination, CancellationToken ct)
    {
        try { await Load(destination, ct); return Page(); }
        catch (Domain.DeskException) { return NotFound(); }
    }
    public Task<IActionResult> OnPostStartAsync(long version, CancellationToken ct) => Act(new(Id, version, WorkAction.Start), ct);
    public Task<IActionResult> OnPostCheckAsync(long version, int lineId, bool isChecked, CancellationToken ct) => Act(new(Id, version, WorkAction.Check, LineId: lineId, Checked: isChecked), ct);
    public Task<IActionResult> OnPostPackAsync(long version, CancellationToken ct) => Act(new(Id, version, WorkAction.Pack), ct);
    public Task<IActionResult> OnPostAssignAsync(long version, int employeeId, DateOnly destination, string? reason, CancellationToken ct) => Act(new(Id, version, WorkAction.Assign, employeeId, destination, reason), ct);
    private async Task<IActionResult> Act(WorkChange change, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            try { await workflow.Change(change, session.Value, ct); return RedirectToPage(new { id = Id }); }
            catch (Exception ex) when (SafeError(ex)) { }
        }
        await Load(change.Date, ct); return Page();
    }
    private async Task Load(DateOnly? destination, CancellationToken ct)
    {
        Work = await queries.Order(Id, ct);
        Destination = destination ?? Work.WorkDate ?? settings.DefaultDate(clock);
        if (!settings.IsDemo && Work.State != Domain.LocalState.Packed)
            Employees = await queries.AvailableEmployees(Destination, ct);
        OwnerEligible = Work.EmployeeId is { } owner && Work.WorkDate is { } date && Work.State != Domain.LocalState.Packed
            && await queries.OwnerEligible(owner, date, ct);
    }
}
