using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using MilkApiManager.Options;
using MilkApiManager.Services;
using Polly;
using Polly.CircuitBreaker;
using Polly.Timeout;
using Xunit;

namespace MilkApiManager.Tests.Services;

/// <summary>
/// Pins the exact Admin API calls. Request/response shapes were checked against APISIX 3.11.
/// </summary>
public class ApisixClientTests
{
    private const string RouteWithPlugin =
        """{"value":{"id":"r1","uri":"/x","upstream":{"nodes":[{"host":"h","port":80,"weight":1}]},"plugins":{"ip-restriction":{"whitelist":["1.1.1.1"]}}}}""";

    private sealed class FakeApisix : HttpMessageHandler
    {
        public List<(string Method, string Path, string Body)> Calls { get; } = new();
        public Dictionary<string, (HttpStatusCode Status, string Json)> Responses { get; } = new();
        public Exception? Failure { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Failure != null) throw Failure;
            var path = request.RequestUri!.AbsolutePath.Replace("/apisix/admin/", "");
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add((request.Method.Method, path, body));
            var (status, json) = Responses.TryGetValue($"{request.Method} {path}", out var r) ? r : (HttpStatusCode.OK, "{}");
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private readonly FakeApisix _apisix = new();
    private readonly ApisixClient _client;

    public ApisixClientTests()
    {
        _client = new ApisixClient(
            new HttpClient(_apisix),
            NullLogger<ApisixClient>.Instance,
            Microsoft.Extensions.Options.Options.Create(new ApisixOptions { AdminUrl = "http://apisix/apisix/admin/", AdminKey = "k" }));
    }

    private IEnumerable<(string Method, string Path, string Body)> Writes => _apisix.Calls.Where(c => c.Method != "GET");

    [Fact]
    public async Task UpdateBlacklist_BindsTrafficBlockerGlobally_WhenNoRuleHasIt()
    {
        _apisix.Responses["GET global_rules"] = (HttpStatusCode.OK, """{"total":0,"list":[]}""");

        await _client.UpdateBlacklistAsync(new List<string> { "9.9.9.9" });

        Assert.Contains(Writes, c => c.Path == "plugin_metadata/traffic-blocker" && c.Body.Contains("9.9.9.9"));
        var rule = Assert.Single(Writes, c => c.Path.StartsWith("global_rules/"));
        Assert.Equal("PUT", rule.Method);
        Assert.Contains("traffic-blocker", rule.Body);
    }

    [Fact]
    public async Task UpdateBlacklist_DoesNotRebind_WhenAGlobalRuleAlreadyHasIt()
    {
        _apisix.Responses["GET global_rules"] = (HttpStatusCode.OK,
            """{"list":[{"value":{"id":"ops","plugins":{"traffic-blocker":{}}}}]}""");

        await _client.UpdateBlacklistAsync(new List<string> { "9.9.9.9" });

        Assert.DoesNotContain(Writes, c => c.Path.StartsWith("global_rules/"));
    }

    [Fact]
    public async Task UpdateWhitelist_PatchesOnlyIpRestrictionOfThatRoute()
    {
        await _client.UpdateWhitelistForRouteAsync("r1", new List<string> { "1.2.3.4", "10.0.0.0/8" });

        var call = Assert.Single(Writes);
        Assert.Equal(("PATCH", "routes/r1/plugins/ip-restriction", """{"whitelist":["1.2.3.4","10.0.0.0/8"]}"""), call);
    }

    [Fact]
    public async Task UpdateWhitelist_Empty_RemovesTheRestriction()
    {
        _apisix.Responses["GET routes/r1"] = (HttpStatusCode.OK, RouteWithPlugin);

        await _client.UpdateWhitelistForRouteAsync("r1", new List<string>());

        Assert.Equal(("PATCH", "routes/r1", """{"plugins":{"ip-restriction":null}}"""), Assert.Single(Writes));
    }

    [Fact]
    public async Task UpdateWhitelist_Empty_KeepsAnIpRestrictionThatIsABlacklist()
    {
        _apisix.Responses["GET routes/r1"] = (HttpStatusCode.OK,
            """{"value":{"plugins":{"ip-restriction":{"blacklist":["6.6.6.6"]}}}}""");

        await _client.UpdateWhitelistForRouteAsync("r1", new List<string>());

        Assert.Empty(Writes);
    }

    [Fact]
    public async Task GetWhitelist_ReadsItFromTheRoute()
    {
        _apisix.Responses["GET routes/r1"] = (HttpStatusCode.OK, RouteWithPlugin);

        Assert.Equal(new[] { "1.1.1.1" }, await _client.GetWhitelistForRouteAsync("r1"));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, """{"value":{"plugins":{}}}""")]
    [InlineData(HttpStatusCode.NotFound, """{"message":"Key not found"}""")]
    public async Task RemoveRoutePlugin_IsANoOp_WhenThereIsNothingToRemove(HttpStatusCode status, string json)
    {
        // APISIX rejects a null for a plugin that is not there, so it must not be sent.
        _apisix.Responses["GET routes/r1"] = (status, json);

        await _client.RemoveRoutePluginAsync("r1", "api-breaker");

        Assert.Empty(Writes);
    }

    [Fact]
    public async Task SetRoutePlugin_SurfacesTheGatewayReason()
    {
        _apisix.Responses["PATCH routes/r1/plugins/api-breaker"] = (HttpStatusCode.BadRequest, """{"error_msg":"unknown plugin [api-breaker]"}""");

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => _client.SetRoutePluginAsync("r1", "api-breaker", new { }));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Contains("unknown plugin", ex.Message);
    }

    [Fact]
    public async Task SetRouteUpstream_ReplacesAnInlineUpstream()
    {
        _apisix.Responses["GET routes/r1"] = (HttpStatusCode.OK, RouteWithPlugin);

        await _client.SetRouteUpstreamAsync("r1", "u2");

        Assert.Equal(("PATCH", "routes/r1", """{"upstream_id":"u2","upstream":null}"""), Assert.Single(Writes));
    }

    [Fact]
    public async Task SetUpstreamChecks_PatchesOnlyChecks()
    {
        await _client.SetUpstreamChecksAsync("u1", new { active = new { type = "http" } });

        Assert.Equal(("PATCH", "upstreams/u1/checks", """{"active":{"type":"http"}}"""), Assert.Single(Writes));
    }

    [Fact]
    public async Task RemoveConsumerKey_KeepsTheRestOfTheConsumer()
    {
        // APISIX rejects create_time/update_time in a PUT.
        _apisix.Responses["GET consumers/bob"] = (HttpStatusCode.OK,
            """{"value":{"username":"bob","group_id":"g1","create_time":1,"update_time":2,"plugins":{"key-auth":{"key":"abc"},"limit-count":{"count":5}}}}""");

        Assert.Equal("abc", await _client.GetConsumerKeyAsync("bob"));
        await _client.RemoveConsumerKeyAsync("bob");

        Assert.Equal(("PUT", "consumers/bob", """{"username":"bob","group_id":"g1","plugins":{"limit-count":{"count":5}}}"""), Assert.Single(Writes));
    }

    [Fact]
    public async Task ConsumerKey_MissingConsumer_HasNoKeyAndNothingToRemove()
    {
        _apisix.Responses["GET consumers/bob"] = (HttpStatusCode.NotFound, """{"message":"Key not found"}""");

        Assert.Null(await _client.GetConsumerKeyAsync("bob"));
        await _client.RemoveConsumerKeyAsync("bob");

        Assert.Empty(Writes);
    }

    [Theory]
    [InlineData("""{"list":[],"total":0}""", new string[0])]
    [InlineData("""{"list":[{"key":"/apisix/plugin_metadata/http-logger","value":{"log_format":{}}},{"key":"/apisix/plugin_metadata/traffic-blocker","value":{"blacklist":["9.9.9.9"]}}]}""", new[] { "9.9.9.9" })]
    public async Task GetBlacklist_ReadsTheList_BecauseApisixCrashesOnMissingMetadata(string json, string[] expected)
    {
        _apisix.Responses["GET plugin_metadata/traffic-blocker"] = (HttpStatusCode.InternalServerError, "");
        _apisix.Responses["GET plugin_metadata"] = (HttpStatusCode.OK, json);

        Assert.Equal(expected, await _client.GetBlacklistAsync());
    }

    public static TheoryData<ExecutionRejectedException> ResilienceFailures => new() { new TimeoutRejectedException(), new BrokenCircuitException() };

    /// <summary>The resilience handler gives up with its own exceptions, which callers do not know about.</summary>
    [Theory]
    [MemberData(nameof(ResilienceFailures))]
    public async Task GatewayNotAnswering_IsReportedLikeAnyOtherGatewayFailure(ExecutionRejectedException failure)
    {
        _apisix.Failure = failure;

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => _client.SetRoutePluginAsync("r1", "cors", new { }));

        Assert.Same(failure, ex.InnerException);
        Assert.Null(ex.StatusCode);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, true)]
    [InlineData(HttpStatusCode.NotFound, false)]
    public async Task UpstreamExists_AsksTheGateway(HttpStatusCode status, bool expected)
    {
        _apisix.Responses["GET upstreams/u1"] = (status, "{}");

        Assert.Equal(expected, await _client.UpstreamExistsAsync("u1"));
    }

    [Fact]
    public async Task UpstreamExists_GatewayFailure_IsNotMistakenForAMissingUpstream()
    {
        _apisix.Responses["GET upstreams/u1"] = (HttpStatusCode.InternalServerError, "");

        await Assert.ThrowsAsync<HttpRequestException>(() => _client.UpstreamExistsAsync("u1"));
    }

    [Fact]
    public async Task GetBlacklist_GatewayFailure_IsNotMistakenForAnEmptyList()
    {
        _apisix.Responses["GET plugin_metadata"] = (HttpStatusCode.InternalServerError, "");

        await Assert.ThrowsAsync<HttpRequestException>(() => _client.GetBlacklistAsync());
    }
}
