using System.Text;
using DrinkApp.Api.Data;
using Google.Cloud.Firestore;

namespace DrinkApp.Api.Services;

// Page views are kept as one small document per Nairobi day: a total, a list of random visitor ids
// (to count unique visitors) and a count per page. No IP address and no user agent is stored.
public class VisitService
{
    private readonly Store _store;
    public VisitService(Store store) => _store = store;

    public static string DayKey(DateTime utc) => DateOnly.FromDateTime(utc + ShopRules.NairobiOffset).ToString("yyyy-MM-dd");

    // Field names in Firestore cannot hold arbitrary characters, so a page path is stored as hex.
    private static string Encode(string path) => Convert.ToHexString(Encoding.UTF8.GetBytes(path));
    private static string Decode(string hex) => Encoding.UTF8.GetString(Convert.FromHexString(hex));

    public Task RecordAsync(string visitorId, string path)
    {
        var day = DayKey(DateTime.UtcNow);
        return _store.VisitDays.Document(day).SetAsync(new Dictionary<string, object>
        {
            ["Date"] = day,
            ["Visits"] = FieldValue.Increment(1),
            ["Visitors"] = FieldValue.ArrayUnion(visitorId),
            ["Paths"] = new Dictionary<string, object> { [Encode(path)] = FieldValue.Increment(1) }
        }, SetOptions.MergeAll);
    }

    public record DayStats(string Date, int Visits, List<string> Visitors, Dictionary<string, int> Paths);

    public async Task<List<DayStats>> RangeAsync(string fromDay, string toDay)
    {
        var snap = await _store.VisitDays.WhereGreaterThanOrEqualTo("Date", fromDay).WhereLessThanOrEqualTo("Date", toDay).GetSnapshotAsync();
        var list = new List<DayStats>();
        foreach (var d in snap.Documents)
        {
            var visits = d.TryGetValue("Visits", out long v) ? (int)v : 0;
            var visitors = d.TryGetValue("Visitors", out List<string> vs) ? vs : new List<string>();
            var paths = new Dictionary<string, int>();
            if (d.TryGetValue("Paths", out Dictionary<string, long> raw))
                foreach (var (k, c) in raw) { try { paths[Decode(k)] = (int)c; } catch (FormatException) { } }
            list.Add(new DayStats(d.GetValue<string>("Date"), visits, visitors, paths));
        }
        return list;
    }
}
