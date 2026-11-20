using FulfilDesk.Web.Data;
using FulfilDesk.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FulfilDesk.Web.Pages;

public sealed class ConnectionModel(DeskSettings settings, CurrentSession session, DeskDb db) : DeskPage
{
    public string SourceUrl => settings.Source.AbsoluteUri;
    public bool Connected => session.Value.Connected;
    public DateTimeOffset? Until => session.Value.TokenUntil;
    public DateTime? LastRefresh { get; private set; }
    public async Task OnGetAsync(CancellationToken ct) => LastRefresh = await db.Metadata.Select(x => x.LastRefreshUtc).SingleAsync(ct);
    public async Task<IActionResult> OnPostConnectAsync(string? accessToken, CancellationToken ct)
    {
        ModelState.Remove("accessToken"); // Never reflect attempted token values into rendered forms.
        try { session.Value.Connect(accessToken ?? ""); return RedirectToPage(); }
        catch (Exception ex) when (SafeError(ex)) { await OnGetAsync(ct); return Page(); }
    }
    public IActionResult OnPostDisconnect() { session.Value.Disconnect(); return RedirectToPage(); }
}
