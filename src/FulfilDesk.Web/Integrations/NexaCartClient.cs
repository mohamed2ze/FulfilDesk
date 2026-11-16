using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using FulfilDesk.Web.Data;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Services;

namespace FulfilDesk.Web.Integrations;

public sealed class SourceFailure(string message, Guid? orderId = null, bool compatibility = false) : Exception(message)
{
    public Guid? OrderId { get; } = orderId;
    public bool Compatibility { get; } = compatibility;
}
public sealed record SourceLine(string Sku, string Name, int Quantity);
public sealed record SourceOrder(Guid Id, string Status, DateTime CreatedUtc, DateTime UpdatedUtc, SourceLine[] Lines, DateTime CheckedUtc);

// Only these two narrow read methods are exposed; no login, proxy, writes, or source database access.
public sealed class NexaCartClient(HttpClient http, DeskSettings settings, TimeProvider clock)
{
    public const int MaxOrders = 5000;
    public const int MaxResponseBytes = 2 * 1024 * 1024;
    private const string OrdersPath = "api/v1/admin/orders";

    public async Task<HashSet<Guid>> EligibleIds(LocalSession session, CancellationToken ct)
    {
        settings.RequireOperational();
        var ids = new HashSet<Guid>();
        foreach (var status in new[] { "CONFIRMED", "PROCESSING" })
        {
            var seenPages = new HashSet<string>(StringComparer.Ordinal);
            for (var page = 0; page < 100; page++)
            {
                using var doc = await Get($"{OrdersPath}?status={status}&page={page}&size=100", session, ct)
                    ?? throw new SourceFailure("Order-list endpoint returned 404; check the configured source/API version.");
                try
                {
                    var root = doc.RootElement;
                    Unique(root);
                    int actualPage = Int(root, "page"), size = Int(root, "size"), pages = Int(root, "totalPages");
                    var total = root.GetProperty("totalElements").GetInt64();
                    bool first = root.GetProperty("first").GetBoolean(), last = root.GetProperty("last").GetBoolean();
                    var content = root.GetProperty("content");
                    if (actualPage != page || size != 100 || pages < 0 || pages > 100 || total < 0 || total > 10000 ||
                        pages != (total + 99) / 100 || first != (page == 0) || last != (pages == 0 || page == pages - 1) ||
                        (pages == 0 && page != 0) || (pages > 0 && page >= pages) || content.ValueKind != JsonValueKind.Array || content.GetArrayLength() > 100 ||
                        (!last && content.GetArrayLength() != 100) || (total == 0 && content.GetArrayLength() != 0) ||
                        (total > 0 && content.GetArrayLength() == 0) || content.GetArrayLength() != Math.Min(100L, Math.Max(0L, total - page * 100L))) throw new FormatException();
                    var pageIds = new HashSet<Guid>();
                    foreach (var summary in content.EnumerateArray())
                    {
                        Unique(summary);
                        var id = summary.GetProperty("id").GetGuid();
                        if (id == Guid.Empty || Text(summary, "status") != status) throw new FormatException();
                        _ = Instant(summary, "createdAt");
                        pageIds.Add(id);
                        ids.Add(id);
                        if (ids.Count > MaxOrders) throw new SourceFailure("Refresh exceeds the 5,000 distinct-order limit.");
                    }
                    if (!seenPages.Add(string.Join(',', pageIds.Order()))) throw new FormatException();
                    if (last) break;
                    if (page == 99) throw new FormatException();
                }
                catch (Exception ex) when (InvalidJson(ex)) { throw new SourceFailure("Incompatible or repeating NexaCart pagination. Previous snapshot retained."); }
            }
        }
        return ids;
    }

    public async Task<SourceOrder?> Detail(Guid id, LocalSession session, CancellationToken ct)
    {
        settings.RequireOperational();
        using var doc = await Get($"{OrdersPath}/{id:D}", session, ct);
        if (doc == null) return null;
        try
        {
            var root = doc.RootElement;
            Unique(root);
            if (id == Guid.Empty || root.GetProperty("id").GetGuid() != id) throw new FormatException();
            var status = Text(root, "status");
            if (!Rules.SourceStatuses.Contains(status)) throw new FormatException();
            var created = Instant(root, "createdAt");
            var updated = Instant(root, "updatedAt");
            if (updated < created) throw new FormatException();
            var items = root.GetProperty("items");
            if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() is < 1 or > 1000) throw new FormatException();
            var lines = new List<SourceLine>();
            var skus = new HashSet<string>(StringComparer.Ordinal);
            long units = 0;
            foreach (var item in items.EnumerateArray())
            {
                Unique(item);
                var sku = Text(item, "sku");
                var name = Text(item, "productName");
                var quantity = Int(item, "quantity");
                var product = item.GetProperty("productId");
                if (product.ValueKind != JsonValueKind.Null) _ = product.GetGuid();
                if (string.IsNullOrWhiteSpace(sku) || sku.Length > 256 || sku.Any(char.IsControl) ||
                    string.IsNullOrWhiteSpace(name) || name.Length > 512 || quantity <= 0 || !skus.Add(sku)) throw new FormatException();
                units = checked(units + quantity);
                lines.Add(new(sku, name, quantity));
            }
            return new(id, status, created, updated, lines.ToArray(), clock.GetUtcNow().UtcDateTime);
        }
        catch (Exception ex) when (InvalidJson(ex))
        { throw new SourceFailure("Source compatibility conflict: invalid detail fields, unknown status or ambiguous item snapshot.", id, true); }
    }

    private async Task<JsonDocument?> Get(string path, LocalSession session, CancellationToken ct)
    {
        var (token, generation) = session.RequireCredential();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(settings.Source, path));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                var cleared = session.RejectCredential(generation);
                var message = response.StatusCode == HttpStatusCode.Unauthorized
                    ? "NexaCart rejected the token used for this request."
                    : "NexaCart requires ADMIN permission for this request.";
                throw new SourceFailure(cleared ? $"{message} Reconnect locally. Previous data retained." : message);
            }
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retry = response.Headers.RetryAfter;
                var delay = retry?.Delta ?? (retry?.Date - clock.GetUtcNow()) ?? TimeSpan.FromSeconds(30);
                var seconds = Math.Clamp(delay.TotalSeconds, 1, 120);
                var throttled = session.ThrottleCredential(generation, clock.GetUtcNow().AddSeconds(seconds));
                throw new SourceFailure(throttled
                    ? $"NexaCart rate limit. Wait at least {seconds:0} seconds before a manual retry."
                    : "NexaCart rate limited the request made with the previous credential.");
            }
            if ((int)response.StatusCode is >= 300 and < 400) throw new SourceFailure("NexaCart redirect rejected; credentials were not forwarded.");
            if (!response.IsSuccessStatusCode) throw new SourceFailure("NexaCart is unavailable or rejected the request. Previous data retained.");
            if (response.Content.Headers.ContentType?.MediaType != "application/json" || response.Content.Headers.ContentEncoding.Count != 0)
                throw new SourceFailure("NexaCart returned an unsupported content type/encoding; expected JSON.");
            if (response.Content.Headers.ContentLength > MaxResponseBytes) throw new SourceFailure("Source response exceeds the 2 MiB limit.");
            await using var body = await response.Content.ReadAsStreamAsync(deadline.Token);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await body.ReadAsync(chunk, deadline.Token)) > 0)
            {
                if (buffer.Length + read > MaxResponseBytes) throw new SourceFailure("Source response exceeds the 2 MiB limit.");
                await buffer.WriteAsync(chunk.AsMemory(0, read), deadline.Token);
            }
            try { return JsonDocument.Parse(buffer.ToArray(), new JsonDocumentOptions { MaxDepth = 32 }); }
            catch (JsonException) { throw new SourceFailure("NexaCart returned malformed JSON; previous data retained."); }
        }
        catch (OperationCanceledException) { throw new SourceFailure("Source request timed out or refresh deadline elapsed. Previous data retained."); }
        catch (HttpRequestException) { throw new SourceFailure("Cannot reach the configured loopback NexaCart source. Previous data retained."); }
        catch (IOException) { throw new SourceFailure("Source connection interrupted. Previous data retained."); }
    }

    private static bool InvalidJson(Exception ex) => ex is InvalidOperationException or KeyNotFoundException or FormatException or OverflowException;
    private static string Text(JsonElement root, string name) => root.GetProperty(name).GetString() ?? throw new FormatException();
    private static int Int(JsonElement root, string name) => root.GetProperty(name).GetInt32();
    private static DateTime Instant(JsonElement root, string name)
    {
        var value = Text(root, name);
        if (!(value.EndsWith('Z') || (value.Length >= 6 && value[^6..] == "+00:00")) ||
            !root.GetProperty(name).TryGetDateTimeOffset(out var instant) || instant.Offset != TimeSpan.Zero) throw new FormatException();
        return instant.UtcDateTime;
    }
    private static void Unique(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != root.EnumerateObject().Count())
            throw new FormatException();
    }
}
