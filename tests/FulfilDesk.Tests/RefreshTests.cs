using System.Net;
using System.Text;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Integrations;
using FulfilDesk.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FulfilDesk.Tests;

public sealed class RefreshTests
{
    [Fact]
    public async Task Multiple_pages_statuses_duplicates_and_tracked_details_use_only_supported_GETs()
    {
        await using var s = new Scenario();
        var ids = Enumerable.Range(1, 101).Select(i => Guid.Parse($"00000000-0000-4000-8000-{i:000000000000}")).ToArray();
        s.Factory.HttpDouble.Override = (r, _) =>
        {
            if (r.RequestUri!.AbsolutePath == "/api/v1/admin/orders")
            {
                if (r.RequestUri.Query.Contains("CONFIRMED"))
                    return Task.FromResult(r.RequestUri.Query.Contains("page=0") ? FictionalNexaCartHttp.Page("CONFIRMED", 0, 2, 102, ids[..100]) : FictionalNexaCartHttp.Page("CONFIRMED", 1, 2, 102, ids[99..]));
                return Task.FromResult(FictionalNexaCartHttp.Page("PROCESSING", ids: [ids[0]]));
            }
            var id = Guid.Parse(r.RequestUri.AbsolutePath.Split('/')[^1]);
            return Task.FromResult(FictionalNexaCartHttp.Json(FictionalNexaCartHttp.Detail(id)));
        };
        Assert.Equal(101, await s.Refresh.Refresh(s.Session, default));
        Assert.Equal(101, await s.Db.Orders.CountAsync());
        Assert.Equal(104, s.Factory.HttpDouble.Requests.Count);
        Assert.All(s.Factory.HttpDouble.Requests, r => { Assert.Equal("GET", r.Method); Assert.StartsWith("/api/v1/admin/orders", r.Uri.AbsolutePath); });
    }

    [Fact]
    public async Task Advancing_page_with_the_same_ID_set_in_reverse_order_is_rejected()
    {
        await using var s = new Scenario(); await s.Prepare();
        var last = await s.Db.Metadata.Select(x => x.LastRefreshUtc).SingleAsync();
        var ids = Enumerable.Range(1, 100).Select(i => Guid.Parse($"00000000-0000-4000-8000-{i:000000000000}")).ToArray();
        s.Factory.HttpDouble.Requests.Clear();
        s.Factory.HttpDouble.Override = (r, _) => Task.FromResult(r.RequestUri!.Query.Contains("page=0")
            ? FictionalNexaCartHttp.Page("CONFIRMED", 0, 2, 200, ids)
            : FictionalNexaCartHttp.Page("CONFIRMED", 1, 2, 200, ids.Reverse().ToArray()));
        var failure = await Assert.ThrowsAsync<SourceFailure>(() => s.Refresh.Refresh(s.Session, default));
        Assert.Contains("repeating NexaCart pagination", failure.Message);
        Assert.Equal(2, s.Factory.HttpDouble.Requests.Count);
        Assert.Single(await s.Db.Orders.ToArrayAsync());
        Assert.Equal(last, await s.Db.Metadata.Select(x => x.LastRefreshUtc).SingleAsync());
    }

    [Theory]
    [InlineData("CANCELLED")]
    [InlineData("404")]
    public async Task A_known_blocker_before_a_later_detail_failure_survives_in_handoff_and_CSV(string blocker)
    {
        await using var s = new Scenario(); await s.Prepare(LocalState.Packed);
        var other = Guid.Parse("22222222-2222-4222-8222-222222222222");
        var packed = await s.Order();
        s.Factory.HttpDouble.Override = (r, _) => Task.FromResult(TwoOrderPage(r, packed.Id, other)
            ?? FictionalNexaCartHttp.Json(FictionalNexaCartHttp.Detail(Guid.Parse(r.RequestUri!.Segments[^1]))));
        Assert.Equal(2, await s.Refresh.Refresh(s.Session, default));
        packed = await s.Order();
        var last = await s.Db.Metadata.Select(x => x.LastRefreshUtc).SingleAsync();
        s.Factory.Clock.Now += TimeSpan.FromMinutes(1);
        s.Factory.HttpDouble.Override = (r, _) => Task.FromResult(TwoOrderPage(r, packed.Id, other) ??
            (r.RequestUri!.Segments[^1] == packed.Id.ToString("D")
                ? blocker == "404" ? new HttpResponseMessage(HttpStatusCode.NotFound) : FictionalNexaCartHttp.Json(FictionalNexaCartHttp.Detail(packed.Id, blocker))
                : new HttpResponseMessage(HttpStatusCode.InternalServerError)));

        await Assert.ThrowsAsync<SourceFailure>(() => s.Refresh.Refresh(s.Session, default));

        var retained = await s.Order();
        Assert.Equal(packed.Version, retained.Version);
        Assert.Equal(packed.SourceStatus, retained.SourceStatus);
        Assert.Equal(packed.SourceCheckedAtUtc, retained.SourceCheckedAtUtc);
        Assert.Equal(packed.AssignedName, retained.AssignedName);
        Assert.Equal(packed.PackedAtUtc, retained.PackedAtUtc);
        Assert.Equal(packed.Lines.Select(x => (x.Id, x.CheckedAtUtc)), retained.Lines.Select(x => (x.Id, x.CheckedAtUtc)));
        Assert.Equal(2, await s.Db.Orders.CountAsync());
        Assert.Equal(last, await s.Db.Metadata.Select(x => x.LastRefreshUtc).SingleAsync());
        Assert.False((await s.Db.RefreshAttempts.OrderByDescending(x => x.Id).FirstAsync()).Success);
        using var browser = s.Factory.Browser();
        var history = await browser.GetStringAsync($"/History?Date={s.Date:yyyy-MM-dd}");
        Assert.Contains("<strong>0</strong> qualifying packed orders", history);
        Assert.Contains(packed.Id.ToString("D"), history);
        Assert.Contains("Excluded: Source", history);
        Assert.Contains(blocker, history);
        var csv = Encoding.UTF8.GetString(await s.Export.Export(s.Date, true, default));
        Assert.DoesNotContain(packed.Id.ToString("D"), csv);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_older_failed_refresh_cannot_replace_a_newer_source_result(bool newerFails)
    {
        await using var s = new Scenario(); await s.Prepare(LocalState.Packed);
        var id = FictionalNexaCartHttp.OrderId;
        var other = Guid.Parse("22222222-2222-4222-8222-222222222222");
        var lastSuccess = await s.Db.Metadata.Select(x => x.LastRefreshUtc).SingleAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        s.Factory.HttpDouble.Override = async (r, ct) =>
        {
            if (TwoOrderPage(r, id, other) is { } page) return page;
            if (r.RequestUri!.Segments[^1] == id.ToString("D")) return new(HttpStatusCode.NotFound);
            entered.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            return new(HttpStatusCode.InternalServerError);
        };
        var pending = s.Refresh.Refresh(s.Session, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            s.Factory.Clock.Now += TimeSpan.FromMinutes(1);
            using var scope = s.Factory.Services.CreateScope();
            var newer = scope.ServiceProvider.GetRequiredService<RefreshService>();
            if (newerFails)
            {
                s.Factory.HttpDouble.Override = (r, _) => Task.FromResult(TwoOrderPage(r, id, other) ??
                    (r.RequestUri!.Segments[^1] == id.ToString("D")
                        ? FictionalNexaCartHttp.Json(FictionalNexaCartHttp.Detail(id, "SHIPPED"))
                        : new HttpResponseMessage(HttpStatusCode.InternalServerError)));
                await Assert.ThrowsAsync<SourceFailure>(() => newer.Refresh(s.Session, default));
            }
            else
            {
                s.Factory.HttpDouble.Override = null;
                Assert.Equal(1, await newer.Refresh(s.Session, default));
            }
        }
        finally { release.TrySetResult(); }
        await Assert.ThrowsAsync<SourceFailure>(() => pending);
        if (newerFails)
            Assert.Contains("SHIPPED", (await s.Db.SourceProblems.SingleAsync()).Reason);
        else
            Assert.Empty(await s.Db.SourceProblems.ToArrayAsync());
        Assert.Equal(newerFails ? 0 : 1, await s.Export.Qualifying(s.Date).CountAsync());
        Assert.Equal(newerFails ? lastSuccess : s.Factory.Clock.Now.UtcDateTime,
            await s.Db.Metadata.Select(x => x.LastRefreshUtc).SingleAsync());
    }

    private static HttpResponseMessage? TwoOrderPage(HttpRequestMessage r, Guid first, Guid second) =>
        r.RequestUri!.AbsolutePath != "/api/v1/admin/orders" ? null : r.RequestUri.Query.Contains("CONFIRMED")
            ? FictionalNexaCartHttp.Page("CONFIRMED", total: 2, ids: [first, second])
            : FictionalNexaCartHttp.Page("PROCESSING", total: 0, totalPages: 0);

    [Fact]
    public async Task Filtered_absence_does_not_mean_cancelled_and_packed_orders_are_rechecked()
    {
        await using var s = new Scenario(); await s.Prepare(LocalState.Packed);
        s.Factory.HttpDouble.Override = (r, _) => Task.FromResult(r.RequestUri!.AbsolutePath == "/api/v1/admin/orders"
            ? FictionalNexaCartHttp.Page(r.RequestUri.Query.Contains("CONFIRMED") ? "CONFIRMED" : "PROCESSING", total: 0, totalPages: 0)
            : FictionalNexaCartHttp.Json(FictionalNexaCartHttp.Detail(FictionalNexaCartHttp.OrderId, "SHIPPED")));
        await s.Refresh.Refresh(s.Session, default);
        var order = await s.Order(); Assert.Equal("SHIPPED", order.SourceStatus); Assert.Equal(LocalState.Packed, order.State);
        Assert.Equal(0, await s.Export.Qualifying(s.Date).CountAsync());
        Assert.NotNull(order.PackedAtUtc);
    }

    [Theory]
    [InlineData("500")][InlineData("timeout")][InlineData("malformed")][InlineData("wrong-id")]
    [InlineData("unknown-status")][InlineData("snapshot-drift")][InlineData("oversized")][InlineData("pagination")]
    public async Task Failed_staged_refresh_preserves_prior_snapshots_checks_and_last_success(string failure)
    {
        await using var s = new Scenario(); await s.Prepare(LocalState.Picking);
        var original = await s.Order(); await s.Change(WorkAction.Check, lineId: original.Lines[0].Id, isChecked: true);
        original = await s.Order();
        var last = await s.Db.Metadata.AsNoTracking().Select(x => x.LastRefreshUtc).SingleAsync();
        s.Factory.Clock.Now += TimeSpan.FromMinutes(1);
        s.Factory.HttpDouble.Override = (r, _) =>
        {
            var list = r.RequestUri!.AbsolutePath == "/api/v1/admin/orders";
            if (list) return Task.FromResult(failure == "pagination" ? FictionalNexaCartHttp.Page("CONFIRMED", page: 7) :
                r.RequestUri.Query.Contains("CONFIRMED") ? FictionalNexaCartHttp.Page("CONFIRMED") : FictionalNexaCartHttp.Page("PROCESSING", total: 0, totalPages: 0));
            return failure switch
            {
                "500" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)),
                "timeout" => throw new TaskCanceledException(),
                "malformed" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{", Encoding.UTF8, "application/json") }),
                "wrong-id" => Task.FromResult(FictionalNexaCartHttp.Json(FictionalNexaCartHttp.Detail(Guid.NewGuid()))),
                "unknown-status" => Task.FromResult(FictionalNexaCartHttp.Json(FictionalNexaCartHttp.Detail(original.Id, "UNKNOWN"))),
                "snapshot-drift" => Task.FromResult(FictionalNexaCartHttp.Json(FictionalNexaCartHttp.Detail(original.Id, quantity: 100))),
                "oversized" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string('x', NexaCartClient.MaxResponseBytes + 1), Encoding.UTF8, "application/json") }),
                _ => Task.FromResult(FictionalNexaCartHttp.Json(FictionalNexaCartHttp.Detail(original.Id)))
            };
        };
        await Assert.ThrowsAsync<SourceFailure>(() => s.Refresh.Refresh(s.Session, default));
        var after = await s.Order();
        Assert.Equal(original.SourceCheckedAtUtc, after.SourceCheckedAtUtc); Assert.Equal(original.SourceStatus, after.SourceStatus);
        Assert.Equal(original.Version, after.Version); Assert.Equal(original.Lines.Select(x => (x.Id, x.IsChecked, x.Quantity)), after.Lines.Select(x => (x.Id, x.IsChecked, x.Quantity)));
        Assert.Equal(last, await s.Db.Metadata.AsNoTracking().Select(x => x.LastRefreshUtc).SingleAsync());
        Assert.False((await s.Db.RefreshAttempts.OrderByDescending(x => x.Id).FirstAsync()).Success);
    }

    [Fact]
    public async Task Detail_404_preserves_known_work_and_new_listed_order_has_no_fabricated_items()
    {
        await using var s = new Scenario(); await s.Prepare(LocalState.Picking);
        s.Factory.HttpDouble.Details.Clear();
        await s.Refresh.Refresh(s.Session, default);
        var known = await s.Order(); Assert.Equal(LocalState.Picking, known.State); Assert.Equal(2, known.Lines.Count); Assert.Contains("404", known.BlockReason);
        await using var fresh = new Scenario(); fresh.Factory.HttpDouble.Details.Clear();
        await fresh.Refresh.Refresh(fresh.Session, default);
        var unavailable = await fresh.Order(); Assert.Empty(unavailable.Lines); Assert.Contains("404", unavailable.BlockReason);
        Assert.Null(unavailable.SourceCreatedAtUtc);
    }

    [Fact]
    public async Task Complete_refresh_is_rejected_if_local_work_changes_while_HTTP_is_in_flight()
    {
        await using var s = new Scenario(); await s.Prepare();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        s.Factory.HttpDouble.Override = async (r, ct) =>
        {
            if (r.RequestUri!.AbsolutePath == "/api/v1/admin/orders")
                return r.RequestUri.Query.Contains("CONFIRMED") ? FictionalNexaCartHttp.Page("CONFIRMED") : FictionalNexaCartHttp.Page("PROCESSING", total: 0, totalPages: 0);
            entered.SetResult(); await release.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            return FictionalNexaCartHttp.Json(FictionalNexaCartHttp.Detail(FictionalNexaCartHttp.OrderId));
        };
        var pending = s.Refresh.Refresh(s.Session, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        using (var scope = s.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<WorkflowService>().OpenBatch(s.Date.AddDays(2), default);
        release.SetResult();
        await Assert.ThrowsAsync<DeskException>(() => pending);
    }
}
