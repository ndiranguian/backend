using Google.Cloud.Firestore;

namespace DrinkApp.Api.Models;

// Firestore has no decimal type, so money is stored as double rounded to 2 places
// and converted with Money.D / Money.F at the edges.
public static class Money
{
    public static decimal D(double v) => Math.Round((decimal)v, 2);
    public static decimal? D(double? v) => v.HasValue ? D(v.Value) : null;
    public static double F(decimal v) => (double)Math.Round(v, 2);
    public static double? F(decimal? v) => v.HasValue ? F(v.Value) : null;
}

public static class Roles
{
    public const string Admin = "Admin", Staff = "Staff", Customer = "Customer";
    public static readonly string[] All = { Customer, Staff, Admin };
}

[FirestoreData]
public class AppUser
{
    [FirestoreDocumentId] public string Id { get; set; } = "";
    [FirestoreProperty] public string FullName { get; set; } = "";
    [FirestoreProperty] public string Phone { get; set; } = "";
    [FirestoreProperty] public string? Email { get; set; }
    [FirestoreProperty] public string PasswordHash { get; set; } = "";
    [FirestoreProperty] public string Role { get; set; } = Roles.Customer;
    [FirestoreProperty] public bool IsActive { get; set; } = true;
    // Bumped when the password is reset or the account is switched off, which signs the person out.
    [FirestoreProperty] public int SessionVersion { get; set; }
    [FirestoreProperty] public int FailedAttempts { get; set; }
    [FirestoreProperty] public DateTime? LockoutEnd { get; set; }
    [FirestoreProperty] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

[FirestoreData]
public class Category
{
    [FirestoreProperty] public int Id { get; set; }
    [FirestoreProperty] public string Name { get; set; } = "";
    [FirestoreProperty] public string Slug { get; set; } = "";
    [FirestoreProperty] public int SortOrder { get; set; }
}

[FirestoreData]
public class Product
{
    [FirestoreProperty] public int Id { get; set; }
    [FirestoreProperty] public string Name { get; set; } = "";
    [FirestoreProperty] public int CategoryId { get; set; }
    [FirestoreProperty] public string? Origin { get; set; }
    [FirestoreProperty] public string? Size { get; set; }
    [FirestoreProperty] public double? AbvPercent { get; set; }
    [FirestoreProperty] public double Price { get; set; }
    [FirestoreProperty] public double? WasPrice { get; set; }
    [FirestoreProperty] public int Stock { get; set; }
    [FirestoreProperty] public bool IsActive { get; set; } = true;
    [FirestoreProperty] public string? ImageUrl { get; set; }
    [FirestoreProperty] public string? Shape { get; set; }
    [FirestoreProperty] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    [FirestoreProperty] public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    // Set when an order includes this product. A product that has ever been ordered is hidden, never deleted.
    [FirestoreProperty] public DateTime? LastOrderedAt { get; set; }
    [FirestoreProperty] public DateTime? LastDeliveredAt { get; set; }
}

public static class OrderStatus
{
    public const string AwaitingQuote = "awaitingQuote";
    public const string Quoted = "quoted";
    public const string Confirmed = "confirmed";
    public const string Packed = "packed";
    public const string Dispatched = "dispatched";
    public const string Delivered = "delivered";
    public const string Cancelled = "cancelled";
    public static readonly string[] All = { AwaitingQuote, Quoted, Confirmed, Packed, Dispatched, Delivered, Cancelled };
}

public static class PaymentMethods
{
    public static readonly string[] All = { "mpesa", "card", "cash" };
}

[FirestoreData]
public class Order
{
    [FirestoreProperty] public int Id { get; set; }
    [FirestoreProperty] public string Ref { get; set; } = "";
    [FirestoreProperty] public string? UserId { get; set; }
    [FirestoreProperty] public string CustomerName { get; set; } = "";
    [FirestoreProperty] public string Phone { get; set; } = "";
    [FirestoreProperty] public string Address { get; set; } = "";
    [FirestoreProperty] public string Area { get; set; } = "";
    [FirestoreProperty] public string? Notes { get; set; }
    [FirestoreProperty] public string PaymentMethod { get; set; } = "mpesa";
    [FirestoreProperty] public string PaymentStatus { get; set; } = "unpaid";
    [FirestoreProperty] public string Status { get; set; } = OrderStatus.AwaitingQuote;
    [FirestoreProperty] public double Subtotal { get; set; }
    [FirestoreProperty] public double? DeliveryFee { get; set; }
    [FirestoreProperty] public double? Total { get; set; }
    [FirestoreProperty] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    [FirestoreProperty] public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    [FirestoreProperty] public DateTime? DeliveredAt { get; set; }
    [FirestoreProperty] public List<OrderItem> Items { get; set; } = new();
}

[FirestoreData]
public class OrderItem
{
    [FirestoreProperty] public int ProductId { get; set; }
    [FirestoreProperty] public string ProductName { get; set; } = "";
    [FirestoreProperty] public double UnitPrice { get; set; }
    [FirestoreProperty] public int Quantity { get; set; }
    [FirestoreProperty] public double LineTotal { get; set; }
}
