using System.Net;
using System.Text;
using System.Text.Json;
using FulfilDesk.Web.Integrations;
using FulfilDesk.Web.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FulfilDesk.Tests;

public sealed class LiveContractFixtureTests
{
    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Fact]
    public async Task Captured_real_NexaCart_envelopes_stay_compatible_with_the_strict_client()
    {
        var confirmed = Fixture("nexacart-admin-orders-confirmed-page.json");
        var processing = Fixture("nexacart-admin-orders-processing-page.json");
        var detail = Fixture("nexacart-admin-orders-detail.json");
        using var detailDoc = JsonDocument.Parse(detail);
        var detailId = detailDoc.RootElement.GetProperty("id").GetGuid();
        using var confirmedDoc = JsonDocument.Parse(confirmed);
        var confirmedIds = confirmedDoc.RootElement.GetProperty("content").EnumerateArray()
            .Select(x => x.GetProperty("id").GetGuid()).ToHashSet();
        Assert.Contains(detailId, confirmedIds);

        using var transport = new CapturedNexaCartHttp(detailId, confirmed, processing, detail);
        var clock = new TestClock();
        var session = new LocalSession(clock);
        session.Connect(Forms.FixtureToken);
        using var client = new HttpClient(transport);
        var adapter = new NexaCartClient(client, new(new Uri("http://127.0.0.1:8080"), new Uri("http://127.0.0.1:5090"), "unused"), clock);

        var ids = await adapter.EligibleIds(session, default);
        Assert.Equal(confirmedIds, ids);
        var order = await adapter.Detail(detailId, session, default);
        Assert.NotNull(order);
        Assert.Equal("CONFIRMED", order!.Status);
        Assert.Equal(5, order.Lines.Sum(x => x.Quantity));
        Assert.Equal(new[] { "NX-EL-001", "NX-EL-004" }, order.Lines.Select(x => x.Sku));
        Assert.Equal(new[]
        {
            "/api/v1/admin/orders?status=CONFIRMED&page=0&size=100",
            "/api/v1/admin/orders?status=PROCESSING&page=0&size=100",
            $"/api/v1/admin/orders/{detailId:D}"
        }, transport.Requests.Select(r => r.PathAndQuery));
        Assert.All(transport.Requests, request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("127.0.0.1", request.Host);
        });
    }

    [Fact]
    public async Task Captured_real_Emplyo_export_header_and_rows_are_accepted_and_committed()
    {
        var raw = Fixture("emplyo-employee-directory.csv");
        Assert.Equal(new byte[] { 0xef, 0xbb, 0xbf }, raw[..3]);
        var text = Encoding.UTF8.GetString(raw);
        Assert.Contains("\r\n", text);
        Assert.Equal(RosterParser.Headers, text.TrimStart('\uFEFF').Split("\r\n", 2)[0].Split(','));

        var rows = await RosterParser.Parse(new MemoryStream(raw));
        Assert.Equal(20, rows.Length);
        Assert.Equal(17, rows.Count(r => r.Status == "Active"));
        Assert.Equal(1, rows.Count(r => r.Status == "OnLeave"));
        Assert.Equal(1, rows.Count(r => r.Status == "Pending"));
        Assert.Equal(1, rows.Count(r => r.Status == "Terminated"));

        await using var s = new Scenario();
        await s.Import(text);
        Assert.Equal(20, await s.Db.Employees.CountAsync(x => x.IsCurrent));
        Assert.Equal(17, await s.Db.Employees.CountAsync(x => x.IsCurrent && x.Status == "Active"));
        var employee = await s.Db.Employees.AsNoTracking().SingleAsync(x => x.Number == "EMP-0013");
        Assert.Equal("Aisha Bello", employee.Name);
        Assert.Equal("Customer Support", employee.Department);
        Assert.Equal("Active", employee.Status);
    }

    private sealed class CapturedNexaCartHttp(Guid detailId, byte[] confirmed, byte[] processing, byte[] detail) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Host, string PathAndQuery)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method, request.RequestUri!.Host, request.RequestUri.PathAndQuery));
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.False(string.IsNullOrWhiteSpace(request.Headers.Authorization?.Parameter));
            var path = request.RequestUri.AbsolutePath;
            var query = request.RequestUri.Query;
            byte[]? body = null;
            if (path == "/api/v1/admin/orders" && query.Contains("status=CONFIRMED", StringComparison.Ordinal)) body = confirmed;
            else if (path == "/api/v1/admin/orders" && query.Contains("status=PROCESSING", StringComparison.Ordinal)) body = processing;
            else if (path == $"/api/v1/admin/orders/{detailId:D}") body = detail;
            if (body == null) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
            response.Content.Headers.ContentType = new("application/json");
            return Task.FromResult(response);
        }
    }
}
