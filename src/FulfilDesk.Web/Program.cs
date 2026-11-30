using FulfilDesk.Web.Data;
using FulfilDesk.Web.Demo;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Integrations;
using FulfilDesk.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var demo = DemoHosting.IsEnabled(builder.Configuration);
var deploymentHost = demo ? DemoHosting.ProductionDeploymentHost(builder.Configuration) : null;
if (builder.Configuration.GetSection("Kestrel:Endpoints").GetChildren().Any() ||
    !string.IsNullOrEmpty(builder.Configuration["HTTP_PORTS"]) || !string.IsNullOrEmpty(builder.Configuration["HTTPS_PORTS"]))
    throw new DeskException("Use only ASPNETCORE_URLS for the single loopback listener; Kestrel endpoints/HTTP_PORTS overrides are not supported.");
if (string.Equals(builder.Configuration["FORWARDEDHEADERS_ENABLED"], "true", StringComparison.OrdinalIgnoreCase))
    throw new DeskException("Automatic forwarded-header trust is not supported. FulfilDesk validates its configured origin explicitly.");
if (demo && (args.Contains("migrate") || args.Contains("check")))
    throw new DeskException("Demo maintenance is disabled; startup generates only a fresh fictional database.");
var endpoints = demo ? DemoHosting.Validate(builder.Configuration) :
    (Listener: NetworkBoundary.BaseUrl(builder.Configuration["urls"] ?? "http://127.0.0.1:5090"), Origin: (Uri?)null);
var listener = endpoints.Listener;
builder.WebHost.UseUrls(listener.GetLeftPart(UriPartial.Authority));
builder.Services.Configure<KestrelServerOptions>(o => { o.AddServerHeader = false; o.Limits.MaxRequestBodySize = demo ? 0 : 6 * 1024 * 1024; });
var source = demo ? new Uri("https://source-disabled.invalid/") :
    NetworkBoundary.BaseUrl(builder.Configuration["FulfilDesk:NexaCartBaseUrl"] ?? "http://127.0.0.1:8080");
var data = demo ? await PortfolioDemo.CreateDatabase(builder.Environment.ContentRootPath, DemoHosting.IsVercel(builder.Configuration)) :
    Storage.Resolve(builder.Environment.ContentRootPath, builder.Configuration["FulfilDesk:DataDirectory"] ?? "App_Data");
var settings = new DeskSettings(source, listener, data, demo, endpoints.Origin);
builder.Services.AddSingleton(settings);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<WriteGate>();
if (!demo)
{
    builder.Services.AddSingleton<LocalSessions>();
    builder.Services.AddHostedService(s => s.GetRequiredService<LocalSessions>());
}
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CurrentSession>();
builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider()
    .AddKeyManagementOptions(o => o.XmlRepository = new MemoryKeyRepository());
builder.Services.AddAntiforgery(o =>
{
    o.Cookie.Name = "FulfilDesk.Antiforgery";
    o.Cookie.SameSite = SameSiteMode.Strict; o.Cookie.HttpOnly = true;
});
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = 6 * 1024 * 1024;
    o.MemoryBufferThreshold = 6 * 1024 * 1024; // Bounded uploads never spill raw employee CSV to a shared temp directory.
    o.ValueLengthLimit = 16384; o.ValueCountLimit = 128;
});
builder.Services.AddRazorPages();
builder.Services.AddDbContext<DeskDb>(o => o.UseSqlite(new SqliteConnectionStringBuilder
{ DataSource = Path.Combine(data, "fulfildesk.db"), Mode = demo ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
    ForeignKeys = true, DefaultTimeout = 5, Pooling = false }.ToString()));
builder.Services.AddScoped<DeskWriter>();
builder.Services.AddScoped<RosterService>();
builder.Services.AddScoped<RefreshService>();
builder.Services.AddScoped<WorkflowService>();
builder.Services.AddScoped<ExportService>();
builder.Services.AddScoped<DeskQueries>();
builder.Services.AddHttpClient<NexaCartClient>(c => c.Timeout = Timeout.InfiniteTimeSpan)
    .ConfigurePrimaryHttpMessageHandler(NetworkBoundary.Handler).RemoveAllLoggers();
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<DeskDb>();
    if (!demo && args.Length == 1 && args[0] == "migrate")
    {
        var initializing = Storage.TryCreateDatabase(data);
        if (!initializing) await Storage.RequireSourceOwnership(data, source);
        await db.Database.MigrateAsync();
        if (initializing)
        {
            db.Metadata.Add(new DeskMetadata { SourceUrl = source.AbsoluteUri });
            await db.SaveChangesAsync();
        }
        Storage.Protect(data);
        Console.WriteLine("FulfilDesk private SQLite migrations applied. No source system contacted.");
        return;
    }
    if (!demo && args.Length == 1 && args[0] == "check")
    {
        var dbFile = Path.Combine(data, "fulfildesk.db");
        if (!File.Exists(dbFile))
            throw new DeskException("FulfilDesk database absent. Run: dotnet run --project src/FulfilDesk.Web --no-launch-profile -- migrate");
        await Storage.RequireSourceOwnership(data, source);
        if ((await db.Database.GetPendingMigrationsAsync()).Any())
            throw new DeskException("FulfilDesk schema outdated. Run: dotnet run --project src/FulfilDesk.Web --no-launch-profile -- migrate");
        var diag = await scope.ServiceProvider.GetRequiredService<DeskQueries>().Diagnostics(CancellationToken.None);
        var lastAttempt = diag.RecentAttempts.FirstOrDefault();
        Console.WriteLine("FulfilDesk operational check: OK");
        Console.WriteLine($"  Listener: {listener.AbsoluteUri}");
        Console.WriteLine($"  Bound NexaCart source: {diag.SourceUrl}");
        Console.WriteLine($"  Schema migrations applied: {diag.AppliedMigrations.Length} (Revision {diag.Revision})");
        Console.WriteLine($"  Orders: {diag.TrackedOrders} tracked, {diag.UnassignedOrders} unassigned, {diag.BlockedOrders} blocked");
        Console.WriteLine($"  Roster: {diag.CurrentEmployees} current ({diag.ActiveEmployees} Active), {diag.BatchesCount} work-date batches, {diag.ActivityCount} activity events");
        Console.WriteLine($"  Last complete refresh: {diag.LastRefreshUtc?.ToString("u") ?? "never"}");
        if (lastAttempt != null)
        {
            Console.WriteLine($"  Latest refresh attempt: {(lastAttempt.Success ? "Success" : "Failed")} at {lastAttempt.AtUtc:u}");
            if (lastAttempt.OrdersChecked is { } count && lastAttempt.DurationMs is { } milliseconds)
                Console.WriteLine($"  Refresh metrics: {count} orders checked, {milliseconds} ms");
        }
        return;
    }
    if (!File.Exists(Path.Combine(data, "fulfildesk.db")) || (await db.Database.GetPendingMigrationsAsync()).Any())
        throw new DeskException("FulfilDesk schema absent/outdated. Run: dotnet run --project src/FulfilDesk.Web --no-launch-profile -- migrate");
    var existing = await db.Metadata.AsNoTracking().SingleOrDefaultAsync();
    if (existing == null || existing.SourceUrl != (demo ? PortfolioDemo.SourceMarker : source.AbsoluteUri))
        throw new DeskException("Database source URL does not match configuration. Do not mix source instances; use a separately approved new database.");
    Storage.Protect(data);
}

app.Use(async (context, next) =>
{
    context.Response.Headers.CacheControl = "no-cache, no-store";
    context.Response.Headers.Pragma = "no-cache";
    context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'; object-src 'none'";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "DENY";
    context.Response.Headers["Referrer-Policy"] = demo ? "no-referrer" : "same-origin";
    var expected = settings.Origin.GetLeftPart(UriPartial.Authority);
    var isRead = HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method);
    var hasBody = context.Request.ContentLength > 0 || context.Request.Headers.TransferEncoding.Count != 0;
    // Hosted ingress terminates HTTPS and forwards HTTP privately. Never trust client-supplied
    // X-Forwarded-* values or use them to select an origin. All demo links are relative.
    if (!string.Equals(context.Request.Host.Value, settings.Origin.Authority, StringComparison.OrdinalIgnoreCase) ||
        !demo && context.Request.Scheme != settings.Listener.Scheme)
    {
        if (isRead && !hasBody && deploymentHost != null &&
            string.Equals(context.Request.Host.Value, deploymentHost, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.Redirect(settings.Origin.AbsoluteUri);
            return;
        }
        context.Response.StatusCode = 400;
        await context.Response.WriteAsync("Unapproved Host or scheme.");
        return;
    }
    if (demo)
    {
        context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        if (settings.Origin.Scheme == "https") context.Response.Headers.StrictTransportSecurity = "max-age=31536000";
        if (!isRead)
        {
            context.Response.StatusCode = 405; context.Response.Headers.Allow = "GET, HEAD";
            await context.Response.WriteAsync("Fictional portfolio demo: read-only. Connections, uploads and operational actions are disabled.");
            return;
        }
        if (hasBody)
        { context.Response.StatusCode = 400; await context.Response.WriteAsync("Demo browsing requests must not contain a body."); return; }
    }
    if (!isRead)
    {
        var origin = context.Request.Headers.Origin.ToString();
        var referer = context.Request.Headers.Referer.ToString();
        var sameOrigin = origin == expected || origin.Length == 0 && Uri.TryCreate(referer, UriKind.Absolute, out var r) && r.GetLeftPart(UriPartial.Authority) == expected;
        if (!sameOrigin || context.Request.Headers["Sec-Fetch-Site"] == "cross-site")
        { context.Response.StatusCode = 400; await context.Response.WriteAsync("Same-origin form submission required."); return; }
    }
    try
    {
        if (!demo && context.Request.Path != "/healthz") context.Items[typeof(LocalSession)] = app.Services.GetRequiredService<LocalSessions>().Get(context);
        await next(context);
    }
    catch (Microsoft.AspNetCore.Http.BadHttpRequestException)
    { context.Response.StatusCode = 400; await context.Response.WriteAsync("Request rejected: invalid or oversized form."); }
    catch (Exception ex) when (!context.Response.HasStarted)
    {
        // Never log exception bodies: framework/source/parser errors can contain private values.
        app.Logger.LogWarning("Local request failed: {FailureType}", ex.GetType().Name);
        context.Response.StatusCode = 500;
        await context.Response.WriteAsync("FulfilDesk could not complete the request. No source write was sent. Reload and check local configuration.");
    }
});
app.UseStaticFiles();
app.UseRouting();
app.MapGet("/healthz", () => Results.Text(demo ? "FulfilDesk fictional read-only demo" : "FulfilDesk operational"));
app.MapRazorPages();
await app.RunAsync();

public partial class Program;
