# .NET 11 升級工作報告

**日期：** 2026-11-29
**專案：** Milk API Manager System

## 摘要

將全部 11 個專案（backend 6 個、demo 4 個及共用程式庫）由 `net8.0` 升級至最新正式版 **.NET 11**（SDK 11.0.100 / Runtime 11.0.0），同步更新 NuGet 相依套件、Dockerfile、CI 與文件。依官方遷移技能逐步檢查 .NET 8→9→10→11 的破壞性變更。

## 採用技能

透過 `find-skills`（`npx skills find dotnet upgrade`）搜尋後，選用 Microsoft 官方 [dotnet/skills](https://github.com/dotnet/skills) 的遷移技能，已安裝至 `.agents/skills/` 並記錄於 `skills-lock.json`：

- `migrate-dotnet8-to-dotnet9`
- `migrate-dotnet9-to-dotnet10`
- `migrate-dotnet10-to-dotnet11`

## 完成項目

1. 所有 `.csproj` 的 `TargetFramework` 改為 `net11.0`；新增 `global.json` 固定 SDK `11.0.100`（`rollForward: latestFeature`）。
2. 升級 Microsoft 套件至 11.0.x（ASP.NET Core、EF Core、Extensions、Blazor WebAssembly），`Microsoft.Extensions.Http.Resilience` 11.0.1。
3. 升級第三方相依：Npgsql / Npgsql EF provider 11.0.0、Swashbuckle 11.0.1、Asp.Versioning 10.2.1、OpenTelemetry 1.21.0（EF instrumentation 1.21.0-beta.2）、AspNetCore.HealthChecks.NpgSql 9.0.0、System.IdentityModel.Tokens.Jwt 8.23.0、測試工具（Test SDK 18.12.0、xunit.runner.visualstudio 3.1.5、coverlet 10.1.1、Moq 4.21.0、FluentAssertions 8.11.0）。
4. 依 NU1510 移除已由共享框架提供的套件參考：`System.Text.Json`、`Microsoft.Extensions.Configuration.Abstractions`、`DependencyInjection.Abstractions`、`Logging.Abstractions`、`Caching.Memory`（Web 專案）、`Microsoft.Extensions.Hosting`（Worker）。
5. Microsoft.OpenApi v2+ 命名空間變更：`Microsoft.OpenApi.Models.OpenApiInfo` → `Microsoft.OpenApi.OpenApiInfo`。
6. `MilkApiManager` 設定 `StaticWebAssetsEnabled=false`：API 無靜態資源；避免 SDK 11 在 Debug 建置時，引用它的 `MilkAdminBlazor` 產生 Hot Reload JS module endpoint 錯誤。
7. Dockerfile 改用 `mcr.microsoft.com/dotnet/{sdk,aspnet}:11.0-alpine`；`MilkDemo.Api` 改用映像內建 `app` 使用者（UID 1654 已被佔用，原 `adduser` 失敗）。
8. CI `actions/setup-dotnet` 改為 `11.0.x`；README、ARCHITECTURE、ONBOARDING、USER_GUIDE、Demo 文件與 UI 版本徽章更新為 .NET 11。

### 相容性決策

- `Novell.Directory.Ldap.NETStandard` 維持 3.6.0：4.x 改為純非同步 API，屬於與 .NET 版本無關的重寫，不在本次範圍。
- `MudBlazor` 維持 8.x、`xunit` 維持 2.x 主版本，避免無關的 UI/測試框架遷移。
- BackgroundService 在 .NET 11 遇未處理例外會停止 Host：已檢查所有 Worker 迴圈均有 try/catch，無需修改。
- Asp.Versioning 10 新增 AV0013/AV0016 分析器警告；加入 `.AddMvc()` 會改變控制器版本行為，暫不調整。

## 驗證結果

| 驗證項目 | 結果 |
|---|---|
| `dotnet build`（.NET 11 SDK，全部專案） | 成功，0 錯誤 |
| `dotnet test`（`sdk:11.0` 容器） | MilkApiManager.Tests 344/345、MilkWorker.Tests 5/5、MilkDemo.Tests 18/18 |
| 5 個 Dockerfile 建置 | 全部成功 |
| `docker-compose.test.yml` | PostgreSQL、Backend（EF migration 套用、`/health/ready` 200）、Admin UI（`/health` 200）皆 healthy；Swagger JSON 正常產生 |
| `dotnet list package --vulnerable --include-transitive` | 所有專案均無易受攻擊套件 |

## 既有問題（升級前即存在，未於本次修改）

- `EnterpriseAccessTests.ProductionApiChecksDelegatedTokenBeforeWritingAndAuditsSubject`：測試送出的 body 缺少 `ApisixRoute` 的 `required` 屬性 `name`，回傳 400。已於 `sdk:8.0` 容器以升級前 HEAD 重現相同失敗（344/345）。
- `docker-compose.test.yml` 的 `milk-worker` 只設定 `ASPNETCORE_ENVIRONMENT`，而 `Host.CreateApplicationBuilder` 讀取 `DOTNET_ENVIRONMENT`，因此觸發 Production guardrail 而退出；已以升級前 .NET 8 映像重現。
- 本機 Windows 應用程式控制原則會封鎖新建置的測試 DLL，故測試改在 Docker 容器內執行。
