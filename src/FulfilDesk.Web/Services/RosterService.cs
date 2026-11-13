using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using FulfilDesk.Web.Domain;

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
