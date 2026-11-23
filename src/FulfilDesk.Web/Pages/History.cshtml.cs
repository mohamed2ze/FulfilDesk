using FulfilDesk.Web.Data;
using FulfilDesk.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FulfilDesk.Web.Pages;

public sealed class HistoryModel(DeskQueries queries, DeskDb db, ExportService exports, TimeProvider clock, DeskSettings settings) : DeskPage
{
    [BindProperty(SupportsGet = true)] public DateOnly? Date { get; set; }
    [BindProperty(SupportsGet = true)] public int EventPage { get; set; } = 1;
    public DateOnly WorkDate => Date ?? settings.DefaultDate(clock);
    public HandoffOrder[] Orders { get; private set; } = [];
    public Domain.Activity[] Events { get; private set; } = [];
    public int Qualifying => Orders.Count(x => x.Included);
    public bool MoreEvents { get; private set; }
    public async Task OnGetAsync(CancellationToken ct) => await Load(ct);
    public async Task<IActionResult> OnGetSampleAsync(CancellationToken ct)
    {
        if (!settings.IsDemo) return NotFound();
        if (!ModelState.IsValid) return BadRequest();
        return File(await exports.Sample(WorkDate, ct), "text/csv; charset=utf-8", $"fulfildesk-FICTIONAL-DEMO-{WorkDate:yyyyMMdd}.csv");
    }
    public async Task<IActionResult> OnPostExportAsync(bool acknowledge, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            try { return File(await exports.Export(WorkDate, acknowledge, ct), "text/csv; charset=utf-8", $"fulfildesk-handoff-{WorkDate:yyyyMMdd}-{clock.GetUtcNow():yyyyMMddHHmmss}.csv"); }
            catch (Exception ex) when (SafeError(ex)) { }
        }
        await Load(ct); return Page();
    }
    private async Task Load(CancellationToken ct)
    {
        Orders = await queries.Handoff(WorkDate, ct);
        EventPage = Math.Clamp(EventPage, 1, 100000);
        // Activity is an independent UTC audit timeline; work-date records are filtered above.
        var list = await db.Activities.AsNoTracking().OrderByDescending(x => x.Id).Skip((EventPage - 1) * 50).Take(51).ToArrayAsync(ct);
        MoreEvents = list.Length > 50; Events = list.Take(50).ToArray();
    }
}
