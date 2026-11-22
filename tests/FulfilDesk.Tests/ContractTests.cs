using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FulfilDesk.Web.Integrations;
using FulfilDesk.Web.Services;
using Xunit;

namespace FulfilDesk.Tests;

public sealed class ContractTests
{
    [Theory]
    [InlineData("empty")][InlineData("zero")][InlineData("negative")][InlineData("overflow")][InlineData("duplicate-sku")]
    [InlineData("missing-name")][InlineData("oversized-sku")][InlineData("invalid-product-id")][InlineData("invalid-time")][InlineData("reversed-time")]
    public async Task Malformed_detail_contract_never_becomes_pickable_work(string kind)
    {
        var node = JsonSerializer.SerializeToNode(FictionalNexaCartHttp.Detail(FictionalNexaCartHttp.OrderId))!;
        var lines = (JsonArray)node["items"]!;
        switch (kind)
        {
            case "empty": lines.Clear(); break;
            case "zero": lines[0]!["quantity"] = 0; break;
            case "negative": lines[0]!["quantity"] = -1; break;
            case "overflow": lines[0]!["quantity"] = 2147483648L; break;
            case "duplicate-sku": lines[1]!["sku"] = "TEST-SKU"; break;
            case "missing-name": lines[0]!.AsObject().Remove("productName"); break;
            case "oversized-sku": lines[0]!["sku"] = new string('S', 257); break;
            case "invalid-product-id": lines[0]!["productId"] = "not-a-uuid"; break;
            case "invalid-time": node["updatedAt"] = "Friday 13 Nov 2026Z"; break;
            case "reversed-time": node["updatedAt"] = "2020-01-01T00:00:00Z"; break;
        }
        using var transport = new FictionalNexaCartHttp { Override = (_, _) => Task.FromResult(FictionalNexaCartHttp.Json(node)) };
        var clock = new TestClock(); var session = new LocalSession(clock); session.Connect(Forms.FixtureToken);
        using var client = new HttpClient(transport);
        var adapter = new NexaCartClient(client, new(new Uri("http://127.0.0.1:8080"), new Uri("http://127.0.0.1:5090"), "unused"), clock);
        await Assert.ThrowsAsync<SourceFailure>(() => adapter.Detail(FictionalNexaCartHttp.OrderId, session, default));
    }

    [Theory]
    [InlineData("pages")][InlineData("repeating")][InlineData("orders")][InlineData("wrong-size")]
    public async Task Pagination_limits_and_contract_errors_are_explicit_not_silently_complete(string kind)
    {
        var pageNumber = 0;
        using var transport = new FictionalNexaCartHttp { Override = (_, _) =>
        {
            if (kind == "pages") return Task.FromResult(FictionalNexaCartHttp.Page("CONFIRMED", totalPages: 101, total: 10001));
            if (kind == "wrong-size") return Task.FromResult(FictionalNexaCartHttp.Json(new { content = Array.Empty<object>(), page = 0, size = 20, totalElements = 0, totalPages = 0, first = true, last = true }));
            var ids = Enumerable.Range(pageNumber * 100, 100).Select(i => Guid.Parse($"00000000-0000-4000-8000-{i:000000000000}")).ToArray();
            return Task.FromResult(FictionalNexaCartHttp.Page("CONFIRMED", kind == "repeating" ? 0 : pageNumber++, 60, 6000, ids));
        } };
        var clock = new TestClock(); var session = new LocalSession(clock); session.Connect(Forms.FixtureToken);
        using var client = new HttpClient(transport);
        var adapter = new NexaCartClient(client, new(new Uri("http://127.0.0.1:8080"), new Uri("http://127.0.0.1:5090"), "unused"), clock);
        await Assert.ThrowsAsync<SourceFailure>(() => adapter.EligibleIds(session, default));
        Assert.True(transport.Requests.Count <= 51);
    }

    [Fact]
    public async Task Streaming_limit_applies_even_without_ContentLength_and_cancelled_requests_fail_closed()
    {
        using var transport = new FictionalNexaCartHttp { Override = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(new string('x', NexaCartClient.MaxResponseBytes + 1)))) }) };
        var clock = new TestClock(); var session = new LocalSession(clock); session.Connect(Forms.FixtureToken);
        using var client = new HttpClient(transport);
        transport.Override = (_, _) =>
        {
            var content = new StreamContent(new NonSeekableReadStream(new byte[NexaCartClient.MaxResponseBytes + 1]));
            content.Headers.ContentType = new("application/json");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        };
        var adapter = new NexaCartClient(client, new(new Uri("http://127.0.0.1:8080"), new Uri("http://127.0.0.1:5090"), "unused"), clock);
        await Assert.ThrowsAsync<SourceFailure>(() => adapter.Detail(FictionalNexaCartHttp.OrderId, session, default));
        transport.Override = (_, _) => throw new TaskCanceledException();
        await Assert.ThrowsAsync<SourceFailure>(() => adapter.Detail(FictionalNexaCartHttp.OrderId, session, default));
    }

    private sealed class NonSeekableReadStream(byte[] bytes) : Stream
    {
        private readonly MemoryStream inner = new(bytes);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => inner.ReadAsync(buffer, ct);
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }
}
