using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Integrations;

namespace FulfilDesk.Web.Services;

public static class OrderSnapshots
{
    public static string? BlockReason(SourceOrder? source) => source == null
        ? "Source order unavailable (404). History retained; forward work and dispatch export blocked."
        : Rules.Eligible(source.Status) ? null : $"Source {source.Status} blocks forward work and dispatch export.";

    public static void Validate(OrderWork existing, SourceOrder? source)
    {
        if (source == null || existing.Lines.Count == 0 && existing.State == LocalState.Unassigned && existing.SourceCreatedAtUtc == null) return;
        if (existing.Lines.Count != source.Lines.Length || source.Lines.Any(s => !existing.Lines.Any(l => l.Sku == s.Sku && l.Name == s.Name && l.Quantity == s.Quantity)))
            throw new SourceFailure("Source item snapshot changed. Existing lines and checklist retained; work/export blocked pending source compatibility resolution.", existing.Id, true);
    }

    public static void Apply(OrderWork order, SourceOrder? source, DateTime checkedAt, DeskWriter writer)
    {
        var previous = order.SourceStatus;
        order.SourceCheckedAtUtc = source?.CheckedUtc ?? checkedAt;
        order.BlockReason = BlockReason(source);
        if (source == null)
        {
            if (string.IsNullOrEmpty(order.SourceStatus)) order.SourceStatus = "UNAVAILABLE";
        }
        else
        {
            order.SourceStatus = source.Status;
            order.SourceCreatedAtUtc = source.CreatedUtc;
            order.SourceUpdatedAtUtc = source.UpdatedUtc;
            if (order.Lines.Count == 0)
                order.Lines = source.Lines.Select(x => new OrderLine { Sku = x.Sku, Name = x.Name, Quantity = x.Quantity }).ToList();
        }
        order.Version = checked(order.Version + 1);
        if (previous != order.SourceStatus || source == null)
            writer.Event("Source observed", order.Id, source == null ? "Detail unavailable (404)." : $"{previous} → {source.Status}. Local progress unchanged.");
    }
}
