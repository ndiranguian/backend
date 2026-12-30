using System.Text.RegularExpressions;
using DrinkApp.Api.Data;
using DrinkApp.Api.Dtos;
using DrinkApp.Api.Infrastructure;
using DrinkApp.Api.Models;
using Google.Cloud.Firestore;

namespace DrinkApp.Api.Services;

public class CatalogService
{
    private static readonly string[] Shapes = { "spirit", "wine", "water", "can", "pack", "vape" };
    private readonly Store _store;
    public CatalogService(Store store) => _store = store;

    // ---------- Reads ----------
    public async Task<List<Category>> CategoriesAsync() =>
        (await _store.Categories.GetSnapshotAsync()).Documents.Select(d => d.ConvertTo<Category>())
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToList();

    public async Task<List<Product>> ProductsAsync(bool activeOnly)
    {
        Query q = _store.Products;
        if (activeOnly) q = q.WhereEqualTo("IsActive", true);
        return (await q.GetSnapshotAsync()).Documents.Select(d => d.ConvertTo<Product>()).ToList();
    }

    public async Task<List<ProductDto>> PublicProductsAsync()
    {
        var cats = (await CategoriesAsync()).ToDictionary(c => c.Id);
        return (await ProductsAsync(true)).Where(p => cats.ContainsKey(p.CategoryId))
            .OrderBy(p => cats[p.CategoryId].SortOrder).ThenBy(p => p.Name)
            .Select(p => ToDto(p, cats[p.CategoryId])).ToList();
    }

    public async Task<List<AdminProductDto>> AdminProductsAsync()
    {
        var cats = (await CategoriesAsync()).ToDictionary(c => c.Id);
        return (await ProductsAsync(false)).Where(p => cats.ContainsKey(p.CategoryId))
            .OrderBy(p => cats[p.CategoryId].SortOrder).ThenBy(p => p.Name)
            .Select(p => ToAdminDto(p, cats[p.CategoryId])).ToList();
    }

    public static ProductDto ToDto(Product p, Category c) => new(
        p.Id, p.Name, p.CategoryId, c.Name, c.Slug, p.Origin, p.Size, Money.D(p.AbvPercent), Money.D(p.Price), Money.D(p.WasPrice),
        p.Stock, p.ImageUrl, p.Shape);

    public static AdminProductDto ToAdminDto(Product p, Category c) => new(
        p.Id, p.Name, p.CategoryId, c.Name, c.Slug, p.Origin, p.Size, Money.D(p.AbvPercent), Money.D(p.Price), Money.D(p.WasPrice),
        p.Stock, p.ImageUrl, p.Shape, p.IsActive, Utc(p.CreatedAt), Utc(p.UpdatedAt));

    private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);

    private async Task<Category> CategoryAsync(int id)
    {
        var snap = await _store.Category(id).GetSnapshotAsync();
        return snap.Exists ? snap.ConvertTo<Category>() : throw ApiException.BadRequest("Choose a category.");
    }

    // ---------- Products ----------
    private async Task Apply(Product p, ProductInput i)
    {
        var name = (i.Name ?? "").Trim();
        if (name.Length is 0 or > 150) throw ApiException.BadRequest("Enter a product name (up to 150 characters).");
        await CategoryAsync(i.CategoryId);
        if (i.Price <= 0 || i.Price > 10_000_000) throw ApiException.BadRequest("Enter a price above 0.");
        if (i.WasPrice.HasValue && i.WasPrice.Value <= i.Price) throw ApiException.BadRequest("The old price must be higher than the price, or left empty.");
        if (i.Stock < 0) throw ApiException.BadRequest("Stock cannot be negative.");
        if (i.AbvPercent is < 0 or > 100) throw ApiException.BadRequest("Alcohol percentage must be between 0 and 100.");
        var origin = Clean(i.Origin, 60, "Origin");
        var size = Clean(i.Size, 30, "Size");
        var image = Clean(i.ImageUrl, 500, "Image address");
        if (image != null && !(image.StartsWith("https://") || image.StartsWith("/"))) throw ApiException.BadRequest("The image address must start with https://");
        var shape = Clean(i.Shape, 10, "Picture");
        if (shape != null && !Shapes.Contains(shape)) throw ApiException.BadRequest("Choose a valid picture.");

        p.Name = name; p.CategoryId = i.CategoryId; p.Origin = origin; p.Size = size;
        p.AbvPercent = i.AbvPercent.HasValue ? Math.Round((double)i.AbvPercent.Value, 1) : null;
        p.Price = Money.F(i.Price); p.WasPrice = Money.F(i.WasPrice);
        p.Stock = i.Stock; p.IsActive = i.IsActive; p.ImageUrl = image; p.Shape = shape;
        p.UpdatedAt = DateTime.UtcNow;
    }

    private static string? Clean(string? v, int max, string label)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        v = v.Trim();
        if (v.Length > max) throw ApiException.BadRequest($"{label} is too long (up to {max} characters).");
        return v;
    }

    public async Task<AdminProductDto> CreateProductAsync(ProductInput input)
    {
        var p = new Product { CreatedAt = DateTime.UtcNow };
        await Apply(p, input);
        p.Id = await _store.NextIdAsync("products");
        await _store.Product(p.Id).SetAsync(p);
        return ToAdminDto(p, await CategoryAsync(p.CategoryId));
    }

    public async Task<AdminProductDto> UpdateProductAsync(int id, ProductInput input)
    {
        var snap = await _store.Product(id).GetSnapshotAsync();
        if (!snap.Exists) throw ApiException.NotFound("Product not found");
        var p = snap.ConvertTo<Product>();
        await Apply(p, input);
        await _store.Product(id).SetAsync(p);
        return ToAdminDto(p, await CategoryAsync(p.CategoryId));
    }

    public async Task<AdminProductDto> AdjustStockAsync(int id, int? delta, int? set)
    {
        if (delta.HasValue == set.HasValue) throw ApiException.BadRequest("Send either delta or set.");
        var p = await _store.Db.RunTransactionAsync(async tx =>
        {
            var doc = _store.Product(id);
            var snap = await tx.GetSnapshotAsync(doc);
            if (!snap.Exists) throw ApiException.NotFound("Product not found");
            var product = snap.ConvertTo<Product>();
            var next = set ?? product.Stock + delta!.Value;
            if (next < 0) throw ApiException.BadRequest("Stock cannot go below 0.");
            product.Stock = next; product.UpdatedAt = DateTime.UtcNow;
            tx.Set(doc, product);
            return product;
        });
        return ToAdminDto(p, await CategoryAsync(p.CategoryId));
    }

    // ---------- Photos ----------
    // The phone shrinks each photo to a small JPEG before sending it. It is stored as text inside Firestore
    // (about 100 KB each) and served by GET /api/products/{id}/image, so no extra storage service is needed.
    private const string JpegPrefix = "data:image/jpeg;base64,";
    private const int MaxImageBytes = 500_000;

    public async Task<AdminProductDto> SetImageAsync(int id, string? dataUrl)
    {
        var snap = await _store.Product(id).GetSnapshotAsync();
        if (!snap.Exists) throw ApiException.NotFound("Product not found");
        if (string.IsNullOrEmpty(dataUrl) || !dataUrl.StartsWith(JpegPrefix, StringComparison.Ordinal))
            throw ApiException.BadRequest("Send the photo as a JPEG.");
        var b64 = dataUrl.Substring(JpegPrefix.Length);
        if (b64.Length > 700_000) throw ApiException.BadRequest("That photo is too large. Try again with a smaller one.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(b64); }
        catch (FormatException) { throw ApiException.BadRequest("The photo could not be read."); }
        if (bytes.Length < 100 || bytes.Length > MaxImageBytes) throw ApiException.BadRequest("That photo is too large. Try again with a smaller one.");
        // Only real JPEG files are kept, because this is what the shop will serve to every visitor.
        if (bytes[0] != 0xFF || bytes[1] != 0xD8 || bytes[2] != 0xFF) throw ApiException.BadRequest("Only JPEG photos are accepted.");

        var now = DateTime.UtcNow;
        var version = now.Ticks;
        var url = $"/api/products/{id}/image?v={version}";
        var batch = _store.Db.StartBatch();
        batch.Set(_store.ProductImage(id), new Dictionary<string, object> { ["Data"] = b64, ["Version"] = version, ["UpdatedAt"] = now });
        batch.Update(_store.Product(id), new Dictionary<string, object> { ["ImageUrl"] = url, ["UpdatedAt"] = now });
        await batch.CommitAsync();

        var p = snap.ConvertTo<Product>();
        p.ImageUrl = url; p.UpdatedAt = now;
        return ToAdminDto(p, await CategoryAsync(p.CategoryId));
    }

    public async Task<AdminProductDto> RemoveImageAsync(int id)
    {
        var snap = await _store.Product(id).GetSnapshotAsync();
        if (!snap.Exists) throw ApiException.NotFound("Product not found");
        var now = DateTime.UtcNow;
        var batch = _store.Db.StartBatch();
        batch.Delete(_store.ProductImage(id));
        batch.Update(_store.Product(id), new Dictionary<string, object> { ["ImageUrl"] = null!, ["UpdatedAt"] = now });
        await batch.CommitAsync();
        var p = snap.ConvertTo<Product>();
        p.ImageUrl = null; p.UpdatedAt = now;
        return ToAdminDto(p, await CategoryAsync(p.CategoryId));
    }

    public async Task<byte[]?> GetImageAsync(int id)
    {
        var snap = await _store.ProductImage(id).GetSnapshotAsync();
        if (!snap.Exists) return null;
        try { return Convert.FromBase64String(snap.GetValue<string>("Data")); }
        catch (FormatException) { return null; }
    }

    // Returns true when the product was removed, false when it was only hidden because it has past orders.
    public async Task<bool> DeleteProductAsync(int id)
    {
        var snap = await _store.Product(id).GetSnapshotAsync();
        if (!snap.Exists) throw ApiException.NotFound("Product not found");
        var p = snap.ConvertTo<Product>();
        if (p.LastOrderedAt != null)
        {
            await _store.Product(id).UpdateAsync(new Dictionary<string, object> { ["IsActive"] = false, ["UpdatedAt"] = DateTime.UtcNow });
            return false;
        }
        await _store.Product(id).DeleteAsync();
        await _store.ProductImage(id).DeleteAsync();
        return true;
    }

    // ---------- Categories ----------
    public async Task<CategoryDto> CreateCategoryAsync(string? rawName)
    {
        var name = (rawName ?? "").Trim();
        if (name.Length is 0 or > 60) throw ApiException.BadRequest("Enter a category name (up to 60 characters).");
        var all = await CategoriesAsync();
        if (all.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))) throw ApiException.Conflict("That category already exists");
        var baseSlug = Regex.Replace(name.ToLowerInvariant().Replace("&", " "), "[^a-z0-9]+", "-").Trim('-');
        if (baseSlug.Length == 0) baseSlug = "category";
        var slug = baseSlug; var n = 2;
        while (all.Any(c => c.Slug == slug)) slug = $"{baseSlug}-{n++}";
        var cat = new Category { Id = await _store.NextIdAsync("categories"), Name = name, Slug = slug, SortOrder = (all.Count == 0 ? 0 : all.Max(c => c.SortOrder)) + 1 };
        await _store.Category(cat.Id).SetAsync(cat);
        return new CategoryDto(cat.Id, cat.Name, cat.Slug);
    }

    public async Task<CategoryDto> UpdateCategoryAsync(int id, CategoryInput input)
    {
        var snap = await _store.Category(id).GetSnapshotAsync();
        if (!snap.Exists) throw ApiException.NotFound("Category not found");
        var cat = snap.ConvertTo<Category>();
        var name = (input.Name ?? "").Trim();
        if (name.Length is 0 or > 60) throw ApiException.BadRequest("Enter a category name (up to 60 characters).");
        if ((await CategoriesAsync()).Any(c => c.Id != id && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))) throw ApiException.Conflict("That category already exists");
        cat.Name = name; cat.SortOrder = input.SortOrder;
        await _store.Category(id).SetAsync(cat);
        return new CategoryDto(cat.Id, cat.Name, cat.Slug);
    }
}
