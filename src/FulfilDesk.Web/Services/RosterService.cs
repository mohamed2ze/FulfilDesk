using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using FulfilDesk.Web.Data;
using FulfilDesk.Web.Domain;
using Microsoft.EntityFrameworkCore;

namespace FulfilDesk.Web.Services;

public sealed record RosterRow(string Number, string Name, string Department, string Position, string Status)
{
    public string Key => Number.ToUpperInvariant();
}
public sealed record PreviewChange(string Number, string Name, string Change);
public sealed record RosterPreview(string Id, DateTimeOffset ExpiresAt, long Revision, RosterRow[] Rows,
    int Added, int Updated, int Missing, int Ineligible, PreviewChange[] Changes);

public static class RosterParser
{
    public const int MaxBytes = 5 * 1024 * 1024;
    public static readonly string[] Headers = ["EmployeeNumber", "Name", "WorkEmail", "Department", "Position", "Manager", "Type", "Status", "HireDate", "Location"];

    public static async Task<RosterRow[]> Parse(Stream stream, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int length;
        while ((length = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + length > MaxBytes) throw new DeskException("CSV exceeds the 5 MiB limit.");
            await buffer.WriteAsync(chunk.AsMemory(0, length), ct);
        }
        string text;
        try { text = new UTF8Encoding(false, true).GetString(buffer.ToArray()); }
        catch (DecoderFallbackException) { throw new DeskException("CSV must use valid UTF-8 encoding."); }
        if (text.StartsWith('\uFEFF')) text = text[1..];
        var rowNumber = 1;
        try
        {
            using var csv = new CsvReader(new StringReader(text), new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                HasHeaderRecord = true, IgnoreBlankLines = false, TrimOptions = TrimOptions.None,
                Mode = CsvMode.RFC4180, MaxFieldSize = 16384,
                ExceptionMessagesContainRawData = false,
                BadDataFound = _ => throw new DeskException($"CSV row {rowNumber}: malformed quoting."),
                DetectColumnCountChanges = true
            });
            if (!csv.Read()) throw new DeskException("CSV is empty; a full directory with employees is required.");
            csv.ReadHeader();
            var headers = csv.HeaderRecord!;
            if (headers.Length != 10 || headers.Distinct(StringComparer.Ordinal).Count() != 10 || !Headers.All(h => headers.Contains(h, StringComparer.Ordinal)))
                throw new DeskException("CSV schema changed: require each of the ten documented employee-directory headers exactly once; no extra headers.");
            var rows = new List<RosterRow>();
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (csv.Read())
            {
                rowNumber++;
                if (rows.Count >= 10000) throw new DeskException("CSV exceeds the 10,000 employee limit.");
                if (csv.Parser.Count != 10) throw new DeskException($"CSV row {rowNumber}: require ten fields.");
                string Field(string name) => csv.GetField(name) ?? "";
                var number = Field("EmployeeNumber").Trim();
                var name = Field("Name");
                var department = Field("Department");
                var position = Field("Position");
                var status = Field("Status");
                if (string.IsNullOrWhiteSpace(number) || number.Length > 128 || number.Any(char.IsControl))
                    throw new DeskException($"CSV row {rowNumber}: employee number is required, at most 128 characters, without control characters.");
                if (string.IsNullOrWhiteSpace(name) || name.Length > 256 || department.Length > 256 || position.Length > 256)
                    throw new DeskException($"CSV row {rowNumber}: name is required; name, department and position must be at most 256 characters.");
                if (!Rules.EmploymentStatuses.Contains(status)) throw new DeskException($"CSV row {rowNumber}: unrecognized employment status.");
                if (!DateOnly.TryParseExact(Field("HireDate"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                    throw new DeskException($"CSV row {rowNumber}: HireDate must use yyyy-MM-dd.");
                if (!keys.Add(number)) throw new DeskException($"CSV row {rowNumber}: duplicate or case-ambiguous employee number.");
                rows.Add(new(number, name, department, position, status));
            }
            if (rows.Count == 0) throw new DeskException("Header-only/empty directories cannot replace the roster.");
            return rows.ToArray();
        }
        catch (CsvHelperException) { throw new DeskException($"CSV row {rowNumber}: invalid CSV, wrong field count or field exceeds 16,384 characters."); }
    }
}

public sealed class RosterService(DeskDb db, DeskWriter writer, TimeProvider clock, DeskSettings settings)
{
    public async Task<RosterPreview> Preview(Stream file, LocalSession session, CancellationToken ct)
    {
        settings.RequireOperational();
        session.Preview = null;
        var rows = await RosterParser.Parse(file, ct);
        var metadata = await db.Metadata.AsNoTracking().SingleAsync(ct);
        var old = await db.Employees.AsNoTracking().ToDictionaryAsync(x => x.Key, ct);
        var changes = new List<PreviewChange>();
        var availabilityChanges = new List<PreviewChange>();
        int added = 0, updated = 0, missing = 0, ineligible = 0;
        foreach (var row in rows)
        {
            if (!old.TryGetValue(row.Key, out var employee)) { added++; changes.Add(new(row.Number, row.Name, "Add")); }
            else
            {
                if (employee.Number != row.Number) throw new DeskException("Case-only employee-number changes are ambiguous. Correct the export or resolve the identity in Emplyo; no automatic merge was made.");
                if (!employee.IsCurrent || employee.Name != row.Name || employee.Department != row.Department || employee.Position != row.Position || employee.Status != row.Status)
                { updated++; changes.Add(new(row.Number, row.Name, "Update")); }
                if (employee.IsEligible && row.Status != "Active") { ineligible++; availabilityChanges.Add(new(row.Number, row.Name, "Becomes ineligible")); }
            }
        }
        var keys = rows.Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        var missingChanges = new List<PreviewChange>();
        foreach (var employee in old.Values.Where(x => x.IsCurrent && !keys.Contains(x.Key)).OrderBy(x => x.Number, StringComparer.Ordinal))
        { missing++; if (employee.IsEligible) ineligible++; missingChanges.Add(new(employee.Number, employee.Name, "Missing — not inferred terminated")); }
        var preview = new RosterPreview(Guid.NewGuid().ToString("N"), clock.GetUtcNow().AddMinutes(10), metadata.Revision,
            rows, added, updated, missing, ineligible, [.. missingChanges, .. availabilityChanges, .. changes]);
        session.Preview = preview;
        return preview;
    }

    public async Task Commit(LocalSession session, string previewId, bool fullDirectory, CancellationToken ct)
    {
        settings.RequireOperational();
        var p = session.Preview;
        if (!fullDirectory) throw new DeskException("Confirm that this is the full, unfiltered employee directory.");
        if (p == null || p.Id != previewId || p.ExpiresAt <= clock.GetUtcNow()) throw new DeskException("Preview expired or does not belong to this session. Upload again.");
        await writer.Run(async _ =>
        {
            if (!ReferenceEquals(session.Preview, p)) throw new DeskException("Preview expired or was replaced. Upload again.");
            var imported = new RosterImport { ImportedAtUtc = clock.GetUtcNow().UtcDateTime, RowCount = p.Rows.Length, Added = p.Added, Updated = p.Updated, Missing = p.Missing };
            db.Imports.Add(imported);
            var old = await db.Employees.ToDictionaryAsync(x => x.Key, ct);
            var formerlyEligible = old.Values.Where(x => x.IsEligible).Select(x => x.Id).ToHashSet();
            foreach (var employee in old.Values) employee.IsCurrent = false;
            foreach (var row in p.Rows)
            {
                if (!old.TryGetValue(row.Key, out var e))
                { e = new Employee { Number = row.Number, Key = row.Key }; db.Employees.Add(e); }
                else if (e.Number != row.Number) throw new DeskException("Ambiguous employee identity; upload a corrected file.");
                e.Name = row.Name; e.Department = row.Department; e.Position = row.Position; e.Status = row.Status;
                e.IsCurrent = true; e.Import = imported;
            }
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            var plans = await db.Availability.Where(x => x.WorkDate >= today && x.Available).Include(x => x.Employee).ToListAsync(ct);
            foreach (var plan in plans.Where(x => !x.Employee.IsEligible || !formerlyEligible.Contains(x.EmployeeId)))
            { plan.Available = false; plan.Version++; plan.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime; }
            writer.Event("Roster imported", null, $"Full directory confirmed: {p.Rows.Length} employees; {p.Added} additions, {p.Updated} updates, {p.Missing} missing. Historical ownership retained.");
            return true;
        }, p.Revision, ct);
        session.ClearPreview(p);
    }
}
