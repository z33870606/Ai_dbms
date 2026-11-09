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

狀態以 [PROGRESS.md](PROGRESS.md) 為準；以下皆已有自動測試或瀏覽器操作驗證。介面以「資料、設計、流程」三模式切換，單筆詳情與欄位設定使用側邊面板。

- **資料表與欄位**：文字、數字（整數／小數）、日期、單選、連結其他資料表、自動帶入、公式。欄位可改名、調整順序、停用、刪除；規則收緊前會檢查既有資料。
- **試算表式編輯**：單擊選取、雙擊或 Enter 編輯、Tab／方向鍵移動、Esc 取消；依型態的編輯器（連結可搜尋）；同一筆依序儲存並顯示儲存中／成功／失敗；別人先改時保留你的輸入並可「載入最新版本並重新套用」；底部新增列；拖拉欄寬；從 Excel 貼上矩形範圍並先預覽每格的錯誤，全部成功或全部不寫入。
- **建立結構**：一次新增多個欄位（可貼上多行名稱）；連結精靈（一頁選表、顯示名稱、帶入欄位並預覽）；子表格（在上層表單裡直接編輯，刪上層時一起進回收區、一起還原）與「關聯」（對方只列出，可開啟）；子表格從表頭「＋ → 子表格…」或關聯圖建立；點表頭名稱或「⋯」可排序、篩選、分組統計與欄位設定。
- **儀表板**：側欄「儀表板」集中工作區共用的數字卡與長條圖（筆數／加總／平均，可加篩選條件、依欄位分組），數字由後端以全部資料即時計算；管理者的新增卡片、修改、排序、移除與改名都直接保存（別人同時改過時以最新版本重做），其他成員唯讀。
- **關聯圖**：側欄「關聯圖」以卡片與連線顯示整個工作區的資料表關係（被選的一方在左、連過去的一方在右），可搜尋定位、只看相關表；從圖上開啟資料表、新增連結、建立子表格或開欄位設定，沿用既有精靈與驗證；子表格以綠色粗線與「〇〇的子表格」標示。
- **計算欄與加總**：表頭「＋ → 計算欄」在格線上組算式（點表頭放入欄位，支援 `+ - × ÷`、括號、比較、`IF`、`ROUND`），每列即時顯示代入結果；修改算式會在交易中重算所有資料。之後點任何灰底格子，上方 ƒx 列寫出它怎麼算的；數字欄底部的合計是全部資料（跟著篩選）的合計。上層格線最右的「▤ 子表格」欄表頭一鍵加「Σ 某欄加總」或「筆數」，一般連結也能在計算欄算筆數；子表格新增、修改、改連結、刪除時都會更新。單價這類欄可在表頭「⋯」關掉底部合計（存在資料表上）。
- **工作區與權限**：多工作區、邀請、admin／editor／viewer，權限在伺服器端檢查。
- **建立與移轉**：首頁「建立與範本」統一入口；多 Excel／CSV 匯入建表（多工作表預覽、去重、關聯建議、結果不明可安全重試）、批次 Excel 匯出、應用範本中心（訂單管理、維修工單、活動報名：一鍵建立整組表、連結、公式、預設檢視、總覽儀表板與可選範例資料）、常用欄位範本。
- **排版、檢視與分組統計**：在資料詳情「調整版面」（排版、群組、條件顯示、預設值）；拖拉表頭調整欄位順序；篩選與排序立即生效、可存成工作區共用的檢視（後端 AND 篩選／型別排序／分頁，連結欄用搜尋選取）；工具列「分組統計」或表頭「⋯ → 分組統計…」看全部資料依某欄分組的筆數與合計，可一鍵加到儀表板；醒目顯示。
- **流程**：單關卡簽核（每張表可開關，預設關閉；可撤回、核准後可重新開啟；格線標出狀態並可依狀態篩選）；自動化規則（新增、修改、送審、核准、退回時觸發，可改同一筆或在另一張表新增一筆）；流程圖。
- **歷程與復原**：單筆詳情的修改紀錄（誰、何時、哪個來源、逐欄前後值），刪除改為移到回收區（資料表「⋯」選單）並可還原。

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

## 連接埠與資料庫

每種用途固定一組連接埠與資料庫，測試不碰日常資料。本機 PostgreSQL 叢集在 5433（5432 是系統另裝的 PostgreSQL，與本專案無關）。

| 用途 | 網址 | 資料庫 | 啟動方式 |
|---|---|---|---|
| 日常本機展示 | <http://localhost:5080> | `tablemint` | `scripts/run-local.ps1`（免登入＋範例資料） |
| Docker Compose（Authgear 登入） | <http://localhost:8080> | Compose volume | `docker compose up --build` |
| Compose 免登入驗收 | <http://localhost:18080> | 獨立 Compose volume | 見上方「方式一」備註 |
| 自動測試：免登入＋範例資料 | <http://localhost:5090> | `tablemint_e2e` | 見下方「瀏覽器測試」 |
| 自動測試：測試身分（BypassAuth） | <http://localhost:5091> | `tablemint_test` | 見下方「瀏覽器測試」 |
| viewer 測試用 Vite | <http://localhost:5175> | （轉 5091） | `TABLEMINT_API=http://localhost:5091 npx vite --port 5175` |
| 臨時驗收、教學 | 5100–5199 | `tablemint_<用途>` | 用完關閉；資料庫確認不用後再刪 |

`tablemint_test` 同時給後端 Infrastructure 測試使用。測試伺服器請從獨立建置目錄執行（`dotnet build --artifacts-path <暫存目錄>`、`vite build --outDir <暫存目錄>`），不要在 5080 執行中時 `npm run build`，否則會直接換掉 5080 正在提供的畫面。

## 測試

```powershell
dotnet test TableMint.slnx                       # Application、WebApi、Infrastructure
cd tablemint-web; npm test                        # 前端純邏輯（node --test）
```

Infrastructure 測試需要真的 PostgreSQL：`$env:TABLEMINT_TEST_CONNECTION="Host=localhost;Port=5433;Database=tablemint_test;Username=tablemint"`。

### 瀏覽器測試（本機 Edge＋`playwright-core`）

兩種 API 各開一個（先 `dotnet build -c Release` 並建好前端）：

```powershell
# 5090：免登入＋範例資料
$env:ASPNETCORE_ENVIRONMENT="Development"; $env:ASPNETCORE_URLS="http://localhost:5090"
$env:Authgear__Enabled="false"; $env:SeedData__Enabled="true"; $env:Database__ApplyMigrationsOnStartup="true"
$env:ConnectionStrings__DefaultConnection="Host=localhost;Port=5433;Database=tablemint_e2e;Username=tablemint"
dotnet TableMint.WebApi/bin/Release/net10.0/TableMint.WebApi.dll
```

```powershell
# 5091：測試身分（X-Test-User）
$env:ASPNETCORE_ENVIRONMENT="Development"; $env:ASPNETCORE_URLS="http://localhost:5091"
$env:Authentication__BypassAuth="true"; $env:TableMint__DefaultTenantId="11111111-1111-1111-1111-111111111111"
$env:ConnectionStrings__DefaultConnection="Host=localhost;Port=5433;Database=tablemint_test;Username=tablemint"
dotnet TableMint.WebApi/bin/Release/net10.0/TableMint.WebApi.dll
```

```powershell
cd tablemint-web
$env:PLAYWRIGHT_CORE="$env:LOCALAPPDATA\TableMintTools\e2e\node_modules\playwright-core"
node e2e/grid.e2e.mjs http://localhost:5090
```

| 對象 | 腳本 |
|---|---|
| 5090 | grid、fields、formula、layout、views、approval、automation、subtable-conflict、toolbar、record-panel、modes、schema-panel、analysis、workflow、relations、flow、dashboard、form-designer、flow-designer、history、subtable-tools、cleanup、flow5、flow6 |
| 5091 | creation、transfer、transfer-retry、templates |
| 5175（Vite 轉 5091） | viewer |

腳本會建立與修改資料，只能對測試資料庫執行。Compose 免登入驗收可把網址換成 `http://localhost:18080`。viewer 驗收不涵蓋外部 Authgear 登入。各次結果見 [PROGRESS.md](PROGRESS.md)。

**本機後端被 Windows 擋住時**：「智慧型應用程式控制」有時會封鎖剛建好的 DLL（0x800711C7），重試也不行。改在 Docker 的 Linux 容器裡測試與執行，不受影響（2026-11-10 起這樣驗收）：

```powershell
docker network create tm6net
docker run -d --name tm6-pg --network tm6net -e POSTGRES_USER=tablemint -e POSTGRES_HOST_AUTH_METHOD=trust -e POSTGRES_DB=tablemint_test -e POSTGRES_INITDB_ARGS="--locale=C --encoding=UTF8" postgres:17-alpine
docker run --rm --network tm6net -v "${PWD}:/src:ro" -v tm6-nuget:/root/.nuget/packages -e TABLEMINT_TEST_CONNECTION="Host=tm6-pg;Database=tablemint_test;Username=tablemint" mcr.microsoft.com/dotnet/sdk:10.0 bash -c "cd /src && dotnet test TableMint.slnx --artifacts-path /tmp/art"
docker build -t tablemint-flow6 .
docker run -d --name tm6-api --network tm6net -p 5119:8080 -e ASPNETCORE_ENVIRONMENT=Development -e Authgear__Enabled=false -e SeedData__Enabled=true -e Database__ApplyMigrationsOnStartup=true -e ConnectionStrings__DefaultConnection="Host=tm6-pg;Database=tablemint_e2e6;Username=tablemint" tablemint-flow6
```

瀏覽器腳本照常從本機 Edge 跑，網址換成 <http://localhost:5119>（測試身分的容器另開 5120，加 `-e Authentication__BypassAuth=true`）。

本機環境備註：Node 在 `%LOCALAPPDATA%\TableMintTools\node-v22.20.0-win-x64`，`playwright-core` 在同目錄的 `e2e\node_modules`。電腦重開或異常關機後，5433 叢集可能留下過期的 `postmaster.pid`：確認該 PID 已不存在，再用 `pg_ctl -D %LOCALAPPDATA%\TableMintTools\pgdata -o "-p 5433" start` 啟動，它會自動復原；不要手動刪鎖或重建資料。

## 專案結構

```text
TableMint.Domain/          領域模型與不變條件（Table、FieldDefinition、Record）
TableMint.Application/     使用案例、驗證、公式、交易介面
TableMint.Infrastructure/  EF Core、PostgreSQL jsonb、migrations、交易實作
TableMint.WebApi/          HTTP API、授權、錯誤格式、靜態工作台
tablemint-web/             Vue 工作台（src/）與瀏覽器驗收腳本（e2e/）
scripts/run-local.ps1      不用 Docker 的本機展示環境
```
