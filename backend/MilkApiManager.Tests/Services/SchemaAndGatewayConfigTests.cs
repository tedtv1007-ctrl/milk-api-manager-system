using Microsoft.EntityFrameworkCore;
using MilkApiManager.Data;
using Xunit;

namespace MilkApiManager.Tests.Services;

public class SchemaAndGatewayConfigTests
{
    /// <summary>The InMemory provider hides missing migrations; this compares the model with the snapshot.</summary>
    [Fact]
    public void EveryModelChange_HasAMigration()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=unused", o => o.MigrationsAssembly("MilkApiManager")).Options;
        using var db = new AppDbContext(options);

        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Theory]
    [InlineData("traffic-blocker")]
    [InlineData("pii-masker")]
    [InlineData("ip-restriction")]
    [InlineData("mocking")]
    [InlineData("proxy-rewrite")]
    [InlineData("response-rewrite")]
    [InlineData("api-breaker")]
    [InlineData("proxy-cache")]
    [InlineData("traffic-split")]
    public void GatewayConfig_EnablesPluginsTheControlPlaneUses(string plugin)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "apisix_conf", "config.yaml"))) dir = dir.Parent;
        Assert.NotNull(dir);

        Assert.Contains($"- {plugin}", File.ReadAllLines(Path.Combine(dir!.FullName, "apisix_conf", "config.yaml")).Select(l => l.Trim()));
    }
}
