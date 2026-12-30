using DrinkApp.Api.Dtos;
using DrinkApp.Api.Infrastructure;
using Microsoft.Extensions.Options;

namespace DrinkApp.Api.Services;

public class ShopOptions
{
    public string Brand { get; set; } = "Drinkapp";
    public string Town { get; set; } = "";
    public string Address { get; set; } = "";
    public string Phone { get; set; } = "";
    public HoursOptions? Hours { get; set; }
    public bool BlockWhenClosed { get; set; } = true;
    public decimal? MinOrder { get; set; }
    public decimal? FreeOver { get; set; }
    public string[] FreeAreas { get; set; } = Array.Empty<string>();
}

public class HoursOptions
{
    public string? Open { get; set; }
    public string? Close { get; set; }
    public bool Always { get; set; }
}

// Business rules that depend on the shop settings. The server decides; the browser only displays.
public class ShopRules
{
    // Nairobi has no daylight saving, so a fixed +3 offset is correct.
    public static readonly TimeSpan NairobiOffset = TimeSpan.FromHours(3);
    private readonly IOptionsMonitor<ShopOptions> _opts;
    public ShopRules(IOptionsMonitor<ShopOptions> opts) => _opts = opts;
    public ShopOptions Options => _opts.CurrentValue;

    public static DateTime NairobiNow(DateTime utcNow) => utcNow + NairobiOffset;

    private static bool TryTime(string? text, out TimeSpan t) => TimeSpan.TryParse(text, out t);

    public bool HasHours
    {
        get
        {
            var h = Options.Hours;
            return h != null && (h.Always || (TryTime(h.Open, out _) && TryTime(h.Close, out _)));
        }
    }

    public bool? IsOpenNow(DateTime utcNow)
    {
        var h = Options.Hours;
        if (!HasHours || h == null) return null;
        if (h.Always) return true;
        TryTime(h.Open, out var open);
        TryTime(h.Close, out var close);
        var now = NairobiNow(utcNow).TimeOfDay;
        if (open == close) return true;
        return open < close ? now >= open && now < close : now >= open || now < close;
    }

    public string? HoursLabel()
    {
        var h = Options.Hours;
        if (!HasHours || h == null) return null;
        return h.Always ? "Open 24 hours, every day" : $"Daily, {h.Open} to {h.Close}";
    }

    public bool IsFreeArea(string area)
    {
        var a = (area ?? "").Trim().ToLowerInvariant();
        if (a.Length == 0) return false;
        return Options.FreeAreas.Any(k => !string.IsNullOrWhiteSpace(k) && a.Contains(k.Trim().ToLowerInvariant()));
    }

    public bool IsFreeDelivery(string area, decimal subtotal) =>
        IsFreeArea(area) || (Options.FreeOver.HasValue && subtotal >= Options.FreeOver.Value);

    public void EnsureOpen(DateTime utcNow)
    {
        if (Options.BlockWhenClosed && IsOpenNow(utcNow) == false)
            throw ApiException.BadRequest("We are closed right now. " + HoursLabel() + ".");
    }

    public SettingsDto ToDto(DateTime utcNow)
    {
        var o = Options;
        HoursDto? hours = !HasHours ? null
            : o.Hours!.Always ? new HoursDto(null, null, true)
            : new HoursDto(o.Hours.Open, o.Hours.Close, null);
        return new SettingsDto(o.Brand, o.Town, o.Address, o.Phone, hours, o.BlockWhenClosed, IsOpenNow(utcNow),
            o.MinOrder, o.FreeOver, o.FreeAreas.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray());
    }
}
