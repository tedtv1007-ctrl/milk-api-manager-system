using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MilkApiManager.Migrations;

/// <inheritdoc />
public partial class AddGatewayFeatureTables : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_WhitelistEntries_RouteId",
            table: "WhitelistEntries");

        migrationBuilder.CreateTable(
            name: "ApiLifecycleEntries",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                ApiIdentifier = table.Column<string>(type: "text", nullable: false),
                Version = table.Column<string>(type: "text", nullable: false),
                Status = table.Column<string>(type: "text", nullable: false),
                PublishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                DeprecatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                SunsetAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                RetiredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                DeprecationNotice = table.Column<string>(type: "text", nullable: true),
                SuccessorUrl = table.Column<string>(type: "text", nullable: true),
                OwnerTeam = table.Column<string>(type: "text", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ApiLifecycleEntries", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "CachePolicies",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                RouteId = table.Column<string>(type: "text", nullable: false),
                CacheTtlSeconds = table.Column<int>(type: "integer", nullable: false),
                CacheHttpMethods = table.Column<string>(type: "text", nullable: false),
                CacheHttpStatuses = table.Column<string>(type: "text", nullable: false),
                CacheStrategy = table.Column<string>(type: "text", nullable: false),
                CacheKey = table.Column<string>(type: "text", nullable: true),
                VaryHeaders = table.Column<string>(type: "text", nullable: true),
                IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CachePolicies", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "CanaryReleases",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                RouteId = table.Column<string>(type: "text", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false),
                StableUpstreamId = table.Column<string>(type: "text", nullable: false),
                CanaryUpstreamId = table.Column<string>(type: "text", nullable: false),
                StableWeight = table.Column<int>(type: "integer", nullable: false),
                CanaryWeight = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<string>(type: "text", nullable: false),
                MatchRulesJson = table.Column<string>(type: "jsonb", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CanaryReleases", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "CircuitBreakerConfigs",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                RouteId = table.Column<string>(type: "text", nullable: false),
                BreakResponseCode = table.Column<int>(type: "integer", nullable: false),
                BreakResponseBody = table.Column<string>(type: "text", nullable: true),
                MaxBreakerSec = table.Column<int>(type: "integer", nullable: false),
                UnhealthyHttpStatuses = table.Column<string>(type: "text", nullable: false),
                UnhealthyFailures = table.Column<int>(type: "integer", nullable: false),
                HealthyHttpStatuses = table.Column<string>(type: "text", nullable: false),
                HealthySuccesses = table.Column<int>(type: "integer", nullable: false),
                IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CircuitBreakerConfigs", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "HealthCheckConfigs",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                UpstreamId = table.Column<string>(type: "text", nullable: false),
                ActiveEnabled = table.Column<bool>(type: "boolean", nullable: false),
                ActiveHttpPath = table.Column<string>(type: "text", nullable: false),
                ActiveIntervalSeconds = table.Column<int>(type: "integer", nullable: false),
                ActiveHealthySuccesses = table.Column<int>(type: "integer", nullable: false),
                ActiveUnhealthyFailures = table.Column<int>(type: "integer", nullable: false),
                ActiveHealthyStatuses = table.Column<string>(type: "text", nullable: false),
                ActiveUnhealthyStatuses = table.Column<string>(type: "text", nullable: false),
                ActiveTimeoutSeconds = table.Column<int>(type: "integer", nullable: false),
                PassiveEnabled = table.Column<bool>(type: "boolean", nullable: false),
                PassiveHealthyStatuses = table.Column<string>(type: "text", nullable: false),
                PassiveUnhealthyStatuses = table.Column<string>(type: "text", nullable: false),
                PassiveUnhealthyTimeouts = table.Column<int>(type: "integer", nullable: false),
                IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_HealthCheckConfigs", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "RequestTransformRules",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                RouteId = table.Column<string>(type: "text", nullable: false),
                Phase = table.Column<string>(type: "text", nullable: false),
                OperationType = table.Column<string>(type: "text", nullable: false),
                Key = table.Column<string>(type: "text", nullable: false),
                Value = table.Column<string>(type: "text", nullable: true),
                Priority = table.Column<int>(type: "integer", nullable: false),
                IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RequestTransformRules", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_WhitelistEntries_RouteId_ExpiresAt",
            table: "WhitelistEntries",
            columns: new[] { "RouteId", "ExpiresAt" });

        migrationBuilder.CreateIndex(
            name: "IX_MockRules_RouteId",
            table: "MockRules",
            column: "RouteId");

        migrationBuilder.CreateIndex(
            name: "IX_AuditLogs_DetailsJson_GIN",
            table: "AuditLogs",
            column: "DetailsJson")
            .Annotation("Npgsql:IndexMethod", "GIN");

        migrationBuilder.CreateIndex(
            name: "IX_AuditLogs_User",
            table: "AuditLogs",
            column: "User");

        migrationBuilder.CreateIndex(
            name: "IX_ApiKeys_KeyHash_Active",
            table: "ApiKeys",
            column: "KeyHash",
            filter: "\"IsActive\" = true");

        migrationBuilder.CreateIndex(
            name: "IX_ApiLifecycleEntries_ApiIdentifier_Version",
            table: "ApiLifecycleEntries",
            columns: new[] { "ApiIdentifier", "Version" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_CachePolicies_RouteId",
            table: "CachePolicies",
            column: "RouteId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_CanaryReleases_RouteId",
            table: "CanaryReleases",
            column: "RouteId");

        migrationBuilder.CreateIndex(
            name: "IX_CircuitBreakerConfigs_RouteId",
            table: "CircuitBreakerConfigs",
            column: "RouteId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_HealthCheckConfigs_UpstreamId",
            table: "HealthCheckConfigs",
            column: "UpstreamId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RequestTransformRules_RouteId_Phase_Priority",
            table: "RequestTransformRules",
            columns: new[] { "RouteId", "Phase", "Priority" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ApiLifecycleEntries");

        migrationBuilder.DropTable(
            name: "CachePolicies");

        migrationBuilder.DropTable(
            name: "CanaryReleases");

        migrationBuilder.DropTable(
            name: "CircuitBreakerConfigs");

        migrationBuilder.DropTable(
            name: "HealthCheckConfigs");

        migrationBuilder.DropTable(
            name: "RequestTransformRules");

        migrationBuilder.DropIndex(
            name: "IX_WhitelistEntries_RouteId_ExpiresAt",
            table: "WhitelistEntries");

        migrationBuilder.DropIndex(
            name: "IX_MockRules_RouteId",
            table: "MockRules");

        migrationBuilder.DropIndex(
            name: "IX_AuditLogs_DetailsJson_GIN",
            table: "AuditLogs");

        migrationBuilder.DropIndex(
            name: "IX_AuditLogs_User",
            table: "AuditLogs");

        migrationBuilder.DropIndex(
            name: "IX_ApiKeys_KeyHash_Active",
            table: "ApiKeys");

        migrationBuilder.CreateIndex(
            name: "IX_WhitelistEntries_RouteId",
            table: "WhitelistEntries",
            column: "RouteId");
    }
}
