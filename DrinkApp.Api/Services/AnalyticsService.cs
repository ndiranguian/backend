using DrinkApp.Api.Data;
using DrinkApp.Api.Dtos;
using DrinkApp.Api.Infrastructure;
using DrinkApp.Api.Models;
using Google.Cloud.Firestore;

namespace DrinkApp.Api.Services;

// Sales and visit figures. Orders in the chosen range are read and added up in memory.
// That is fine for a small shop (you pay one Firestore read per order in the range).
// If volume grows, keep running totals per day in a summary document instead.
public class AnalyticsService
{
    private readonly Store _store;
    private readonly VisitService _visits;
    private readonly CatalogService _catalog;

    public AnalyticsService(Store store, VisitService visits, CatalogService catalog) { _store = store; _visits = visits; _catalog = catalog; }

    private static readonly TimeSpan Tz = ShopRules.NairobiOffset;

    private record Range(DateOnly From, DateOnly To, string Basis)
    {
        public DateTime FromUtc => DateTime.SpecifyKind(From.ToDateTime(TimeOnly.MinValue) - Tz, DateTimeKind.Utc);
        public DateTime ToUtcExclusive => DateTime.SpecifyKind(To.AddDays(1).ToDateTime(TimeOnly.MinValue) - Tz, DateTimeKind.Utc);
        public int Days => To.DayNumber - From.DayNumber + 1;
    }

    private static Range Parse(string? from, string? to, string? basis)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow + Tz);
        var t = today;
        var f = today.AddDays(-29);
        if (!string.IsNullOrWhiteSpace(to) && !DateOnly.TryParse(to, out t)) throw ApiException.BadRequest("The end date is not valid.");
        if (!string.IsNullOrWhiteSpace(from) && !DateOnly.TryParse(from, out f)) throw ApiException.BadRequest("The start date is not valid.");
        if (string.IsNullOrWhiteSpace(from) && !string.IsNullOrWhiteSpace(to)) f = t.AddDays(-29);
        if (f > t) throw ApiException.BadRequest("The start date must be before the end date.");
        if (t.DayNumber - f.DayNumber + 1 > 366) throw ApiException.BadRequest("Choose a range of 366 days or less.");
        var b = string.IsNullOrWhiteSpace(basis) ? "delivered" : basis.ToLowerInvariant();
        if (b is not ("delivered" or "all")) throw ApiException.BadRequest("Basis must be delivered or all.");
        return new Range(f, t, b);
    }

    private static string Day(DateTime utc) => DateOnly.FromDateTime(utc + Tz).ToString("yyyy-MM-dd");

    private async Task<List<Order>> OrdersByAsync(string field, Range r) =>
        (await _store.Orders.WhereGreaterThanOrEqualTo(field, r.FromUtc).WhereLessThan(field, r.ToUtcExclusive).GetSnapshotAsync())
            .Documents.Select(d => d.ConvertTo<Order>()).ToList();

    private record Counted(Order Order, DateTime When);

    // The orders counted as "sales" for the chosen basis, dated by the matching column.
    private static List<Counted> ToSales(List<Order> createdInRange, List<Order>? deliveredInRange, string basis) =>
        basis == "delivered"
            ? deliveredInRange!.Where(o => o.Status == OrderStatus.Delivered && o.DeliveredAt != null && o.Total != null).Select(o => new Counted(o, o.DeliveredAt!.Value)).ToList()
            : createdInRange.Where(o => o.Status != OrderStatus.Cancelled && o.Total != null).Select(o => new Counted(o, o.CreatedAt)).ToList();

    public async Task<SummaryDto> SummaryAsync(string? from, string? to, string? basis)
    {
        var r = Parse(from, to, basis);
        var created = await OrdersByAsync("CreatedAt", r);
        var delivered = r.Basis == "delivered" ? await OrdersByAsync("DeliveredAt", r) : null;
        var sales = ToSales(created, delivered, r.Basis);

        var totalSales = sales.Sum(s => Money.D(s.Order.Total ?? 0));
        var count = sales.Count;
        var items = sales.Sum(s => s.Order.Items.Sum(i => i.Quantity));

        var days = Enumerable.Range(0, r.Days).Select(i => r.From.AddDays(i).ToString("yyyy-MM-dd")).ToList();
        var salesMap = sales.GroupBy(s => Day(s.When)).ToDictionary(g => g.Key, g => (Sales: g.Sum(x => Money.D(x.Order.Total ?? 0)), Orders: g.Count()));

        var visitDays = await _visits.RangeAsync(days[0], days[^1]);
        var visitsMap = visitDays.ToDictionary(d => d.Date);
        var uniqueVisitors = visitDays.SelectMany(d => d.Visitors).Distinct().Count();
        var totalVisits = visitDays.Sum(d => d.Visits);
        var pages = visitDays.SelectMany(d => d.Paths).GroupBy(p => p.Key).Select(g => new PageCount(g.Key, g.Sum(x => x.Value)))
            .OrderByDescending(p => p.Visits).ThenBy(p => p.Path).Take(5).ToList();

        return new SummaryDto(
            days[0], days[^1], r.Basis,
            totalSales, count, count == 0 ? 0 : Math.Round(totalSales / count, 0), items,
            totalVisits, uniqueVisitors, uniqueVisitors == 0 ? null : (double)count / uniqueVisitors,
            days.Select(d => salesMap.TryGetValue(d, out var s) ? new SalesDay(d, s.Sales, s.Orders) : new SalesDay(d, 0, 0)).ToList(),
            days.Select(d => visitsMap.TryGetValue(d, out var v) ? new VisitDay(d, v.Visits, v.Visitors.Count) : new VisitDay(d, 0, 0)).ToList(),
            created.GroupBy(o => o.Status).Select(g => new StatusCount(g.Key, g.Count())).OrderByDescending(s => s.Count).ToList(),
            sales.GroupBy(s => s.Order.PaymentMethod).Select(g => new PaymentMix(g.Key, g.Count(), g.Sum(x => Money.D(x.Order.Total ?? 0)))).OrderByDescending(m => m.Sales).ToList(),
            pages);
    }

    public async Task<List<ProductStatsDto>> ProductsAsync(string? from, string? to, string? basis)
    {
        var r = Parse(from, to, basis);
        var created = r.Basis == "all" ? await OrdersByAsync("CreatedAt", r) : new List<Order>();
        var delivered = r.Basis == "delivered" ? await OrdersByAsync("DeliveredAt", r) : null;
        var sales = ToSales(created, delivered, r.Basis);

        var perProduct = sales.SelectMany(s => s.Order.Items.Select(i => (i.ProductId, i.Quantity, i.LineTotal, s.Order.Id)))
            .GroupBy(x => x.ProductId)
            .ToDictionary(g => g.Key, g => (Units: g.Sum(x => x.Quantity), Revenue: g.Sum(x => Money.D(x.LineTotal)), Orders: g.Select(x => x.Id).Distinct().Count()));

        var cats = (await _catalog.CategoriesAsync()).ToDictionary(c => c.Id);
        // Every active product, plus any hidden product that sold in this range.
        var products = (await _catalog.ProductsAsync(false)).Where(p => p.IsActive || perProduct.ContainsKey(p.Id)).ToList();

        // Ranking: among products that sold, the top quarter is fast and the bottom quarter is slow.
        var ranked = products.Where(p => perProduct.ContainsKey(p.Id)).OrderByDescending(p => perProduct[p.Id].Units).ToList();
        var fastCount = (int)Math.Ceiling(ranked.Count * 0.25);
        var slowCount = (int)Math.Floor(ranked.Count * 0.25);
        var movement = new Dictionary<int, string>();
        for (var i = 0; i < ranked.Count; i++)
        {
            // Ties share the rank of the first tied product.
            var rank = ranked.FindIndex(x => perProduct[x.Id].Units == perProduct[ranked[i].Id].Units);
            movement[ranked[i].Id] = rank < fastCount ? "fast" : rank >= ranked.Count - slowCount ? "slow" : "steady";
        }

        return products.Select(p =>
        {
            perProduct.TryGetValue(p.Id, out var s);
            var units = s.Units;
            double? days = units == 0 ? null : Math.Round(p.Stock / (units / (double)r.Days), 1);
            // "Last sold" comes from a timestamp kept on the product, so no history scan is needed.
            // On the "all" basis it is the last time the product was ordered, cancelled orders included.
            var last = r.Basis == "delivered" ? p.LastDeliveredAt : p.LastOrderedAt;
            return new ProductStatsDto(p.Id, p.Name, cats.TryGetValue(p.CategoryId, out var c) ? c.Name : "", units, s.Revenue, s.Orders,
                last.HasValue ? DateTime.SpecifyKind(last.Value, DateTimeKind.Utc) : null,
                p.Stock, days, units == 0 ? "none" : movement[p.Id]);
        }).OrderByDescending(x => x.UnitsSold).ThenBy(x => x.Name).ToList();
    }
}
