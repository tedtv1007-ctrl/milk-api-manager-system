using System.Text.Json;
using System.Text.RegularExpressions;
using MilkApiManager.Models;

namespace MilkApiManager.Services;

/// <summary>The route already has this plugin, configured by something other than this feature.</summary>
public class GatewayConflictException : Exception
{
    public GatewayConflictException(string message) : base(message) { }
}

/// <summary>The settings cannot be expressed as an APISIX configuration.</summary>
public class GatewayValidationException : Exception
{
    public GatewayValidationException(string message) : base(message) { }
}

/// <summary>
/// Translates the per-route/per-upstream feature settings stored in the database into APISIX
/// configuration and pushes it. Callers push before saving, so a change the gateway rejects
/// is never recorded as if it were in effect.
/// </summary>
public class GatewayFeatureSync
{
    private readonly IApisixClient _apisix;

    public GatewayFeatureSync(IApisixClient apisix)
    {
        _apisix = apisix;
    }

    // ---- Circuit breaker -> api-breaker ----

    public Task SyncAsync(CircuitBreakerConfig config, bool wasEnabled) =>
        SyncRoutePluginAsync(config.RouteId, "api-breaker", config.IsEnabled ? Build(config) : null, wasEnabled);

    public Task RemoveAsync(CircuitBreakerConfig config) =>
        SyncRoutePluginAsync(config.RouteId, "api-breaker", null, config.IsEnabled);

    private static Dictionary<string, object> Build(CircuitBreakerConfig c)
    {
        var plugin = new Dictionary<string, object>
        {
            ["break_response_code"] = c.BreakResponseCode,
            ["max_breaker_sec"] = c.MaxBreakerSec,
            ["unhealthy"] = new { http_statuses = Statuses(c.UnhealthyHttpStatuses), failures = c.UnhealthyFailures },
            ["healthy"] = new { http_statuses = Statuses(c.HealthyHttpStatuses), successes = c.HealthySuccesses }
        };
        if (!string.IsNullOrEmpty(c.BreakResponseBody)) plugin["break_response_body"] = c.BreakResponseBody;
        return plugin;
    }

    // ---- Cache policy -> proxy-cache ----

    public Task SyncAsync(CachePolicy policy, bool wasEnabled) =>
        SyncRoutePluginAsync(policy.RouteId, "proxy-cache", policy.IsEnabled ? Build(policy) : null, wasEnabled);

    public Task RemoveAsync(CachePolicy policy) =>
        SyncRoutePluginAsync(policy.RouteId, "proxy-cache", null, policy.IsEnabled);

    private static Dictionary<string, object> Build(CachePolicy p)
    {
        var inMemory = !string.Equals(p.CacheStrategy, "disk", StringComparison.OrdinalIgnoreCase);
        var plugin = new Dictionary<string, object>
        {
            ["cache_strategy"] = inMemory ? "memory" : "disk",
            // Zone names come from the APISIX defaults (apisix.proxy_cache.zones).
            ["cache_zone"] = inMemory ? "memory_cache" : "disk_cache_one",
            // APISIX applies cache_ttl to the memory strategy only; disk follows the upstream's cache headers.
            ["cache_ttl"] = p.CacheTtlSeconds,
            ["cache_method"] = Split(p.CacheHttpMethods).Select(m => m.ToUpperInvariant()).ToArray(),
            ["cache_http_status"] = Statuses(p.CacheHttpStatuses)
        };

        var vary = Split(p.VaryHeaders).Select(HeaderVariable).ToList();
        if (!string.IsNullOrWhiteSpace(p.CacheKey) || vary.Count > 0)
        {
            var template = string.IsNullOrWhiteSpace(p.CacheKey) ? "$host$request_uri" : p.CacheKey;
            plugin["cache_key"] = Regex.Matches(template, @"\$[A-Za-z0-9_]+|[^$]+").Select(m => m.Value).Concat(vary).ToArray();
        }
        return plugin;
    }

    // ---- Transform rules -> proxy-rewrite (request) / response-rewrite (response) ----

    /// <param name="routeId">The route whose rules changed.</param>
    /// <param name="before">The route's rules as currently saved.</param>
    /// <param name="after">The route's rules as they will be saved.</param>
    public async Task SyncTransformsAsync(
        string routeId, IReadOnlyCollection<RequestTransformRule> before, IReadOnlyCollection<RequestTransformRule> after)
    {
        // Build both first so an invalid rule changes nothing on the gateway.
        var request = BuildRequestRewrite(Enabled(after, "request"));
        var response = BuildResponseRewrite(Enabled(after, "response"));

        await SyncRoutePluginAsync(routeId, "proxy-rewrite", request, Enabled(before, "request").Count > 0);
        await SyncRoutePluginAsync(routeId, "response-rewrite", response, Enabled(before, "response").Count > 0);
    }

    private static List<RequestTransformRule> Enabled(IEnumerable<RequestTransformRule> rules, string phase) =>
        rules.Where(r => r.IsEnabled && string.Equals(r.Phase, phase, StringComparison.OrdinalIgnoreCase))
            // A rule that is not saved yet has no id and comes after the existing ones.
            .OrderBy(r => r.Priority).ThenBy(r => r.Id == 0 ? int.MaxValue : r.Id).ToList();

    private static Dictionary<string, object>? BuildRequestRewrite(List<RequestTransformRule> rules)
    {
        if (rules.Count == 0) return null;

        var plugin = new Dictionary<string, object>();
        Dictionary<string, string> add = new(), set = new();
        List<string> remove = new();

        foreach (var rule in rules)
        {
            switch (rule.OperationType.ToLowerInvariant())
            {
                case "add_header": add[rule.Key] = Value(rule); break;
                case "remove_header": remove.Add(rule.Key); break;
                case "rename_header":
                    set[Value(rule)] = HeaderVariable(rule.Key);
                    remove.Add(rule.Key);
                    break;
                case "rewrite_uri":
                    // A key anchored with ^ is a regex to replace; otherwise the whole URI is replaced.
                    plugin.Remove("uri");
                    plugin.Remove("regex_uri");
                    if (rule.Key.StartsWith('^')) plugin["regex_uri"] = new[] { rule.Key, Value(rule) };
                    else plugin["uri"] = Value(rule);
                    break;
                case "rewrite_host": plugin["host"] = Value(rule); break;
                default: throw new GatewayValidationException($"Unsupported operation '{rule.OperationType}'.");
            }
        }

        AddHeaders(plugin, add.Count > 0 ? add : null, set, remove);
        return plugin;
    }

    private static Dictionary<string, object>? BuildResponseRewrite(List<RequestTransformRule> rules)
    {
        if (rules.Count == 0) return null;

        var plugin = new Dictionary<string, object>();
        Dictionary<string, string> set = new();
        List<string> add = new(), remove = new();

        foreach (var rule in rules)
        {
            switch (rule.OperationType.ToLowerInvariant())
            {
                case "add_header": add.Add($"{rule.Key}: {Value(rule)}"); break;
                case "remove_header": remove.Add(rule.Key); break;
                case "rename_header":
                    set[Value(rule)] = "$upstream_" + HeaderVariable(rule.Key)[1..];
                    remove.Add(rule.Key);
                    break;
                default: throw new GatewayValidationException($"Operation '{rule.OperationType}' is not available in the response phase.");
            }
        }

        AddHeaders(plugin, add.Count > 0 ? add : null, set, remove);
        return plugin;
    }

    private static void AddHeaders(Dictionary<string, object> plugin, object? add, Dictionary<string, string> set, List<string> remove)
    {
        var headers = new Dictionary<string, object>();
        if (add != null) headers["add"] = add;
        if (set.Count > 0) headers["set"] = set;
        if (remove.Count > 0) headers["remove"] = remove;
        if (headers.Count > 0) plugin["headers"] = headers;
    }

    private static string Value(RequestTransformRule rule) =>
        !string.IsNullOrEmpty(rule.Value)
            ? rule.Value
            : throw new GatewayValidationException($"Operation '{rule.OperationType}' requires a value.");

    // ---- Canary release -> traffic-split ----

    public async Task SyncAsync(CanaryRelease release, bool wasActive)
    {
        var split = Build(release);

        // APISIX accepts a split to an unknown upstream and then fails every request on the route.
        foreach (var upstreamId in new[] { release.StableUpstreamId, release.CanaryUpstreamId })
        {
            if (!await _apisix.UpstreamExistsAsync(upstreamId))
                throw new GatewayValidationException($"Upstream '{upstreamId}' does not exist.");
        }

        await SyncRoutePluginAsync(release.RouteId, "traffic-split", split, wasActive);
    }

    public Task RemoveAsync(CanaryRelease release) => _apisix.RemoveRoutePluginAsync(release.RouteId, "traffic-split");

    /// <summary>
    /// Ends a release by making <paramref name="upstreamId"/> the route's own upstream. The split is
    /// dropped last so traffic never falls back to whatever the route pointed at before.
    /// </summary>
    public async Task FinishCanaryAsync(CanaryRelease release, string upstreamId)
    {
        await _apisix.SetRouteUpstreamAsync(release.RouteId, upstreamId);
        await _apisix.RemoveRoutePluginAsync(release.RouteId, "traffic-split");
    }

    private static Dictionary<string, object> Build(CanaryRelease r)
    {
        var rule = new Dictionary<string, object>
        {
            ["weighted_upstreams"] = new[]
            {
                new { upstream_id = r.CanaryUpstreamId, weight = r.CanaryWeight },
                new { upstream_id = r.StableUpstreamId, weight = r.StableWeight }
            }
        };
        if (ParseMatch(r.MatchRulesJson) is { } match) rule["match"] = match;
        return new Dictionary<string, object> { ["rules"] = new[] { rule } };
    }

    /// <summary>Accepts APISIX expressions ([["http_x","==","1"]]) or a complete match list ([{"vars":[...]}]).</summary>
    private static object? ParseMatch(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var root = JsonDocument.Parse(json).RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                if (root.GetArrayLength() == 0) return null;
                return root[0].ValueKind == JsonValueKind.Object ? root : new[] { new { vars = root } };
            }
        }
        catch (JsonException)
        {
            // Reported below together with the other unusable shapes.
        }
        throw new GatewayValidationException("MatchRulesJson must be a JSON array of APISIX match expressions.");
    }

    // ---- Health check -> upstream checks ----

    public async Task SyncAsync(HealthCheckConfig config, bool wasEnabled)
    {
        if (!config.IsEnabled)
        {
            await RemoveChecksAsync(config.UpstreamId, wasEnabled);
            return;
        }

        var checks = Build(config);
        if (!wasEnabled && await _apisix.GetUpstreamChecksAsync(config.UpstreamId) != null)
            throw new GatewayConflictException($"Upstream '{config.UpstreamId}' already has health checks configured outside this feature.");

        await _apisix.SetUpstreamChecksAsync(config.UpstreamId, checks);
    }

    public Task RemoveAsync(HealthCheckConfig config) => RemoveChecksAsync(config.UpstreamId, config.IsEnabled);

    private async Task RemoveChecksAsync(string upstreamId, bool owned)
    {
        if (owned) await _apisix.SetUpstreamChecksAsync(upstreamId, null);
    }

    private static Dictionary<string, object> Build(HealthCheckConfig c)
    {
        if (!c.ActiveEnabled)
            throw new GatewayValidationException("APISIX requires active health checks; passive checks can only be added to them.");

        var checks = new Dictionary<string, object>
        {
            ["active"] = new
            {
                type = "http",
                http_path = c.ActiveHttpPath,
                timeout = c.ActiveTimeoutSeconds,
                healthy = new { interval = c.ActiveIntervalSeconds, successes = c.ActiveHealthySuccesses, http_statuses = Statuses(c.ActiveHealthyStatuses) },
                unhealthy = new { interval = c.ActiveIntervalSeconds, http_failures = c.ActiveUnhealthyFailures, http_statuses = Statuses(c.ActiveUnhealthyStatuses) }
            }
        };
        if (c.PassiveEnabled)
        {
            checks["passive"] = new
            {
                type = "http",
                healthy = new { http_statuses = Statuses(c.PassiveHealthyStatuses) },
                unhealthy = new { http_statuses = Statuses(c.PassiveUnhealthyStatuses), timeouts = c.PassiveUnhealthyTimeouts }
            };
        }
        return checks;
    }

    // ---- Shared ----

    /// <param name="routeId">The route to change.</param>
    /// <param name="plugin">The plugin this feature maps to.</param>
    /// <param name="config">The plugin configuration, or null when the feature is off.</param>
    /// <param name="owned">Whether this feature was already in effect, i.e. the plugin on the route is ours to replace or remove.</param>
    private async Task SyncRoutePluginAsync(string routeId, string plugin, object? config, bool owned)
    {
        if (config == null)
        {
            if (owned) await _apisix.RemoveRoutePluginAsync(routeId, plugin);
            return;
        }

        if (!owned && await _apisix.GetRoutePluginAsync(routeId, plugin) != null)
            throw new GatewayConflictException($"Route '{routeId}' already has the '{plugin}' plugin configured outside this feature.");

        await _apisix.SetRoutePluginAsync(routeId, plugin, config);
    }

    private static string HeaderVariable(string header) => "$http_" + header.Trim().ToLowerInvariant().Replace('-', '_');

    private static string[] Split(string? list) =>
        (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static int[] Statuses(string list)
    {
        var parts = Split(list);
        var statuses = parts.Select(p => int.TryParse(p, out var s) ? s : 0).Distinct().ToArray();
        if (statuses.Length == 0 || statuses.Any(s => s is < 200 or > 599))
            throw new GatewayValidationException($"'{list}' is not a comma-separated list of HTTP status codes.");
        return statuses;
    }
}
