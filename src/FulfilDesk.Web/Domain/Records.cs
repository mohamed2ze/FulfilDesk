namespace FulfilDesk.Web.Domain;

public enum LocalState { Unassigned, Assigned, Picking, Packed }

public static class Rules
{
    public static readonly string[] EmploymentStatuses = ["Pending", "Active", "OnLeave", "Suspended", "Terminated"];
    public static readonly string[] SourceStatuses = ["PENDING", "CONFIRMED", "PROCESSING", "SHIPPED", "DELIVERED", "CANCELLED"];
    public static bool Eligible(string status) => status is "CONFIRMED" or "PROCESSING";
    public static bool Terminal(string status) => status is "CANCELLED" or "DELIVERED";
    public static long Units(IEnumerable<OrderLine> lines) => lines.Aggregate(0L, (n, l) => checked(n + l.Quantity));
    public const string Stale = "This record changed in another request. Reload and retry.";
}

public sealed class DeskException(string message) : Exception(message);

public sealed class DeskMetadata
{
    public int Id { get; set; } = 1;
    public string SourceUrl { get; set; } = "";
    public long Revision { get; set; }
    public DateTime? LastRefreshUtc { get; set; }
}

public sealed class RosterImport
{
    public int Id { get; set; }
    public DateTime ImportedAtUtc { get; set; }
    public int RowCount { get; set; }
    public int Added { get; set; }
    public int Updated { get; set; }
    public int Missing { get; set; }
}

public sealed class Employee
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Department { get; set; } = "";
    public string Position { get; set; } = "";
    public string Status { get; set; } = "";
    public bool IsCurrent { get; set; }
    public int ImportId { get; set; }
    public RosterImport Import { get; set; } = null!;
    public bool IsEligible => IsCurrent && Status == "Active";
}

public sealed class Availability
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    public DateOnly WorkDate { get; set; }
    public bool Available { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public long Version { get; set; } = 1;
}

public sealed class Batch
{
    public int Id { get; set; }
    public DateOnly WorkDate { get; set; }
}

// One row is both the source snapshot and its one lifetime local work record.
public sealed class OrderWork
{
    public Guid Id { get; set; }
    public string SourceStatus { get; set; } = "";
    public string? BlockReason { get; set; }
    public DateTime? SourceCreatedAtUtc { get; set; }
    public DateTime? SourceUpdatedAtUtc { get; set; }
    public DateTime SourceCheckedAtUtc { get; set; }
    public LocalState State { get; set; }
    public int? BatchId { get; set; }
    public Batch? Batch { get; set; }
    public int? EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public string? AssignedNumber { get; set; }
    public string? AssignedName { get; set; }
    public DateTime? PackedAtUtc { get; set; }
    public long Version { get; set; } = 1;
    public List<OrderLine> Lines { get; set; } = [];
}

public sealed class OrderLine
{
    public int Id { get; set; }
    public Guid OrderId { get; set; }
    public OrderWork Order { get; set; } = null!;
    public string Sku { get; set; } = "";
    public string Name { get; set; } = "";
    public int Quantity { get; set; }
    public bool IsChecked { get; set; }
    public DateTime? CheckedAtUtc { get; set; }
}

public sealed class Activity
{
    public long Id { get; set; }
    public DateTime AtUtc { get; set; }
    public string Action { get; set; } = "";
    public Guid? OrderId { get; set; }
    public string Detail { get; set; } = "";
}

public sealed class RefreshAttempt
{
    public int Id { get; set; }
    public DateTime AtUtc { get; set; }
    public bool Success { get; set; }
    public int? OrdersChecked { get; set; }
    public long? DurationMs { get; set; }
    public string Message { get; set; } = "";
}

// A failed staged refresh may diagnose a conflict without replacing its prior snapshots.
public sealed class SourceProblem
{
    public Guid OrderId { get; set; }
    public string Reason { get; set; } = "";
    public DateTime AtUtc { get; set; }
}
