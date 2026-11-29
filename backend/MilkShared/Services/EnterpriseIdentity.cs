using System.Security.Claims;
using Microsoft.Extensions.Configuration;

namespace MilkApiManager.Services;

public sealed class EnterpriseIdentity(IConfiguration config)
{
    public const string RoleClaim = "urn:milk:management-role";

    public string Required(string key) =>
        !string.IsNullOrWhiteSpace(config[$"Oidc:{key}"]) ? config[$"Oidc:{key}"]! :
            throw new InvalidOperationException($"Oidc:{key} is required.");

    public string Authority()
    {
        var authority = Required("Authority");
        if (!Uri.TryCreate(authority, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Oidc:Authority must be an absolute HTTPS URL.");
        return authority;
    }

    private static readonly string[] Roles = ["Viewer", "Operator", "Admin"];

    public void ValidateMapping()
    {
        if (Required("GroupClaim") == RoleClaim ||
            Roles.Select(role => Required($"Groups:{role}")).Distinct(StringComparer.Ordinal).Count() != Roles.Length)
            throw new InvalidOperationException("OIDC requires distinct role groups and a separate group claim.");
    }

    public bool MapRoles(ClaimsPrincipal? principal)
    {
        if (principal?.Identity is not ClaimsIdentity identity) return false;
        foreach (var claim in identity.FindAll(RoleClaim).ToArray()) identity.RemoveClaim(claim);
        if (string.IsNullOrWhiteSpace(identity.FindFirst("sub")?.Value)) return false;
        var groups = identity.FindAll(Required("GroupClaim")).Select(c => c.Value).ToHashSet(StringComparer.Ordinal);
        foreach (var role in Roles.Where(role => groups.Contains(Required($"Groups:{role}"))))
            identity.AddClaim(new Claim(RoleClaim, role));
        return identity.FindFirst(RoleClaim) != null;
    }
}
