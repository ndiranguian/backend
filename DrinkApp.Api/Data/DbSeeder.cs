using DrinkApp.Api.Models;
using DrinkApp.Api.Services;
using Google.Cloud.Firestore;

namespace DrinkApp.Api.Data;

// Creates structure only: the six categories and the first admin. No products, no orders.
public static class DbSeeder
{
    public static async Task SeedAsync(IServiceProvider sp)
    {
        var store = sp.GetRequiredService<Store>();
        var users = sp.GetRequiredService<UserService>();
        var config = sp.GetRequiredService<IConfiguration>();
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("DbSeeder");

        if ((await store.Categories.Limit(1).GetSnapshotAsync()).Count == 0)
        {
            var names = new[] { ("Whisky", "whisky"), ("Gin", "gin"), ("Vodka", "vodka"), ("Wine", "wine"), ("Water & mixers", "water-mixers"), ("Cigarettes & vapes", "cigarettes-vapes") };
            var batch = store.Db.StartBatch();
            for (var i = 0; i < names.Length; i++)
                batch.Set(store.Category(i + 1), new Category { Id = i + 1, Name = names[i].Item1, Slug = names[i].Item2, SortOrder = i + 1 });
            batch.Set(store.Counters.Document("categories"), new Dictionary<string, object> { ["next"] = names.Length });
            await batch.CommitAsync();
        }

        if ((await store.Users.WhereEqualTo("Role", Roles.Admin).Limit(1).GetSnapshotAsync()).Count == 0)
        {
            var phone = Phone.Normalize(config["Seed:AdminPhone"]);
            var password = config["Seed:AdminPassword"];
            var name = config["Seed:AdminName"];
            if (phone == null || string.IsNullOrEmpty(password))
            {
                log.LogWarning("No admin exists and Seed:AdminPhone / Seed:AdminPassword are not set in user secrets. Nobody can sign in to the admin area yet.");
                return;
            }
            if (!UserService.StrongEnough(password)) { log.LogWarning("Seed:AdminPassword needs at least 8 characters and one number."); return; }
            try
            {
                await users.CreateAsync(string.IsNullOrWhiteSpace(name) ? "Admin" : name.Trim(), phone, null, password, Roles.Admin);
                log.LogInformation("Created the first admin account for {Phone}", phone);
            }
            catch (Infrastructure.ApiException e) { log.LogWarning("Could not create the first admin: {Message}", e.Message); }
        }
    }
}
