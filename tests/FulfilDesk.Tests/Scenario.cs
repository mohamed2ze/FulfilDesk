using System.Text;
using FulfilDesk.Web.Data;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FulfilDesk.Tests;

public sealed class Scenario : IAsyncDisposable
{
    public DeskFactory Factory { get; } = new();
    private readonly IServiceScope scope;
    public DeskDb Db => scope.ServiceProvider.GetRequiredService<DeskDb>();
    public WorkflowService Workflow => scope.ServiceProvider.GetRequiredService<WorkflowService>();
    public RefreshService Refresh => scope.ServiceProvider.GetRequiredService<RefreshService>();
    public RosterService Roster => scope.ServiceProvider.GetRequiredService<RosterService>();
    public ExportService Export => scope.ServiceProvider.GetRequiredService<ExportService>();
    public LocalSession Session { get; }
    public DateOnly Date { get; } = new(2026, 11, 13);
    public int EmployeeId { get; private set; }
    public Scenario()
    {
        scope = Factory.Services.CreateScope();
        Session = new LocalSession(Factory.Clock); Session.Connect(Forms.FixtureToken);
    }
    public async Task Import(string csv)
    {
        var preview = await Roster.Preview(new MemoryStream(Encoding.UTF8.GetBytes(csv)), Session, default);
        await Roster.Commit(Session, preview.Id, true, default);
    }
    public async Task Prepare(LocalState state = LocalState.Unassigned)
    {
        await Import(Forms.Csv());
        EmployeeId = await Db.Employees.Select(x => x.Id).SingleAsync();
        await Workflow.SetAvailability(EmployeeId, Date, true, 0, default);
        await Refresh.Refresh(Session, default);
        if (state == LocalState.Unassigned) return;
        await Change(WorkAction.Assign, EmployeeId, Date);
        if (state == LocalState.Assigned) return;
        await Change(WorkAction.Start);
        if (state == LocalState.Picking) return;
        foreach (var id in (await Order()).Lines.Select(x => x.Id)) await Change(WorkAction.Check, lineId: id, isChecked: true);
        await Change(WorkAction.Pack);
    }
    public async Task<OrderWork> Order()
    {
        Db.ChangeTracker.Clear();
        return await Db.Orders.AsNoTracking().Include(x => x.Lines).Include(x => x.Batch).SingleAsync(x => x.Id == FictionalNexaCartHttp.OrderId);
    }
    public async Task Change(WorkAction action, int? employeeId = null, DateOnly? date = null, string? reason = null, int? lineId = null, bool isChecked = false)
    {
        var order = await Order();
        await Workflow.Change(new(order.Id, order.Version, action, employeeId, date, reason, lineId, isChecked), Session, default);
    }
    public async ValueTask DisposeAsync() { scope.Dispose(); await Factory.DisposeAsync(); }
}
