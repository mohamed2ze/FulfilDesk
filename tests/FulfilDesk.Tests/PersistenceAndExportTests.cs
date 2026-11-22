using System.Globalization;
using System.Text;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Integrations;
using FulfilDesk.Web.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FulfilDesk.Tests;

public sealed class PersistenceAndExportTests
{
    [Fact]
    public async Task SQLite_itself_enforces_lifetime_identity_line_identity_foreign_keys_and_availability_uniqueness()
    {
        await using var s = new Scenario(); await s.Prepare();
        using (var independent = s.Factory.NewDb())
        {
            independent.Orders.Add(new OrderWork { Id = FictionalNexaCartHttp.OrderId });
            await Assert.ThrowsAsync<DbUpdateException>(() => independent.SaveChangesAsync());
        }
        using (var independent = s.Factory.NewDb())
        {
            var line = (await s.Order()).Lines[0];
            independent.Lines.Add(new OrderLine { OrderId = FictionalNexaCartHttp.OrderId, Sku = line.Sku, Name = "Duplicate", Quantity = 1 });
            await Assert.ThrowsAsync<DbUpdateException>(() => independent.SaveChangesAsync());
        }
        using (var independent = s.Factory.NewDb())
        {
            independent.Availability.Add(new Availability { EmployeeId = s.EmployeeId, WorkDate = s.Date });
            await Assert.ThrowsAsync<DbUpdateException>(() => independent.SaveChangesAsync());
        }
        using (var independent = s.Factory.NewDb())
        {
            independent.Availability.Add(new Availability { EmployeeId = int.MaxValue, WorkDate = s.Date });
            await Assert.ThrowsAsync<DbUpdateException>(() => independent.SaveChangesAsync());
        }
        using (var independent = s.Factory.NewDb())
        {
            independent.Lines.Add(new OrderLine { OrderId = FictionalNexaCartHttp.OrderId, Sku = "ZERO", Name = "Invalid zero", Quantity = 0 });
            await Assert.ThrowsAsync<DbUpdateException>(() => independent.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Independent_connections_enforce_integer_concurrency_without_last_writer_wins()
    {
        await using var s = new Scenario(); await s.Prepare();
        using var a = s.Factory.NewDb(); using var b = s.Factory.NewDb();
        var first = await a.Orders.SingleAsync(); var second = await b.Orders.SingleAsync();
        first.Version++; first.BlockReason = "First observation"; await a.SaveChangesAsync();
        second.Version++; second.BlockReason = "Stale observation";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => b.SaveChangesAsync());
        Assert.Equal("First observation", (await s.Order()).BlockReason);
    }

    [Fact]
    public async Task Dispatch_qualifies_exact_date_and_excludes_known_terminal_unavailable_or_conflicting_history()
    {
        await using var s = new Scenario(); await s.Prepare(LocalState.Packed);
        Assert.Equal(1, await s.Export.Qualifying(s.Date).CountAsync()); Assert.Equal(0, await s.Export.Qualifying(s.Date.AddDays(1)).CountAsync());
        await s.Import(Forms.Csv(name: "Renamed staff"));
        var bytes = await s.Export.Export(s.Date, true, default);
        var csv = Encoding.UTF8.GetString(bytes); Assert.Contains("Fictional Staff", csv); Assert.DoesNotContain("Renamed staff", csv);
        s.Factory.HttpDouble.Details[FictionalNexaCartHttp.OrderId] = FictionalNexaCartHttp.Detail(FictionalNexaCartHttp.OrderId, quantity: 999);
        await Assert.ThrowsAsync<SourceFailure>(() => s.Refresh.Refresh(s.Session, default));
        Assert.Equal(0, await s.Export.Qualifying(s.Date).CountAsync());
        s.Factory.HttpDouble.Details[FictionalNexaCartHttp.OrderId] = FictionalNexaCartHttp.Detail(FictionalNexaCartHttp.OrderId);
        await s.Refresh.Refresh(s.Session, default); Assert.Equal(1, await s.Export.Qualifying(s.Date).CountAsync());
        s.Factory.HttpDouble.Details.Clear(); await s.Refresh.Refresh(s.Session, default);
        Assert.Equal(0, await s.Export.Qualifying(s.Date).CountAsync()); Assert.Equal(LocalState.Packed, (await s.Order()).State);
        s.Factory.HttpDouble.Details[FictionalNexaCartHttp.OrderId] = FictionalNexaCartHttp.Detail(FictionalNexaCartHttp.OrderId, "CANCELLED");
        await s.Refresh.Refresh(s.Session, default); Assert.Equal(0, await s.Export.Qualifying(s.Date).CountAsync());
        Assert.NotEmpty(await s.Db.Activities.ToListAsync()); Assert.Single(await s.Db.Orders.ToListAsync());
    }

    [Theory]
    [InlineData("=SUM(1)")][InlineData("  +1")][InlineData("\t@evil")][InlineData("\r\n-1")][InlineData("\uFEFF =1")][InlineData("\u0001=1")]
    public void CSV_neutralizes_formula_markers_after_whitespace_or_controls(string value) => Assert.StartsWith("\"'", SafeCsv.Cell(value));

    [Fact]
    public async Task CSV_is_quoted_invariant_UTC_BOM_and_progress_survives_invalid_imports()
    {
        await using var s = new Scenario(); await s.Prepare(LocalState.Packed);
        await Assert.ThrowsAsync<DeskException>(() => s.Import(Forms.Header));
        Assert.Single(await s.Db.Employees.ToListAsync()); Assert.Equal(LocalState.Packed, (await s.Order()).State);
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("ar-EG");
            var text = Encoding.UTF8.GetString(await s.Export.Export(s.Date, true, default));
            Assert.Contains("\"2026-11-13\"", text); Assert.Contains("\"2\",\"5\"", text); Assert.Contains("2026-11-13T12:00:00.0000000Z", text);
        }
        finally { CultureInfo.CurrentCulture = previous; }
        Assert.Equal("\"O'Brien, \"\"literal\"\"\"", SafeCsv.Cell("O'Brien, \"literal\""));
        Assert.Equal("\"'literal\"", SafeCsv.Cell("'literal"));
    }
}
