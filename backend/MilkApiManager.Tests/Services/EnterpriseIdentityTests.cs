using System.Security.Claims;
using Microsoft.Extensions.Configuration;
using MilkApiManager.Services;

namespace MilkApiManager.Tests.Services;

public class EnterpriseIdentityTests
{
    [Theory]
    [InlineData("readers", "alice", true, false)]
    [InlineData("owners", "alice", true, true)]
    [InlineData("unknown", "alice", false, false)]
    [InlineData("owners", "", false, false)]
    public void UsesOnlyMappedGroupsAndRequiresSubject(string group, string subject, bool accepted, bool admin)
    {
        var options = new EnterpriseIdentity(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> {
                ["Oidc:GroupClaim"] = "membership", ["Oidc:Groups:Viewer"] = "readers",
                ["Oidc:Groups:Operator"] = "operators", ["Oidc:Groups:Admin"] = "owners"
            }).Build());
        var identity = new ClaimsIdentity([
            new Claim("sub", subject), new Claim("membership", group), new Claim(EnterpriseIdentity.RoleClaim, "Admin")
        ], "oidc", "sub", EnterpriseIdentity.RoleClaim);
        var principal = new ClaimsPrincipal(identity);
        Assert.Equal(accepted, options.MapRoles(principal));
        Assert.Equal(admin, principal.IsInRole("Admin"));
        Assert.Equal(group == "readers", principal.IsInRole("Viewer"));
    }
}
