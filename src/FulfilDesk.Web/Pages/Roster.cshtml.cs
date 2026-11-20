using FulfilDesk.Web.Data;
using FulfilDesk.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FulfilDesk.Web.Pages;

public sealed record RosterEmployee(string Number, string Name, string Department, string Position, string Status, bool Current);
public sealed class RosterModel(RosterService roster, CurrentSession session, DeskDb db) : DeskPage
{
    private const int PreviewPageSize = 50;
    [BindProperty(SupportsGet = true)] public int PreviewPage { get; set; } = 1;
    public RosterPreview? Preview { get; private set; }
    public int PreviewPages { get; private set; }
    public PreviewChange[] Changes { get; private set; } = [];
    public RosterEmployee[] Employees { get; private set; } = [];
    public DateTime? Imported { get; private set; }
    public async Task OnGetAsync(CancellationToken ct)
    {
        Preview = session.Value.Preview;
        if (Preview is { } preview)
        {
            PreviewPages = Math.Max(1, (preview.Changes.Length + PreviewPageSize - 1) / PreviewPageSize);
            PreviewPage = Math.Clamp(PreviewPage, 1, PreviewPages);
            Changes = preview.Changes.Skip((PreviewPage - 1) * PreviewPageSize).Take(PreviewPageSize).ToArray();
        }
        Employees = await db.Employees.AsNoTracking().OrderBy(x => x.Number).Select(x => new RosterEmployee(x.Number, x.Name, x.Department, x.Position, x.Status, x.IsCurrent)).ToArrayAsync(ct);
        Imported = await db.Imports.OrderByDescending(x => x.Id).Select(x => (DateTime?)x.ImportedAtUtc).FirstOrDefaultAsync(ct);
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
        try { await roster.Commit(session.Value, previewId, fullDirectory, ct); return RedirectToPage(new { imported = true }); }
        catch (Exception ex) when (SafeError(ex)) { await OnGetAsync(ct); return Page(); }
    }
    public IActionResult OnPostCancel() { session.Value.Preview = null; return RedirectToPage(); }
}
