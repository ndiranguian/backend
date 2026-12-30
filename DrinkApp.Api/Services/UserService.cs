using DrinkApp.Api.Data;
using DrinkApp.Api.Infrastructure;
using DrinkApp.Api.Models;
using Google.Cloud.Firestore;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;

namespace DrinkApp.Api.Services;

// Users live in Firestore. Passwords are hashed with ASP.NET's PasswordHasher (PBKDF2); only the hash is stored.
public class UserService
{
    private const int MaxFailures = 5;
    private static readonly TimeSpan LockFor = TimeSpan.FromMinutes(10);
    private readonly Store _store;
    private readonly IMemoryCache _cache;
    private readonly PasswordHasher<AppUser> _hasher = new();

    public UserService(Store store, IMemoryCache cache) { _store = store; _cache = cache; }

    public static bool StrongEnough(string? p) => p is { Length: >= 8 } && p.Any(char.IsDigit);

    public async Task<AppUser?> FindByIdAsync(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Contains('/')) return null;
        var snap = await _store.Users.Document(id).GetSnapshotAsync();
        return snap.Exists ? snap.ConvertTo<AppUser>() : null;
    }

    public async Task<AppUser?> FindByPhoneAsync(string phone)
    {
        var q = await _store.Users.WhereEqualTo("Phone", phone).Limit(1).GetSnapshotAsync();
        return q.Count == 0 ? null : q[0].ConvertTo<AppUser>();
    }

    // Used on every request to check the person is still allowed in. Cached for 20 seconds.
    public async Task<AppUser?> FindCachedAsync(string id)
    {
        if (_cache.TryGetValue("user:" + id, out AppUser? cached)) return cached;
        var user = await FindByIdAsync(id);
        _cache.Set("user:" + id, user, TimeSpan.FromSeconds(20));
        return user;
    }

    private void Forget(string id) => _cache.Remove("user:" + id);

    public async Task<AppUser> CreateAsync(string fullName, string phone, string? email, string password, string role)
    {
        var user = new AppUser
        {
            FullName = fullName, Phone = phone, Email = email, Role = role, IsActive = true, CreatedAt = DateTime.UtcNow
        };
        user.PasswordHash = _hasher.HashPassword(user, password);
        var id = Guid.NewGuid().ToString("N");
        await _store.Db.RunTransactionAsync(async tx =>
        {
            var phoneDoc = _store.Phones.Document(phone);
            if ((await tx.GetSnapshotAsync(phoneDoc)).Exists) throw ApiException.Conflict("That phone number is already registered");
            tx.Set(phoneDoc, new Dictionary<string, object> { ["UserId"] = id });
            tx.Set(_store.Users.Document(id), user);
        });
        user.Id = id;
        return user;
    }

    public async Task<AppUser> LoginAsync(string phone, string password)
    {
        const string wrong = "Wrong phone number or password";
        var user = await FindByPhoneAsync(phone);
        if (user == null) throw new ApiException(401, wrong);
        if (!user.IsActive) throw new ApiException(403, "This account is switched off");
        if (user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTime.UtcNow)
            throw new ApiException(401, "Too many wrong attempts. Try again in 10 minutes.");

        var result = _hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (result == PasswordVerificationResult.Failed)
        {
            var failures = user.FailedAttempts + 1;
            var update = new Dictionary<string, object> { ["FailedAttempts"] = failures >= MaxFailures ? 0 : failures };
            if (failures >= MaxFailures) update["LockoutEnd"] = DateTime.UtcNow + LockFor;
            await _store.Users.Document(user.Id).UpdateAsync(update);
            throw new ApiException(401, wrong);
        }
        if (user.FailedAttempts != 0 || user.LockoutEnd != null)
            await _store.Users.Document(user.Id).UpdateAsync(new Dictionary<string, object> { ["FailedAttempts"] = 0, ["LockoutEnd"] = null! });
        return user;
    }

    public async Task<List<AppUser>> ListAsync(string? role)
    {
        var query = string.IsNullOrWhiteSpace(role) ? (Query)_store.Users : _store.Users.WhereEqualTo("Role", role);
        var snap = await query.GetSnapshotAsync();
        return snap.Documents.Select(d => d.ConvertTo<AppUser>()).OrderByDescending(u => u.CreatedAt).Take(500).ToList();
    }

    public async Task<int> ActiveAdminCountAsync()
    {
        var snap = await _store.Users.WhereEqualTo("Role", Roles.Admin).WhereEqualTo("IsActive", true).GetSnapshotAsync();
        return snap.Count;
    }

    public async Task SetRoleAsync(AppUser u, string role)
    {
        await _store.Users.Document(u.Id).UpdateAsync(new Dictionary<string, object> { ["Role"] = role, ["SessionVersion"] = u.SessionVersion + 1 });
        Forget(u.Id);
    }

    public async Task SetActiveAsync(AppUser u, bool active)
    {
        await _store.Users.Document(u.Id).UpdateAsync(new Dictionary<string, object> { ["IsActive"] = active, ["SessionVersion"] = u.SessionVersion + 1 });
        Forget(u.Id);
    }

    public async Task SetPasswordAsync(AppUser u, string newPassword)
    {
        var hash = _hasher.HashPassword(u, newPassword);
        await _store.Users.Document(u.Id).UpdateAsync(new Dictionary<string, object>
        {
            ["PasswordHash"] = hash, ["SessionVersion"] = u.SessionVersion + 1, ["FailedAttempts"] = 0, ["LockoutEnd"] = null!
        });
        Forget(u.Id);
    }
}
