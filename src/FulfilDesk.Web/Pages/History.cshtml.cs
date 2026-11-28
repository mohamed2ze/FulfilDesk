using FulfilDesk.Web.Data;
using FulfilDesk.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace FulfilDesk.Web.Pages;

public sealed class HistoryModel(DeskQueries queries, ExportService exports, TimeProvider clock, DeskSettings settings) : DeskPage
{
    [BindProperty(SupportsGet = true)] public DateOnly? Date { get; set; }
    [BindProperty(SupportsGet = true)] public string? OrderSearch { get; set; }
    [BindProperty(SupportsGet = true)] public string? Eligibility { get; set; }
    [BindProperty(SupportsGet = true)] public int OrderPage { get; set; } = 1;
    [BindProperty(SupportsGet = true)] public string? EventSearch { get; set; }
    [BindProperty(SupportsGet = true)] public string? EventAction { get; set; }
    [BindProperty(SupportsGet = true)] public DateOnly? EventFrom { get; set; }
    [BindProperty(SupportsGet = true)] public DateOnly? EventTo { get; set; }
    [BindProperty(SupportsGet = true)] public int EventPage { get; set; } = 1;
    public DateOnly WorkDate => Date ?? settings.DefaultDate(clock);
    public string DateValue => FormDate(WorkDate);
    public HistoryFilter Filter => new(OrderSearch, Eligibility, OrderPage, EventSearch, EventAction, EventFrom, EventTo, EventPage);
    public HistoryView Records { get; private set; } = null!;

    public Dictionary<string, string> Routes(int orderPage, int eventPage, bool includeOrders = true, bool includeEvents = true)
    {
        var routes = new Dictionary<string, string> { ["Date"] = DateValue };
        if (includeOrders)
        {
            if (!string.IsNullOrWhiteSpace(OrderSearch)) routes["OrderSearch"] = OrderSearch;
            if (!string.IsNullOrWhiteSpace(Eligibility)) routes["Eligibility"] = Eligibility;
            if (orderPage > 1) routes["OrderPage"] = orderPage.ToString();
        }
        if (includeEvents)
        {
            if (!string.IsNullOrWhiteSpace(EventSearch)) routes["EventSearch"] = EventSearch;
            if (!string.IsNullOrWhiteSpace(EventAction)) routes["EventAction"] = EventAction;
            if (EventFrom is { } from) routes["EventFrom"] = FormDate(from);
            if (EventTo is { } to) routes["EventTo"] = FormDate(to);
            if (eventPage > 1) routes["EventPage"] = eventPage.ToString();
        }
        return routes;
    }

    public async Task OnGetAsync(CancellationToken ct)
    {
        if (EventFrom > EventTo) ModelState.AddModelError("", "The activity end date must be on or after its start date.");
        await Load(ct);
    }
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
        await Load(ct);
        return Page();
    }

    private async Task Load(CancellationToken ct) => Records = await queries.History(WorkDate, Filter, ct);
}
