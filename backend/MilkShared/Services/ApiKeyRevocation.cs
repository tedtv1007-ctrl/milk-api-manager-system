using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using MilkApiManager.Data;
using MilkApiManager.Models;

namespace MilkApiManager.Services;

public static class ApiKeyRevocation
{
    /// <summary>
    /// Makes the gateway stop accepting a key. The caller marks it inactive afterwards, so a failure
    /// here leaves the record active instead of hiding a key that still works.
    /// </summary>
    /// <remarks>
    /// APISIX holds one key per owner, the latest issued. An older key was replaced when the next one
    /// was issued, so revoking it must not take the owner's current key away.
    /// </remarks>
    public static async Task RevokeAsync(IApisixClient apisix, AppDbContext db, ApiKey key)
    {
        var now = DateTime.UtcNow;
        var isOwnersOnlyKey = key.IsActive &&
            !await db.ApiKeys.AnyAsync(k => k.Id != key.Id && k.Owner == key.Owner && k.IsActive && k.ExpiresAt > now);

        if (isOwnersOnlyKey ||
            (await apisix.GetConsumerKeyAsync(key.Owner) is { } current && ComputeHash(current) == key.KeyHash))
        {
            await apisix.RemoveConsumerKeyAsync(key.Owner);
        }
    }

    /// <summary>Only the hash of a key is stored, never the key itself.</summary>
    public static string ComputeHash(string key) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}
