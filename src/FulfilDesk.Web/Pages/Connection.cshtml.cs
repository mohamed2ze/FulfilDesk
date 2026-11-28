using FulfilDesk.Web.Data;
using FulfilDesk.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace FulfilDesk.Web.Pages;

public sealed class ConnectionModel(DeskSettings settings, CurrentSession session, DeskQueries queries) : DeskPage
{
    public bool Connected => session.Value.Connected;
    public DateTimeOffset? Until => session.Value.TokenUntil;
    public DateTimeOffset? RetryAfter => session.Value.RetryAfter;
    public DiagnosticsView? Diagnostics { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        if (!settings.IsDemo) Diagnostics = await queries.Diagnostics(ct);
    }
    public async Task<IActionResult> OnPostConnectAsync(string? accessToken, CancellationToken ct)
    {
        ModelState.Remove("accessToken"); // Never reflect attempted token values into rendered forms.
        try { session.Value.Connect(accessToken ?? ""); return RedirectToPage(); }
        catch (Exception ex) when (SafeError(ex)) { await OnGetAsync(ct); return Page(); }
    }
    public IActionResult OnPostDisconnect() { session.Value.Disconnect(); return RedirectToPage(); }
}
