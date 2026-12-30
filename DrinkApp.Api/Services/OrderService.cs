using DrinkApp.Api.Data;
using DrinkApp.Api.Dtos;
using DrinkApp.Api.Infrastructure;
using DrinkApp.Api.Models;
using Google.Cloud.Firestore;

namespace DrinkApp.Api.Services;

public class OrderService
{
    private const string RefAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private readonly Store _store;
    private readonly ShopRules _rules;

    public OrderService(Store store, ShopRules rules) { _store = store; _rules = rules; }

    // ---------- Mapping ----------
    private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);

    private static List<TrackedItemDto> ItemDtos(Order o) =>
        o.Items.Select(i => new TrackedItemDto(i.ProductId, i.ProductName, Money.D(i.UnitPrice), i.Quantity, Money.D(i.LineTotal))).ToList();

    public static TrackedOrderDto ToTracked(Order o) => new(
        o.Ref, o.Status, Utc(o.CreatedAt), o.CustomerName, o.Phone, o.Area, o.Address,
        o.PaymentMethod, o.PaymentStatus, Money.D(o.Subtotal), Money.D(o.DeliveryFee), Money.D(o.Total),
        o.Status == OrderStatus.Quoted,
        o.Status is OrderStatus.AwaitingQuote or OrderStatus.Quoted or OrderStatus.Confirmed,
        ItemDtos(o));

    public static AdminOrderRowDto ToRow(Order o) => new(
        o.Id, o.Ref, o.Status, o.CustomerName, o.Phone, o.Area, o.PaymentMethod, o.PaymentStatus,
        Money.D(o.Subtotal), Money.D(o.DeliveryFee), Money.D(o.Total), o.Items.Sum(i => i.Quantity), Utc(o.CreatedAt));

    public static AdminOrderDto ToAdmin(Order o) => new(
        o.Id, o.Ref, o.Status, o.CustomerName, o.Phone, o.Area, o.PaymentMethod, o.PaymentStatus,
        Money.D(o.Subtotal), Money.D(o.DeliveryFee), Money.D(o.Total), o.Items.Sum(i => i.Quantity), Utc(o.CreatedAt),
        o.Address, o.Notes, o.DeliveredAt.HasValue ? Utc(o.DeliveredAt.Value) : null, Utc(o.UpdatedAt), ItemDtos(o));

    // ---------- Create ----------
    public async Task<OrderCreatedDto> CreateAsync(NewOrderRequest req, string? userId)
    {
        var name = (req.CustomerName ?? "").Trim();
        var address = (req.Address ?? "").Trim();
        var area = (req.Area ?? "").Trim();
        var notes = string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim();
        var phone = Phone.Normalize(req.Phone);

        if (name.Length is 0 or > 120) throw ApiException.BadRequest("Enter your name.");
        if (phone == null) throw ApiException.BadRequest("Enter a Kenyan phone number, like 0712 345 678.");
        if (area.Length is 0 or > 100) throw ApiException.BadRequest("Enter your estate or area.");
        if (address.Length is 0 or > 250) throw ApiException.BadRequest("Enter your street, building and house number.");
        if (notes is { Length: > 500 }) throw ApiException.BadRequest("Delivery notes are too long.");
        var method = (req.PaymentMethod ?? "").Trim().ToLowerInvariant();
        if (!PaymentMethods.All.Contains(method)) throw ApiException.BadRequest("Choose M-Pesa, card or cash on delivery.");
        if (!req.AgeConfirmed) throw ApiException.BadRequest("You must confirm you are 18 or over.");

        var lines = (req.Items ?? new()).GroupBy(i => i.ProductId)
            .Select(g => new { ProductId = g.Key, Quantity = g.Sum(x => x.Quantity) }).ToList();
        if (lines.Count is 0 or > 50) throw ApiException.BadRequest("Your basket must have between 1 and 50 different items.");
        if (lines.Any(l => l.Quantity is < 1 or > 99)) throw ApiException.BadRequest("Each item must have a quantity from 1 to 99.");

        _rules.EnsureOpen(DateTime.UtcNow);

        var created = await _store.Db.RunTransactionAsync(async tx =>
        {
            // All reads first (Firestore requires it), then all writes.
            var products = new List<(Product P, int Qty)>();
            foreach (var l in lines)
            {
                var snap = await tx.GetSnapshotAsync(_store.Product(l.ProductId));
                var p = snap.Exists ? snap.ConvertTo<Product>() : null;
                if (p == null || !p.IsActive) throw ApiException.BadRequest("One of the items is no longer available. Please refresh your basket.");
                if (p.Stock < l.Quantity) throw ApiException.Conflict($"Only {p.Stock} left of {p.Name}");
                products.Add((p, l.Quantity));
            }

            var items = products.Select(x => new OrderItem
            {
                ProductId = x.P.Id, ProductName = x.P.Name, UnitPrice = x.P.Price, Quantity = x.Qty,
                LineTotal = Money.F(Money.D(x.P.Price) * x.Qty)   // prices come from the database only
            }).ToList();
            var subtotal = items.Sum(i => Money.D(i.LineTotal));

            var min = _rules.Options.MinOrder;
            if (min.HasValue && subtotal < min.Value) throw ApiException.BadRequest($"The minimum order is KSh {min.Value:N0}.");

            var id = await _store.ReadNextIdAsync(tx, "orders");
            string orderRef = "";
            for (var attempt = 0; attempt < 8; attempt++)
            {
                orderRef = NewRef();
                if ((await tx.GetSnapshotAsync(_store.Orders.WhereEqualTo("Ref", orderRef).Limit(1))).Count == 0) break;
                if (attempt == 7) throw new InvalidOperationException("Could not generate an order reference");
            }

            var free = _rules.IsFreeDelivery(area, subtotal);
            var now = DateTime.UtcNow;
            var order = new Order
            {
                Id = id, Ref = orderRef, UserId = userId, CustomerName = name, Phone = phone, Address = address, Area = area, Notes = notes,
                PaymentMethod = method, PaymentStatus = "unpaid", Subtotal = Money.F(subtotal),
                Status = free ? OrderStatus.Confirmed : OrderStatus.AwaitingQuote,
                DeliveryFee = free ? 0 : null, Total = free ? Money.F(subtotal) : null,
                CreatedAt = now, UpdatedAt = now, Items = items
            };

            foreach (var (p, qty) in products)
                tx.Update(_store.Product(p.Id), new Dictionary<string, object> { ["Stock"] = p.Stock - qty, ["LastOrderedAt"] = now });
            tx.Set(_store.Order(id), order);
            _store.WriteCounter(tx, "orders", id);
            return order;
        });

        var message = created.Status == OrderStatus.Confirmed
            ? "Thank you. We will call you to confirm the arrival time."
            : "Thank you. We will confirm your delivery fee, based on the Uber price, before we dispatch.";
        return new OrderCreatedDto(created.Ref, created.Status, Money.D(created.Subtotal), Money.D(created.DeliveryFee), Money.D(created.Total), message);
    }

    private static string NewRef()
    {
        var chars = new char[6];
        for (var i = 0; i < chars.Length; i++) chars[i] = RefAlphabet[System.Security.Cryptography.RandomNumberGenerator.GetInt32(RefAlphabet.Length)];
        return "DA-" + new string(chars);
    }

    // ---------- Customer lookups (by ref + phone) ----------
    public async Task<Order> FindForCustomerAsync(string? orderRef, string? phone)
    {
        var p = Phone.Normalize(phone);
        var r = (orderRef ?? "").Trim().ToUpperInvariant();
        if (p == null || r.Length == 0) throw ApiException.NotFound("Order not found");
        var snap = await _store.Orders.WhereEqualTo("Ref", r).Limit(1).GetSnapshotAsync();
        var order = snap.Count == 0 ? null : snap[0].ConvertTo<Order>();
        // Same message whether the ref or the phone is wrong, so refs cannot be probed.
        return order != null && order.Phone == p ? order : throw ApiException.NotFound("Order not found");
    }

    public async Task<Order> CustomerConfirmAsync(string? orderRef, string? phone)
    {
        var o = await FindForCustomerAsync(orderRef, phone);
        return await ChangeStatusAsync(o.Id, OrderStatus.Confirmed, fromQuotedOnly: true);
    }

    public async Task<Order> CustomerCancelAsync(string? orderRef, string? phone)
    {
        var o = await FindForCustomerAsync(orderRef, phone);
        return await ChangeStatusAsync(o.Id, OrderStatus.Cancelled, customerCancel: true);
    }

    public async Task<List<Order>> ForUserAsync(string userId)
    {
        // Matched by account only. Phone numbers are not verified, so they are never used to link orders.
        var snap = await _store.Orders.WhereEqualTo("UserId", userId).GetSnapshotAsync();
        return snap.Documents.Select(d => d.ConvertTo<Order>()).OrderByDescending(o => o.CreatedAt).Take(100).ToList();
    }

    // ---------- Staff actions ----------
    public async Task<Order> GetAsync(int id)
    {
        var snap = await _store.Order(id).GetSnapshotAsync();
        return snap.Exists ? snap.ConvertTo<Order>() : throw ApiException.NotFound("Order not found");
    }

    // Newest first. Reads the latest 500 and filters here, which avoids needing a Firestore composite index.
    public async Task<List<Order>> ListAsync(string? status, string? q, int take)
    {
        var snap = await _store.Orders.OrderByDescending("CreatedAt").Limit(500).GetSnapshotAsync();
        IEnumerable<Order> orders = snap.Documents.Select(d => d.ConvertTo<Order>());
        if (!string.IsNullOrWhiteSpace(status)) orders = orders.Where(o => o.Status == status);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim();
            var digits = new string(t.Where(char.IsDigit).ToArray());
            orders = orders.Where(o => o.Ref.Contains(t, StringComparison.OrdinalIgnoreCase)
                || o.CustomerName.Contains(t, StringComparison.OrdinalIgnoreCase)
                || (digits.Length >= 3 && o.Phone.Contains(digits)));
        }
        return orders.Take(take).ToList();
    }

    public async Task<Order> QuoteAsync(int id, decimal? fee)
    {
        if (fee is null or < 0 or > 100000) throw ApiException.BadRequest("Enter a delivery fee between 0 and 100,000.");
        return await _store.Db.RunTransactionAsync(async tx =>
        {
            var doc = _store.Order(id);
            var snap = await tx.GetSnapshotAsync(doc);
            if (!snap.Exists) throw ApiException.NotFound("Order not found");
            var o = snap.ConvertTo<Order>();
            if (o.Status is not (OrderStatus.AwaitingQuote or OrderStatus.Quoted))
                throw ApiException.Conflict($"An order that is {o.Status} cannot be quoted");
            var rounded = Math.Round(fee.Value, 0);
            o.DeliveryFee = Money.F(rounded);
            o.Total = Money.F(Money.D(o.Subtotal) + rounded);
            o.Status = OrderStatus.Quoted;
            o.UpdatedAt = DateTime.UtcNow;
            tx.Set(doc, o);
            return o;
        });
    }

    public Task<Order> SetStatusAsync(int id, string? target)
    {
        if (target is null || !OrderStatus.All.Contains(target) || target is OrderStatus.AwaitingQuote or OrderStatus.Quoted)
            throw ApiException.BadRequest("Choose confirmed, packed, dispatched, delivered or cancelled.");
        return ChangeStatusAsync(id, target);
    }

    private static readonly Dictionary<string, string> Next = new()
    {
        [OrderStatus.Quoted] = OrderStatus.Confirmed,
        [OrderStatus.Confirmed] = OrderStatus.Packed,
        [OrderStatus.Packed] = OrderStatus.Dispatched,
        [OrderStatus.Dispatched] = OrderStatus.Delivered
    };

    private Task<Order> ChangeStatusAsync(int id, string target, bool fromQuotedOnly = false, bool customerCancel = false) =>
        _store.Db.RunTransactionAsync(async tx =>
        {
            var doc = _store.Order(id);
            var snap = await tx.GetSnapshotAsync(doc);
            if (!snap.Exists) throw ApiException.NotFound("Order not found");
            var o = snap.ConvertTo<Order>();

            var allowed = target == OrderStatus.Cancelled
                ? (customerCancel
                    ? o.Status is OrderStatus.AwaitingQuote or OrderStatus.Quoted or OrderStatus.Confirmed
                    : o.Status is not (OrderStatus.Delivered or OrderStatus.Cancelled))
                : Next.TryGetValue(o.Status, out var n) && n == target && (!fromQuotedOnly || o.Status == OrderStatus.Quoted);
            if (!allowed) throw ApiException.Conflict($"An order that is {o.Status} cannot become {target}");
            if (target == OrderStatus.Confirmed && o.DeliveryFee == null)
                throw ApiException.Conflict("Quote the delivery fee before confirming this order");

            // Reads before writes: when cancelling, load each product so its stock can go back on the shelf.
            var restock = new List<(int Id, int Stock)>();
            if (target == OrderStatus.Cancelled)
                foreach (var item in o.Items)
                {
                    var ps = await tx.GetSnapshotAsync(_store.Product(item.ProductId));
                    if (ps.Exists) restock.Add((item.ProductId, ps.GetValue<int>("Stock") + item.Quantity));
                }

            var now = DateTime.UtcNow;
            o.Status = target;
            o.UpdatedAt = now;
            if (target == OrderStatus.Delivered)
            {
                o.DeliveredAt = now;
                if (o.PaymentMethod == "cash") o.PaymentStatus = "paid";
                foreach (var item in o.Items)
                    tx.Update(_store.Product(item.ProductId), new Dictionary<string, object> { ["LastDeliveredAt"] = now });
            }
            foreach (var (pid, stock) in restock)
                tx.Update(_store.Product(pid), new Dictionary<string, object> { ["Stock"] = stock, ["UpdatedAt"] = now });
            tx.Set(doc, o);
            return o;
        });

    public async Task<Order> SetPaymentAsync(int id, string? status)
    {
        if (status is not ("paid" or "unpaid")) throw ApiException.BadRequest("Payment status must be paid or unpaid.");
        return await _store.Db.RunTransactionAsync(async tx =>
        {
            var doc = _store.Order(id);
            var snap = await tx.GetSnapshotAsync(doc);
            if (!snap.Exists) throw ApiException.NotFound("Order not found");
            var o = snap.ConvertTo<Order>();
            if (o.Status == OrderStatus.Cancelled) throw ApiException.Conflict("This order was cancelled");
            o.PaymentStatus = status;
            o.UpdatedAt = DateTime.UtcNow;
            tx.Set(doc, o);
            return o;
        });
    }
}
