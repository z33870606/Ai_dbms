# TableMint

TableMint 是通用的無程式碼資料平台，概念類似 Ragic 或 Airtable：使用者在網頁上自己建立資料表、欄位、資料表之間的連結與公式，像試算表一樣輸入與貼上資料。系統不為每張資料表執行 `CREATE TABLE`：欄位定義存在關聯表，資料內容存在 PostgreSQL `jsonb`，並在伺服器端依欄位規則嚴格驗證。採購、庫存、客戶、訂單只是範例，程式裡沒有寫死任何業務表。

技術：ASP.NET Core（.NET 10）、EF Core + Npgsql、PostgreSQL、Vue 3 + Vite + Bootstrap、Authgear（登入）。

## 功能

- **資料表與欄位**：文字、數字、日期、單選、連結、自動帶入、計算欄；欄位規則、改欄位類型、常用欄位。
- **試算表式編輯**：鍵盤操作、批次貼上預覽、多人同時修改的 409 衝突處理。
- **連結與子表格**：子表格在上層詳情裡用同一套格線編輯，上層可加總／計算筆數。
- **檢視與統計**：篩選、排序、全欄搜尋、共用檢視、分組統計、底部合計。
- **頁面與職務**：頁面由數字卡、長條圖、清單、明細組成，清單點一筆、明細跟著換；依職務決定誰看得到哪些頁面。
- **建立與匯入匯出**：應用範本、多檔 Excel／CSV 匯入建表、匯入到既有資料表、匯出 Excel。
- **關聯圖、表單版面、簽核與自動化、修改紀錄與回收區、成員與權限**（權限在伺服器端檢查）。

現況與下一步見 [ROADMAP.md](ROADMAP.md)，操作方式在 App 右上「使用說明」（在「管理」裡是「管理說明」）。AI 仍屬規劃。

## 文件

| 文件 | 用途 |
|---|---|
| README.md（本文件） | 專案介紹、功能、安裝及啟動 |
| [ARCHITECTURE.md](docs/ARCHITECTURE.md) | 系統架構、資料庫、API、核心流程 |
| [PRODUCT_REQUIREMENTS.md](docs/PRODUCT_REQUIREMENTS.md) | 產品方向、比賽案例與原則 |
| [ROADMAP.md](ROADMAP.md) | 現況、已知問題與下一步 |
| [AGENTS.md](AGENTS.md) | Codex、Claude 修改專案時的規則 |

過往開發與驗證紀錄見 Git commit 說明；私人草稿放 `local-notes/`（不納入 Git）。

## 啟動

需要 Docker Desktop。

```bash
docker compose up --build -d
```

- 工作台：<http://localhost:8080>
- Swagger UI：<http://localhost:8080/swagger>
- Health：<http://localhost:8080/health>

Compose 會啟動 PostgreSQL、等它健康、啟動 API 並自動套用 migration。資料存在 `tablemint-postgres` volume，一般 `docker compose down` 不會刪除資料。

> Compose 使用 Authgear 登入，Authgear 只允許 8080 來源。不要加 `down -v`，以免刪掉資料。Docker Desktop 偶爾會自己關閉，重新開啟後用 `docker compose up -d` 叫回來。

## 設定

設定在 `TableMint.WebApi/appsettings*.json`，可用環境變數覆寫（`:` 換成 `__`）。

| 設定 | 用途 |
|---|---|
| `ConnectionStrings:DefaultConnection` | PostgreSQL 連線字串 |
| `Authgear:Enabled` | `false` 時關閉登入（本機展示） |
| `Authgear:*` | Authgear endpoint 與 client。實際網址須同時符合 Redirect URI 和瀏覽器允許來源，例如 Redirect URI 為 `http://localhost:8080/`，來源為 `http://localhost:8080`。換連接埠須重新核對兩項。 |
| `Database:ApplyMigrationsOnStartup` | 啟動時套用 migration |
| `SeedData:Enabled` | 關閉登入時，啟動建立範例資料表 |

啟用登入時，使用者第一次登入會建立個人工作區並成為 admin；API 請求以 `X-Workspace-Id` 指定工作區。

## 連接埠

| 用途 | 網址 | 資料庫 | 啟動方式 |
|---|---|---|---|
| 使用（Authgear 登入） | <http://localhost:8080> | Compose volume `tablemint-postgres` | `docker compose up --build -d` |
| 瀏覽器驗證（免登入、範例資料） | <http://localhost:5090> | Compose volume `tablemint-verify-postgres` | `docker compose -f compose.verify.yaml up --build -d` |

5090 只供開發時在瀏覽器確認畫面：沒帶身分就是「本機管理者」；在上方「成員」區產生邀請後，用 Cookie 或 API 標頭 `X-Test-User=<使用者 Id>` 扮成那位成員，再以 `POST /api/invitations/accept`（body：`{"token": "..."}`）加入（免登入時前端不會自動接受邀請連結）。可以和正式環境一樣建立、切換、刪除工作區；驗收時建立自己的測試工作區，做完刪除並永久刪除。不要對 8080 執行會寫資料的操作。

本機環境備註：這台 Windows 的「智慧型應用程式控制」會封鎖剛建好的 DLL（0x800711C7），所以後端在 Docker 裡建置與執行；Node 在 `%LOCALAPPDATA%\TableMintTools\node-v22.20.0-win-x64`。

## 測試

```bash
cd tablemint-web && npm test                              # 前端邏輯（node:test），約 1 秒
docker compose -f compose.verify.yaml run --rm tests      # 後端單元、資料庫與 API 測試，約 2 分鐘
```

- 後端測試連到 compose 裡獨立的 `tests-postgres`（資料放記憶體，資料庫名稱必須是 `tablemint_test`，連到別的資料庫會在連線前被拒絕），不碰 8080 與 5090 的資料。每個測試用新的工作區 Id，可以重複執行。
- 清掉測試資料庫：`docker compose -f compose.verify.yaml rm -sf tests-postgres`。
- 只跑一部分：`docker compose -f compose.verify.yaml run --rm tests dotnet test TableMint.slnx --artifacts-path /tmp/art --filter "FullyQualifiedName~PageRoleTests"`。
- 測試專案：`TableMint.Application.Tests`（純邏輯）、`TableMint.Infrastructure.Tests`（PostgreSQL：交易、權限、頁面與職務、範本、工作區刪除）、`TableMint.WebApi.Tests`（HTTP 授權與錯誤格式，記憶體替身）；前端測試是 `tablemint-web/src/*.test.js`。

## 專案結構

```text
TableMint.Domain/          領域模型與不變條件（Table、FieldDefinition、Record）
TableMint.Application/     使用案例、驗證、公式、交易介面
TableMint.Infrastructure/  EF Core、PostgreSQL jsonb、migrations、交易實作
TableMint.WebApi/          HTTP API、授權、錯誤格式、靜態工作台
TableMint.*.Tests/         後端測試（見「測試」）
tablemint-web/             Vue 工作台（src/）
compose.yaml               8080 使用環境
compose.verify.yaml        5090 驗證環境與後端測試（tests 服務）
```
