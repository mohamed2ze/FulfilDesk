using System.Net;
using System.Security.Cryptography;
using System.Text;
using AngleSharp.Html.Parser;
using FulfilDesk.Web.Data;
using FulfilDesk.Web.Demo;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Integrations;
using FulfilDesk.Web.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace FulfilDesk.Tests;

public sealed class DemoFactory : WebApplicationFactory<Program>
{
    private IHost? host;
    private string? dataPath;
    public const string Host = "fulfildesk-test.vercel.app";
    public const string DeploymentHost = "fulfildesk-test-instance.vercel.app";
    public ForbiddenDemoHttp Outbound { get; } = new();
    protected override IHost CreateHost(IHostBuilder builder)
    {
        builder.ConfigureHostConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FulfilDesk:Mode"] = "PortfolioDemo", ["VERCEL"] = "1",
            ["VERCEL_PROJECT_PRODUCTION_URL"] = Host, ["PORT"] = "10000",
            ["VERCEL_ENV"] = "production", ["VERCEL_URL"] = DeploymentHost
        }));
        host = base.CreateHost(builder);
        dataPath = host.Services.GetRequiredService<DeskSettings>().DataPath;
        return host;
    }
    public Task Stop() => host!.StopAsync();
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (dataPath != null && Directory.Exists(dataPath)) Directory.Delete(dataPath, recursive: true);
    }
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>(); services.AddSingleton<TimeProvider>(new TestClock());
            services.AddHttpClient<NexaCartClient>().ConfigurePrimaryHttpMessageHandler(() => Outbound);
        });
    }
    public HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions
    { BaseAddress = new Uri("https://" + Host), AllowAutoRedirect = false });
    public string DatabasePath => Path.Combine(Services.GetRequiredService<DeskSettings>().DataPath, "fulfildesk.db");
}

// A fail-on-use transport, not a source simulation: demo requests must never reach it.
public sealed class ForbiddenDemoHttp : HttpMessageHandler
{
    public int Calls { get; private set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        throw new InvalidOperationException("Demo attempted an outbound request.");
    }
}

public sealed class DemoTests
{
    private static Task<byte[]> Hash(DemoFactory f) => File.ReadAllBytesAsync(f.DatabasePath);

    [Fact]
    public async Task Actual_demo_pages_browse_representative_states_without_sessions_forms_or_private_details()
    {
        await using var f = new DemoFactory();
        using var browser = f.Browser();
        var before = SHA256.HashData(await Hash(f));
        var paths = new[] { "/", "/Roster", "/Connection", "/History", "/History?Date=2026-11-12",
            "/Print/" + PortfolioDemo.OrderId(4), "/Print/" + PortfolioDemo.OrderId(5), "/Print/Shift" }
            .Concat(Enumerable.Range(1, 12).Select(i => "/Order/" + PortfolioDemo.OrderId(i)));
        foreach (var path in paths)
        {
            using var response = await browser.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl!.NoStore);
            Assert.False(response.Headers.Contains("Set-Cookie"));
            Assert.False(response.Headers.Contains("Server"));
            Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
            Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("Fictional portfolio demo", html);
            Assert.DoesNotContain(Forms.FixtureToken, html);
            Assert.DoesNotContain(DeskFactory.Root, html);
            Assert.DoesNotContain("StackTrace", html);
            Assert.DoesNotContain("style=", html);
            var document = await new HtmlParser().ParseDocumentAsync(html);
            Assert.Empty(document.QuerySelectorAll("form[method=post], input[type=password], input[type=file], input[name=__RequestVerificationToken]"));
        }
        var board = await browser.GetStringAsync("/");
        foreach (var state in new[] { "Assigned", "Picking", "Packed", "CANCELLED", "SHIPPED", "snapshot conflict" })
            Assert.Contains(state, board);
        Assert.Contains("2026-11-13", board); // Not dependent on the hosting machine's current date.
        Assert.Equal(before, SHA256.HashData(await Hash(f)));
        Assert.Null(f.Services.GetService<LocalSessions>());
        Assert.IsType<EphemeralDataProtectionProvider>(f.Services.GetRequiredService<IDataProtectionProvider>());
        Assert.IsType<MemoryKeyRepository>(f.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlRepository);
        Assert.Equal(0, f.Outbound.Calls);
    }

    [Fact]
    public async Task Every_operational_handler_and_unsafe_method_is_blocked_before_form_parsing()
    {
        await using var f = new DemoFactory();
        using var browser = f.Browser();
        var before = SHA256.HashData(await Hash(f));
        var paths = new[]
        {
            "/?handler=Open", "/?handler=Availability", "/?handler=Refresh", "/?handler=Assign", "/?handler=BatchAssign",
            "/Connection?handler=Connect", "/Connection?handler=Disconnect",
            "/Roster?handler=Preview", "/Roster?handler=Confirm", "/Roster?handler=Cancel",
            "/History?handler=Export", "/History?handler=Sample",
            "/Order/" + PortfolioDemo.OrderId(4) + "?handler=Start",
            "/Order/" + PortfolioDemo.OrderId(4) + "?handler=Check",
            "/Order/" + PortfolioDemo.OrderId(4) + "?handler=CheckAll",
            "/Order/" + PortfolioDemo.OrderId(4) + "?handler=Recheck",
            "/Order/" + PortfolioDemo.OrderId(4) + "?handler=Pack",
            "/Order/" + PortfolioDemo.OrderId(4) + "?handler=Assign"
        };
        foreach (var path in paths)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path)
            { Content = new StringContent("intentionally malformed multipart; not a real upload or credential") };
            request.Content.Headers.ContentType = new("multipart/form-data"); // Missing boundary must not reach the form parser.
            using var response = await browser.SendAsync(request);
            Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
            Assert.Contains("GET", response.Content.Headers.Allow);
            Assert.DoesNotContain("Set-Cookie", response.Headers.Select(x => x.Key));
        }
        foreach (var method in new[] { "PUT", "PATCH", "DELETE", "OPTIONS", "TRACE", "CUSTOM" })
        {
            using var response = await browser.SendAsync(new HttpRequestMessage(new HttpMethod(method), "/"));
            Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        }
        using var getBody = new HttpRequestMessage(HttpMethod.Get, "/Roster") { Content = new StringContent("fictional body") };
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.SendAsync(getBody)).StatusCode);
        Assert.Equal(before, SHA256.HashData(await Hash(f)));
        Assert.Equal(0, f.Outbound.Calls);
    }

    [Fact]
    public async Task Sample_csv_is_labelled_qualifying_and_does_not_write_an_export_event()
    {
        await using var f = new DemoFactory();
        using var browser = f.Browser();
        var before = SHA256.HashData(await Hash(f));
        using var response = await browser.GetAsync("/History?handler=Sample&Date=2026-11-13");
        response.EnsureSuccessStatusCode();
        Assert.Contains("FICTIONAL-DEMO", response.Content.Headers.ContentDisposition!.FileName);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0xef, 0xbb, 0xbf }, bytes[..3]);
        var csv = Encoding.UTF8.GetString(bytes);
        Assert.Contains("DataClassification", csv);
        Assert.Contains(PortfolioDemo.Classification, csv);
        Assert.Contains(PortfolioDemo.OrderId(5).ToString(), csv);
        Assert.Contains(PortfolioDemo.OrderId(6).ToString(), csv);
        Assert.Equal(3, csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
        foreach (var number in new[] { 7, 8, 10, 11, 12 }) Assert.DoesNotContain(PortfolioDemo.OrderId(number).ToString(), csv);
        Assert.DoesNotContain("source-disabled", csv);
        Assert.DoesNotContain("@", csv);
        Assert.Equal(before, SHA256.HashData(await Hash(f)));
        await using var scope = f.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DeskDb>();
        Assert.DoesNotContain(await db.Activities.ToListAsync(), x => x.Action == "Dispatch snapshot exported");
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.GetAsync("/History?handler=Sample&Date=invalid")).StatusCode);
    }

    [Fact]
    public async Task Private_storage_source_and_debug_files_are_not_static_downloads()
    {
        await using var f = new DemoFactory();
        using var browser = f.Browser();
        var directory = Path.GetFileName(Path.GetDirectoryName(f.DatabasePath))!;
        foreach (var path in new[] { "/.env", "/App_Data/fulfildesk.db", "/.portfolio-demo/" + directory + "/fulfildesk.db",
            "/FulfilDesk.Web.pdb", "/Demo/PortfolioDemo.cs", "/appsettings.json" })
            Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Demo_services_credentials_EF_and_raw_SQL_fail_closed_even_without_HTTP()
    {
        await using var f = new DemoFactory();
        using var browser = f.Browser();
        await using var scope = f.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<DeskDb>();
        var session = services.GetRequiredService<CurrentSession>().Value;
        Assert.Throws<DeskException>(() => session.Connect(Forms.FixtureToken));
        Assert.False(session.Connected);
        await using var unreadable = new UnreadableDemoUpload();
        await Assert.ThrowsAsync<DeskException>(() => services.GetRequiredService<RosterService>().Preview(unreadable, session, default));
        await Assert.ThrowsAsync<DeskException>(() => services.GetRequiredService<RosterService>().Commit(session, "", true, default));
        await Assert.ThrowsAsync<DeskException>(() => services.GetRequiredService<RefreshService>().Refresh(session, default));
        await Assert.ThrowsAsync<DeskException>(() => services.GetRequiredService<RefreshService>().RecordProblem(PortfolioDemo.OrderId(1), 1, DateTime.UtcNow, "fictional", default));
        var workflow = services.GetRequiredService<WorkflowService>();
        await Assert.ThrowsAsync<DeskException>(() => workflow.OpenBatch(PortfolioDemo.WorkDate, default));
        await Assert.ThrowsAsync<DeskException>(() => workflow.SetAvailability(1, PortfolioDemo.WorkDate, false, 1, default));
        foreach (var action in Enum.GetValues<WorkAction>())
            await Assert.ThrowsAsync<DeskException>(() => workflow.Change(new(PortfolioDemo.OrderId(4), 1, action), session, default));
        await Assert.ThrowsAsync<DeskException>(() => services.GetRequiredService<ExportService>().Export(PortfolioDemo.WorkDate, true, default));
        await Assert.ThrowsAsync<DeskException>(() => services.GetRequiredService<NexaCartClient>().Detail(PortfolioDemo.OrderId(1), session, default));
        await Assert.ThrowsAsync<DeskException>(() => services.GetRequiredService<NexaCartClient>().EligibleIds(session, default));
        Assert.Throws<DeskException>(() => db.SaveChanges());
        await Assert.ThrowsAsync<DeskException>(() => db.SaveChangesAsync());
        Assert.Equal(SqliteOpenMode.ReadOnly, new SqliteConnectionStringBuilder(db.Database.GetConnectionString()).Mode);
        var sql = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync("UPDATE Metadata SET Revision = Revision + 1"));
        Assert.Equal(8, sql.SqliteErrorCode);
        Assert.Equal(0, unreadable.Reads);
        Assert.Equal(0, f.Outbound.Calls);
    }

    [Fact]
    public async Task Host_is_exact_forwarded_headers_cannot_select_it_and_anonymous_visitors_have_no_session_ceiling()
    {
        await using var f = new DemoFactory();
        using var browser = f.Browser();
        using var evil = new HttpRequestMessage(HttpMethod.Get, "/");
        evil.Headers.Host = "attacker.invalid";
        evil.Headers.Add("X-Forwarded-Host", DemoFactory.Host);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.SendAsync(evil)).StatusCode);
        using var ignored = new HttpRequestMessage(HttpMethod.Get, "http://" + DemoFactory.Host + "/");
        ignored.Headers.Add("X-Forwarded-Host", "attacker.invalid");
        ignored.Headers.Add("X-Forwarded-Proto", "https");
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(ignored)).StatusCode); // Simulated private HTTP proxy hop, not external TLS verification.
        for (var i = 0; i < 24; i++)
        {
            using var visitor = f.Browser();
            using var response = await visitor.GetAsync("/");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(response.Headers.Contains("Set-Cookie"));
        }
        using var head = await browser.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/"));
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/healthz")).StatusCode);
    }

    [Fact]
    public async Task The_production_deployment_host_only_redirects_bodyless_reads_to_the_canonical_board()
    {
        await using var f = new DemoFactory();
        using var browser = f.Browser();
        var deployment = new Uri($"https://{DemoFactory.DeploymentHost}/?sample=discard");
        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Head })
        {
            using var request = new HttpRequestMessage(method, deployment);
            using var response = await browser.SendAsync(request);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal(new Uri($"https://{DemoFactory.Host}/"), response.Headers.Location);
        }
        using var post = await browser.PostAsync(deployment, new StringContent("fictional"));
        Assert.Equal(HttpStatusCode.BadRequest, post.StatusCode);
        using var getWithBody = new HttpRequestMessage(HttpMethod.Get, deployment) { Content = new StringContent("fictional") };
        using var rejected = await browser.SendAsync(getWithBody);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
    }

    [Fact]
    public async Task Restart_uses_new_owned_storage_and_never_opens_the_isolated_operational_database()
    {
        await using var operational = new DeskFactory();
        var opPath = Path.Combine(operational.DataPath, "fulfildesk.db");
        var operationalBefore = SHA256.HashData(await File.ReadAllBytesAsync(opPath));
        await using var first = new DemoFactory();
        var oldPath = first.DatabasePath;
        var oldHash = SHA256.HashData(await Hash(first));
        var snapshotDirectory = Directory.GetParent(oldPath)!;
        Assert.StartsWith("fulfildesk-portfolio-", snapshotDirectory.Name);
        Assert.Equal(Path.TrimEndingDirectorySeparator(Path.GetTempPath()), snapshotDirectory.Parent!.FullName);
        Assert.DoesNotContain(operational.DataPath, oldPath);
        await first.Stop();
        await using (var restarted = new DemoFactory())
        {
            using var browser = restarted.Browser();
            Assert.NotEqual(oldPath, restarted.DatabasePath);
            await using var scope = restarted.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<DeskDb>();
            Assert.Equal(PortfolioDemo.SourceMarker, (await db.Metadata.SingleAsync()).SourceUrl);
            Assert.Equal(12, await db.Orders.CountAsync());
            Assert.Equal(6, await db.Employees.CountAsync());
            var timeline = await db.Activities.OrderByDescending(x => x.Id).Select(x => x.AtUtc).ToArrayAsync();
            Assert.Equal(timeline.OrderByDescending(x => x), timeline);
            var missing = await db.Employees.Include(x => x.Import).SingleAsync(x => !x.IsCurrent);
            Assert.True(missing.Import.ImportedAtUtc < (await db.Imports.MaxAsync(x => x.ImportedAtUtc)));
            Assert.True(await db.Availability.AnyAsync(x => x.EmployeeId == missing.Id && x.WorkDate == PortfolioDemo.WorkDate.AddDays(-1) && x.Available));
        }
        Assert.Equal(oldHash, SHA256.HashData(await File.ReadAllBytesAsync(oldPath)));
        Assert.Equal(operationalBefore, SHA256.HashData(await File.ReadAllBytesAsync(opPath)));
    }

    [Theory]
    [InlineData("FulfilDesk:DataDirectory", "App_Data")]
    [InlineData("FulfilDesk:NexaCartBaseUrl", "http://127.0.0.1:8080")]
    [InlineData("FulfilDesk:AccessToken", "FICTIONAL-CONFIG-MUST-BE-REJECTED")]
    [InlineData("VERCEL_PROJECT_PRODUCTION_URL", "http://wrong.vercel.app")]
    [InlineData("VERCEL_PROJECT_PRODUCTION_URL", "attacker.invalid")]
    [InlineData("VERCEL_PROJECT_PRODUCTION_URL", "valid.vercel.app/path")]
    [InlineData("VERCEL_PROJECT_PRODUCTION_URL", "user@valid.vercel.app")]
    [InlineData("VERCEL_PROJECT_PRODUCTION_URL", "")]
    [InlineData("urls", "http://0.0.0.0:10000;http://127.0.0.1:5091")]
    [InlineData("PORT", "18012")]
    [InlineData("PORT", "0")]
    public void Demo_configuration_rejects_operational_inputs_and_ambiguous_origins(string key, string value)
    {
        var values = new Dictionary<string, string?>
        {
            ["FulfilDesk:Mode"] = "PortfolioDemo", ["VERCEL"] = "1",
            ["VERCEL_PROJECT_PRODUCTION_URL"] = "valid.vercel.app"
        };
        values[key] = value;
        Assert.Throws<DeskException>(() => DemoHosting.Validate(new ConfigurationBuilder().AddInMemoryCollection(values).Build()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("portfolioDemo")]
    [InlineData("Unknown")]
    public void Unknown_modes_do_not_fall_back_to_operational(string mode)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["FulfilDesk:Mode"] = mode }).Build();
        Assert.Throws<DeskException>(() => DemoHosting.IsEnabled(config));
    }

    [Fact]
    public async Task Operational_mode_has_no_demo_sample_export_or_automatic_seed()
    {
        await using var f = new DeskFactory();
        using var browser = f.Browser();
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/History?handler=Sample")).StatusCode);
        using var db = f.NewDb();
        Assert.Empty(await db.Orders.ToArrayAsync());
        Assert.Empty(await db.Employees.ToArrayAsync());
        Assert.False(f.Services.GetRequiredService<DeskSettings>().IsDemo);
        Assert.Throws<DeskException>(() => Storage.CreateDemoDirectory(Path.GetFullPath(Path.Combine(DeskFactory.Root, "../NexaCart"))));
    }

    private sealed class UnreadableDemoUpload : MemoryStream
    {
        public int Reads { get; private set; }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        { Reads++; throw new InvalidOperationException("Demo tried to read upload data."); }
    }
}
