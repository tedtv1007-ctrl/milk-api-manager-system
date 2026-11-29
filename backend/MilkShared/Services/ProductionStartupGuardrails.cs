using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace MilkApiManager.Services;

public static class ProductionStartupGuardrails
{
    private const string DefaultApiAuthKey = "milk-admin-secret-key-change-me";
    private const string DefaultApisixAdminKey = "edd1c9f034335f136f87ad84b625c88b";

    public static void ValidateForApi(IConfiguration configuration, IHostEnvironment environment)
    {
        if (!environment.IsProduction())
        {
            return;
        }

        ValidateCommon(environment, configuration);

        var apiAuthKey = configuration["API_AUTH_KEY"]
            ?? Environment.GetEnvironmentVariable("API_AUTH_KEY");
        if (string.IsNullOrWhiteSpace(apiAuthKey) || apiAuthKey == DefaultApiAuthKey)
        {
            throw new InvalidOperationException("Production guardrail: API_AUTH_KEY must be explicitly configured and must not use default placeholder.");
        }

        var allowedOrigins = AllowedOrigins(configuration);
        if (allowedOrigins.Any(IsLocalOrigin))
        {
            throw new InvalidOperationException("Production guardrail: CORS allowed origins must not include localhost/127.0.0.1 entries.");
        }

    }

    public static string[] AllowedOrigins(IConfiguration configuration)
    {
        if (configuration["Management:Origin"] is not string origin)
            return configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            origin != uri.GetLeftPart(UriPartial.Authority) || uri.UserInfo.Length != 0)
            throw new InvalidOperationException("Management:Origin must be an HTTPS origin without a path.");
        return [origin];
    }

    public static void ValidateForWorker(IConfiguration configuration, IHostEnvironment environment)
    {
        if (!environment.IsProduction())
        {
            return;
        }

        ValidateCommon(environment, configuration);
    }

    private static void ValidateCommon(IHostEnvironment environment, IConfiguration configuration)
    {
        var isTestMode = configuration.GetValue<bool>("USE_TEST_MODE") || configuration.GetValue<bool>("Auth:UseTestMode");
        var useDemoAuth = configuration.GetValue<bool>("USE_DEMO_AUTH") || configuration.GetValue<bool>("Auth:UseDemoAuth");

        if (isTestMode || useDemoAuth)
        {
            throw new InvalidOperationException($"Production guardrail: USE_TEST_MODE and USE_DEMO_AUTH must both be disabled. (Current Env: {environment.EnvironmentName})");
        }
        if (configuration.GetValue<bool>("Database:UseInMemory"))
            throw new InvalidOperationException("Production guardrail: Database:UseInMemory must be disabled.");
        if (!Uri.TryCreate(configuration["APISIX_ADMIN_URL"], UriKind.Absolute, out var adminUrl) ||
            adminUrl.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Production guardrail: APISIX_ADMIN_URL must be an absolute HTTPS URL.");

        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
            ?? string.Empty;

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("Production guardrail: DefaultConnection connection string must be configured.");
        }

        var db = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
        if (db.SslMode is not (Npgsql.SslMode.VerifyFull or Npgsql.SslMode.VerifyCA or Npgsql.SslMode.Require))
            throw new InvalidOperationException("Production guardrail: PostgreSQL must require TLS.");
        if (ContainsInsensitive(connectionString, "Host=localhost") ||
            ContainsInsensitive(connectionString, "Host=127.0.0.1") ||
            ContainsInsensitive(connectionString, "Username=milk_user") ||
            ContainsInsensitive(connectionString, "Password=milk_password") ||
            ContainsInsensitive(connectionString, "SSL Mode=Disable"))
        {
            throw new InvalidOperationException("Production guardrail: DefaultConnection contains insecure local/default settings.");
        }

        var apisixAdminKey = configuration["APISIX_ADMIN_KEY"]
            ?? Environment.GetEnvironmentVariable("APISIX_ADMIN_KEY");
        if (string.IsNullOrWhiteSpace(apisixAdminKey) || apisixAdminKey == DefaultApisixAdminKey)
        {
            throw new InvalidOperationException("Production guardrail: APISIX_ADMIN_KEY must be explicitly configured and must not use default placeholder.");
        }
    }

    private static bool IsLocalOrigin(string origin)
    {
        if (string.IsNullOrWhiteSpace(origin))
        {
            return false;
        }

        return origin.Contains("localhost", StringComparison.OrdinalIgnoreCase)
            || origin.Contains("127.0.0.1", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ContainsInsensitive(string source, string value)
    {
        return source.Contains(value, StringComparison.OrdinalIgnoreCase);
    }
}
