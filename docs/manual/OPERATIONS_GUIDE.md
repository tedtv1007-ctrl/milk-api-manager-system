# Milk API Manager 維運手冊

| 用途 | 設定檔 | 管理入口 |
|---|---|---|
| 本機 Demo | `docker-compose.yml` | `http://localhost:5000`；API 在 `5001`。僅限隔離的開發環境。 |
| 正式部署 | `docker-compose.production.yml`（單獨使用） | 管理者透過受信任的 HTTPS 入口登入；主機僅發布 `127.0.0.1:8443`。 |

本機 Demo 在專案根目錄執行 `docker compose up -d` 即可，不必再啟動另一份後端或 UI。Demo 容器不會在 Docker 或主機重新啟動後自動啟動；需要時請再次執行 `docker compose up -d`。路由、黑名單、監控與稽核的操作見[功能操作手冊](USER_GUIDE.md)。以下均為正式設定。

## 部署前準備

準備既有的內網 APISIX、可使用 TLS 的 PostgreSQL、Prometheus 與 Logstash。Milk 不需要連線到 etcd，也不替這些外部服務設定防火牆。只允許必要的工作負載連線；讓容器信任企業 CA。部署前先備份資料庫並確認還原程序，因為此流程會執行遷移。

在部署程序中透過環境變數提供以下設定，密鑰由秘密管理系統注入。不要把真實密鑰放在 Git、工單、瀏覽器或命令範例。具有 Docker 管理權限的人員可能讀取容器環境變數，請限制 Docker 主機存取權。

| 變數 | 如何設定 |
|---|---|
| `MILK_DB_CONNECTION` | 正式資料庫連線字串。建議 `SSL Mode=VerifyFull`；使用與憑證相符的主機名稱及非 Demo 帳密。 |
| `APISIX_ADMIN_URL`、`APISIX_ADMIN_KEY`、`APISIX_PUBLIC_URL` | 內網 HTTPS 管理 API 基底（含 `/apisix/admin/`）、其管理金鑰、資料平面網址。兩個 URL 用途不同。 |
| `PROMETHEUS_URL`、`LOGSTASH_URL` | 可從容器連線的指標服務與稽核日誌接收端。 |
| `API_AUTH_KEY` | 自動化呼叫 Milk 管理 API 的金鑰，不是 APISIX 金鑰。管理 UI 不應取得任一把。 |
| `OIDC_AUTHORITY`、`OIDC_CLIENT_ID`、`OIDC_CLIENT_SECRET` | HTTPS issuer 及 confidential web client 的註冊資料。回呼使用實際管理 origin 加 `/signin-oidc`，包含非預設連接埠。 |
| `OIDC_API_AUDIENCE`、`OIDC_API_SCOPE`、`OIDC_TOKEN_SCOPE` | 分別是 API audience、UI 向 IdP 請求的委派 scope、API 在 access token 中應看到的 scope 值。`OIDC_SCOPE_CLAIM` 預設 `scope`；依 IdP 可改為 `scp`。 |
| `OIDC_GROUP_CLAIM`、`OIDC_VIEWER_GROUP`、`OIDC_OPERATOR_GROUP`、`OIDC_ADMIN_GROUP` | 要求 ID token 和 JWT access token 都包含 `sub` 及群組 claim。三個群組值須相異，並與 IdP 回傳的值完全一致。 |
| `ADMIN_HOST`、`ADMIN_ORIGIN` | 對外管理 DNS 名稱（不含埠）、完整 HTTPS origin（可含埠，不含路徑或結尾斜線）。反向代理須保留 Host、支援 WebSocket，並信任 UI 的 HTTPS 憑證。 |
| `ADMIN_TLS_PFX`、`ADMIN_TLS_PASSWORD` | 主機上 PFX 檔案的路徑及密碼。檔案置於 repo 外，容器執行帳號須可讀。 |

## 預檢、啟動與狀態

在專案根目錄執行；需 Python 3 與 Docker Compose v2 以上：

```powershell
python scripts/check-production-compose.py
```

Windows 若使用 Python Launcher，請改執行 `py -3 scripts\check-production-compose.py`。

預檢會解析套用變數後的正式設定，但不顯示設定值、不連線 IdP 或資料庫、不啟動容器。結束碼非零請停止部署。若 Compose 無法解析，可用 `docker compose -f docker-compose.production.yml config --quiet` 找到缺少的變數；不要在含有正式密鑰的環境輸出完整 `config`。

預檢成功並確認備份後，在部署主機執行：

```powershell
docker compose -f docker-compose.production.yml up -d --build
docker compose -f docker-compose.production.yml ps -a
```

`migrate` 應以 0 結束；後端 `/health/ready` 通過後，Worker 與管理 UI 才啟動。UI 的 `/health` 是匿名探針，成功不代表 OIDC 已可用。`vault` 是後端與 Worker 共用的敏感資料卷，並非外部 HashiCorp Vault；限制存取並納入備份。不要用 `down -v` 排障。

## 預備環境驗收

使用專用測試路由和不同帳號，不要操作業務路由。測使用者權限時，只送其委派 Bearer token，不要同時送 `X-API-KEY`。

| 操作 | 預期結果 |
|---|---|
| 私密瀏覽視窗進入 `/routes-management` | 導向企業 IdP。無管理群組的帳號不能進入後台。 |
| Viewer 讀取測試路由，再對同一路由送 `PUT /api/Route/{id}` | 可讀；修改回傳 `403`，再次讀取確認內容未變。直接呼叫 API 須從可達後端的授權網路進行。 |
| Admin 修改同一路由，再開啟 Audit Logs | 可找到 `Update`、路由 ID、時間，以及能和 IdP 比對的操作者 `sub`。驗收後恢復測試路由。 |
| 從非管理網路檢查網路邊界 | 不應直接連到 Milk 後端、APISIX Admin、etcd 或資料庫；既有服務必須另外驗證，不能只看 Compose。 |

## 故障判讀

- **無法完成登入或回呼**：比對 IdP 登記的回呼、瀏覽器 origin、代理的 Host、TLS 信任及 WebSocket 設定。不要改成 Development 排障。
- **API 回傳 401**：確認 access token 未過期、issuer、audience、scope 和群組均符合設定。不要把 token 貼到第三方解碼網站。工作階段到期先重新載入頁面登入。
- **API 回傳 403**：已識別使用者但角色不足，依最小權限原則檢查群組，不要以機器管理金鑰代替使用者。
- **遷移失敗或 backend 未就緒**：在受控終端查看 `docker compose -f docker-compose.production.yml logs migrate milk-backend`，核對資料庫 DNS、TLS 與遷移權限。分享日誌前先移除敏感資料；不要跳過遷移或清除資料卷。
- **需要停止或回退**：使用同一份正式設定執行 `docker compose -f docker-compose.production.yml stop`。更換成舊版程式前先確認其相容於目前 schema；不相容時，依已演練的資料庫還原程序處理，不要假定停止服務會回滾資料。
