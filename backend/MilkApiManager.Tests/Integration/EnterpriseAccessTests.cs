using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using MilkApiManager.Models;
using MilkApiManager.Services;
using Moq;

namespace MilkApiManager.Tests.Integration;

public class EnterpriseAccessTests
{
    private const string Issuer = "https://id.example.invalid";
    private const string Audience = "milk-management";

    private static void Configure(IWebHostBuilder host)
    {
        host.UseEnvironment("Production").UseSetting("USE_TEST_MODE", "false").UseSetting("USE_DEMO_AUTH", "false")
            .UseSetting("Oidc:Authority", Issuer).UseSetting("Oidc:GroupClaim", "groups")
            .UseSetting("Oidc:Groups:Admin", "owners").UseSetting("Oidc:Groups:Operator", "ops")
            .UseSetting("Oidc:Groups:Viewer", "readers").UseSetting("Oidc:ApiScope", "manage");
    }

    [Fact]
    public async Task ProductionUiChallengesAnonymousPageAndCircuitButNotHealth()
    {
        using var root = new WebApplicationFactory<MilkAdminBlazor.Program>();
        using var factory = root.WithWebHostBuilder(host =>
        {
            Configure(host);
            host.UseSetting("BackendApiUrl", "http://milk-backend:8080")
                .UseSetting("Oidc:ClientId", "browser").UseSetting("Oidc:ClientSecret", "test-only");
            host.ConfigureTestServices(services => services.PostConfigure<OpenIdConnectOptions>(
                OpenIdConnectDefaults.AuthenticationScheme, options =>
                    options.ConfigurationManager = new Microsoft.IdentityModel.Protocols.StaticConfigurationManager<OpenIdConnectConfiguration>(
                        new() { Issuer = Issuer, AuthorizationEndpoint = Issuer + "/authorize" })));
        });
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        foreach (var response in new[] { await client.GetAsync("/routes-management"), await client.PostAsync("/_blazor/negotiate", null) })
        {
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal(Issuer + "/authorize", response.Headers.Location?.GetLeftPart(UriPartial.Path));
        }
    }

    [Fact]
    public async Task ProductionApiChecksDelegatedTokenBeforeWritingAndAuditsSubject()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "fixture" };
        var audit = new Mock<IAuditLogService>();
        using var root = new WebApplicationFactory<Program>();
        using var factory = root.WithWebHostBuilder(host =>
        {
            Configure(host);
            host.UseSetting("Oidc:Audience", Audience).UseSetting("Management:Origin", "https://portal.example.invalid")
                .UseSetting("APISIX_ADMIN_URL", "https://gateway.example.invalid/apisix/admin/")
                .UseSetting("ConnectionStrings:DefaultConnection", "Host=db.example.invalid;SSL Mode=VerifyFull")
                .UseSetting("API_AUTH_KEY", "fixture-automation-key").UseSetting("APISIX_ADMIN_KEY", "fixture-gateway-key")
                .UseSetting("Database:UseInMemory", "false");
            host.ConfigureTestServices(services =>
            {
                services.AddSingleton(Mock.Of<IApisixClient>());
                services.AddSingleton(audit.Object);
                services.PostConfigure<JwtBearerOptions>("Bearer", options =>
                {
                    var metadata = new OpenIdConnectConfiguration { Issuer = Issuer };
                    metadata.SigningKeys.Add(key);
                    options.ConfigurationManager = new Microsoft.IdentityModel.Protocols.StaticConfigurationManager<OpenIdConnectConfiguration>(metadata);
                });
            });
        });
        using var client = factory.CreateClient();
        async Task<HttpStatusCode> Write(string group, string audience = Audience, string scope = "manage")
        {
            var token = new JwtSecurityToken(Issuer, audience, [new Claim("sub", "subject-42"),
                new Claim("groups", group), new Claim("scope", scope)], expires: DateTime.UtcNow.AddMinutes(2),
                signingCredentials: new SigningCredentials(key, SecurityAlgorithms.RsaSha256));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
            return (await client.PutAsJsonAsync("/api/Route/fixture", new { id = "fixture", name = "fixture", uri = "/fixture" })).StatusCode;
        }
        Assert.Equal(HttpStatusCode.Unauthorized, await Write("owners", audience: "browser"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Write("owners", scope: "unrelated"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Write("unassigned"));
        Assert.Equal(HttpStatusCode.Forbidden, await Write("readers"));
        Assert.Equal(HttpStatusCode.NoContent, await Write("owners"));
        audit.Verify(a => a.LogAsync(It.Is<AuditLogEntry>(entry => entry.User == "subject-42" && entry.Action == "Update")), Times.Once);
    }
}
