using DrinkApp.Api.Data;
using DrinkApp.Api.Dtos;
using DrinkApp.Api.Models;
using Microsoft.Extensions.Caching.Memory;

namespace DrinkApp.Api.Services;

// A cheap "anything new?" signal for the admin pages. It asks Firestore for the newest order and the
// most recently changed order (one document each) and keeps the answer for 5 seconds, so any number of
// open admin pages cost the same number of reads.
public class FeedService
{
    private readonly Store _store;
    private readonly IMemoryCache _cache;
    public FeedService(Store store, IMemoryCache cache) { _store = store; _cache = cache; }

    public async Task<FeedDto> GetAsync()
    {
        var feed = await _cache.GetOrCreateAsync("order-feed", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(5);
            var newest = await _store.Orders.OrderByDescending("CreatedAt").Limit(1).GetSnapshotAsync();
            var changed = await _store.Orders.OrderByDescending("UpdatedAt").Limit(1).GetSnapshotAsync();
            var n = newest.Count > 0 ? newest.Documents[0].ConvertTo<Order>() : null;
            var c = changed.Count > 0 ? changed.Documents[0].ConvertTo<Order>() : null;
            return new FeedDto(
                n?.Id, n?.Ref, n?.Status, n?.Area, n == null ? 0m : Money.D(n.Subtotal),
                n == null ? null : DateTime.SpecifyKind(n.CreatedAt, DateTimeKind.Utc),
                c == null ? null : DateTime.SpecifyKind(c.UpdatedAt, DateTimeKind.Utc));
        });
        return feed!;
    }
}
