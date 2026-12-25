using System.Text.Json;
using MilkApiManager.Models;
using MilkApiManager.Services;
using Moq;
using Xunit;

namespace MilkApiManager.Tests.Services;

/// <summary>Checks the plugin configuration each advanced feature sends to APISIX.</summary>
public class GatewayFeatureSyncTests
{
    private readonly Mock<IApisixClient> _apisix = new();
    private readonly GatewayFeatureSync _sync;
    private readonly Dictionary<string, JsonElement> _sent = new();

    public GatewayFeatureSyncTests()
    {
        _apisix.Setup(a => a.SetRoutePluginAsync("r1", It.IsAny<string>(), It.IsAny<object>()))
            .Callback<string, string, object>((_, plugin, config) => _sent[plugin] = JsonSerializer.SerializeToElement(config))
            .Returns(Task.CompletedTask);
        _apisix.Setup(a => a.UpstreamExistsAsync(It.IsAny<string>())).ReturnsAsync(true);
        _sync = new GatewayFeatureSync(_apisix.Object);
    }

    private void AssertSent(string plugin, string expectedJson) =>
        Assert.True(JsonElement.DeepEquals(JsonDocument.Parse(expectedJson).RootElement, _sent[plugin]), _sent[plugin].GetRawText());

    [Fact]
    public async Task CircuitBreaker_MapsToApiBreaker()
    {
        await _sync.SyncAsync(new CircuitBreakerConfig { RouteId = "r1", BreakResponseBody = "down" }, wasEnabled: false);

        AssertSent("api-breaker", """
            {"break_response_code":502,"break_response_body":"down","max_breaker_sec":300,
             "unhealthy":{"http_statuses":[500,503],"failures":3},"healthy":{"http_statuses":[200],"successes":3}}
            """);
    }

    [Fact]
    public async Task DisablingAFeature_RemovesItsPlugin()
    {
        await _sync.SyncAsync(new CircuitBreakerConfig { RouteId = "r1", IsEnabled = false }, wasEnabled: true);

        _apisix.Verify(a => a.RemoveRoutePluginAsync("r1", "api-breaker"), Times.Once);
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task EnablingAFeature_RefusesToOverwriteAPluginConfiguredElsewhere()
    {
        _apisix.Setup(a => a.GetRoutePluginAsync("r1", "api-breaker")).ReturnsAsync(JsonSerializer.SerializeToElement(new { }));

        await Assert.ThrowsAsync<GatewayConflictException>(() =>
            _sync.SyncAsync(new CircuitBreakerConfig { RouteId = "r1" }, wasEnabled: false));

        Assert.Empty(_sent);
    }

    [Fact]
    public async Task DeletingADisabledFeature_LeavesAForeignPluginAlone()
    {
        await _sync.RemoveAsync(new CircuitBreakerConfig { RouteId = "r1", IsEnabled = false });

        _apisix.Verify(a => a.RemoveRoutePluginAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task CachePolicy_Memory_MapsToProxyCache()
    {
        await _sync.SyncAsync(new CachePolicy
        {
            RouteId = "r1", CacheHttpMethods = "GET, HEAD", CacheHttpStatuses = "200,301",
            CacheKey = "$host$request_uri", VaryHeaders = "Accept-Language"
        }, wasEnabled: false);

        AssertSent("proxy-cache", """
            {"cache_strategy":"memory","cache_zone":"memory_cache","cache_ttl":300,"cache_method":["GET","HEAD"],
             "cache_http_status":[200,301],"cache_key":["$host","$request_uri","$http_accept_language"]}
            """);
    }

    [Fact]
    public async Task CachePolicy_InvalidStatusList_IsAValidationError()
    {
        await Assert.ThrowsAsync<GatewayValidationException>(() =>
            _sync.SyncAsync(new CachePolicy { RouteId = "r1", CacheHttpStatuses = "ok" }, wasEnabled: false));
    }

    [Fact]
    public async Task Transforms_AggregateEnabledRulesPerPhase()
    {
        var rules = new[]
        {
            Rule("request", "add_header", "X-A", "1"),
            Rule("request", "rename_header", "X-Old", "X-New"),
            Rule("request", "rewrite_uri", "^/v1/(.*)", "/v2/$1"),
            Rule("request", "rewrite_host", "host", "internal.local"),
            Rule("response", "add_header", "X-B", "2"),
            Rule("response", "remove_header", "Server", null),
            Rule("request", "add_header", "X-Off", "0", enabled: false),
        };

        await _sync.SyncTransformsAsync("r1", before: Array.Empty<RequestTransformRule>(), after: rules);

        AssertSent("proxy-rewrite", """
            {"regex_uri":["^/v1/(.*)","/v2/$1"],"host":"internal.local",
             "headers":{"add":{"X-A":"1"},"set":{"X-New":"$http_x_old"},"remove":["X-Old"]}}
            """);
        AssertSent("response-rewrite", """{"headers":{"add":["X-B: 2"],"remove":["Server"]}}""");
    }

    [Fact]
    public async Task Transforms_RemovingTheLastRuleOfAPhase_RemovesOnlyThatPlugin()
    {
        var request = Rule("request", "add_header", "X-A", "1");
        var response = Rule("response", "remove_header", "Server", null);

        await _sync.SyncTransformsAsync("r1", before: new[] { request, response }, after: new[] { request });

        _apisix.Verify(a => a.RemoveRoutePluginAsync("r1", "response-rewrite"), Times.Once);
        _apisix.Verify(a => a.RemoveRoutePluginAsync("r1", "proxy-rewrite"), Times.Never);
    }

    [Theory]
    [InlineData("response", "rewrite_uri", "uri", "/x")]
    [InlineData("request", "add_header", "X-A", null)]
    public async Task Transforms_ImpossibleRule_IsAValidationError(string phase, string op, string key, string? value)
    {
        await Assert.ThrowsAsync<GatewayValidationException>(() => _sync.SyncTransformsAsync(
            "r1", Array.Empty<RequestTransformRule>(), new[] { Rule(phase, op, key, value) }));
    }

    [Fact]
    public async Task Canary_MapsToTrafficSplit()
    {
        await _sync.SyncAsync(Canary(), wasActive: false);

        AssertSent("traffic-split", """
            {"rules":[{"weighted_upstreams":[{"upstream_id":"c1","weight":10},{"upstream_id":"s1","weight":90}]}]}
            """);
    }

    /// <summary>APISIX accepts a split to an unknown upstream and then fails every request on the route.</summary>
    [Theory]
    [InlineData("s1", false)]
    [InlineData("c1", true)]
    public async Task Canary_UnknownUpstream_IsAValidationErrorAndSendsNothing(string missing, bool wasActive)
    {
        _apisix.Setup(a => a.UpstreamExistsAsync(missing)).ReturnsAsync(false);

        var ex = await Assert.ThrowsAsync<GatewayValidationException>(() => _sync.SyncAsync(Canary(), wasActive));

        Assert.Contains($"'{missing}'", ex.Message);
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task Canary_MatchExpression_IsWrappedAsVars()
    {
        var release = Canary();
        release.MatchRulesJson = """[["http_x_beta","==","1"]]""";

        await _sync.SyncAsync(release, wasActive: false);

        Assert.Equal("""[{"vars":[["http_x_beta","==","1"]]}]""",
            _sent["traffic-split"].GetProperty("rules")[0].GetProperty("match").GetRawText());
    }

    [Fact]
    public async Task Canary_Finish_PointsTheRouteAtTheWinnerBeforeDroppingTheSplit()
    {
        var order = new List<string>();
        _apisix.Setup(a => a.SetRouteUpstreamAsync("r1", "c1")).Callback(() => order.Add("upstream")).Returns(Task.CompletedTask);
        _apisix.Setup(a => a.RemoveRoutePluginAsync("r1", "traffic-split")).Callback(() => order.Add("remove")).Returns(Task.CompletedTask);

        await _sync.FinishCanaryAsync(Canary(), "c1");

        Assert.Equal(new[] { "upstream", "remove" }, order);
    }

    [Fact]
    public async Task HealthCheck_MapsToUpstreamChecks()
    {
        JsonElement sent = default;
        _apisix.Setup(a => a.SetUpstreamChecksAsync("u1", It.IsAny<object?>()))
            .Callback<string, object?>((_, c) => sent = JsonSerializer.SerializeToElement(c)).Returns(Task.CompletedTask);

        await _sync.SyncAsync(new HealthCheckConfig { UpstreamId = "u1", PassiveEnabled = true }, wasEnabled: false);

        Assert.True(JsonElement.DeepEquals(JsonDocument.Parse("""
            {"active":{"type":"http","http_path":"/health","timeout":5,
               "healthy":{"interval":10,"successes":2,"http_statuses":[200]},
               "unhealthy":{"interval":10,"http_failures":3,"http_statuses":[429,500,503]}},
             "passive":{"type":"http","healthy":{"http_statuses":[200,201,202,301,302]},
               "unhealthy":{"http_statuses":[429,500,503],"timeouts":3}}}
            """).RootElement, sent), sent.GetRawText());
    }

    [Fact]
    public async Task HealthCheck_PassiveWithoutActive_IsAValidationError()
    {
        await Assert.ThrowsAsync<GatewayValidationException>(() => _sync.SyncAsync(
            new HealthCheckConfig { UpstreamId = "u1", ActiveEnabled = false, PassiveEnabled = true }, wasEnabled: false));
    }

    private static CanaryRelease Canary() => new() { RouteId = "r1", Name = "n", StableUpstreamId = "s1", CanaryUpstreamId = "c1" };

    private static RequestTransformRule Rule(string phase, string op, string key, string? value, bool enabled = true) =>
        new() { RouteId = "r1", Phase = phase, OperationType = op, Key = key, Value = value, IsEnabled = enabled };
}
