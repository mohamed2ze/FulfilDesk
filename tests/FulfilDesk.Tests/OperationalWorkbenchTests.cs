using System.Net;
using AngleSharp.Html.Dom;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Integrations;
using FulfilDesk.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FulfilDesk.Tests;

public sealed class OperationalWorkbenchTests
{
    private static readonly Guid First = FictionalNexaCartHttp.OrderId;
    private static readonly Guid Second = Guid.Parse("22222222-2222-4222-8222-222222222222");

    [Fact]
    public async Task Rendered_batch_and_pick_forms_require_CSRF_versions_and_full_quantity_confirmation()
    {
        await using var s = new Scenario();
        await PrepareTwo(s);
        using var browser = s.Factory.Browser();
        await Forms.Connect(browser);
        var date = s.Date.ToString("yyyy-MM-dd");
        var boardPath = $"/?Date={date}&Search=TEST-SECOND&SourceStatus=CONFIRMED";
        var doc = await Forms.Document(browser, boardPath);
        var form = (IHtmlFormElement)doc.QuerySelector("form#batch-assign")!;
        var selections = doc.QuerySelectorAll("input[form=batch-assign]").OfType<IHtmlInputElement>().Select(x => x.Value).ToArray();
        Assert.Equal(2, selections.Length);
        var action = form.GetAttribute("action");
        var csrf = ((IHtmlInputElement)form.QuerySelector("input[name=__RequestVerificationToken]")!).Value;
        var fields = selections.Select(x => KeyValuePair.Create("selection", x)).Append(KeyValuePair.Create("employeeId", s.EmployeeId.ToString())).ToArray();
        using var missingCsrf = await browser.PostAsync(action, new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        Assert.Empty(s.Factory.HttpDouble.Requests);

        using var malformed = await browser.PostAsync(action, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["selection"] = "", ["employeeId"] = s.EmployeeId.ToString(), ["__RequestVerificationToken"] = csrf
        }));
        Assert.Contains("selections are invalid", await malformed.Content.ReadAsStringAsync());
        Assert.Empty(s.Factory.HttpDouble.Requests);

        await s.Refresh.Refresh(s.Session, default);
        s.Factory.HttpDouble.Requests.Clear();
        using var stale = await browser.PostAsync(action, new FormUrlEncodedContent(fields.Append(KeyValuePair.Create("__RequestVerificationToken", csrf))));
        Assert.Contains(Rules.Stale, await stale.Content.ReadAsStringAsync());
        Assert.Empty(s.Factory.HttpDouble.Requests);
        Assert.All(await s.Db.Orders.AsNoTracking().ToArrayAsync(), x => Assert.Equal(LocalState.Unassigned, x.State));

        doc = await Forms.Document(browser, boardPath);
        selections = doc.QuerySelectorAll("input[form=batch-assign]").OfType<IHtmlInputElement>().Select(x => x.Value).ToArray();
        fields = selections.Select(x => KeyValuePair.Create("selection", x))
            .Append(KeyValuePair.Create("employeeId", s.EmployeeId.ToString()))
            .Append(KeyValuePair.Create("__RequestVerificationToken", csrf)).ToArray();
        using var assigned = await browser.PostAsync(action, new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.Redirect, assigned.StatusCode);
        Assert.Equal(2, s.Factory.HttpDouble.Requests.Count);
        Assert.Contains("Search=TEST-SECOND", assigned.Headers.Location!.OriginalString);
        Assert.Contains("Assigned 2 orders", await browser.GetStringAsync(assigned.Headers.Location));
        Assert.Equal(2, await s.Db.Activities.CountAsync(x => x.Action == "Ownership assigned/moved"));

        var orderPath = $"/Order/{First:D}";
        using var started = await Forms.Post(browser, orderPath, "Start");
        Assert.Equal(HttpStatusCode.Redirect, started.StatusCode);
        var checkedLine = (await s.Order()).Lines.First();
        using var checkedOne = await Forms.Post(browser, orderPath, "Check", new()
        {
            ["lineId"] = checkedLine.Id.ToString(), ["isChecked"] = "true"
        });
        Assert.Equal(HttpStatusCode.Redirect, checkedOne.StatusCode);
        var priorCheckedAt = (await s.Order()).Lines.Single(x => x.Id == checkedLine.Id).CheckedAtUtc;
        Assert.NotNull(priorCheckedAt);
        s.Factory.Clock.Now = s.Factory.Clock.Now.AddMinutes(1);

        using var unconfirmed = await Forms.Post(browser, orderPath, "CheckAll");
        Assert.Contains("Confirm the full required quantity", await unconfirmed.Content.ReadAsStringAsync());
        Assert.Single((await s.Order()).Lines, x => x.IsChecked);
        using var confirmed = await Forms.Post(browser, orderPath, "CheckAll", new() { ["confirmFullQuantities"] = "true" });
        Assert.Equal(HttpStatusCode.Redirect, confirmed.StatusCode);
        var checkedOrder = await s.Order();
        Assert.All(checkedOrder.Lines, x => Assert.True(x.IsChecked));
        Assert.Equal(priorCheckedAt, checkedOrder.Lines.Single(x => x.Id == checkedLine.Id).CheckedAtUtc);
        var work = await Forms.Document(browser, orderPath);
        Assert.Equal("2", work.QuerySelector("progress")!.GetAttribute("value"));

        var shift = await Forms.Document(browser, $"/Print/Shift?Date={date}&EmployeeId={s.EmployeeId}");
        Assert.Equal(2, shift.QuerySelectorAll(".shift-order").Length);
        Assert.Contains("Checked locally", shift.QuerySelector(".shift-order")!.TextContent);
        Assert.Empty((await Forms.Document(browser, $"/Print/Shift?Date={date}&EmployeeId=999")).QuerySelectorAll(".shift-order"));

        using var packed = await Forms.Post(browser, orderPath, "Pack");
        Assert.Equal(HttpStatusCode.Redirect, packed.StatusCode);
        shift = await Forms.Document(browser, $"/Print/Shift?Date={date}");
        Assert.Contains(Second.ToString("D"), Assert.Single(shift.QuerySelectorAll(".shift-order")).TextContent);
        Assert.All(s.Factory.HttpDouble.Requests, request => Assert.Equal("GET", request.Method));
    }

    [Fact]
    public async Task Batch_eligibility_failure_commits_source_blocker_without_any_assignments()
    {
        await using var s = new Scenario();
        await PrepareTwo(s);
        var items = await Selections(s);
        s.Factory.HttpDouble.Details[Second] = FictionalNexaCartHttp.Detail(Second, status: "CANCELLED");

        var rejected = await Assert.ThrowsAsync<DeskException>(() => s.Workflow.BatchAssign(items, s.EmployeeId, s.Date, s.Session, default));
        Assert.Contains(Second.ToString("D"), rejected.Message);
        Assert.Equal(2, s.Factory.HttpDouble.Requests.Count);
        Assert.All(await s.Db.Orders.AsNoTracking().ToArrayAsync(), x => Assert.Equal(LocalState.Unassigned, x.State));
        Assert.Contains("CANCELLED", await s.Db.Orders.Where(x => x.Id == Second).Select(x => x.BlockReason).SingleAsync());
        Assert.False(await s.Db.Activities.AnyAsync(x => x.Action == "Ownership assigned/moved"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Batch_revalidates_versions_and_availability_after_source_reads(bool newerOrder)
    {
        await using var s = new Scenario();
        await PrepareTwo(s);
        var items = await Selections(s);
        var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        s.Factory.HttpDouble.Override = async (request, ct) =>
        {
            var id = Guid.Parse(request.RequestUri!.Segments[^1]);
            if (id == First)
            {
                reading.TrySetResult();
                await release.Task.WaitAsync(ct);
            }
            return FictionalNexaCartHttp.Json(s.Factory.HttpDouble.Details[id]);
        };
        using var alternateScope = s.Factory.Services.CreateScope();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var pending = s.Workflow.BatchAssign(items, s.EmployeeId, s.Date, s.Session, timeout.Token);

        try
        {
            // This write must finish while the batch is still waiting for its GET.
            await reading.Task.WaitAsync(timeout.Token);
            if (newerOrder)
                await alternateScope.ServiceProvider.GetRequiredService<RefreshService>().RefreshOrder(Second, s.Session, timeout.Token);
            else
                await alternateScope.ServiceProvider.GetRequiredService<WorkflowService>().SetAvailability(s.EmployeeId, s.Date, false, 1, timeout.Token);
        }
        finally { release.TrySetResult(); }

        var rejected = await Assert.ThrowsAsync<DeskException>(() => pending);
        Assert.Contains(newerOrder ? Rules.Stale : "manually available", rejected.Message);
        Assert.All(await s.Db.Orders.AsNoTracking().ToArrayAsync(), x => Assert.Equal(LocalState.Unassigned, x.State));
        Assert.Equal(items[0].Version, (await s.Order()).Version);
        Assert.False(await s.Db.Activities.AnyAsync(x => x.Action == "Ownership assigned/moved"));
    }

    [Fact]
    public async Task Conflicting_source_rejects_bulk_check_without_changing_partial_progress()
    {
        await using var s = new Scenario();
        await s.Prepare(LocalState.Picking);
        var priorLine = (await s.Order()).Lines.First().Id;
        await s.Change(WorkAction.Check, lineId: priorLine, isChecked: true);
        s.Factory.HttpDouble.Details[First] = FictionalNexaCartHttp.Detail(First, quantity: 25);

        await Assert.ThrowsAsync<SourceFailure>(() => s.Change(WorkAction.CheckAll));

        Assert.Equal(priorLine, Assert.Single((await s.Order()).Lines, x => x.IsChecked).Id);
        Assert.True(await s.Db.SourceProblems.AnyAsync(x => x.OrderId == First));
        Assert.False(await s.Db.Activities.AnyAsync(x => x.Action == "All remaining lines checked"));
    }

    [Fact]
    public async Task Board_triage_links_to_source_recheck_and_filters_unavailable_owners()
    {
        await using var s = new Scenario();
        await s.Prepare(LocalState.Assigned);
        var date = s.Date.ToString("yyyy-MM-dd");
        await s.Workflow.SetAvailability(s.EmployeeId, s.Date, false, 1, default);
        using var browser = s.Factory.Browser();
        await Forms.Connect(browser);
        var board = await Forms.Document(browser, $"/?Date={date}&Search=fictional&LocalState=Assigned&Owner={s.EmployeeId}&BlockedOnly=true");

        Assert.Contains("unavailable", board.QuerySelector(".triage-list")!.TextContent);
        Assert.Contains("#resolution", board.QuerySelector(".triage-list a")!.GetAttribute("href"));
        Assert.Single(board.QuerySelectorAll("[aria-labelledby=assigned-heading] tbody tr"));
        Assert.Empty(board.QuerySelectorAll("[aria-labelledby=backlog-heading] tbody tr"));
        var shift = await browser.GetStringAsync($"/Print/Shift?Date={date}");
        Assert.Contains("HOLD", shift);

        s.Factory.HttpDouble.Details.Remove(First);
        var order = $"/Order/{First:D}";
        using var blocked = await Forms.Post(browser, order, "Recheck");
        Assert.Equal(HttpStatusCode.Redirect, blocked.StatusCode);
        Assert.Contains("404", await browser.GetStringAsync(order));
        s.Factory.HttpDouble.Details[First] = FictionalNexaCartHttp.Detail(First);
        using var recovered = await Forms.Post(browser, order, "Recheck");
        Assert.Equal(HttpStatusCode.Redirect, recovered.StatusCode);
        Assert.Null((await s.Order()).BlockReason);
        Assert.Equal(LocalState.Assigned, (await s.Order()).State);
    }

    [Fact]
    public async Task Saved_roster_and_history_paginate_filtered_rows_and_preserve_filters()
    {
        await using var s = new Scenario();
        await s.Prepare(LocalState.Assigned);
        var staff = Enumerable.Range(1, 51).Select(i => Forms.Csv($"SHIFT-{i:000}", $"Picker {i}", "OnLeave")[Forms.Header.Length..]);
        await s.Import(Forms.Csv() + string.Concat(staff));
        using var browser = s.Factory.Browser();
        var roster = await Forms.Document(browser, "/Roster?Search=shift-&Status=OnLeave&Membership=current");
        Assert.Equal(50, roster.QuerySelectorAll("#saved-roster tbody tr").Length);
        var rosterNext = roster.QuerySelector("nav[aria-label='Saved roster pages'] a")!.GetAttribute("href")!;
        Assert.Contains("Membership=current", rosterNext);
        Assert.Contains("SHIFT-051", Assert.Single((await Forms.Document(browser, rosterNext)).QuerySelectorAll("#saved-roster tbody tr")).TextContent);
        Assert.Empty((await Forms.Document(browser, "/Roster?Search=%25")).QuerySelectorAll("#saved-roster tbody tr"));

        var day = s.Date.ToString("yyyy-MM-dd");
        var original = await s.Order();
        var otherIds = Enumerable.Range(1, 50).Select(i => Guid.Parse($"40000000-0000-4000-8000-{i:000000000000}")).ToArray();
        s.Db.Orders.AddRange(otherIds.Select(id => new OrderWork
        {
            Id = id, BatchId = original.BatchId, EmployeeId = original.EmployeeId,
            AssignedNumber = original.AssignedNumber, AssignedName = original.AssignedName,
            State = LocalState.Assigned, SourceStatus = "CONFIRMED", SourceCheckedAtUtc = original.SourceCheckedAtUtc
        }));
        s.Db.Activities.AddRange(Enumerable.Range(1, 51).Select(i => new Activity
        {
            AtUtc = s.Factory.Clock.Now.UtcDateTime, OrderId = First, Action = "Fixture review", Detail = $"Fictional activity {i}"
        }));
        s.Db.Activities.Add(new Activity
        {
            AtUtc = s.Factory.Clock.Now.AddDays(1).UtcDateTime, OrderId = First, Action = "Fixture review", Detail = "Outside range"
        });
        await s.Db.SaveChangesAsync();
        var history = await Forms.Document(browser, $"/History?Date={day}&OrderSearch={First:D}&EventSearch={First:D}&EventAction=Fixture%20review&EventFrom={day}&EventTo={day}");
        Assert.Single(history.QuerySelectorAll("#work-records tbody tr"));
        Assert.Equal(50, history.QuerySelectorAll(".timeline li").Length);
        Assert.DoesNotContain("Outside range", history.QuerySelector(".timeline")!.TextContent);
        var older = history.QuerySelector("nav[aria-label='Activity pages'] a")!.GetAttribute("href")!;
        Assert.Contains("OrderSearch=", older);
        Assert.Contains("Fictional activity 1", Assert.Single((await Forms.Document(browser, older)).QuerySelectorAll(".timeline li")).TextContent);
        Assert.Empty((await Forms.Document(browser, $"/History?Date={day}&Eligibility=included")).QuerySelectorAll("#work-records tbody tr"));
        var records = await Forms.Document(browser, $"/History?Date={day}&OrderSearch=Fictional&Eligibility=pending&EventAction=Fixture%20review");
        Assert.Equal(50, records.QuerySelectorAll("#work-records tbody tr").Length);
        var nextRecords = records.QuerySelector("nav[aria-label='Work records pages'] a")!.GetAttribute("href")!;
        Assert.Contains("EventAction=Fixture%20review", nextRecords);
        Assert.Contains(otherIds[^1].ToString("D"),
            Assert.Single((await Forms.Document(browser, nextRecords)).QuerySelectorAll("#work-records tbody tr")).TextContent);
        Assert.Contains("The activity end date must be on or after its start date",
            await browser.GetStringAsync("/History?EventFrom=2026-11-14&EventTo=2026-11-13"));
        Assert.NotEmpty((await Forms.Document(browser, "/History?EventTo=9999-12-31")).QuerySelectorAll(".timeline li"));
    }

    [Fact]
    public async Task Connection_diagnostics_and_health_show_safe_operational_state()
    {
        await using var s = new Scenario();
        await s.Prepare();
        s.Factory.HttpDouble.Override = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        await Assert.ThrowsAsync<SourceFailure>(() => s.Refresh.Refresh(s.Session, default));
        using var browser = s.Factory.Browser();
        using var health = await browser.GetAsync("/healthz");
        Assert.True(health.Headers.CacheControl!.NoStore);
        Assert.False(health.Headers.Contains("Set-Cookie"));
        Assert.Equal("FulfilDesk operational", await health.Content.ReadAsStringAsync());
        await Forms.Connect(browser);
        var diagnostics = await Forms.Document(browser, "/Connection");
        var text = diagnostics.Body!.TextContent;
        Assert.Contains("http://127.0.0.1:8080/", text);
        Assert.Contains("migrations applied", text);
        Assert.Contains("Token held locally", text);
        Assert.Contains("Complete", text);
        Assert.Contains("Failed", text);
        Assert.DoesNotContain(Forms.FixtureToken, text);
        Assert.Equal(2, await s.Db.RefreshAttempts.CountAsync(x => x.DurationMs >= 0 && x.OrdersChecked != null));
    }

    private static Task<BatchAssignItem[]> Selections(Scenario s) =>
        s.Db.Orders.OrderBy(x => x.Id).Select(x => new BatchAssignItem(x.Id, x.Version)).ToArrayAsync();

    private static async Task PrepareTwo(Scenario s)
    {
        var http = s.Factory.HttpDouble;
        http.Details[Second] = FictionalNexaCartHttp.Detail(Second);
        http.Override = (request, _) =>
        {
            var uri = request.RequestUri!;
            if (uri.Query.Contains("CONFIRMED"))
                return Task.FromResult(FictionalNexaCartHttp.Page("CONFIRMED", total: 2, ids: [First, Second]));
            if (uri.Query.Contains("PROCESSING"))
                return Task.FromResult(FictionalNexaCartHttp.Page("PROCESSING", totalPages: 0, total: 0));
            return Task.FromResult(FictionalNexaCartHttp.Json(http.Details[Guid.Parse(uri.Segments[^1])]));
        };
        await s.Prepare();
        http.Override = null;
        http.Requests.Clear();
    }
}
