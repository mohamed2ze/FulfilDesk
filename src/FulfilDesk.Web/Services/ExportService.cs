using System.Globalization;
using System.Text;
using FulfilDesk.Web.Data;
using FulfilDesk.Web.Domain;
using Microsoft.EntityFrameworkCore;

namespace FulfilDesk.Web.Services;

public static class SafeCsv
{
    public static string Cell(string value)
    {
        var start = 0;
        while (start < value.Length && (char.IsWhiteSpace(value[start]) || char.IsControl(value[start]) || value[start] == '\uFEFF')) start++;
        if (value.Length > 0 && (char.IsControl(value[0]) || start < value.Length && value[start] is '=' or '+' or '-' or '@')) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
    public static byte[] Bytes(IEnumerable<string[]> rows)
    {
        var utf8 = new UTF8Encoding(true);
        return [.. utf8.GetPreamble(), .. utf8.GetBytes(string.Join("\r\n", rows.Select(r => string.Join(',', r.Select(Cell)))) + "\r\n")];
    }
}

public sealed class ExportService(DeskDb db, DeskWriter writer, TimeProvider clock, DeskSettings settings)
{
    public Task<byte[]> Export(DateOnly date, bool acknowledged, CancellationToken ct)
    {
        settings.RequireOperational();
        if (!acknowledged) throw new DeskException("Acknowledge that this is a stale/unverified historical snapshot, not shipping authorization.");
        return writer.Run(async _ =>
        {
            var orders = await Qualifying(date).Include(x => x.Lines).OrderBy(x => x.Id).ToListAsync(ct);
            writer.Event("Dispatch snapshot exported", null, $"{date:yyyy-MM-dd}: {orders.Count} local packed records. Historical last-known source checks; not shipping authorization.");
            return Snapshot(date, orders, sample: false);
        }, ct: ct);
    }

    public async Task<byte[]> Sample(DateOnly date, CancellationToken ct)
    {
        if (!settings.IsDemo) throw new DeskException("Sample export is available only in the fictional portfolio demo.");
        var orders = await Qualifying(date).AsNoTracking().Include(x => x.Lines).OrderBy(x => x.Id).ToListAsync(ct);
        return Snapshot(date, orders, sample: true); // No writer, revision update or activity event.
    }

    private byte[] Snapshot(DateOnly date, List<OrderWork> orders, bool sample)
    {
        var exported = clock.GetUtcNow().UtcDateTime;
        List<string[]> rows = [["WorkDate", "OrderId", "EmployeeNumber", "EmployeeName", "LocalStatus", "SourceStatus", "SourceCheckedAtUtc", "LineCount", "UnitCount", "PackedAtUtc", "ExportedAtUtc"]];
        foreach (var o in orders)
            rows.Add([date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), o.Id.ToString("D"), o.AssignedNumber!, o.AssignedName!,
                "Packed in FulfilDesk; NexaCart unchanged", o.SourceStatus, o.SourceCheckedAtUtc.ToString("O", CultureInfo.InvariantCulture),
                o.Lines.Count.ToString(CultureInfo.InvariantCulture), Rules.Units(o.Lines).ToString(CultureInfo.InvariantCulture),
                o.PackedAtUtc!.Value.ToString("O", CultureInfo.InvariantCulture), exported.ToString("O", CultureInfo.InvariantCulture)]);
        return SafeCsv.Bytes(sample ? rows.Select((r, i) => new[] { i == 0 ? "DataClassification" : Demo.PortfolioDemo.Classification }.Concat(r).ToArray()) : rows);
    }

    public IQueryable<OrderWork> Qualifying(DateOnly date) => db.Orders.Where(x => x.Batch!.WorkDate == date && x.State == LocalState.Packed &&
        (x.SourceStatus == "CONFIRMED" || x.SourceStatus == "PROCESSING") && x.BlockReason == null && !db.SourceProblems.Any(p => p.OrderId == x.Id));
}
