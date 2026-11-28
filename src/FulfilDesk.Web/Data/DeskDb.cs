using FulfilDesk.Web.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace FulfilDesk.Web.Data;

public sealed class DeskDb(DbContextOptions<DeskDb> options, DeskSettings? settings = null) : DbContext(options)
{
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        settings?.RequireOperational();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        settings?.RequireOperational();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public DbSet<DeskMetadata> Metadata => Set<DeskMetadata>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<RosterImport> Imports => Set<RosterImport>();
    public DbSet<Availability> Availability => Set<Availability>();
    public DbSet<Batch> Batches => Set<Batch>();
    public DbSet<OrderWork> Orders => Set<OrderWork>();
    public DbSet<OrderLine> Lines => Set<OrderLine>();
    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<RefreshAttempt> RefreshAttempts => Set<RefreshAttempt>();
    public DbSet<SourceProblem> SourceProblems => Set<SourceProblem>();

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<SourceProblem>().HasKey(x => x.OrderId);
        m.Entity<SourceProblem>().HasOne<OrderWork>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<DeskMetadata>().Property(x => x.Revision).IsConcurrencyToken();
        m.Entity<Employee>().HasIndex(x => x.Key).IsUnique();
        m.Entity<Employee>().Ignore(x => x.IsEligible);
        m.Entity<Employee>().HasOne(x => x.Import).WithMany().HasForeignKey(x => x.ImportId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<Availability>().HasIndex(x => new { x.EmployeeId, x.WorkDate }).IsUnique();
        m.Entity<Availability>().Property(x => x.Version).IsConcurrencyToken();
        m.Entity<Availability>().HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<Batch>().HasIndex(x => x.WorkDate).IsUnique();
        m.Entity<OrderWork>().Property(x => x.Version).IsConcurrencyToken();
        m.Entity<OrderWork>().Property(x => x.State).HasConversion<string>();
        m.Entity<OrderWork>().HasIndex(x => x.State);
        m.Entity<OrderWork>().HasIndex(x => x.SourceStatus);
        m.Entity<OrderWork>().HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<OrderWork>().HasOne(x => x.Batch).WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<Activity>().HasIndex(x => x.AtUtc);
        m.Entity<Activity>().HasIndex(x => x.OrderId);
        m.Entity<Activity>().HasIndex(x => x.Action);
        m.Entity<RefreshAttempt>().HasIndex(x => x.AtUtc);
        m.Entity<OrderLine>().HasIndex(x => new { x.OrderId, x.Sku }).IsUnique();
        m.Entity<OrderLine>().HasOne(x => x.Order).WithMany(x => x.Lines).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<OrderLine>().ToTable(t => t.HasCheckConstraint("CK_Line_Quantity", "Quantity > 0"));
        m.Entity<OrderWork>().ToTable(t => t.HasCheckConstraint("CK_Work_Ownership", "(State = 'Unassigned' AND EmployeeId IS NULL AND BatchId IS NULL) OR (State <> 'Unassigned' AND EmployeeId IS NOT NULL AND BatchId IS NOT NULL)"));
        foreach (var entity in m.Model.GetEntityTypes())
        foreach (var p in entity.GetProperties())
        {
            if (p.ClrType == typeof(DateTime))
                p.SetValueConverter(new ValueConverter<DateTime, DateTime>(v => v.ToUniversalTime(), v => DateTime.SpecifyKind(v, DateTimeKind.Utc)));
            if (p.ClrType == typeof(DateTime?))
                p.SetValueConverter(new ValueConverter<DateTime?, DateTime?>(v => v.HasValue ? v.Value.ToUniversalTime() : v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v));
        }
    }
}
