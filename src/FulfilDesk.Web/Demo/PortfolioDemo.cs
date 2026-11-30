using FulfilDesk.Web.Data;
using FulfilDesk.Web.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FulfilDesk.Web.Demo;

// Authored fictional snapshots, not a simulated source connection or an operational seed.
public static class PortfolioDemo
{
    public static readonly DateOnly WorkDate = new(2026, 11, 13);
    public static readonly DateTime SnapshotUtc = new(2026, 11, 13, 11, 0, 0, DateTimeKind.Utc);
    public const string Classification = "FICTIONAL PORTFOLIO DEMO - NOT FOR DISPATCH";
    public const string SourceMarker = "portfolio-demo:v1";
    public static Guid OrderId(int number) => Guid.Parse($"d{number:0000000}-0000-4000-8000-{number:000000000000}");

    public static async Task<string> CreateDatabase(string contentRoot, bool useTemporaryStorage)
    {
        var directory = Storage.CreateDemoDirectory(contentRoot, useTemporaryStorage);
        var connection = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "fulfildesk.db"), Mode = SqliteOpenMode.ReadWrite,
            ForeignKeys = true, Pooling = false
        }.ToString();
        await using (var db = new DeskDb(new DbContextOptionsBuilder<DeskDb>().UseSqlite(connection).Options))
        {
            await db.Database.MigrateAsync();
            var import = new RosterImport { ImportedAtUtc = SnapshotUtc.AddHours(-3), RowCount = 5, Added = 5, Missing = 1 };
            Employee Staff(int number, string name, string status = "Active", bool current = true) => new()
            {
                Number = $"DEMO-{number:000}", Key = $"DEMO-{number:000}", Name = name,
                Department = "Sample fulfillment", Position = "Sample team member", Status = status,
                IsCurrent = current, Import = import
            };
            Employee[] staff =
            [
                Staff(1, "Maya Ellis"), Staff(2, "Jonah Reed"), Staff(3, "Amira Lane"),
                Staff(4, "Theo Park"), Staff(5, "Leah Stone", "OnLeave"), Staff(6, "Noah Vale", current: false)
            ];
            staff[5].Import = new RosterImport { ImportedAtUtc = import.ImportedAtUtc.AddDays(-1), RowCount = 1, Added = 1 };
            var events = new List<Activity>();
            var batch = new Batch { WorkDate = WorkDate };
            var previous = new Batch { WorkDate = WorkDate.AddDays(-1) };
            db.Metadata.Add(new DeskMetadata { SourceUrl = SourceMarker, LastRefreshUtc = SnapshotUtc });
            db.Employees.AddRange(staff);
            db.Batches.AddRange(batch, previous);
            for (var i = 0; i < staff.Length; i++)
                db.Availability.Add(new Availability { Employee = staff[i], WorkDate = WorkDate, Available = i < 3, UpdatedAtUtc = SnapshotUtc.AddHours(-3) });
            db.Availability.Add(new Availability { Employee = staff[5], WorkDate = previous.WorkDate, Available = true, UpdatedAtUtc = import.ImportedAtUtc.AddDays(-1) });
            OrderWork Work(int number, LocalState state, string sourceStatus, Employee? owner = null, Batch? date = null, string? blocked = null)
            {
                var work = new OrderWork
                {
                    Id = OrderId(number), State = state, SourceStatus = sourceStatus, BlockReason = blocked,
                    SourceCreatedAtUtc = SnapshotUtc.AddDays(-2), SourceUpdatedAtUtc = SnapshotUtc.AddMinutes(-10),
                    SourceCheckedAtUtc = SnapshotUtc, Employee = owner, Batch = owner == null ? null : date ?? batch,
                    AssignedName = owner?.Name, AssignedNumber = owner?.Number,
                    PackedAtUtc = state == LocalState.Packed ? SnapshotUtc.AddHours(date == previous ? -25 : -1) : null,
                    Lines =
                    [
                        new() { Sku = $"DEMO-TOTE-{number:00}", Name = "Sample canvas tote", Quantity = 2, IsChecked = state is LocalState.Picking or LocalState.Packed },
                        new() { Sku = $"DEMO-NOTE-{number:00}", Name = "Sample recycled notebook", Quantity = number % 3 + 1, IsChecked = state == LocalState.Packed }
                    ]
                };
                foreach (var line in work.Lines.Where(x => x.IsChecked)) line.CheckedAtUtc = work.PackedAtUtc ?? SnapshotUtc.AddMinutes(-30);
                db.Orders.Add(work);
                if (owner != null)
                    events.Add(new Activity
                    {
                        AtUtc = work.PackedAtUtc ?? SnapshotUtc.AddMinutes(-number), OrderId = work.Id,
                        Action = $"Sample: {state}", Detail = $"Fictional {state} snapshot for {owner.Number} / {owner.Name}. No source system was contacted."
                    });
                return work;
            }
            Work(1, LocalState.Unassigned, "CONFIRMED");
            Work(2, LocalState.Unassigned, "PROCESSING");
            Work(3, LocalState.Assigned, "CONFIRMED", staff[0]);
            Work(4, LocalState.Picking, "PROCESSING", staff[1]);
            Work(5, LocalState.Packed, "PROCESSING", staff[2]);
            Work(6, LocalState.Packed, "CONFIRMED", staff[0]);
            Work(7, LocalState.Picking, "CANCELLED", staff[1], blocked: "Sample cancellation: retained picking history; forward work is blocked.");
            Work(8, LocalState.Packed, "SHIPPED", staff[2], blocked: "Sample SHIPPED source status: excluded from the handoff; local Packed is separate.");
            Work(9, LocalState.Assigned, "CONFIRMED", staff[3]);
            Work(10, LocalState.Packed, "DELIVERED", staff[5], previous, "Sample historical owner missing from the current roster; history is retained.");
            Work(11, LocalState.Assigned, "CONFIRMED", staff[0], blocked: "Sample unavailable source record: previous lines retained, work blocked.");
            var conflict = Work(12, LocalState.Picking, "PROCESSING", staff[1]);
            db.SourceProblems.Add(new SourceProblem { OrderId = conflict.Id, AtUtc = SnapshotUtc, Reason = "Sample item-snapshot conflict: original checklist retained; work and export blocked." });
            events.Add(new Activity { AtUtc = import.ImportedAtUtc, Action = "Sample roster snapshot", Detail = "Entirely fictional directory and manually declared sample availability. Not an Emplyo import." });
            db.Activities.AddRange(events.OrderBy(x => x.AtUtc));
            db.RefreshAttempts.Add(new RefreshAttempt { AtUtc = SnapshotUtc, Success = true, Message = "Fictional snapshot authored for this portfolio. Not a live refresh." });
            await db.SaveChangesAsync();
        }
        Storage.Protect(directory);
        return directory;
    }
}
