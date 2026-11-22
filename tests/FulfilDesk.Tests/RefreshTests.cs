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
