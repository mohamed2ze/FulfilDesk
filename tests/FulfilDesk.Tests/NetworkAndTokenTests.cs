using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using FulfilDesk.Web.Data;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Integrations;
using FulfilDesk.Web.Services;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace FulfilDesk.Tests;

public sealed class NetworkAndTokenTests
{
    [Theory]
    [InlineData("http://example.com:8080")][InlineData("http://127.0.0.1:0")][InlineData("http://127.0.0.1:65536")]
    [InlineData("http://user:pass@127.0.0.1:8080")][InlineData("http://127.0.0.1:8080/orders")]
    [InlineData("http://127.0.0.1:8080?x=1")][InlineData("http://127.0.0.1:8080#fragment")]
    [InlineData("http://0.0.0.0:5090")][InlineData("http://127.0.0.2:8080")][InlineData("file:///etc/passwd")]
    [InlineData("http://2130706433:8080")][InlineData("http://127.1:8080")][InlineData("http://localhost.:8080")]
    [InlineData("http://localhost:8080\\@remote.invalid")][InlineData("http://127.0.0.1:5090;http://0.0.0.0:5091")]
    public void Unsafe_source_and_listener_URLs_are_rejected(string url) => Assert.Throws<DeskException>(() => NetworkBoundary.BaseUrl(url));

    [Theory]
    [InlineData("http://127.0.0.1:8080")][InlineData("http://[::1]:8080/")][InlineData("https://localhost:8443")]
    public void Narrow_loopback_URLs_are_allowed(string url) => Assert.NotNull(NetworkBoundary.BaseUrl(url));

    [Fact]
    public void Destination_resolution_redirect_and_proxy_settings_are_fail_closed()
    {
        Assert.Throws<HttpRequestException>(() => NetworkBoundary.RequireLoopback([IPAddress.Loopback, IPAddress.Parse("203.0.113.1")]));
        Assert.Throws<HttpRequestException>(() => NetworkBoundary.RequireLoopback([]));
        NetworkBoundary.RequireLoopback([IPAddress.Loopback, IPAddress.IPv6Loopback]);
        using var handler = NetworkBoundary.Handler();
        Assert.False(handler.UseProxy); Assert.False(handler.AllowAutoRedirect); Assert.False(handler.UseCookies); Assert.NotNull(handler.ConnectCallback);
    }

    [Theory]
    [InlineData(401)][InlineData(403)]
    public async Task Auth_failures_clear_memory_token_without_retry_or_leaking_response_body(int status)
    {
        var clock = new TestClock(); var session = new LocalSession(clock); session.Connect(Forms.FixtureToken);
        var transport = new FictionalNexaCartHttp { Override = (_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent("PRIVATE-SOURCE-ERROR") }) };
        using var http = new HttpClient(transport);
        var adapter = new NexaCartClient(http, new(new Uri("http://127.0.0.1:8080"), new Uri("http://127.0.0.1:5090"), "unused"), clock);
        var ex = await Assert.ThrowsAsync<SourceFailure>(() => adapter.Detail(FictionalNexaCartHttp.OrderId, session, default));
        Assert.DoesNotContain("PRIVATE-SOURCE-ERROR", ex.Message); Assert.False(session.Connected); Assert.Single(transport.Requests);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(429)]
    public async Task Delayed_response_cannot_clear_or_throttle_a_replacement_credential(int status)
    {
        var clock = new TestClock();
        var session = new LocalSession(clock);
        session.Connect(Forms.FixtureToken);
        const string replacement = "FICTIONAL-RECONNECTED-ADMIN-TOKEN";
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transport = new FictionalNexaCartHttp { Override = async (request, ct) =>
        {
            if (request.Headers.Authorization?.Parameter == replacement)
                return FictionalNexaCartHttp.Json(FictionalNexaCartHttp.Detail(FictionalNexaCartHttp.OrderId));
            entered.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            var response = new HttpResponseMessage((HttpStatusCode)status);
            if (status == 429) response.Headers.RetryAfter = new(TimeSpan.FromSeconds(60));
            return response;
        } };
        using var http = new HttpClient(transport);
        var adapter = new NexaCartClient(http, new(new Uri("http://127.0.0.1:8080"), new Uri("http://127.0.0.1:5090"), "unused"), clock);
        var pending = adapter.Detail(FictionalNexaCartHttp.OrderId, session, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        session.Connect(replacement);
        release.SetResult();
        await Assert.ThrowsAsync<SourceFailure>(() => pending);
        Assert.True(session.Connected);
        Assert.NotNull(await adapter.Detail(FictionalNexaCartHttp.OrderId, session, default));
        Assert.Equal(2, transport.Requests.Count);
    }

    [Theory]
    [InlineData("redirect")][InlineData("html")][InlineData("429")][InlineData("refused")]
    public async Task Unsafe_unavailable_and_rate_limited_responses_never_become_success(string failure)
    {
        var clock = new TestClock(); var session = new LocalSession(clock); session.Connect(Forms.FixtureToken);
        var transport = new FictionalNexaCartHttp { Override = (_, _) =>
        {
            if (failure == "refused") throw new HttpRequestException();
            var response = new HttpResponseMessage(failure == "redirect" ? HttpStatusCode.Redirect : failure == "429" ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK);
            response.Content = new StringContent("not JSON", Encoding.UTF8, "text/html");
            if (failure == "redirect") response.Headers.Location = new Uri("https://remote.invalid/steal");
            if (failure == "429") response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(60));
            return Task.FromResult(response);
        } };
        using var http = new HttpClient(transport);
        var adapter = new NexaCartClient(http, new(new Uri("http://127.0.0.1:8080"), new Uri("http://127.0.0.1:5090"), "unused"), clock);
        await Assert.ThrowsAsync<SourceFailure>(() => adapter.Detail(FictionalNexaCartHttp.OrderId, session, default));
        if (failure == "429") { await Assert.ThrowsAsync<DeskException>(() => adapter.Detail(FictionalNexaCartHttp.OrderId, session, default)); Assert.Single(transport.Requests); }
        Assert.Single(transport.Requests);
    }

    [Fact]
    public async Task Displayed_rate_limit_cooldown_is_bounded_and_clears_when_elapsed_or_disconnected()
    {
        var clock = new TestClock();
        var session = new LocalSession(clock);
        session.Connect(Forms.FixtureToken);
        var transport = new FictionalNexaCartHttp
        {
            Override = (_, _) =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(10));
                return Task.FromResult(response);
            }
        };
        using var http = new HttpClient(transport);
        var adapter = new NexaCartClient(http, new(new Uri("http://127.0.0.1:8080"), new Uri("http://127.0.0.1:5090"), "unused"), clock);
        await Assert.ThrowsAsync<SourceFailure>(() => adapter.Detail(FictionalNexaCartHttp.OrderId, session, default));
        Assert.Equal(clock.Now.AddSeconds(120), session.RetryAfter);

        clock.Now = clock.Now.AddSeconds(120);
        Assert.Null(session.RetryAfter);
        Assert.True(session.Connected);
        await Assert.ThrowsAsync<SourceFailure>(() => adapter.Detail(FictionalNexaCartHttp.OrderId, session, default));
        Assert.NotNull(session.RetryAfter);
        session.Disconnect();
        Assert.Null(session.RetryAfter);
    }

    [Fact]
    public void Tokens_expire_disconnect_and_are_not_carried_by_new_process_memory_or_other_sessions()
    {
        var clock = new TestClock(); var a = new LocalSession(clock); var b = new LocalSession(clock);
        a.Connect(Forms.FixtureToken); Assert.True(a.Connected); Assert.False(b.Connected);
        clock.Now += TimeSpan.FromMinutes(31); Assert.False(a.Connected);
        a.Connect(Forms.FixtureToken); a.Disconnect(); Assert.False(a.Connected);
        var payload = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new { exp = clock.Now.AddSeconds(1).ToUnixTimeSeconds() })).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        a.Connect($"header.{payload}.untrusted-signature"); clock.Now += TimeSpan.FromSeconds(2); Assert.False(a.Connected);
        var first = new LocalSessions(clock); var context = new DefaultHttpContext(); var local = first.Get(context); local.Connect(Forms.FixtureToken);
        var cookie = context.Response.Headers.SetCookie.ToString().Split(';')[0];
        var restarted = new LocalSessions(clock); var newContext = new DefaultHttpContext(); newContext.Request.Headers.Cookie = cookie;
        Assert.False(restarted.Get(newContext).Connected);
    }

    [Fact]
    public void Private_storage_rejects_external_paths_and_wwwroot()
    {
        var root = Path.Combine(DeskFactory.Root, "src/FulfilDesk.Web");
        Assert.Throws<DeskException>(() => Storage.Resolve(Path.Combine(DeskFactory.Root, "../NexaCart"), "App_Data"));
        Assert.Throws<DeskException>(() => Storage.Resolve(Path.Combine(root, "wwwroot"), "data"));
        Assert.Throws<DeskException>(() => Storage.Resolve(root, "../../../../NexaCart"));
        Assert.Throws<DeskException>(() => Storage.Resolve(root, "/tmp/unapproved"));
        Assert.Throws<DeskException>(() => Storage.Resolve(root, "wwwroot/data"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Private_storage_rejects_existing_and_dangling_symlinks(bool targetExists)
    {
        if (OperatingSystem.IsWindows()) return; // Symlink creation can require elevated privileges on Windows.
        using var owned = new DeskTestDirectory();
        var root = Path.Combine(DeskFactory.Root, "src/FulfilDesk.Web");
        var target = Path.Combine(owned.PathOnDisk, "target");
        if (targetExists) Directory.CreateDirectory(target);
        var link = Path.Combine(owned.PathOnDisk, "link");
        Directory.CreateSymbolicLink(link, target);
        Assert.Equal(targetExists, Directory.Exists(target));
        var failure = Assert.Throws<DeskException>(() => Storage.Resolve(root, Path.GetRelativePath(root, Path.Combine(link, "data"))));
        Assert.Contains("Symlinked storage paths", failure.Message);
        Assert.False(Directory.Exists(Path.Combine(target, "data")));
    }

    [Fact]
    public void Session_and_preview_memory_are_bounded_and_swept_without_source_requests()
    {
        var clock = new TestClock(); using var store = new LocalSessions(clock);
        var first = store.Get(new DefaultHttpContext()); first.Connect(Forms.FixtureToken);
        first.Preview = new RosterPreview("fictional-preview", clock.Now.AddMinutes(10), 0, [], 0, 0, 0, 0, []);
        for (var i = 1; i < 16; i++) store.Get(new DefaultHttpContext());
        Assert.Throws<DeskException>(() => store.Get(new DefaultHttpContext()));
        clock.Now += TimeSpan.FromMinutes(11); store.Sweep(); Assert.Null(first.Preview);
        clock.Now += TimeSpan.FromMinutes(20); store.Sweep(); Assert.False(first.Connected);
        Assert.NotNull(store.Get(new DefaultHttpContext()));
    }
}
