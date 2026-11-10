# TableMint

TableMint 是通用的無程式碼資料平台，概念類似 Ragic 或 Airtable：使用者在網頁上自己建立資料表、欄位、資料表之間的連結與公式，像試算表一樣輸入與貼上資料。系統不為每張資料表執行 `CREATE TABLE`：欄位定義存在關聯表，資料內容存在 PostgreSQL `jsonb`，並在伺服器端依欄位規則嚴格驗證。採購、庫存、客戶、訂單只是範例，程式裡沒有寫死任何業務表。

技術：ASP.NET Core（.NET 10）、EF Core + Npgsql、PostgreSQL、Vue 3 + Vite + Bootstrap、Authgear（登入）。

## 功能

- **資料表與欄位**：文字、數字、日期、單選、連結、自動帶入、計算欄；欄位規則、改欄位類型、常用欄位。
- **試算表式編輯**：鍵盤操作、批次貼上預覽、多人同時修改的 409 衝突處理。
- **連結與子表格**：子表格在上層詳情裡用同一套格線編輯，上層可加總／計算筆數。
- **檢視與統計**：篩選、排序、全欄搜尋、共用檢視、分組統計、底部合計、儀表板。
- **建立與匯入匯出**：應用範本、多檔 Excel／CSV 匯入建表、匯入到既有資料表、匯出 Excel。
- **關聯圖、表單版面、簽核與自動化、修改紀錄與回收區、成員與權限**（權限在伺服器端檢查）。

完成狀態與限制見 [ROADMAP.md](ROADMAP.md)，操作方式在 App 側欄「使用說明」。AI 仍屬規劃。

## 文件

| 文件 | 用途 |
|---|---|
| README.md（本文件） | 專案介紹、功能、安裝及啟動 |
| [ARCHITECTURE.md](docs/ARCHITECTURE.md) | 系統架構、資料庫、API、核心流程 |
| [PRODUCT_REQUIREMENTS.md](docs/PRODUCT_REQUIREMENTS.md) | 產品目標、需求、使用體驗原則 |
| [ROADMAP.md](ROADMAP.md) | 已完成功能、剩餘工作、優先順序 |
| [AGENTS.md](AGENTS.md) | Codex、Claude 修改專案時的規則 |

過往開發與驗證紀錄見 Git commit 與 PR 說明；私人草稿放 `local-notes/`（不納入 Git）。

## 啟動

### 方式一：Docker Compose

```bash
docker compose up --build
```

- 工作台：<http://localhost:8080>
- Swagger UI：<http://localhost:8080/swagger>
- Health：<http://localhost:8080/health>

Compose 會啟動 PostgreSQL、等它健康、啟動 API 並自動套用 migration。資料存在 `tablemint-postgres` volume，一般 `docker compose down` 不會刪除資料。修改前端時用 `docker compose -f compose.yaml -f compose.ui.yaml up --build`（Vite 熱更新）。

> Compose 使用 Authgear 登入，Authgear 只允許 8080 來源。這是人工試用的環境；自動測試用另一組固定端口（見下方「連接埠與資料庫」）。不要加 `down -v`。

### 方式二：不用 Docker 的本機展示

需要 .NET 10 SDK、本機安裝的 PostgreSQL（只用到它的執行檔）、Node 22（建置前端時）。

```powershell
cd tablemint-web; npm install; npm run build; cd ..      # 前端輸出到 TableMint.WebApi/wwwroot
powershell -ExecutionPolicy Bypass -File scripts/run-local.ps1
```

腳本會在 `%LOCALAPPDATA%\TableMintTools\pgdata` 建立只供本機使用的 PostgreSQL 叢集（port 5433、trust 驗證）、建立 `tablemint` 資料庫，然後以「關閉登入、套用 migration、帶範例資料」啟動 API：<http://localhost:5080>。關閉登入時所有人共用一個工作區且都是 admin，**只能用於本機展示**。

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

## 連接埠與資料庫

端口固定，不另開臨時端口。人工試用與自動測試分開，資料庫也分開。

| 用途 | 網址 | 資料庫 | 啟動方式 |
|---|---|---|---|
| 人工試用（Authgear 登入） | <http://localhost:8080> | Compose volume `tablemint-postgres` | `docker compose up --build -d` |
| 自動測試：免登入＋範例資料 | <http://localhost:5090> | `tablemint_e2e`（測試用 Docker） | `docker compose -f compose.test.yaml up --build -d` |
| 自動測試：測試身分（X-Test-User） | <http://localhost:5091> | `tablemint_test`（同上） | 同上 |
| 自動測試：viewer、members 用 Vite | <http://localhost:5175> | （轉 5091） | 見下方「瀏覽器測試」，跑完關閉 |
| 沒有 Docker 的電腦（本機展示） | <http://localhost:5080> | `tablemint`（本機 5433 叢集） | `scripts/run-local.ps1` |

自動測試的 API 一律跑在 Docker（`compose.test.yaml`，專案名稱 `tablemint-test`），測試資料庫只在 Docker 內部、不開到本機。這台 Windows 的「智慧型應用程式控制」會封鎖剛建好的 DLL（0x800711C7），所以不在本機直接執行建好的後端。改了程式後重新 `up --build -d` 才會換成新版；停止用 `docker compose -f compose.test.yaml down`，不要加 `-v`。

## 測試

```powershell
docker compose -f compose.test.yaml run --rm backend-tests   # Application、WebApi、Infrastructure（用測試用 Docker 的 PostgreSQL）
cd tablemint-web; npm test                                    # 前端純邏輯（node --test）
```

### 瀏覽器測試（本機 Edge＋`playwright-core`）

先啟動 `compose.test.yaml`（5090、5091），再從本機 Edge 跑腳本：

```powershell
cd tablemint-web
$env:PLAYWRIGHT_CORE="$env:LOCALAPPDATA\TableMintTools\e2e\node_modules\playwright-core"
node e2e/grid.e2e.mjs http://localhost:5090
```

viewer、members 需要 Vite 轉到 5091（跑完關掉）：

```powershell
cd tablemint-web
$env:TABLEMINT_API="http://localhost:5091"; npx vite --port 5175 --strictPort
```

| 對象 | 腳本 |
|---|---|
| 5090 | grid、fields、formula、layout、views、approval、automation、subtable-conflict、toolbar、record-panel、modes、schema-panel、analysis、workflow、relations、flow、dashboard、form-designer、flow-designer、history、subtable-tools、cleanup、flow5、flow6、flow7 |
| 5091 | creation、transfer、transfer-retry、templates |
| 5175（Vite 轉 5091） | viewer、members |

腳本會建立與修改資料，只能對測試環境執行，不要對 8080 執行。viewer、members 用測試身分，不涵蓋外部 Authgear 登入；Authgear 登入由人工在 8080 試用。最近一次結果見 [ROADMAP.md](ROADMAP.md#驗證摘要2026-11-10main)。

本機環境備註：Node 在 `%LOCALAPPDATA%\TableMintTools\node-v22.20.0-win-x64`，`playwright-core` 在同目錄的 `e2e\node_modules`。Docker Desktop 偶爾會自己關閉：重新開啟 Docker Desktop 後，8080 用 `docker compose up -d`、測試環境用 `docker compose -f compose.test.yaml up -d` 叫回來。

## 專案結構

```text
TableMint.Domain/          領域模型與不變條件（Table、FieldDefinition、Record）
TableMint.Application/     使用案例、驗證、公式、交易介面
TableMint.Infrastructure/  EF Core、PostgreSQL jsonb、migrations、交易實作
TableMint.WebApi/          HTTP API、授權、錯誤格式、靜態工作台
tablemint-web/             Vue 工作台（src/）與瀏覽器驗收腳本（e2e/）
scripts/run-local.ps1      不用 Docker 的本機展示環境
```
