using System.Security.Cryptography;
using System.Text.Json;

namespace FulfilDesk.Web.Services;

// No token/preview serialization: only an opaque random session ID leaves this process.
public sealed class LocalSession(TimeProvider clock, bool readOnly = false)
{
    private readonly object sync = new();
    private string? token;
    private DateTimeOffset tokenUntil;
    private DateTimeOffset retryAfter;
    private long generation;
    private RosterPreview? preview;
    public DateTimeOffset LastSeen { get; set; } = clock.GetUtcNow();
    public RosterPreview? Preview
    {
        get { lock (sync) { if (preview?.ExpiresAt <= clock.GetUtcNow()) preview = null; return preview; } }
        set { lock (sync) preview = value; }
    }

    public void ClearPreview(RosterPreview expected)
    {
        lock (sync) if (ReferenceEquals(preview, expected)) preview = null;
    }
    public bool Connected { get { lock (sync) { Expire(); return token != null; } } }
    public DateTimeOffset? TokenUntil { get { lock (sync) { Expire(); return token == null ? null : tokenUntil; } } }
    public DateTimeOffset? RetryAfter { get { lock (sync) { Expire(); return token != null && retryAfter > clock.GetUtcNow() ? retryAfter : null; } } }

    public void Connect(string value)
    {
        if (readOnly) throw new Domain.DeskException("The fictional portfolio demo cannot accept access tokens.");
        if (string.IsNullOrWhiteSpace(value) || value.Length > 8192 || value.Any(char.IsWhiteSpace) || value.Any(char.IsControl))
            throw new Domain.DeskException("Enter an access token (maximum 8,192 characters, no whitespace). It is never saved to disk.");
        var until = clock.GetUtcNow().AddMinutes(30);
        // Untrusted exp is only used to shorten local retention, never to authorize.
        try
        {
            var parts = value.Split('.');
            if (parts.Length == 3)
            {
                var part = parts[1].Replace('-', '+').Replace('_', '/');
                part = part.PadRight((part.Length + 3) / 4 * 4, '=');
                using var doc = JsonDocument.Parse(Convert.FromBase64String(part));
                if (doc.RootElement.TryGetProperty("exp", out var exp) && exp.TryGetInt64(out var seconds))
                {
                    var hinted = DateTimeOffset.FromUnixTimeSeconds(seconds);
                    if (hinted < until) until = hinted;
                }
            }
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentOutOfRangeException) { }
        if (until <= clock.GetUtcNow()) throw new Domain.DeskException("The token's expiry hint is in the past. Obtain a new ADMIN token locally.");
        lock (sync) { generation++; token = value; tokenUntil = until; retryAfter = default; }
    }

    internal (string Token, long Generation) RequireCredential()
    {
        lock (sync)
        {
            Expire();
            if (token == null) throw new Domain.DeskException("Disconnected or expired token. Enter an ADMIN token on Connection.");
            if (retryAfter > clock.GetUtcNow()) throw new Domain.DeskException("NexaCart rate limit: wait before retrying.");
            return (token, generation);
        }
    }

    internal bool RejectCredential(long requestGeneration)
    {
        lock (sync)
        {
            if (generation != requestGeneration || token == null) return false;
            ClearCredential();
            return true;
        }
    }

    internal bool ThrottleCredential(long requestGeneration, DateTimeOffset until)
    {
        lock (sync)
        {
            Expire();
            if (generation != requestGeneration || token == null) return false;
            if (until > retryAfter) retryAfter = until;
            return true;
        }
    }

    public void Disconnect() { lock (sync) ClearCredential(); }
    private void ClearCredential() { token = null; tokenUntil = default; retryAfter = default; }
    private void Expire() { if (token != null && clock.GetUtcNow() >= tokenUntil) ClearCredential(); }
}

public sealed class LocalSessions(TimeProvider clock) : BackgroundService
{
    public const string CookieName = "FulfilDesk.Session";
    private readonly Dictionary<string, LocalSession> sessions = new(StringComparer.Ordinal);
    private readonly object sync = new();
    public void Sweep()
    {
        lock (sync)
        {
            var now = clock.GetUtcNow();
            foreach (var session in sessions.Values)
            {
                _ = session.Connected; // Clear expired credentials even when there is no browser activity.
                _ = session.Preview; // Drop the bounded preview when it expires.
            }
            foreach (var key in sessions.Where(x => now - x.Value.LastSeen > TimeSpan.FromMinutes(30)).Select(x => x.Key).ToArray())
            { sessions[key].Disconnect(); sessions.Remove(key); }
        }
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        try { while (await timer.WaitForNextTickAsync(stoppingToken)) Sweep(); }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
    public LocalSession Get(HttpContext context)
    {
        lock (sync)
        {
            Sweep();
            var now = clock.GetUtcNow();
            var id = context.Request.Cookies[CookieName];
            if (id == null || !sessions.TryGetValue(id, out var session))
            {
                if (sessions.Count >= 16) throw new Domain.DeskException("Local session limit reached. Close unused sessions and retry after 30 minutes.");
                id = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                sessions[id] = session = new LocalSession(clock);
                context.Response.Cookies.Append(CookieName, id, new CookieOptions
                { HttpOnly = true, SameSite = SameSiteMode.Strict, Secure = context.Request.IsHttps, IsEssential = true, Path = "/" });
            }
            session.LastSeen = now;
            return session;
        }
    }
}

public sealed class CurrentSession(IHttpContextAccessor accessor, Data.DeskSettings settings, TimeProvider clock)
{
    private readonly LocalSession demo = new(clock, readOnly: true);
    public LocalSession Value => settings.IsDemo ? demo : (LocalSession)accessor.HttpContext!.Items[typeof(LocalSession)]!;
}
