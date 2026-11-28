using FulfilDesk.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace FulfilDesk.Web.Pages;

public sealed class RosterModel(RosterService roster, CurrentSession session, DeskQueries queries) : DeskPage
{
    private const int PreviewPageSize = 50;
    [BindProperty(SupportsGet = true)] public int PreviewPage { get; set; } = 1;
    [BindProperty(SupportsGet = true)] public int RosterPage { get; set; } = 1;
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }
    [BindProperty(SupportsGet = true)] public string? Membership { get; set; }
    public RosterFilter Filter => new(Search, Status, Membership, RosterPage);
    public RosterListView Saved { get; private set; } = null!;
    public RosterPreview? Preview { get; private set; }
    public int PreviewPages { get; private set; }
    public PreviewChange[] Changes { get; private set; } = [];

    public Dictionary<string, string> Routes(int rosterPage, int previewPage = 1)
    {
        var routes = new Dictionary<string, string>();
        if (rosterPage > 1) routes["RosterPage"] = rosterPage.ToString();
        if (previewPage > 1) routes["PreviewPage"] = previewPage.ToString();
        if (!string.IsNullOrWhiteSpace(Search)) routes["Search"] = Search;
        if (!string.IsNullOrWhiteSpace(Status)) routes["Status"] = Status;
        if (!string.IsNullOrWhiteSpace(Membership)) routes["Membership"] = Membership;
        return routes;
    }

    public async Task OnGetAsync(CancellationToken ct)
    {
        Preview = session.Value.Preview;
        if (Preview is { } preview)
        {
            PreviewPages = Math.Max(1, (preview.Changes.Length + PreviewPageSize - 1) / PreviewPageSize);
            PreviewPage = Math.Clamp(PreviewPage, 1, PreviewPages);
            Changes = preview.Changes.Skip((PreviewPage - 1) * PreviewPageSize).Take(PreviewPageSize).ToArray();
        }
        Saved = await queries.Roster(Filter, ct);
    }
    public async Task<IActionResult> OnPostPreviewAsync(IFormFile? directory, CancellationToken ct)
    {
        try
        {
            if (directory == null || directory.Length == 0) throw new Domain.DeskException("Choose the full employee-directory CSV.");
            if (directory.Length > RosterParser.MaxBytes) throw new Domain.DeskException("CSV exceeds the 5 MiB limit.");
            await using var file = directory.OpenReadStream();
            await roster.Preview(file, session.Value, ct);
            return RedirectToPage();
        }
        catch (Exception ex) when (SafeError(ex)) { await OnGetAsync(ct); return Page(); }
    }
    public async Task<IActionResult> OnPostConfirmAsync(string previewId, bool fullDirectory, CancellationToken ct)
    {
        if (!ModelState.IsValid) { await OnGetAsync(ct); return Page(); }
        try { await roster.Commit(session.Value, previewId, fullDirectory, ct); return RedirectToPage(); }
        catch (Exception ex) when (SafeError(ex)) { await OnGetAsync(ct); return Page(); }
    }
    public IActionResult OnPostCancel() { session.Value.Preview = null; return RedirectToPage(); }
}
