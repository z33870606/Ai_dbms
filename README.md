# TableMint

TableMint 是通用的無程式碼資料平台，概念類似 Ragic 或 Airtable：使用者在網頁上自己建立資料表、欄位、資料表之間的連結與公式，像試算表一樣輸入與貼上資料。系統不為每張資料表執行 `CREATE TABLE`：欄位定義存在關聯表，資料內容存在 PostgreSQL `jsonb`，並在伺服器端依欄位規則嚴格驗證。採購、庫存、客戶、訂單只是範例，程式裡沒有寫死任何業務表。

技術：ASP.NET Core（.NET 10）、EF Core + Npgsql、PostgreSQL、Vue 3 + Vite + Bootstrap、Authgear（登入）。

## 文件

長期開發入口：[AGENTS.md](AGENTS.md)（開發規則）、[UX_GUIDELINES.md](UX_GUIDELINES.md)（介面與分批整合）、[PRODUCT_REQUIREMENTS.md](PRODUCT_REQUIREMENTS.md)（產品與廠商驗收）。新對話再核對 PROGRESS、TODO_NEXT 與實際工作樹。

| 文件 | 內容 |
|---|---|
| [ARCHITECTURE.md](ARCHITECTURE.md) | 資料怎麼存（jsonb）、關聯、計算順序、權限、版本與交易、API、名詞解釋 |
| [CODE_WALKTHROUGH.md](CODE_WALKTHROUGH.md) | 一天讀懂程式的路線，含教授可能提問與回答 |
| [DEMO.md](DEMO.md) | 可重現的展示資料與操作順序 |
| [PROGRESS.md](PROGRESS.md) | 本週工作包狀態、驗證紀錄、已知問題、下一步 |
| [TODO_NEXT.md](TODO_NEXT.md) | 未完成項目、優先順序、AI 功能提案、要問教授的問題 |

## 目前能做什麼

狀態以 [PROGRESS.md](PROGRESS.md) 為準；以下皆已有自動測試或瀏覽器操作驗證。

- **資料表與欄位**：文字、數字（整數／小數）、日期、單選、連結其他資料表、自動帶入、公式。欄位可改名、調整順序、停用、刪除；規則收緊前會檢查既有資料。
- **試算表式編輯**：單擊選取、雙擊或 Enter 編輯、Tab／方向鍵移動、Esc 取消；依型態的編輯器（連結可搜尋）；同一筆依序儲存並顯示儲存中／成功／失敗；別人先改時保留你的輸入並可「載入最新版本並重新套用」；底部新增列；拖拉欄寬；從 Excel 貼上矩形範圍並先預覽每格的錯誤，全部成功或全部不寫入。
- **建立結構**：一次新增多個欄位（可貼上多行名稱）；關聯精靈（選表 → 選顯示名稱 → 選帶入欄位 → 預覽 → 一次建立）；明細表精靈；表頭「⋯」欄位設定。
- **公式**：點選欄位與符號組公式，支援 `+ - * /`、括號、比較、`IF`、`ROUND`；伺服器即時試算；修改公式會在交易中重算所有資料；統計明細表的加總與筆數，新增、修改、改連結、刪除明細時都會更新。
- **工作區與權限**：多工作區、邀請、admin／editor／viewer，權限在伺服器端檢查。
- **Excel 匯入建表**、常用欄位範本、範例資料。

已實作並驗證 D1–E2：表單排版、共用檢視（後端 AND 篩選／型別排序／分頁）、全資料報表與條件格式、單關卡簽核、有限同筆自動化。子表格與明細表單的衝突輸入遺失已修正。限制與後續項目見 [TODO_NEXT.md](TODO_NEXT.md)。

已實作並驗證 D1：表單排版（拖拉排序、單／雙欄寬度、區塊標題、預覽、資料庫保存及衝突保留草稿）。最新結果見 [PROGRESS.md](PROGRESS.md)。

## 啟動

### 方式一：Docker Compose

```bash
docker compose up --build
```

- 工作台：<http://localhost:8080>
- Swagger UI：<http://localhost:8080/swagger>
- Health：<http://localhost:8080/health>

Compose 會啟動 PostgreSQL、等它健康、啟動 API 並自動套用 migration。資料存在 `tablemint-postgres` volume，一般 `docker compose down` 不會刪除資料。修改前端時用 `docker compose -f compose.yaml -f compose.ui.yaml up --build`（Vite 熱更新）。

> 2026-11-01 已用獨立驗收專案確認 Compose 建置、PostgreSQL 健康檢查、全新 migration、API 與範例資料。原 compose 使用 Authgear；外部登入尚未驗證。本機免登入驗收請用 `docker compose -p tablemint-verify-20261101 -f compose.yaml -f scripts/compose.verify.yaml up --build -d`，網址 http://localhost:18080。不要加 `down -v`。

### 方式二：不用 Docker 的本機展示（本週實際使用）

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
| `Authgear:*` | Authgear endpoint 與 client，啟用登入時使用；Redirect URI 需包含 `http://localhost:8080/` |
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
```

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
