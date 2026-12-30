using DrinkApp.Api.Models;

namespace DrinkApp.Api.Dtos;

// ---------- Public ----------
public record HoursDto(string? Open, string? Close, bool? Always);

public record SettingsDto(
    string Brand, string Town, string Address, string Phone,
    HoursDto? Hours, bool BlockWhenClosed, bool? IsOpenNow,
    decimal? MinOrder, decimal? FreeOver, string[] FreeAreas);

public record CategoryDto(int Id, string Name, string Slug);

public record ProductDto(
    int Id, string Name, int CategoryId, string CategoryName, string CategorySlug,
    string? Origin, string? Size, decimal? AbvPercent, decimal Price, decimal? WasPrice,
    int Stock, string? ImageUrl, string? Shape);

public record AdminProductDto(
    int Id, string Name, int CategoryId, string CategoryName, string CategorySlug,
    string? Origin, string? Size, decimal? AbvPercent, decimal Price, decimal? WasPrice,
    int Stock, string? ImageUrl, string? Shape, bool IsActive, DateTime CreatedAt, DateTime UpdatedAt);

public record NewOrderItem(int ProductId, int Quantity);

public class NewOrderRequest
{
    public string? CustomerName { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public string? Area { get; set; }
    public string? Notes { get; set; }
    public string? PaymentMethod { get; set; }
    public bool AgeConfirmed { get; set; }
    public List<NewOrderItem>? Items { get; set; }
}

public record OrderCreatedDto(string Ref, string Status, decimal Subtotal, decimal? DeliveryFee, decimal? Total, string Message);

public record TrackedItemDto(int ProductId, string Name, decimal UnitPrice, int Quantity, decimal LineTotal);

public record TrackedOrderDto(
    string Ref, string Status, DateTime CreatedAt, string CustomerName, string Phone, string Area, string Address,
    string PaymentMethod, string PaymentStatus, decimal Subtotal, decimal? DeliveryFee, decimal? Total,
    bool CanConfirm, bool CanCancel, List<TrackedItemDto> Items);

public class PhoneBody { public string? Phone { get; set; } }

public class VisitRequest
{
    public string? VisitorId { get; set; }
    public string? Path { get; set; }
    public string? Referrer { get; set; }
}

// ---------- Auth ----------
public class RegisterRequest
{
    public string? FullName { get; set; }
    public string? Phone { get; set; }
    public string? Password { get; set; }
    public string? Email { get; set; }
}

public class LoginRequest
{
    public string? Phone { get; set; }
    public string? Password { get; set; }
}

public record MeDto(string Id, string FullName, string Phone, string? Email, string[] Roles);

// ---------- Admin ----------
public class ProductInput
{
    public string? Name { get; set; }
    public int CategoryId { get; set; }
    public string? Origin { get; set; }
    public string? Size { get; set; }
    public decimal? AbvPercent { get; set; }
    public decimal Price { get; set; }
    public decimal? WasPrice { get; set; }
    public int Stock { get; set; }
    public bool IsActive { get; set; } = true;
    public string? ImageUrl { get; set; }
    public string? Shape { get; set; }
}

public class ImageBody { public string? DataUrl { get; set; } }
public class StockBody { public int? Delta { get; set; } public int? Set { get; set; } }
public class CategoryInput { public string? Name { get; set; } public int SortOrder { get; set; } }
public class QuoteBody { public decimal? DeliveryFee { get; set; } }
public class StatusBody { public string? Status { get; set; } }
public class PaymentBody { public string? PaymentStatus { get; set; } }

public record AdminOrderRowDto(
    int Id, string Ref, string Status, string CustomerName, string Phone, string Area,
    string PaymentMethod, string PaymentStatus, decimal Subtotal, decimal? DeliveryFee, decimal? Total,
    int ItemCount, DateTime CreatedAt);

public record AdminOrderDto(
    int Id, string Ref, string Status, string CustomerName, string Phone, string Area,
    string PaymentMethod, string PaymentStatus, decimal Subtotal, decimal? DeliveryFee, decimal? Total,
    int ItemCount, DateTime CreatedAt,
    string Address, string? Notes, DateTime? DeliveredAt, DateTime UpdatedAt, List<TrackedItemDto> Items);

// A cheap "anything new?" signal for the admin pages (see FeedService).
public record FeedDto(
    int? NewestId, string? NewestRef, string? NewestStatus, string? NewestArea, decimal NewestSubtotal,
    DateTime? NewestAt, DateTime? LastChangeAt);

public record UserRowDto(string Id, string FullName, string Phone, string? Email, string Role, bool IsActive, DateTime CreatedAt);

public class CreateUserRequest
{
    public string? FullName { get; set; }
    public string? Phone { get; set; }
    public string? Password { get; set; }
    public string? Role { get; set; }
}
public class RoleBody { public string? Role { get; set; } }
public class ActiveBody { public bool IsActive { get; set; } }
public class PasswordBody { public string? NewPassword { get; set; } }

// ---------- Analytics ----------
public record SalesDay(string Date, decimal Sales, int Orders);
public record VisitDay(string Date, int Visits, int UniqueVisitors);
public record StatusCount(string Status, int Count);
public record PaymentMix(string Method, int Orders, decimal Sales);
public record PageCount(string Path, int Visits);

public record SummaryDto(
    string From, string To, string Basis,
    decimal TotalSales, int OrderCount, decimal AverageOrderValue, int ItemsSold,
    int Visits, int UniqueVisitors, double? ConversionRate,
    List<SalesDay> SalesByDay, List<VisitDay> VisitsByDay,
    List<StatusCount> OrdersByStatus, List<PaymentMix> PaymentMix, List<PageCount> TopPages);

public record ProductStatsDto(
    int ProductId, string Name, string Category, int UnitsSold, decimal Revenue, int Orders,
    DateTime? LastSoldAt, int Stock, double? DaysOfStockLeft, string Movement);
