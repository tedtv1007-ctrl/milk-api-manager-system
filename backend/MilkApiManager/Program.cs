using MilkApiManager.Services;
using MilkApiManager.Data;
using MilkApiManager.Models;
using MilkApiManager.Options;
using MilkApiManager.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MilkApiManager.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using System.Threading.RateLimiting;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using OpenTelemetry.Metrics;
using Asp.Versioning;

var builder = WebApplication.CreateBuilder(args);

// ===== Strongly-typed Options (P1-3: replace Environment.GetEnvironmentVariable) =====
builder.Services.Configure<ApisixOptions>(builder.Configuration.GetSection(ApisixOptions.SectionName));
builder.Services.PostConfigure<ApisixOptions>(options =>
{
    var envUrl = Environment.GetEnvironmentVariable("APISIX_ADMIN_URL");
    if (!string.IsNullOrEmpty(envUrl)) options.AdminUrl = envUrl;
    var envKey = Environment.GetEnvironmentVariable("APISIX_ADMIN_KEY");
    if (!string.IsNullOrEmpty(envKey)) options.AdminKey = envKey;
    var envPublic = Environment.GetEnvironmentVariable("APISIX_PUBLIC_URL");
    if (!string.IsNullOrEmpty(envPublic)) options.PublicUrl = envPublic;
});
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
builder.Services.PostConfigure<JwtOptions>(options =>
{
    var envSecret = Environment.GetEnvironmentVariable("JWT_SECRET");
    if (!string.IsNullOrEmpty(envSecret)) options.Secret = envSecret;
});
builder.Services.Configure<AuthOptions>(options =>
{
    builder.Configuration.GetSection(AuthOptions.SectionName).Bind(options);
    var envKey = Environment.GetEnvironmentVariable("API_AUTH_KEY");
    if (!string.IsNullOrEmpty(envKey)) options.ApiAuthKey = envKey;
    var envTestMode = Environment.GetEnvironmentVariable("USE_TEST_MODE");
    if (envTestMode == "true") options.UseTestMode = true;
    var envDemoAuth = Environment.GetEnvironmentVariable("USE_DEMO_AUTH");
    if (envDemoAuth == "true") options.UseDemoAuth = true;
});
builder.Services.Configure<PrometheusOptions>(builder.Configuration.GetSection(PrometheusOptions.SectionName));
builder.Services.PostConfigure<PrometheusOptions>(options =>
{
    var envUrl = Environment.GetEnvironmentVariable("PROMETHEUS_URL");
    if (!string.IsNullOrEmpty(envUrl)) options.Url = envUrl;
});

// Add services to the container.

builder.Services.AddControllers(options =>
{
    // P2-4: Global exception filter — unified ProblemDetails responses
    options.Filters.Add<GlobalExceptionFilter>();
});

// P2-1: API Versioning
builder.Services.AddApiVersioning(options =>
{
    options.DefaultApiVersion = new ApiVersion(1, 0);
#pragma warning disable AV0016 // Intentional: preserve v1.0 default for existing callers omitting api-version
    options.AssumeDefaultVersionWhenUnspecified = true;
#pragma warning restore AV0016
    options.ReportApiVersions = true;
    options.ApiVersionReader = ApiVersionReader.Combine(
        new HeaderApiVersionReader("api-version"),
        new QueryStringApiVersionReader("api-version")
    );
}).AddMvc().AddApiExplorer(options =>
{
    options.GroupNameFormat = "'v'VVV";
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new Microsoft.OpenApi.OpenApiInfo
    {
        Title = "Milk API Manager",
        Version = "v1",
        Description = "Enterprise API Management & Security Governance Platform"
    });
    var xmlFile = $"{System.Reflection.Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
    if (File.Exists(xmlPath))
    {
        c.IncludeXmlComments(xmlPath);
    }
});

// CORS — allow Blazor admin UI dynamically
builder.Services.AddCors(options =>
{
    var allowedOrigins = ProductionStartupGuardrails.AllowedOrigins(builder.Configuration);
    
    options.AddDefaultPolicy(policy =>
    {
        policy
            .WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

// Health Checks
var healthChecksBuilder = builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: new[] { "live" });
// PostgreSQL health check will be added after connection string is resolved below

// Rate Limiting — OWASP A07: Protect against brute-force and abuse
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // In test mode, use very high limits to avoid breaking integration tests
    var isRateLimitRelaxed = Environment.GetEnvironmentVariable("USE_TEST_MODE") == "true" 
        || Environment.GetEnvironmentVariable("USE_DEMO_AUTH") == "true";

    // Strict policy for authentication endpoints (5 req/min per IP, relaxed in test)
    options.AddPolicy("auth", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = isRateLimitRelaxed ? 1000 : 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    // General API rate limit (100 req/min per IP)
    options.AddPolicy("api", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = isRateLimitRelaxed ? 10000 : 100,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 10
            }));
});

// OpenTelemetry Observability
var otel = builder.Services.AddOpenTelemetry();
otel.ConfigureResource(resource => resource.AddService("MilkApiManager"));
otel.WithMetrics(metrics => metrics
    .AddAspNetCoreInstrumentation()
    .AddHttpClientInstrumentation()
    .AddOtlpExporter());
otel.WithTracing(tracing => tracing
    .AddAspNetCoreInstrumentation()
    .AddHttpClientInstrumentation()
    .AddEntityFrameworkCoreInstrumentation()
    .AddOtlpExporter());

var isTestMode = Environment.GetEnvironmentVariable("USE_TEST_MODE") == "true";
var useDemoAuth = Environment.GetEnvironmentVariable("USE_DEMO_AUTH") == "true";
var useInMemoryDatabase = DatabaseProviderConfiguration.ShouldUseInMemoryDatabase(
    builder.Configuration,
    isTestMode);

ProductionStartupGuardrails.ValidateForApi(builder.Configuration, builder.Environment);
EnterpriseIdentity? enterprise = null;
if (builder.Environment.IsProduction())
{
    enterprise = new EnterpriseIdentity(builder.Configuration);
    enterprise.ValidateMapping();
    enterprise.Authority();
    enterprise.Required("Audience");
    enterprise.Required("ApiScope");
}

// JWT Bearer Authentication (reads from IOptions<JwtOptions> at startup)
var jwtOpts = new JwtOptions();
builder.Configuration.GetSection(JwtOptions.SectionName).Bind(jwtOpts);
var envJwtSecret = Environment.GetEnvironmentVariable("JWT_SECRET");
if (!string.IsNullOrEmpty(envJwtSecret)) jwtOpts.Secret = envJwtSecret;

var jwtIssuer = jwtOpts.Issuer;
var jwtAudience = jwtOpts.Audience;

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = "BearerOrApiKey";
    options.DefaultChallengeScheme = "BearerOrApiKey";
})
.AddJwtBearer(options =>
{
    if (enterprise != null)
    {
        options.Authority = enterprise.Authority();
        options.Audience = enterprise.Required("Audience");
        options.MapInboundClaims = false;
        options.TokenValidationParameters.NameClaimType = "sub";
        options.TokenValidationParameters.RoleClaimType = EnterpriseIdentity.RoleClaim;
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = context =>
            {
                var scopes = context.Principal?.FindAll(builder.Configuration["Oidc:ScopeClaim"] ?? "scope")
                    .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                if (scopes?.Contains(enterprise.Required("ApiScope"), StringComparer.Ordinal) != true ||
                    !enterprise.MapRoles(context.Principal))
                    context.Fail("A delegated management scope, subject and mapped group are required.");
                return Task.CompletedTask;
            }
        };
        return;
    }
    var jwtSecret = !string.IsNullOrEmpty(jwtOpts.Secret) ? jwtOpts.Secret :
        isTestMode || useDemoAuth ? "milk-api-default-jwt-secret-change-in-production-32chars!" :
        throw new InvalidOperationException("JWT secret must be configured via JWT_SECRET or Jwt:Secret.");
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = jwtIssuer,
        ValidAudience = jwtAudience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret))
    };
})
.AddScheme<ApiKeyAuthenticationOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationOptions.DefaultScheme, null)
.AddPolicyScheme("BearerOrApiKey", "BearerOrApiKey", options =>
{
    options.ForwardDefaultSelector = context =>
    {
        if (context.Request.Headers.ContainsKey("X-API-KEY"))
            return ApiKeyAuthenticationOptions.DefaultScheme;
        
        return JwtBearerDefaults.AuthenticationScheme;
    };
});

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();

    options.AddPolicy(AuthorizationPolicies.ViewerOrAbove, policy =>
        policy.RequireRole("Viewer", "Operator", "Admin"));

    options.AddPolicy(AuthorizationPolicies.OperatorOrAbove, policy =>
        policy.RequireRole("Operator", "Admin"));

    options.AddPolicy(AuthorizationPolicies.AdminOnly, policy =>
        policy.RequireRole("Admin"));
});

// Register DbContext (P1-4: Unified — AuditContext removed, AppDbContext handles all entities)
if (useInMemoryDatabase)
{
    builder.Services.AddDbContext<AppDbContext>(options =>
        options.UseInMemoryDatabase("MilkApiManagerTestDb"));
}
else
{
    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") 
        ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
    builder.Services.AddDbContext<AppDbContext>(options =>
        options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsAssembly("MilkApiManager")));
    
    // Add PostgreSQL health check for deep /health/ready validation
    healthChecksBuilder.AddNpgSql(connectionString, name: "postgresql", tags: new[] { "ready" });
}

// Register Services (P1-1: Interface-based DI)
if (isTestMode)
{
    // Use Singleton for Mock client to preserve in-memory state across requests in the same container
    builder.Services.AddSingleton<MockApisixClient>();
    builder.Services.AddHttpClient<IApisixClient, MockApisixClient>()
        .AddStandardResilienceHandler();
    
    // Explicitly override the interface to use the same singleton instance
    builder.Services.AddSingleton<IApisixClient>(sp => sp.GetRequiredService<MockApisixClient>());
}
else
{
    builder.Services.AddHttpClient<IApisixClient, ApisixClient>().AddStandardResilienceHandler();
}
builder.Services.AddHttpClient<IAuditLogService, AuditLogService>().AddStandardResilienceHandler();
builder.Services.AddHttpClient<IPrometheusService, PrometheusService>().AddStandardResilienceHandler();
builder.Services.AddSingleton<ILoadTestService, LoadTestService>();
builder.Services.AddScoped<GatewayFeatureSync>();
builder.Services.AddScoped<ApisixSyncOutboxService>();
builder.Services.AddScoped<ApisixSyncOutboxProcessor>();
builder.Services.AddScoped<BlacklistConsistencyService>();
builder.Services.AddScoped<IVaultService, VaultService>();
builder.Services.AddScoped<ISecurityAutomationService, SecurityAutomationService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IBlacklistService, BlacklistService>();
builder.Services.AddScoped<IWhitelistService, WhitelistService>();
builder.Services.AddScoped<IDistributedLock, PostgresAdvisoryLock>();

// Register Background Services
// Moved to MilkWorker: AlertMonitoringService, AutoBlockWorker, ApisixRouteSyncService, KeyRotationBackgroundService

// Register AuthService
builder.Services.AddScoped<IAuthService, AuthService>();

var app = builder.Build();

// ===== HTTP Request Pipeline =====

// 0. Global Exception Handler (catches unhandled exceptions, prevents stack trace leaks)
app.UseExceptionHandler(appError =>
{
    appError.Run(async context =>
    {
        var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
        var exceptionFeature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
        if (exceptionFeature != null)
        {
            logger.LogError(exceptionFeature.Error, "Unhandled exception on {Method} {Path}", 
                context.Request.Method, context.Request.Path);
        }
        context.Response.StatusCode = 500;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new { error = "An internal server error occurred." });
    });
});

// 1. Security Headers (first in pipeline, applies to ALL responses)
app.Use(async (context, next) =>
{
    context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
    context.Response.Headers.Append("X-Frame-Options", "DENY");
    context.Response.Headers.Append("X-XSS-Protection", "1; mode=block");
    context.Response.Headers.Append("Content-Security-Policy", "default-src 'self'");
    context.Response.Headers.Append("Referrer-Policy", "strict-origin-when-cross-origin");
    context.Response.Headers.Append("Server", "MilkApiManager");
    await next();
});

// 2. CORS
app.UseCors();

// 2.5 Rate Limiting — OWASP A07
app.UseRateLimiter();

// 3. Swagger (disabled in production for security — OWASP A05)
if (!app.Environment.IsProduction())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// 4. Health Check endpoints (no auth required)
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = r => r.Tags.Contains("live")
}).AllowAnonymous();

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = r => r.Tags.Contains("ready")
}).AllowAnonymous();

// 5. Authentication (JWT Bearer)
app.UseAuthentication();

// 6. Authorization (RBAC)
app.UseAuthorization();

// 7. Controllers
app.MapControllers();

// Auto-migrate / ensure created
var isMigrateOnly = args.Contains("--migrate-only");

using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    var logger = services.GetRequiredService<ILogger<Program>>();
    var db = services.GetRequiredService<AppDbContext>();
    
    try
    {
        if (useInMemoryDatabase)
        {
            db.Database.EnsureCreated();
            logger.LogInformation("In-memory database initialized with EnsureCreated.");
        }
        else if (isMigrateOnly || Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") == "Development")
        {
            // Only migrate if explicit or in dev
            db.Database.Migrate();
            logger.LogInformation("Database migrated successfully.");
        }

        // On startup: sync DB entries to APISIX
        if (!isTestMode && isMigrateOnly)
        {
            await InitializeSystemState(services, logger);
            logger.LogInformation("Migration and Seeding complete. Exiting (--migrate-only).");
            return; // Exit here for Init Container
        }
    }
    catch (Exception ex)
    {
        logger.LogCritical(ex, "An error occurred during startup initialization.");
        throw;
    }
}

async Task InitializeSystemState(IServiceProvider services, ILogger logger)
{
    var db = services.GetRequiredService<AppDbContext>();
    var config = services.GetRequiredService<IConfiguration>();
    var apisix = services.GetRequiredService<IApisixClient>();
    
    // 1. Sync Blacklist
    var persistBlacklist = config.GetValue<bool>("Blacklist:PersistToDatabase");
    if (persistBlacklist)
    {
        try
        {
            var entries = await db.BlacklistEntries.Select(e => e.IpOrCidr).ToListAsync();
            if (entries.Any())
            {
                await apisix.UpdateBlacklistAsync(entries);
                logger.LogInformation("Synced {Count} blacklist entries to APISIX.", entries.Count);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to sync blacklist to APISIX on startup.");
        }
    }

    // 2. Register this service in API Catalog and seed default data
    try 
    {
        var coreService = await db.ApiServices.FirstOrDefaultAsync(s => s.Name == "Milk Manager Core");
        
        if (coreService == null)
        {
            coreService = new ApiServiceMetadata {
                Name = "Milk Manager Core",
                Description = "Central API Management Control Plane",
                BasePath = "/api",
                OpenApiUrl = "http://localhost:5001/swagger/v1/swagger.json",
                OwnerTeam = "Platform Team"
            };
            db.ApiServices.Add(coreService);
            await db.SaveChangesAsync();
            logger.LogInformation("Registered Milk Manager Core in API Catalog.");
        }

        // Seed a default test scenario
        if (!await db.ApiTestScenarios.AnyAsync(s => s.ServiceId == coreService.Id))
        {
            db.ApiTestScenarios.Add(new ApiTestScenario {
                ServiceId = coreService.Id,
                Name = "Health Check",
                Endpoint = "/AuditLogs/stats",
                HttpMethod = "GET",
                ExpectedStatusCode = 200
            });
            await db.SaveChangesAsync();
        }
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Failed to register service in API Catalog on startup.");
    }
}

if (!isMigrateOnly)
{
    app.Run();
}

public partial class Program { }
