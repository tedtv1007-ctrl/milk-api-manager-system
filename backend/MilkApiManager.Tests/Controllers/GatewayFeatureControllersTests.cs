using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MilkApiManager.Controllers;
using MilkApiManager.Data;
using MilkApiManager.Models;
using MilkApiManager.Services;
using Moq;
using Xunit;

namespace MilkApiManager.Tests.Controllers;

/// <summary>The feature controllers must change the gateway, and must not record what the gateway refused.</summary>
public class GatewayFeatureControllersTests
{
    private readonly Mock<IApisixClient> _apisix = new();
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly GatewayFeatureSync _sync;

    public GatewayFeatureControllersTests()
    {
        _apisix.Setup(a => a.UpstreamExistsAsync(It.IsAny<string>())).ReturnsAsync(true);
        _sync = new GatewayFeatureSync(_apisix.Object);
    }

    private T WithUser<T>(T controller) where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        return controller;
    }

    private CircuitBreakerController Breaker() => WithUser(new CircuitBreakerController(_db, _sync, NullLogger<CircuitBreakerController>.Instance, Mock.Of<IAuditLogService>()));
    private CachePolicyController Cache() => WithUser(new CachePolicyController(_db, _sync, NullLogger<CachePolicyController>.Instance, Mock.Of<IAuditLogService>()));
    private TransformController Transform() => WithUser(new TransformController(_db, _sync, NullLogger<TransformController>.Instance, Mock.Of<IAuditLogService>()));
    private HealthCheckController Health() => WithUser(new HealthCheckController(_db, _sync, NullLogger<HealthCheckController>.Instance, Mock.Of<IAuditLogService>()));
    private CanaryReleaseController Canary() => WithUser(new CanaryReleaseController(_db, _sync, NullLogger<CanaryReleaseController>.Instance, Mock.Of<IAuditLogService>()));

    private void VerifySet(string plugin, Times times) => _apisix.Verify(a => a.SetRoutePluginAsync("r1", plugin, It.IsAny<object>()), times);
    private void VerifyRemoved(string plugin) => _apisix.Verify(a => a.RemoveRoutePluginAsync("r1", plugin), Times.Once);

    [Fact]
    public async Task CircuitBreaker_CreateUpdateDelete_ReachTheGateway()
    {
        await Breaker().Create(new CircuitBreakerConfig { RouteId = "r1" }, default);
        await Breaker().Update("r1", new CircuitBreakerConfig { RouteId = "r1", UnhealthyFailures = 9 }, default);
        await Breaker().Delete("r1", default);

        VerifySet("api-breaker", Times.Exactly(2));
        VerifyRemoved("api-breaker");
    }

    [Fact]
    public async Task CachePolicy_CreateUpdateDelete_ReachTheGateway()
    {
        await Cache().Create(new CachePolicy { RouteId = "r1" }, default);
        await Cache().Update("r1", new CachePolicy { RouteId = "r1", CacheTtlSeconds = 9 }, default);
        await Cache().Delete("r1", default);

        VerifySet("proxy-cache", Times.Exactly(2));
        VerifyRemoved("proxy-cache");
    }

    [Fact]
    public async Task HealthCheck_CreateUpdateDelete_ReachTheGateway()
    {
        await Health().Create(new HealthCheckConfig { UpstreamId = "u1" }, default);
        await Health().Update("u1", new HealthCheckConfig { UpstreamId = "u1", ActiveIntervalSeconds = 9 }, default);
        await Health().Delete("u1", default);

        _apisix.Verify(a => a.SetUpstreamChecksAsync("u1", It.IsNotNull<object>()), Times.Exactly(2));
        _apisix.Verify(a => a.SetUpstreamChecksAsync("u1", null), Times.Once);
    }

    [Fact]
    public async Task Transform_CreateUpdateDelete_ReachTheGateway()
    {
        var rule = new RequestTransformRule { RouteId = "r1", Phase = "request", OperationType = "add_header", Key = "X-A", Value = "1" };
        await Transform().Create(rule, default);
        await Transform().Update(rule.Id, new RequestTransformRule { RouteId = "r1", Phase = "request", OperationType = "add_header", Key = "X-A", Value = "2" }, default);
        await Transform().Delete(rule.Id, default);

        VerifySet("proxy-rewrite", Times.Exactly(2));
        VerifyRemoved("proxy-rewrite");
    }

    [Fact]
    public async Task Transform_SecondRule_IsSentTogetherWithTheFirst()
    {
        var sent = new List<string>();
        _apisix.Setup(a => a.SetRoutePluginAsync("r1", "proxy-rewrite", It.IsAny<object>()))
            .Callback<string, string, object>((_, _, c) => sent.Add(JsonSerializer.Serialize(c))).Returns(Task.CompletedTask);

        foreach (var key in new[] { "X-A", "X-B" })
            await Transform().Create(new RequestTransformRule { RouteId = "r1", Phase = "request", OperationType = "add_header", Key = key, Value = "1" }, default);

        Assert.Contains("X-A", sent[1]);
        Assert.Contains("X-B", sent[1]);
    }

    [Fact]
    public async Task Transform_Update_ValidatesPhaseAndOperation()
    {
        var rule = new RequestTransformRule { RouteId = "r1", Phase = "request", OperationType = "add_header", Key = "X-A", Value = "1" };
        await Transform().Create(rule, default);

        var result = await Transform().Update(rule.Id, new RequestTransformRule { RouteId = "r1", Phase = "nope", OperationType = "add_header", Key = "X-A", Value = "1" }, default);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    private CanaryRelease NewRelease() => new() { RouteId = "r1", Name = "n", StableUpstreamId = "s1", CanaryUpstreamId = "c1" };

    [Fact]
    public async Task Canary_CreateUpdateDelete_ReachTheGateway()
    {
        var release = NewRelease();
        await Canary().Create(release, default);
        await Canary().Update(release.Id, new CanaryRelease { RouteId = "r1", Name = "n", StableUpstreamId = "s1", CanaryUpstreamId = "c1", StableWeight = 50, CanaryWeight = 50 }, default);
        await Canary().Delete(release.Id, default);

        VerifySet("traffic-split", Times.Exactly(2));
        VerifyRemoved("traffic-split");
    }

    [Theory]
    [InlineData(true, "c1")]
    [InlineData(false, "s1")]
    public async Task Canary_PromoteAndRollback_SwitchTheRouteUpstream(bool promote, string upstream)
    {
        var release = NewRelease();
        await Canary().Create(release, default);

        _ = promote ? await Canary().Promote(release.Id, default) : await Canary().Rollback(release.Id, default);

        _apisix.Verify(a => a.SetRouteUpstreamAsync("r1", upstream), Times.Once);
        VerifyRemoved("traffic-split");
    }

    [Fact]
    public async Task Canary_Update_WeightsMustAddUpTo100()
    {
        var release = NewRelease();
        await Canary().Create(release, default);

        var result = await Canary().Update(release.Id, new CanaryRelease { RouteId = "r1", Name = "n", StableUpstreamId = "s1", CanaryUpstreamId = "c1", StableWeight = 50, CanaryWeight = 60 }, default);

        Assert.IsType<BadRequestObjectResult>(result);
        VerifySet("traffic-split", Times.Once());
    }

    [Fact]
    public async Task Canary_FinishedRelease_CannotTouchTheRouteAgain()
    {
        var release = NewRelease();
        await Canary().Create(release, default);
        await Canary().Rollback(release.Id, default);

        Assert.IsType<ConflictObjectResult>(await Canary().Promote(release.Id, default));
        Assert.IsType<ConflictObjectResult>(await Canary().Update(release.Id, NewRelease(), default));
        _apisix.Verify(a => a.SetRouteUpstreamAsync("r1", "c1"), Times.Never);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, 400)]
    [InlineData(HttpStatusCode.NotFound, 404)]
    [InlineData(HttpStatusCode.InternalServerError, 502)]
    [InlineData(null, 502)]
    public async Task GatewayRefusal_IsReported_AndNothingIsSaved(HttpStatusCode? gateway, int expected)
    {
        _apisix.Setup(a => a.SetRoutePluginAsync("r1", "api-breaker", It.IsAny<object>())).ThrowsAsync(new HttpRequestException("reason", null, gateway));

        var result = await Breaker().Create(new CircuitBreakerConfig { RouteId = "r1" }, default);

        Assert.Equal(expected, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);
        Assert.Empty(_db.CircuitBreakerConfigs.AsNoTracking());
    }

    [Fact]
    public async Task PluginConfiguredElsewhere_IsAConflict()
    {
        _apisix.Setup(a => a.GetRoutePluginAsync("r1", "proxy-cache")).ReturnsAsync(JsonSerializer.SerializeToElement(new { }));

        Assert.IsType<ConflictObjectResult>(await Cache().Create(new CachePolicy { RouteId = "r1" }, default));
        Assert.Empty(_db.CachePolicies.AsNoTracking());
    }

    [Fact]
    public async Task Whitelist_WithoutPersistence_AddsToTheListHeldByTheGateway()
    {
        _apisix.Setup(a => a.GetWhitelistForRouteAsync("r1")).ReturnsAsync(new List<string> { "1.1.1.1" });
        var controller = WithUser(new WhitelistController(_apisix.Object, NullLogger<WhitelistController>.Instance, _db, new ConfigurationBuilder().Build(), Mock.Of<IAuditLogService>()));

        await controller.AddWhitelistEntry("r1", new WhitelistUpdateRequest { IpCidr = "2.2.2.2" });

        _apisix.Verify(a => a.UpdateWhitelistForRouteAsync("r1", new List<string> { "1.1.1.1", "2.2.2.2" }), Times.Once);
    }

    [Fact]
    public async Task Whitelist_RejectsAnIPv4MaskTheGatewayWouldRefuse()
    {
        var controller = WithUser(new WhitelistController(_apisix.Object, NullLogger<WhitelistController>.Instance, _db, new ConfigurationBuilder().Build(), Mock.Of<IAuditLogService>()));

        Assert.IsType<BadRequestObjectResult>(await controller.AddWhitelistEntry("r1", new WhitelistUpdateRequest { IpCidr = "10.0.0.0/99" }));
    }
}
