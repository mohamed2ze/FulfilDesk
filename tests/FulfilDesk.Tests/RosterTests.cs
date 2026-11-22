using System.Text;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FulfilDesk.Tests;

public sealed class RosterTests
{
    private static Task<RosterRow[]> Parse(string csv) => RosterParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(csv)));

    [Fact]
    public async Task Emplyo_shape_preserves_BOM_quotes_newlines_apostrophes_and_reordered_headers()
    {
        const string csv = "\uFEFFStatus,Name,EmployeeNumber,Position,Department,HireDate,Type,Manager,WorkEmail,Location\r\nActive,\"O'Brien, \"\"Fictional\"\"\r\nStaff\",  '=@emp  ,Picker,\"Ops, team\",2024-02-29,Any label,,,\r\n";
        var row = Assert.Single(await Parse(csv));
        Assert.Equal("'=@emp", row.Number);
        Assert.Equal("O'Brien, \"Fictional\"\r\nStaff", row.Name);
        Assert.Equal("Ops, team", row.Department);
    }

    public static IEnumerable<object[]> BadCsv()
    {
        yield return [Forms.Header];
        yield return [""];
        yield return [Forms.Csv().Replace("WorkEmail", "Unknown")];
        yield return [Forms.Csv().Replace("WorkEmail", "Name")];
        yield return [Forms.Csv().Replace("EmployeeNumber,", "")];
        yield return [Forms.Csv().Replace("Location\r", "Location,Extra\r")];
        yield return [Forms.Csv(status: "active")];
        yield return [Forms.Csv(number: "")];
        yield return [Forms.Csv(name: "")];
        yield return [Forms.Csv().Replace("2025-01-01", "01/01/2025")];
        yield return [Forms.Csv() + Forms.Csv(number: "emp-test")[Forms.Header.Length..]];
        yield return [Forms.Csv() + Forms.Csv()[Forms.Header.Length..]];
        yield return [Forms.Csv(name: "\"unterminated")];
        yield return [Forms.Csv(name: "bad\"quote")];
        yield return [Forms.Csv().Replace("Ops,Picker", "Ops,Picker,Extra")];
        yield return [Forms.Csv(number: new string('X', 129))];
        yield return [Forms.Csv(name: new string('X', 257))];
        yield return [Forms.Csv().Replace("Ops", new string('X', 257))];
        yield return [Forms.Csv().Replace("Picker", new string('X', 257))];
        yield return [Forms.Csv().Replace("discard@example.invalid", new string('X', 16385))];
    }
    [Theory]
    [MemberData(nameof(BadCsv))]
    public async Task Invalid_directory_is_rejected(string csv) => await Assert.ThrowsAsync<DeskException>(() => Parse(csv));

    [Fact]
    public async Task Encoding_byte_and_row_limits_fail_closed()
    {
        await Assert.ThrowsAsync<DeskException>(() => RosterParser.Parse(new MemoryStream([0xff, 0xfe])));
        await Assert.ThrowsAsync<DeskException>(() => RosterParser.Parse(new MemoryStream(new byte[RosterParser.MaxBytes + 1])));
        var csv = Forms.Header + string.Concat(Enumerable.Range(0, 10001).Select(i => Forms.Csv(number: $"E{i}")[Forms.Header.Length..]));
        await Assert.ThrowsAsync<DeskException>(() => Parse(csv));
    }

    [Fact]
    public async Task Preview_is_bounded_expiring_session_bound_atomic_and_identity_safe()
    {
        await using var f = new DeskFactory();
        using var scope = f.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<RosterService>();
        var session = new LocalSession(f.Clock);
        using var db = f.NewDb();
        var preview = await service.Preview(new MemoryStream(Encoding.UTF8.GetBytes(Forms.Csv())), session, default);
        Assert.Empty(await db.Employees.ToListAsync());
        await Assert.ThrowsAsync<DeskException>(() => service.Commit(new LocalSession(f.Clock), preview.Id, true, default));
        await Assert.ThrowsAsync<DeskException>(() => service.Commit(session, "tampered", true, default));
        await Assert.ThrowsAsync<DeskException>(() => service.Commit(session, preview.Id, false, default));
        await service.Commit(session, preview.Id, true, default);
        var original = await db.Employees.AsNoTracking().SingleAsync();
        Assert.Equal("EMP-TEST", original.Number);
        await Assert.ThrowsAsync<DeskException>(() => service.Preview(new MemoryStream(Encoding.UTF8.GetBytes(Forms.Csv(number: "emp-test"))), session, default));
        Assert.Single(await db.Employees.ToListAsync());
        preview = await service.Preview(new MemoryStream(Encoding.UTF8.GetBytes(Forms.Csv(name: "Updated fictional name"))), session, default);
        f.Clock.Now += TimeSpan.FromMinutes(11);
        await Assert.ThrowsAsync<DeskException>(() => service.Commit(session, preview.Id, true, default));
        Assert.Equal("Fictional Staff", (await db.Employees.AsNoTracking().SingleAsync()).Name);
        Assert.Single(await db.Imports.ToListAsync());
    }
}
