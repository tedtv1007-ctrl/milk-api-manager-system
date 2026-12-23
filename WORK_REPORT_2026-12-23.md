# 專案健檢與問題修正工作報告

**日期：** 2026-12-23
**專案：** Milk API Manager System

## 摘要

針對專案程式碼、Docker Compose 設定、Solution 檔案及 .NET 11 升級後的文件進行檢查，修正整合測試缺漏欄位、`milk-worker` 環境變數誤設、根目錄方案檔不完整與文件版本殘留等問題。

## 修正項目

1. **修正整合測試 `EnterpriseAccessTests` 失敗**
   - 檔案：`backend/MilkApiManager.Tests/Integration/EnterpriseAccessTests.cs`
   - 問題：`ProductionApiChecksDelegatedTokenBeforeWritingAndAuditsSubject` 呼叫 `PUT /api/Route/fixture` 時送出的 JSON body 為 `{ id = "fixture", uri = "/fixture" }`，缺少 `ApisixDto.Route` 的 `required` 屬性 `Name`，導致回傳 `400 Bad Request`（`WORK_REPORT_2026-11-29.md` 紀錄之既有失敗）。
   - 修正：補上 `name = "fixture"`。

2. **修正 `milk-worker` 缺少 `DOTNET_ENVIRONMENT`**
   - 檔案：`docker-compose.test.yml`、`docker-compose.yml`
   - 問題：`milk-worker` 僅設定 `ASPNETCORE_ENVIRONMENT=Development`，但 `MilkWorker/Program.cs` 使用 `Host.CreateApplicationBuilder(args)`（讀取 `DOTNET_ENVIRONMENT`）。未設定時預設為 `Production`，觸發 `ProductionStartupGuardrails.ValidateForWorker` 而退出。
   - 修正：於兩份 Compose 檔的 `milk-worker` 環境變數中補上 `DOTNET_ENVIRONMENT=Development`。

3. **補齊根目錄 Solution 檔專案參考**
   - 檔案：`milk-api-manager-system.sln`
   - 問題：原僅包含 `MilkApiManager`、`MilkAdminBlazor`、`MilkApiManager.Tests` 3 個專案，缺少 `MilkShared`、`MilkWorker`、`MilkWorker.Tests`。
   - 修正：比照 `backend/MilkApiManager.sln` 的專案 GUID，將缺失的 3 個專案補入 `backend` 方案資料夾並設定 `Debug` / `Release` 組態映射。

4. **更新 .NET 11 升級後殘留文件**
   - `README.md`：頂部平台徽章由 `.NET 8` 更新為 `.NET 11`。
   - `skills/insecure-defaults/SKILL.md`：說明文字由 `.NET 8 backend` 更新為 `.NET 11 backend`。
   - 未異動項目：`WORK_REPORT.md`、`WORK_REPORT_2026-10-24.md`、`WORK_REPORT_2026-11-29.md`、`demo/docs/WORK_REPORT.md` 屬於歷史紀錄，維持原狀。

## 變更清單

| 檔案 | 變更摘要 |
| --- | --- |
| `backend/MilkApiManager.Tests/Integration/EnterpriseAccessTests.cs` | 測試 payload 補上 `name = "fixture"` |
| `docker-compose.test.yml` | `milk-worker` 新增 `DOTNET_ENVIRONMENT=Development` |
| `docker-compose.yml` | `milk-worker` 新增 `DOTNET_ENVIRONMENT=Development` |
| `milk-api-manager-system.sln` | 補齊 `MilkShared`、`MilkWorker`、`MilkWorker.Tests`（+21 行） |
| `README.md` | 頂部徽章 `.NET 8` → `.NET 11` |
| `skills/insecure-defaults/SKILL.md` | `.NET 8 backend` → `.NET 11 backend` |

## 驗證結果

- **靜態檢查 / `git diff`**：已核對全部 6 個檔案修改內容（共 +26 / -3 行），無非預期變動。
- **自動化測試限制**：目前執行環境沙盒無法存取 `dotnet` 遙測登錄檔與 Windows Store `python.exe` 別名，因此未於本環境重跑 `dotnet test` 與 `scripts/test-production-compose.py`。建議於本機終端或 CI（GitHub Actions）執行以下驗證：
  ```bash
  dotnet test backend/
  python scripts/test-production-compose.py
  docker compose -f docker-compose.test.yml up -d --build
  ```

## 後續保留項目（既有技術債，本次未修改）

- `Novell.Directory.Ldap.NETStandard` 維持 `3.6.0`（4.x 改為純非同步 API，需重寫相關呼叫）。
- `Asp.Versioning` 10 產生之 `AV0013` / `AV0016` 分析器警告（加入 `.AddMvc()` 可能改變控制器版本行為）。
