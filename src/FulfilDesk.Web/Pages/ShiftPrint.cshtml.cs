using FulfilDesk.Web.Data;
using FulfilDesk.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace FulfilDesk.Web.Pages;

public sealed class ShiftPrintModel(DeskQueries queries, DeskSettings settings, TimeProvider clock) : DeskPage
{
    [BindProperty(SupportsGet = true)] public DateOnly? Date { get; set; }
    [BindProperty(SupportsGet = true)] public int? EmployeeId { get; set; }
    public string DateValue => FormDate(WorkDate);
    public DateOnly WorkDate => Date ?? settings.DefaultDate(clock);
    public AvailableEmployee[] Owners { get; private set; } = [];
    public BatchPrintView Shift { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest("Choose a valid work date and employee.");
        Owners = await queries.ShiftOwners(WorkDate, ct);
        Shift = await queries.BatchPrint(WorkDate, EmployeeId, ct);
        return Page();
    }
}
