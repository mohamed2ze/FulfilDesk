using FulfilDesk.Web.Data;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Integrations;
using Microsoft.EntityFrameworkCore;

namespace FulfilDesk.Web.Services;

public sealed class RefreshService(DeskDb db, DeskWriter writer, NexaCartClient source, TimeProvider clock, DeskSettings settings)
{
    private sealed record Blocker(Guid Id, long Version, DateTime ReadStartedUtc, string Reason);

    public async Task<int> Refresh(LocalSession session, CancellationToken ct)
    {
        settings.RequireOperational();
        var blockers = new List<Blocker>();
        try
        {
            var revision = await db.Metadata.AsNoTracking().Select(x => x.Revision).SingleAsync(ct);
            var tracked = await db.Orders.AsNoTracking().Include(x => x.Lines).ToDictionaryAsync(x => x.Id, ct);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(120));
            var ids = await source.EligibleIds(session, deadline.Token);
            ids.UnionWith(tracked.Values.Where(x => !Rules.Terminal(x.SourceStatus)).Select(x => x.Id));
            if (ids.Count > NexaCartClient.MaxOrders) throw new SourceFailure("Refresh exceeds the 5,000 tracked/eligible order limit.");
            var staged = new Dictionary<Guid, (SourceOrder? Detail, DateTime CheckedUtc)>();
            foreach (var id in ids)
            {
                var started = clock.GetUtcNow().UtcDateTime;
                tracked.TryGetValue(id, out var existing);
                string? reason = null;
                try
                {
                    var detail = await source.Detail(id, session, deadline.Token);
                    if (existing != null)
                    {
                        reason = OrderSnapshots.BlockReason(detail);
                        OrderSnapshots.Validate(existing, detail);
                        if (reason != null) blockers.Add(new(id, existing.Version, started, reason));
                    }
                    staged.Add(id, (detail, clock.GetUtcNow().UtcDateTime));
                }
                catch (SourceFailure ex) when (ex.Compatibility && existing != null)
                {
                    blockers.Add(new(id, existing.Version, started, reason ?? ex.Message));
                    throw;
                }
            }
            return await writer.Run(async meta =>
            {
                var current = await db.Orders.Include(x => x.Lines).ToDictionaryAsync(x => x.Id, ct);
                var problems = await db.SourceProblems.ToDictionaryAsync(x => x.OrderId, ct);
                foreach (var (id, (detail, checkedUtc)) in staged)
                {
                    if (!current.TryGetValue(id, out var order))
                    { order = new OrderWork { Id = id }; db.Orders.Add(order); }
                    OrderSnapshots.Validate(order, detail);
                    OrderSnapshots.Apply(order, detail, checkedUtc, writer);
                    if (problems.TryGetValue(id, out var problem)) db.SourceProblems.Remove(problem);
                }
                meta.LastRefreshUtc = clock.GetUtcNow().UtcDateTime;
                db.RefreshAttempts.Add(new RefreshAttempt { AtUtc = clock.GetUtcNow().UtcDateTime, Success = true, Message = $"Complete snapshot: {staged.Count} orders checked." });
                writer.Event("Backlog refreshed", null, $"{staged.Count} distinct orders checked via ADMIN GET only. Pagination is not an atomic source snapshot.");
                return staged.Count;
            }, revision, ct);
        }
        catch (Exception ex) when (ex is SourceFailure or DeskException || ex is OperationCanceledException && blockers.Count > 0)
        {
            // Keep observed blockers even if the browser disconnected before the refresh finished.
            await writer.Run(async _ =>
            {
                db.RefreshAttempts.Add(new RefreshAttempt { AtUtc = clock.GetUtcNow().UtcDateTime, Success = false,
                    Message = ct.IsCancellationRequested ? "Refresh cancelled before completing." : ex.Message });
                foreach (var blocker in blockers)
                    await RecordProblem(blocker.Id, blocker.Version, blocker.ReadStartedUtc, blocker.Reason, CancellationToken.None);
                return true;
            });
            throw;
        }
    }

    public async Task RecordProblem(Guid id, long version, DateTime readStartedUtc, string reason, CancellationToken ct)
    {
        settings.RequireOperational();
        // The caller holds the write transaction. Compare to the current source check and use
        // the original version to break equal timestamps after a concurrent snapshot update.
        if (!await db.Orders.AnyAsync(x => x.Id == id && (x.SourceCheckedAtUtc < readStartedUtc ||
            x.SourceCheckedAtUtc == readStartedUtc && x.Version == version), ct)) return;
        var problem = await db.SourceProblems.FindAsync([id], ct);
        if (problem?.AtUtc >= readStartedUtc) return;
        if (problem == null) { problem = new SourceProblem { OrderId = id }; db.SourceProblems.Add(problem); }
        problem.Reason = reason; problem.AtUtc = readStartedUtc;
    }
}
