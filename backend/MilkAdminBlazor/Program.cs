using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor.Services;
using MilkAdminBlazor.Data;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using MilkApiManager.Services;

namespace MilkAdminBlazor;

public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Add services to the container.
        builder.Services.AddRazorPages();
        builder.Services.AddServerSideBlazor();
        builder.Services.AddMudServices(); // UI Component Library
        builder.Services.AddHealthChecks(); // Add HealthChecks service
        var production = builder.Environment.IsProduction();
        if (production)
        {
            if (builder.Configuration.GetValue<bool>("USE_DEMO_AUTH") || builder.Configuration.GetValue<bool>("USE_TEST_MODE"))
                throw new InvalidOperationException("Demo and test authentication are forbidden in Production.");
            var enterprise = new EnterpriseIdentity(builder.Configuration);
            var authority = enterprise.Authority();
            var clientId = enterprise.Required("ClientId");
            var secret = enterprise.Required("ClientSecret");
            var scope = enterprise.Required("ApiScope");
            enterprise.ValidateMapping();
            if (!Uri.TryCreate(builder.Configuration["BackendApiUrl"], UriKind.Absolute, out var backend)
                || (backend.Scheme != "http" && backend.Scheme != "https") || backend.IsLoopback)
                throw new InvalidOperationException("BackendApiUrl must identify the private management API.");
            builder.Services.AddAuthentication(options =>
            {
                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
            }).AddCookie(options =>
            {
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.SlidingExpiration = false;
            }).AddOpenIdConnect(options =>
            {
                options.Authority = authority;
                options.ClientId = clientId;
                options.ClientSecret = secret;
                options.ResponseType = "code";
                options.UsePkce = true;
                options.SaveTokens = true;
                options.UseTokenLifetime = true;
                options.Scope.Add(scope);
                options.MapInboundClaims = false;
                options.TokenValidationParameters.NameClaimType = "sub";
                options.TokenValidationParameters.RoleClaimType = EnterpriseIdentity.RoleClaim;
                options.Events.OnTokenValidated = context =>
                {
                    if (!enterprise.MapRoles(context.Principal)) context.Fail("No mapped management group or subject.");
                    return Task.CompletedTask;
                };
                options.Events.OnTicketReceived = context =>
                {
                    if (context.Properties is not { } ticket || string.IsNullOrEmpty(ticket.GetTokenValue("access_token")) ||
                        !DateTimeOffset.TryParse(ticket.GetTokenValue("expires_at"), out var expiresAt))
                        context.Fail("A delegated access token and expiry are required.");
                    else if (!ticket.ExpiresUtc.HasValue || ticket.ExpiresUtc > expiresAt)
                        ticket.ExpiresUtc = expiresAt;
                    return Task.CompletedTask;
                };
            });
            builder.Services.AddAuthorization(options => options.FallbackPolicy =
                new AuthorizationPolicyBuilder().RequireAuthenticatedUser().RequireRole("Viewer", "Operator", "Admin").Build());
        }

        // Register HttpClient for ApisixService to talk to MilkApiManager (E-5: with resilience handler)
        builder.Services.AddHttpClient("Management", client =>
        {
            var backendUrl = builder.Configuration["BackendApiUrl"] ?? "http://localhost:5001/";
            client.BaseAddress = new Uri(backendUrl);

            if (!production)
                client.DefaultRequestHeaders.Add("X-API-KEY", builder.Configuration["BackendApiKey"] ?? "milk-admin-secret-key-change-me");
            
            client.Timeout = TimeSpan.FromMinutes(2); // Increase base timeout
        })
        .AddStandardResilienceHandler(options => {
            options.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(2);
            options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(30);
            options.CircuitBreaker.SamplingDuration = TimeSpan.FromMinutes(2);
        });
        builder.Services.AddScoped(sp => sp.GetRequiredService<IHttpClientFactory>().CreateClient("Management"));
        builder.Services.AddScoped<ApisixService>();

        var app = builder.Build();

        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Error");
            app.UseHsts();
            app.UseHttpsRedirection();
        }
        app.UseStaticFiles();
        app.UseRouting();
        if (production)
        {
            app.UseAuthentication();
            app.UseAuthorization();
        }

        app.MapHealthChecks("/health").AllowAnonymous();
        app.MapBlazorHub(options => options.CloseOnAuthenticationExpiration = production);
        app.MapFallbackToPage("/_Host");

        app.Run();
    }
}
