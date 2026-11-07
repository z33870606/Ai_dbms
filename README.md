# TableMint

TableMint 是通用的無程式碼資料平台，概念類似 Ragic 或 Airtable：使用者在網頁上自己建立資料表、欄位、資料表之間的連結與公式，像試算表一樣輸入與貼上資料。系統不為每張資料表執行 `CREATE TABLE`：欄位定義存在關聯表，資料內容存在 PostgreSQL `jsonb`，並在伺服器端依欄位規則嚴格驗證。採購、庫存、客戶、訂單只是範例，程式裡沒有寫死任何業務表。

技術：ASP.NET Core（.NET 10）、EF Core + Npgsql、PostgreSQL、Vue 3 + Vite + Bootstrap、Authgear（登入）。

## 文件怎麼看

- 日常開發先看 [PROGRESS.md](PROGRESS.md)：目前完成狀態、驗證摘要、限制與下一步；開發規則見 [AGENTS.md](AGENTS.md)。
- 產品需求與介面規範：[PRODUCT_REQUIREMENTS.md](docs/PRODUCT_REQUIREMENTS.md)。
- 技術規則、API 與程式追讀路徑：[ARCHITECTURE.md](docs/ARCHITECTURE.md)。
- 操作與展示：[DEMO.md](docs/DEMO.md)。
- 過往開發與驗證紀錄見 Git commit 與 PR 說明。

文件與提交規則見 AGENTS；私人草稿放 `local-notes/`（不納入 Git）。

## 目前能做什麼

狀態以 [PROGRESS.md](PROGRESS.md) 為準；以下皆已有自動測試或瀏覽器操作驗證。介面以「資料、設計、分析、流程」四模式切換，單筆詳情與欄位設定使用側邊面板。

- **資料表與欄位**：文字、數字（整數／小數）、日期、單選、連結其他資料表、自動帶入、公式。欄位可改名、調整順序、停用、刪除；規則收緊前會檢查既有資料。
- **試算表式編輯**：單擊選取、雙擊或 Enter 編輯、Tab／方向鍵移動、Esc 取消；依型態的編輯器（連結可搜尋）；同一筆依序儲存並顯示儲存中／成功／失敗；別人先改時保留你的輸入並可「載入最新版本並重新套用」；底部新增列；拖拉欄寬；從 Excel 貼上矩形範圍並先預覽每格的錯誤，全部成功或全部不寫入。
- **建立結構**：一次新增多個欄位（可貼上多行名稱）；關聯精靈（選表 → 選顯示名稱 → 選帶入欄位 → 預覽 → 一次建立）；明細表精靈；表頭「⋯」欄位設定。
- **儀表板**：側欄「儀表板」集中工作區共用的數字卡與長條圖（筆數／加總／平均，可加篩選條件、依欄位分組），數字由後端以全部資料即時計算；管理者可新增多個儀表板、調整元件順序與大小，其他成員唯讀。
- **關聯圖**：側欄「關聯圖」以卡片與連線顯示整個工作區的資料表關係（被選的一方在左、連過去的一方在右），可搜尋定位、只看相關表；從圖上開啟資料表、新增連結、建立明細表或開欄位設定，沿用既有精靈與驗證。
- **公式**：點選欄位與符號組公式，支援 `+ - * /`、括號、比較、`IF`、`ROUND`；伺服器即時試算；修改公式會在交易中重算所有資料；統計明細表的加總與筆數，新增、修改、改連結、刪除明細時都會更新。
- **工作區與權限**：多工作區、邀請、admin／editor／viewer，權限在伺服器端檢查。
- **建立與移轉**：首頁「建立與範本」統一入口；多 Excel／CSV 匯入建表（多工作表預覽、去重、關聯建議、結果不明可安全重試）、批次 Excel 匯出、應用範本中心（訂單管理、維修工單、活動報名：一鍵建立整組表、連結、公式、預設檢視與可選範例資料）、常用欄位範本。
- **排版、檢視與分析**：表單設定（排版、群組、條件顯示、預設值）、共用檢視（後端 AND 篩選／型別排序／分頁）、全資料報表與條件格式。
- **流程**：單關卡簽核、有限同筆自動化。

- **歷程與復原**：單筆詳情的修改紀錄（誰、何時、哪個來源、逐欄前後值），刪除改為移到回收區並可還原。

AI 仍屬規劃。

## 啟動

### 方式一：Docker Compose

```bash
docker compose up --build
```

- 工作台：<http://localhost:8080>
- Swagger UI：<http://localhost:8080/swagger>
- Health：<http://localhost:8080/health>

Compose 會啟動 PostgreSQL、等它健康、啟動 API 並自動套用 migration。資料存在 `tablemint-postgres` volume，一般 `docker compose down` 不會刪除資料。修改前端時用 `docker compose -f compose.yaml -f compose.ui.yaml up --build`（Vite 熱更新）。

> Compose 使用 Authgear 登入，Authgear 只允許 8080 來源。本機免登入驗收請用 `docker compose -p tablemint-verify-20261101 -f compose.yaml -f scripts/compose.verify.yaml up --build -d`，網址 http://localhost:18080。不要加 `down -v`。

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

## 測試

```powershell
dotnet test TableMint.slnx                       # Application、WebApi、Infrastructure
cd tablemint-web; npm test                        # 前端純邏輯（node --test）
```

Infrastructure 測試需要真的 PostgreSQL，連線字串用 `TABLEMINT_TEST_CONNECTION` 指定，例如 `Host=localhost;Port=5433;Database=tablemint_test;Username=tablemint`。

瀏覽器驗收（本機 Edge、`playwright-core`，API 先以方式二啟動）：

```powershell
cd tablemint-web
$env:PLAYWRIGHT_CORE="<playwright-core 安裝路徑>"
node e2e/grid.e2e.mjs http://localhost:5080
node e2e/fields.e2e.mjs http://localhost:5080
node e2e/formula.e2e.mjs http://localhost:5080
node e2e/layout.e2e.mjs http://localhost:5080
node e2e/views.e2e.mjs http://localhost:5080
node e2e/approval.e2e.mjs http://localhost:5080
node e2e/automation.e2e.mjs http://localhost:5080
node e2e/subtable-conflict.e2e.mjs http://localhost:5080
node e2e/relations.e2e.mjs http://localhost:5080
node e2e/flow.e2e.mjs http://localhost:5080
node e2e/dashboard.e2e.mjs http://localhost:5080
node e2e/form-designer.e2e.mjs http://localhost:5080
node e2e/flow-designer.e2e.mjs http://localhost:5080
node e2e/history.e2e.mjs http://localhost:5080
```

需要測試身分（`X-Test-User`）的腳本，例如 `transfer.e2e.mjs`、`transfer-retry.e2e.mjs`、`creation.e2e.mjs`、`templates.e2e.mjs`、`viewer.e2e.mjs`，要用 Development + BypassAuth 啟動 API，並連到專用測試庫：

```powershell
$env:ASPNETCORE_ENVIRONMENT="Development"; $env:ASPNETCORE_URLS="http://localhost:5091"
$env:Authentication__BypassAuth="true"; $env:TableMint__DefaultTenantId="11111111-1111-1111-1111-111111111111"
$env:ConnectionStrings__DefaultConnection="Host=localhost;Port=5433;Database=tablemint_test;Username=tablemint"
dotnet TableMint.WebApi/bin/Release/net10.0/TableMint.WebApi.dll   # 先 npm run build 與 dotnet build -c Release
node e2e/transfer-retry.e2e.mjs http://localhost:5091
```

本機環境備註：專案用的 Node 在 `%LOCALAPPDATA%\TableMintTools\node-v22.20.0-win-x64`，`playwright-core` 在同目錄的 `e2e\node_modules`。電腦異常關機後，5433 叢集會留下過期的 `postmaster.pid`。只要確認該 PID 已不存在，用 `pg_ctl -D %LOCALAPPDATA%\TableMintTools\pgdata -o "-p 5433" start` 就能正常啟動並自動復原，不要手動刪鎖或重建資料。5432 是另外安裝的系統 PostgreSQL 服務，與本專案無關。

完整回歸時，舊套件與 toolbar、record-panel、modes、schema-panel、analysis、workflow 都對「免登入＋範例資料」的 API 執行（即 run-local 的設定；建議另建專用資料庫）。creation、transfer、transfer-retry、templates 對測試身分 API 執行。viewer 則對 Vite 開發伺服器執行（`TABLEMINT_API` 指向測試身分 API，port 5175）。

獨立 Compose 驗收可把上述網址改為 `http://localhost:18080`。測試會建立與修改驗收資料，請使用測試工作區。viewer 驗收另見 `e2e/viewer.e2e.mjs` 的本機 Development 認證與 Vite 環境設定；它不涵蓋外部 Authgear 登入。各次結果及限制見 [PROGRESS.md](PROGRESS.md)。

## 專案結構

```text
TableMint.Domain/          領域模型與不變條件（Table、FieldDefinition、Record）
TableMint.Application/     使用案例、驗證、公式、交易介面
TableMint.Infrastructure/  EF Core、PostgreSQL jsonb、migrations、交易實作
TableMint.WebApi/          HTTP API、授權、錯誤格式、靜態工作台
tablemint-web/             Vue 工作台（src/）與瀏覽器驗收腳本（e2e/）
scripts/run-local.ps1      不用 Docker 的本機展示環境
```
