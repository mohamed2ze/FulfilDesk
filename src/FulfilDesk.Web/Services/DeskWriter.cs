using FulfilDesk.Web.Data;
using FulfilDesk.Web.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FulfilDesk.Web.Services;

public sealed class WriteGate { public SemaphoreSlim Value { get; } = new(1, 1); }

public sealed class DeskWriter(DeskDb db, WriteGate gate, TimeProvider clock, DeskSettings settings)
{
    public async Task<T> Run<T>(Func<DeskMetadata, Task<T>> change, long? revision = null, CancellationToken ct = default)
    {
        settings.RequireOperational();
        // Only release the write gate if it was actually acquired. If WaitAsync is cancelled
        // before acquiring, unconditional Release would spuriously wake a waiter and break
        // mutual exclusion between concurrent write transactions.
        var acquired = false;
        await gate.Value.WaitAsync(ct);
        acquired = true;
        try
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var metadata = await db.Metadata.SingleAsync(ct);
            if (revision.HasValue && metadata.Revision != revision) throw new DeskException(Rules.Stale);
            var result = await change(metadata);
            metadata.Revision = checked(metadata.Revision + 1);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (DbUpdateConcurrencyException) { throw new DeskException(Rules.Stale); }
        catch (DbUpdateException) { throw new DeskException("A conflicting or invalid database update was rejected. Reload and retry."); }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6 or 19) { throw new DeskException(Rules.Stale); }
        finally
        {
            db.ChangeTracker.Clear();
            if (acquired) gate.Value.Release();
        }
    }

    public void Event(string action, Guid? orderId, string detail)
    {
        settings.RequireOperational();
        db.Activities.Add(new Activity
        { AtUtc = clock.GetUtcNow().UtcDateTime, Action = action, OrderId = orderId, Detail = detail.Length <= 2000 ? detail : detail[..2000] });
    }
}
