using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using FulfilDesk.Web.Data;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Integrations;
using FulfilDesk.Web.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace FulfilDesk.Tests;

public sealed class TestClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
}

// FICTIONAL HTTP TEST DOUBLE. No source project/service is contacted or seeded.
public sealed class FictionalNexaCartHttp : HttpMessageHandler
{
    public static readonly Guid OrderId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    public ConcurrentQueue<(string Method, Uri Uri)> Requests { get; } = new();
    public Dictionary<Guid, object> Details { get; } = new() { [OrderId] = Detail(OrderId) };
    public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? Override { get; set; }
    public static object Detail(Guid id, string status = "CONFIRMED", string name = "Fictional item", int quantity = 3, string sku = "TEST-SKU", bool reverse = false) => new
    {
        id, status, createdAt = "2026-11-10T10:00:00Z", updatedAt = "2026-11-13T11:00:00Z",
        items = reverse ? new[] { new { productId = (Guid?)null, productName = "Second fictional item", sku = "TEST-SECOND", quantity = 2 }, new { productId = (Guid?)null, productName = name, sku, quantity } }
            : new[] { new { productId = (Guid?)null, productName = name, sku, quantity }, new { productId = (Guid?)null, productName = "Second fictional item", sku = "TEST-SECOND", quantity = 2 } },
        customerEmail = "discarded@example.invalid", totalAmount = 123.45, shippingAddress = new { line1 = "DO NOT PERSIST FICTIONAL ADDRESS" }
    };
    public static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    public static HttpResponseMessage Page(string status, int page = 0, int totalPages = 1, int total = 1, Guid[]? ids = null) => Json(new
    {
        content = (ids ?? (status == "CONFIRMED" && total != 0 ? [OrderId] : [])).Select(id => new { id, status, createdAt = "2026-11-10T10:00:00Z" }),
        page, size = 100, totalElements = total, totalPages, first = page == 0, last = totalPages == 0 || page == totalPages - 1
    });
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Enqueue((request.Method.Method, request.RequestUri!));
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
        Assert.False(string.IsNullOrEmpty(request.Headers.Authorization?.Parameter));
        Assert.Equal("127.0.0.1", request.RequestUri!.Host);
        if (Override != null) return Override(request, ct);
        var path = request.RequestUri.AbsolutePath;
        if (path == "/api/v1/admin/orders")
        {
            Assert.Contains("page=0&size=100", request.RequestUri.Query);
            return Task.FromResult(request.RequestUri.Query.Contains("status=CONFIRMED") ? Page("CONFIRMED") : Page("PROCESSING", total: 0, totalPages: 0));
        }
        Assert.StartsWith("/api/v1/admin/orders/", path);
        var id = Guid.Parse(path.Split('/')[^1]);
        return Task.FromResult(Details.TryGetValue(id, out var detail) ? Json(detail) : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}

public sealed class CapturedLogs : ILoggerProvider
{
    public ConcurrentQueue<string> Messages { get; } = new();
    public ILogger CreateLogger(string categoryName) => new Sink(this);
    public void Dispose() { }
    private sealed class Sink(CapturedLogs owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => owner.Messages.Enqueue(formatter(state, exception));
    }
}

public sealed class DeskTestDirectory : IDisposable
{
    public string RelativePath { get; } = $"App_Data/tests/{Guid.NewGuid():N}";
    public string PathOnDisk => Path.Combine(DeskFactory.Root, "src/FulfilDesk.Web", RelativePath);

    public DeskTestDirectory() => Directory.CreateDirectory(PathOnDisk);

    public void Dispose() => Directory.Delete(PathOnDisk, recursive: true);
}

public sealed class DeskFactory : WebApplicationFactory<Program>
{
    private static string FilePath([CallerFilePath] string path = "") => path;
    public static string Root => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(FilePath())!, "../.."));
    private readonly DeskTestDirectory? ownedDirectory;
    private readonly DeskTestDirectory directory;
    public string RelativeData => directory.RelativePath;
    public string DataPath => directory.PathOnDisk;
    public FictionalNexaCartHttp HttpDouble { get; } = new();
    public TestClock Clock { get; } = new();
    public CapturedLogs Logs { get; } = new();
    public DeskFactory(DeskTestDirectory? data = null)
    {
        directory = data ?? (ownedDirectory = new DeskTestDirectory());
        using var db = NewDb();
        db.Database.Migrate();
        if (!db.Metadata.Any()) { db.Metadata.Add(new DeskMetadata { SourceUrl = "http://127.0.0.1:8080/" }); db.SaveChanges(); }
    }
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (ownedDirectory != null && Directory.Exists(DataPath)) ownedDirectory.Dispose();
    }
    public DeskDb NewDb() => new(new DbContextOptionsBuilder<DeskDb>().UseSqlite($"Data Source={Path.Combine(DataPath, "fulfildesk.db")};Foreign Keys=True;Pooling=False;Default Timeout=5").Options);
    protected override IHost CreateHost(IHostBuilder builder)
    {
        builder.ConfigureHostConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["urls"] = "http://127.0.0.1:5090", ["FulfilDesk:DataDirectory"] = RelativeData,
            ["FulfilDesk:NexaCartBaseUrl"] = "http://127.0.0.1:8080"
        }));
        return base.CreateHost(builder);
    }
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>(); services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<ILoggerProvider>(Logs);
            services.AddHttpClient<NexaCartClient>().ConfigurePrimaryHttpMessageHandler(() => HttpDouble);
        });
    }
    public HttpClient Browser()
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://127.0.0.1:5090"), AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("Origin", "http://127.0.0.1:5090");
        return client;
    }
}

public static class Forms
{
    public const string FixtureToken = "FICTIONAL-HTTP-TEST-DOUBLE-ADMIN-TOKEN";
    public const string Header = "EmployeeNumber,Name,WorkEmail,Department,Position,Manager,Type,Status,HireDate,Location\r\n";
    public static string Csv(string number = "EMP-TEST", string name = "Fictional Staff", string status = "Active") => Header + $"{number},{name},discard@example.invalid,Ops,Picker,,Full time,{status},2025-01-01,\r\n";
    public static async Task<IHtmlDocument> Document(HttpClient client, string path)
    {
        var response = await client.GetAsync(path); response.EnsureSuccessStatusCode();
        return await new HtmlParser().ParseDocumentAsync(await response.Content.ReadAsStringAsync());
    }
    public static async Task<HttpResponseMessage> Post(HttpClient client, string page, string handler, Dictionary<string, string>? values = null)
    {
        var doc = await Document(client, page);
        var form = doc.QuerySelectorAll("form").OfType<IHtmlFormElement>().First(f => f.Action.Contains("handler=" + handler, StringComparison.Ordinal));
        var fields = form.QuerySelectorAll("input[type=hidden]").OfType<IHtmlInputElement>().ToDictionary(x => x.Name!, x => x.Value);
        if (values != null) foreach (var (key, value) in values) fields[key] = value;
        return await client.PostAsync(form.GetAttribute("action"), new FormUrlEncodedContent(fields));
    }
    public static async Task Upload(HttpClient client, string csv)
    {
        var doc = await Document(client, "/Roster");
        var form = (IHtmlFormElement)doc.QuerySelector("form[enctype]")!;
        using var body = new MultipartFormDataContent();
        body.Add(new StringContent(((IHtmlInputElement)form.QuerySelector("input[name=__RequestVerificationToken]")!).Value), "__RequestVerificationToken");
        body.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(csv)), "directory", "fictional-directory.csv");
        var response = await client.PostAsync(form.GetAttribute("action"), body);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }
    public static async Task Import(HttpClient client, string? csv = null)
    {
        await Upload(client, csv ?? Csv());
        var confirmed = await Post(client, "/Roster", "Confirm", new() { ["fullDirectory"] = "true" });
        Assert.Equal(HttpStatusCode.Redirect, confirmed.StatusCode);
    }
    public static async Task Connect(HttpClient client)
    {
        var response = await Post(client, "/Connection", "Connect", new() { ["accessToken"] = FixtureToken });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }
}
