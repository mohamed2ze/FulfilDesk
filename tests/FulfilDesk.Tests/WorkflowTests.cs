using System.Net;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Integrations;
using FulfilDesk.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FulfilDesk.Tests;

public sealed class WorkflowTests
{
    [Theory]
    [InlineData("name")][InlineData("sku")]
    public async Task Changed_name_or_exact_SKU_is_not_silently_adopted(string field)
    {
        await using var s = new Scenario(); await s.Prepare(LocalState.Picking);
        var before = await s.Order();
        s.Factory.HttpDouble.Details[before.Id] = FictionalNexaCartHttp.Detail(before.Id,
            name: field == "name" ? "Changed fictional product" : "Fictional item", sku: field == "sku" ? "test-sku" : "TEST-SKU");
        await Assert.ThrowsAsync<SourceFailure>(() => s.Change(WorkAction.Check, lineId: before.Lines[0].Id, isChecked: true));
        var after = await s.Order();
        Assert.Equal(before.Lines.Select(x => (x.Id, x.Sku, x.Name, x.IsChecked)), after.Lines.Select(x => (x.Id, x.Sku, x.Name, x.IsChecked)));
        Assert.Single(await s.Db.SourceProblems.ToListAsync());
    }

    [Fact]
    public async Task Workflow_rejects_skips_unrelated_lines_unchecked_pack_repeat_pack_and_stale_forms()
    {
        await using var s = new Scenario(); await s.Prepare();
        await Assert.ThrowsAsync<DeskException>(() => s.Change(WorkAction.Pack));
        await Assert.ThrowsAsync<DeskException>(() => s.Change(WorkAction.Start));
        await s.Change(WorkAction.Assign, s.EmployeeId, s.Date);
        var stale = await s.Order();
        await Assert.ThrowsAsync<DeskException>(() => s.Change(WorkAction.Check, lineId: stale.Lines[0].Id, isChecked: true));
        await s.Change(WorkAction.Start);
        await Assert.ThrowsAsync<DeskException>(() => s.Workflow.Change(new(stale.Id, stale.Version, WorkAction.Start), s.Session, default));
        await Assert.ThrowsAsync<DeskException>(() => s.Change(WorkAction.Check, lineId: int.MaxValue, isChecked: true));
        await Assert.ThrowsAsync<DeskException>(() => s.Change(WorkAction.Pack));
        foreach (var line in (await s.Order()).Lines) await s.Change(WorkAction.Check, lineId: line.Id, isChecked: true);
        await s.Change(WorkAction.Pack);
        var packed = await s.Order();
        Assert.Equal(LocalState.Packed, packed.State); Assert.NotNull(packed.PackedAtUtc);
        await Assert.ThrowsAsync<DeskException>(() => s.Change(WorkAction.Pack));
        await Assert.ThrowsAsync<DeskException>(() => s.Change(WorkAction.Assign, s.EmployeeId, s.Date.AddDays(1), "Try packed"));
        Assert.Single(await s.Db.Orders.ToListAsync());
        Assert.Equal(1, await s.Db.Activities.CountAsync(x => x.Action == "Packed locally"));
    }

    [Theory]
    [InlineData("Pending")][InlineData("OnLeave")][InlineData("Suspended")][InlineData("Terminated")]
    public async Task Roster_ineligibility_clears_future_not_past_and_preserves_work(string status)
    {
        await using var s = new Scenario(); await s.Prepare(LocalState.Picking);
        var order = await s.Order(); var line = order.Lines[0];
        await s.Change(WorkAction.Check, lineId: line.Id, isChecked: true);
        await s.Workflow.SetAvailability(s.EmployeeId, s.Date.AddDays(-1), true, 0, default);
        await s.Workflow.SetAvailability(s.EmployeeId, s.Date.AddDays(1), true, 0, default);
        await s.Import(Forms.Csv(name: "Changed roster name", status: status));
        var plans = await s.Db.Availability.AsNoTracking().OrderBy(x => x.WorkDate).ToArrayAsync();
        Assert.True(plans[0].Available); Assert.False(plans[1].Available); Assert.False(plans[2].Available);
        await Assert.ThrowsAsync<DeskException>(() => s.Change(WorkAction.Check, lineId: line.Id, isChecked: false));
        var after = await s.Order();
        Assert.True(after.Lines.Single(x => x.Id == line.Id).IsChecked); Assert.Equal("Fictional Staff", after.AssignedName);
        await s.Import(Forms.Csv());
        Assert.False((await s.Db.Availability.AsNoTracking().SingleAsync(x => x.WorkDate == s.Date)).Available);
        await Assert.ThrowsAsync<DeskException>(() => s.Change(WorkAction.Pack));
    }

    [Fact]
    public async Task Missing_staff_and_manual_unavailability_block_work_reassignment_retains_checks_and_reason()
    {
        await using var s = new Scenario(); await s.Prepare(LocalState.Picking);
        var line = (await s.Order()).Lines[0]; await s.Change(WorkAction.Check, lineId: line.Id, isChecked: true);
        await s.Import(Forms.Csv(number: "NEW-TEST", name: "New fictional owner"));
        var old = await s.Db.Employees.AsNoTracking().SingleAsync(x => x.Id == s.EmployeeId);
        Assert.False(old.IsCurrent); Assert.Equal("Active", old.Status);
        var owner = await s.Db.Employees.AsNoTracking().SingleAsync(x => x.IsCurrent);
        Assert.Empty(await s.Db.Availability.Where(x => x.EmployeeId == owner.Id).ToListAsync());
        await Assert.ThrowsAsync<DeskException>(() => s.Change(WorkAction.Check, lineId: line.Id, isChecked: false));
        await Assert.ThrowsAsync<DeskException>(() => s.Change(WorkAction.Assign, owner.Id, s.Date.AddDays(1), "Owner changed"));
        await s.Workflow.SetAvailability(owner.Id, s.Date.AddDays(1), true, 0, default);
        await Assert.ThrowsAsync<DeskException>(() => s.Change(WorkAction.Assign, owner.Id, s.Date.AddDays(1)));
        await s.Change(WorkAction.Assign, owner.Id, s.Date.AddDays(1), "Fictional handover reason");
        var changed = await s.Order();
        Assert.Equal(LocalState.Picking, changed.State); Assert.Equal(owner.Id, changed.EmployeeId);
        Assert.Equal(s.Date.AddDays(1), changed.Batch!.WorkDate); Assert.True(changed.Lines.Single(x => x.Id == line.Id).IsChecked);
        Assert.Contains(await s.Db.Activities.ToArrayAsync(), x => x.Detail.Contains("Fictional handover reason") && x.Detail.Contains("Fictional Staff"));
        var availability = await s.Db.Availability.AsNoTracking().SingleAsync(x => x.EmployeeId == owner.Id);
        await s.Workflow.SetAvailability(owner.Id, s.Date.AddDays(1), false, availability.Version, default);
        await Assert.ThrowsAsync<DeskException>(() => s.Change(WorkAction.Check, lineId: line.Id, isChecked: false));
    }

    [Theory]
    [InlineData("PENDING")][InlineData("CANCELLED")][InlineData("SHIPPED")][InlineData("DELIVERED")]
    public async Task Fresh_ineligible_source_observation_is_saved_without_forward_action(string status)
    {
        await using var s = new Scenario(); await s.Prepare(LocalState.Picking);
        foreach (var l in (await s.Order()).Lines) await s.Change(WorkAction.Check, lineId: l.Id, isChecked: true);
        s.Factory.HttpDouble.Details[FictionalNexaCartHttp.OrderId] = FictionalNexaCartHttp.Detail(FictionalNexaCartHttp.OrderId, status);
        await Assert.ThrowsAsync<DeskException>(() => s.Change(WorkAction.Pack));
        var result = await s.Order(); Assert.Equal(status, result.SourceStatus); Assert.Equal(LocalState.Picking, result.State);
        Assert.NotNull(result.BlockReason); Assert.All(result.Lines, x => Assert.True(x.IsChecked));
    }

    [Fact]
    public async Task Item_drift_unknown_status_and_404_block_pack_but_line_reorder_and_null_productId_do_not_reset_checks()
    {
        await using var s = new Scenario(); await s.Prepare(LocalState.Picking);
        var original = await s.Order();
        await s.Change(WorkAction.Check, lineId: original.Lines[0].Id, isChecked: true);
        s.Factory.HttpDouble.Details[original.Id] = FictionalNexaCartHttp.Detail(original.Id, reverse: true);
        await s.Refresh.Refresh(s.Session, default);
        var reordered = await s.Order();
        Assert.Equal(original.Lines.Select(x => x.Id).Order(), reordered.Lines.Select(x => x.Id).Order());
        Assert.True(reordered.Lines.Single(x => x.Id == original.Lines[0].Id).IsChecked);
        s.Factory.HttpDouble.Details[original.Id] = FictionalNexaCartHttp.Detail(original.Id, quantity: 999);
        await Assert.ThrowsAsync<SourceFailure>(() => s.Change(WorkAction.Pack));
        Assert.Equal(original.Lines[0].Quantity, (await s.Order()).Lines[0].Quantity);
        Assert.Single(await s.Db.SourceProblems.ToArrayAsync());
        s.Factory.HttpDouble.Details[original.Id] = FictionalNexaCartHttp.Detail(original.Id, status: "FUTURE_UNKNOWN");
        await Assert.ThrowsAsync<SourceFailure>(() => s.Change(WorkAction.Pack));
        s.Factory.HttpDouble.Details.Remove(original.Id);
        await Assert.ThrowsAsync<DeskException>(() => s.Change(WorkAction.Pack));
        Assert.Contains("404", (await s.Order()).BlockReason);
    }

    [Theory]
    [InlineData(LocalState.Unassigned, WorkAction.Assign)]
    [InlineData(LocalState.Picking, WorkAction.Pack)]
    public async Task Concurrent_scopes_cannot_duplicate_assignment_or_packing(LocalState state, WorkAction action)
    {
        await using var s = new Scenario(); await s.Prepare(state);
        if (action == WorkAction.Pack) foreach (var line in (await s.Order()).Lines) await s.Change(WorkAction.Check, lineId: line.Id, isChecked: true);
        var work = await s.Order();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrivals = 0;
        s.Factory.HttpDouble.Override = async (_, ct) =>
        {
            if (Interlocked.Increment(ref arrivals) == 2) ready.SetResult();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            return FictionalNexaCartHttp.Json(FictionalNexaCartHttp.Detail(work.Id));
        };
        async Task<bool> Attempt(DateOnly date)
        {
            using var scope = s.Factory.Services.CreateScope();
            try
            {
                await scope.ServiceProvider.GetRequiredService<WorkflowService>().Change(new(work.Id, work.Version, action, s.EmployeeId, date), s.Session, default);
                return true;
            }
            catch (DeskException) { return false; }
        }
        await s.Workflow.SetAvailability(s.EmployeeId, s.Date.AddDays(1), true, 0, default);
        var outcomes = await Task.WhenAll(Attempt(s.Date), Attempt(s.Date.AddDays(1)));
        Assert.Single(outcomes, x => x);
        Assert.Single(await s.Db.Orders.AsNoTracking().ToListAsync());
        Assert.Equal(1, await s.Db.Activities.CountAsync(x => x.Action == (action == WorkAction.Pack ? "Packed locally" : "Ownership assigned/moved")));
    }
}
