using System.Net;
using System.Text;
using AngleSharp.Html.Dom;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FulfilDesk.Tests;

public sealed class HttpWorkflowTests
{
    [Fact]
    public async Task Actual_forms_complete_workflow_with_CSRF_real_SQLite_and_labelled_HTTP_test_double_then_reopen()
    {
        using var data = new DeskTestDirectory();
        DateTime packedAt;
        long eventCount;
        const string date = "2026-11-13";
        await using (var f = new DeskFactory(data))
        {
            using var client = f.Browser();
            await Forms.Import(client, Forms.Csv(name: "\"  =FICTIONAL(), staff\""));
            await Forms.Connect(client);
            using var db = f.NewDb();
            var employee = await db.Employees.AsNoTracking().SingleAsync();
            Assert.Equal(HttpStatusCode.Redirect, (await Forms.Post(client, "/?Date=" + date, "Availability", new()
            { ["employeeId"] = employee.Id.ToString(), ["available"] = "true", ["version"] = "0", ["Date"] = date })).StatusCode);
            Assert.Equal(HttpStatusCode.Redirect, (await Forms.Post(client, "/?Date=" + date, "Refresh")).StatusCode);
            var order = await db.Orders.AsNoTracking().SingleAsync();
            Assert.Equal(HttpStatusCode.Redirect, (await Forms.Post(client, "/?Date=" + date, "Assign", new()
            { ["employeeId"] = employee.Id.ToString(), ["orderId"] = order.Id.ToString(), ["version"] = order.Version.ToString(), ["Date"] = date })).StatusCode);
            var workPage = "/Order/" + order.Id;
            Assert.Equal(HttpStatusCode.Redirect, (await Forms.Post(client, workPage, "Start")).StatusCode);
            foreach (var line in await db.Lines.AsNoTracking().ToArrayAsync())
                Assert.Equal(HttpStatusCode.Redirect, (await Forms.Post(client, workPage, "Check", new() { ["lineId"] = line.Id.ToString(), ["isChecked"] = "true" })).StatusCode);
            Assert.Equal(HttpStatusCode.Redirect, (await Forms.Post(client, workPage, "Pack")).StatusCode);
            var work = await db.Orders.AsNoTracking().SingleAsync();
            packedAt = work.PackedAtUtc!.Value;
            Assert.Equal(DateTimeKind.Utc, packedAt.Kind); Assert.Equal(LocalState.Packed, work.State);
            var packedHtml = await client.GetStringAsync(workPage);
            Assert.Contains("Packed in FulfilDesk; NexaCart unchanged", packedHtml);
            Assert.DoesNotContain("discard@example.invalid", packedHtml);
            var print = await client.GetStringAsync("/Print/" + work.Id);
            Assert.Contains("2026-11-13", print); Assert.Contains("TEST-SKU", print); Assert.Contains("source eligibility is unverified", print);
            var export = await Forms.Post(client, "/History?Date=" + date, "Export", new() { ["acknowledge"] = "true" });
            export.EnsureSuccessStatusCode();
            var bytes = await export.Content.ReadAsByteArrayAsync();
            Assert.Equal(new byte[] { 0xef, 0xbb, 0xbf }, bytes[..3]);
            var csv = Encoding.UTF8.GetString(bytes);
            Assert.Contains("'  =FICTIONAL(), staff", csv); Assert.Contains("CONFIRMED", csv);
            Assert.Contains("Packed in FulfilDesk; NexaCart unchanged", csv); Assert.Contains("2026-11-13T12:00:00.0000000Z", csv);
            Assert.DoesNotContain("discard", csv); Assert.DoesNotContain("ADDRESS", csv);
            Assert.Contains("fulfildesk-handoff-20261113", export.Content.Headers.ContentDisposition!.FileName);
            Assert.All(f.HttpDouble.Requests, r => Assert.Equal("GET", r.Method));
            eventCount = await db.Activities.LongCountAsync();
            Assert.True(eventCount >= 8);
        }
        await using (var restarted = new DeskFactory(data))
        {
            using var client = restarted.Browser();
            var connection = await client.GetStringAsync("/Connection"); Assert.Contains("Disconnected", connection);
            using var db = restarted.NewDb();
            var work = await db.Orders.AsNoTracking().Include(x => x.Lines).SingleAsync();
            Assert.Equal(packedAt, work.PackedAtUtc); Assert.All(work.Lines, l => Assert.True(l.IsChecked));
            Assert.Single(await db.Employees.ToListAsync()); Assert.Single(await db.Availability.ToListAsync());
            Assert.Equal(eventCount, await db.Activities.LongCountAsync());
            var csv = await Forms.Post(client, "/History?Date=" + date, "Export", new() { ["acknowledge"] = "true" });
            csv.EnsureSuccessStatusCode(); Assert.Empty(restarted.HttpDouble.Requests);
        }
    }

    [Fact]
    public async Task Local_UI_enforces_CSRF_Host_origin_encoding_no_store_and_session_isolation()
    {
        await using var f = new DeskFactory(); using var a = f.Browser(); using var b = f.Browser();
        var page = await a.GetAsync("/Connection");
        Assert.True(page.Headers.CacheControl!.NoStore);
        Assert.Equal("same-origin", page.Headers.GetValues("Referrer-Policy").Single());
        Assert.Contains("frame-ancestors 'none'", page.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Contains(page.Headers.GetValues("Set-Cookie"), c => c.StartsWith("FulfilDesk.Session=") && c.Contains("httponly") && c.Contains("samesite=strict"));
        foreach (var path in new[] { "/Connection?handler=Connect", "/?handler=Availability", "/Roster?handler=Confirm", "/History?handler=Export" })
            Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string>()))).StatusCode);
        var evilHost = new HttpRequestMessage(HttpMethod.Get, "/"); evilHost.Headers.Host = "rebinding.invalid:5090";
        Assert.Equal(HttpStatusCode.BadRequest, (await a.SendAsync(evilHost)).StatusCode);
        var connectionForm = await Forms.Document(a, "/Connection");
        var validCsrf = ((IHtmlInputElement)connectionForm.QuerySelector("input[name=__RequestVerificationToken]")!).Value;
        foreach (var origin in new[] { "http://remote.invalid", "https://127.0.0.1:5090", "null" })
        {
            using var wrongOrigin = new HttpRequestMessage(HttpMethod.Post, "/Connection?handler=Connect")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                    { ["__RequestVerificationToken"] = validCsrf, ["accessToken"] = Forms.FixtureToken })
            };
            wrongOrigin.Headers.Add("Origin", origin);
            using var rejected = await a.SendAsync(wrongOrigin);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Contains("Same-origin form submission required", await rejected.Content.ReadAsStringAsync());
        }
        using var wrongCsrf = await a.PostAsync("/Connection?handler=Connect", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["__RequestVerificationToken"] = "invalid", ["accessToken"] = Forms.FixtureToken }));
        Assert.Equal(HttpStatusCode.BadRequest, wrongCsrf.StatusCode);
        await Forms.Upload(a, Forms.Csv(name: "<script>alert('FICTIONAL')</script>"));
        var preview = await Forms.Document(a, "/Roster");
        var previewId = ((IHtmlInputElement)preview.QuerySelector("input[name=previewId]")!).Value;
        // Session B cannot commit A's preview even with its own valid antiforgery token.
        var other = await Forms.Document(b, "/Roster");
        var csrf = ((IHtmlInputElement)other.QuerySelector("input[name=__RequestVerificationToken]")!).Value;
        var rejection = await b.PostAsync("/Roster?handler=Confirm", new FormUrlEncodedContent(new Dictionary<string, string>
        { ["__RequestVerificationToken"] = csrf, ["previewId"] = previewId, ["fullDirectory"] = "true" }));
        Assert.Contains("does not belong to this session", await rejection.Content.ReadAsStringAsync());
        using var db = f.NewDb(); Assert.Empty(await db.Employees.ToArrayAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await Forms.Post(a, "/Roster", "Confirm", new() { ["fullDirectory"] = "true" })).StatusCode);
        var roster = await a.GetStringAsync("/Roster"); Assert.DoesNotContain("<script>alert", roster); Assert.Contains("&lt;script&gt;", roster);
        await Forms.Connect(a);
        Assert.Contains("Disconnected", await b.GetStringAsync("/Connection"));
        foreach (var path in new[] { "/Connection", "/", "/Roster", "/History" })
        {
            var html = await a.GetStringAsync(path);
            Assert.DoesNotContain(Forms.FixtureToken, html);
            Assert.DoesNotContain("style=", html); // Razor's default validation placeholder has inline CSS; our summary must not.
        }
        Assert.DoesNotContain(f.Logs.Messages, log => log.Contains(Forms.FixtureToken));
        Assert.DoesNotContain(Forms.FixtureToken, Encoding.UTF8.GetString(await File.ReadAllBytesAsync(Path.Combine(f.DataPath, "fulfildesk.db"))));
        Assert.Equal(HttpStatusCode.Redirect, (await Forms.Post(a, "/Connection", "Disconnect")).StatusCode);
        Assert.Contains("Disconnected", await a.GetStringAsync("/Connection"));
        // Downloads are unsafe POST actions too; acknowledgement is separately enforced.
        var downloadPage = await Forms.Post(a, "/History", "Export");
        Assert.Contains("Acknowledge", await downloadPage.Content.ReadAsStringAsync());
    }
}
