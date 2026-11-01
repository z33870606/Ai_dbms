# TableMint 專案進度

本文件是本週里程碑的唯一進度來源。啟動方式見 [README.md](README.md)，架構見 [ARCHITECTURE.md](ARCHITECTURE.md)。

狀態定義：

- **已驗證**：程式存在，並有自動測試或實際操作紀錄證明可用。
- **已實作**：程式存在，但只有部分驗證（例如只有建置通過、只有單元測試）。
- **部分完成**：只做了需求的一部分，缺口寫在備註。
- **尚未實作**：沒有對應程式。

## GitHub main 同步準備（2026-11-01，最新）

- 依使用者本次明確授權，將目前文件工作樹整理提交並同步 GitHub main；推送結果以實際遠端核對及交付訊息為準。
- 範圍：三份長期規範、README／TODO_NEXT／本文件，以及既有 GLOSSARY.md 刪除（用語已整合 ARCHITECTURE）；沒有業務程式變動。
- 已驗證：讀取規範與主要程式路徑；fetch 後 main 與 origin/main 同為 29ccc33，沒有分歧；文件相對連結與 diff 檢查通過。未重跑功能測試，191／51 與瀏覽器結果仍為前次紀錄。
- 下一步：先選定主畫面、格子編輯與單筆詳情方案，並補齊 P0 競態、外部登入及備份還原驗收。

## 長期規範與新對話接手（2026-11-01，歷史）

- 已完成：[AGENTS.md](AGENTS.md)、[UX_GUIDELINES.md](UX_GUIDELINES.md)、[PRODUCT_REQUIREMENTS.md](PRODUCT_REQUIREMENTS.md)，分別規範開發、互動視覺及產品驗收。README 與 TODO_NEXT 已加入接手入口；本次僅修改文件。
- 分支：main 保存最新 A–E 版本 29ccc33，已 Push；master 保存舊版 3d37880。先前兩個 workbench 名稱已移除，下方為歷史紀錄。
- 已驗證：核對現有 styles.css、TableWorkspace 與既有架構、測試紀錄；文件連結及 diff 檢查通過。未重跑功能測試，後端 191、前端 51 與 E 瀏覽器結果為前次驗證。
- 問題：UI/UX 新方案尚未選定或實作；E 競態專項、外部登入、負載及備份還原尚待補強。本次文件尚未 Commit／Push，既有 GLOSSARY.md 刪除保留。
- 下一步：新對話讀三份規範、本文件與 TODO_NEXT，再核對 git status 與程式。第一批先討論資料表主畫面、格子編輯與單筆詳情入口，選定方案後實作及操作驗收；後續依序處理欄位／關聯、檢視／報表、簽核／自動化。每批保留所有既有能力並更新文件。

## 版本保存（2026-11-01，歷史）

- 依使用者授權，將已驗證且相依的 A–E 程式、migration、測試與文件整理為同一個本機提交，目標為 `tablemin-vue-workbench` 新分支。舊 `tablemint-vue-workbench` 與 main 保留。
- 提交排除本機瀏覽器截圖、編譯產物，以及既存但與本次無關的 GLOSSARY.md 刪除。GitHub 登入與遠端分支已確認；Push 結果以實際遠端確認為準。
- 最新驗證為下節 E 核對紀錄；三份長期規範仍為下一步，未宣稱已建立。

## E 重新核對（2026-11-01）

- **範圍**：依本次要求只核對 E；讀取 README、架構、進度、待辦及簽核／自動化的 Controller、Application、Repository、Vue 與測試。分支仍為 `tablemint-vue-workbench`、HEAD `3d37880`；原有未提交修改與 GLOSSARY.md 刪除保留，沒有 Commit／Push。
- **確認實作**：E1 有後端角色、版本與狀態檢查、歷史、工作區隔離、子表與 schema 寫入鎖；E2 已注入正式寫入流程，驗證一般欄位、同筆動作、單次觸發與交易內紀錄。沒有新增功能或改動業務程式。
- **本次重跑**：`dotnet test TableMint.slnx --no-restore`，專用 5433 測試資料庫，Application 89、Infrastructure 44、WebApi 58，合計 191 全部通過、無略過。前端 node 測試 51 通過，Vite 建置成功。
- **實際操作**：對既有獨立 Docker 驗收環境 localhost:18080 重跑 approval、automation、subtable-conflict 三套 Edge 瀏覽器腳本，全部通過；涵蓋提交／退回／再送／核准與歷史保存、UI 建規則／觸發／停用／刷新，以及兩種子表衝突重套用。本次沒有重建 Docker，也沒有重跑所有 A–D 瀏覽器套件。
- **結論**：既定 E 第一版核心已實作且本次測試通過，沒有發現需立即修正的核心失敗；不等同廠商正式上線驗收。尚缺多人修改規則、簽核與明細寫入競態，以及 E 畫面衝突復原的專項驗收；外部登入與負載仍未驗證。
- **下一步**：先建立 AGENTS.md、UX_GUIDELINES.md、PRODUCT_REQUIREMENTS.md，將上述驗收缺口納入產品化優先順序，再討論 UI/UX 整合入口。此三份規範尚未建立。

## 前次完整驗收（2026-11-01）

- **已完成**：沿用 A–C；依序完成 D1 拖拉表單排版、D2 工作區共用檢視、D3 全量報表與條件格式、E1 單關卡簽核、E2 有限同筆自動化，再修正子表格與明細表單的衝突輸入保留。新增結構均用 EF Core migration，未重置資料庫。
- **後端已驗證**：全套 Application 89/89、Infrastructure 43/43、WebApi 58/58；最後新增自我 Link 邊界案例後，ApprovalTests 3/3 通過（包含新增案例，Infrastructure 現有 44 個案例；沒有將局部重跑寫成全套 44 次執行）。
- **前端已驗證**：node 測試 51/51、Vite 建置與最終 Docker 映像建置成功。最終映像在獨立 localhost:18080 完整跑過 grid（14）、fields（8）、formula（6）、layout（4 組）、views（5 組）、approval、automation、subtable-conflict（2 組）八套瀏覽器腳本，全部通過。
- **環境與權限已驗證**：viewer 真實會員角色下的 UI 與 API 403 已通過本機測試認證；獨立 Compose 的 PostgreSQL 17、migration、健康檢查與 API 通過。原有 8080 專案未修改；驗收環境保留於 http://localhost:18080，使用獨立 volume。
- **尚未驗證／限制**：外部 Authgear 登入與 token 更新、大量資料負載與吞吐未驗證。簽核允許 admin 自審、核准後不重開；報表設定未另存、自動化整體交易失敗不另存稽核紀錄。詳見 [TODO_NEXT.md](TODO_NEXT.md)。
- **文件與下一步**：依 [DEMO.md](DEMO.md) 演練，最後一天保留給 [CODE_WALKTHROUGH.md](CODE_WALKTHROUGH.md) 的實際呼叫路徑與 34 題問答；架構見 [ARCHITECTURE.md](ARCHITECTURE.md)。未 commit、push 或部署，原有未提交變更保留。

下方為逐階段紀錄；當時的「下一步」與「未驗證」以本節最終結果為準。

## 接手盤點（2026-10-31，本次工作）

- 已完成：讀取六份交接文件與 A–C 主要程式／測試。分支 `tablemint-vue-workbench`，HEAD `3d37880`；大量未提交修改與既存 GLOSSARY.md 刪除均保留，未 commit、push 或部署。未找到 AGENTS.md。
- 已確認：DataGrid 有同筆儲存佇列、批次預覽及 409 重套用；批次建欄走交易；關聯／明細精靈存在；公式修改及 SUM／COUNT 在交易內重算。SubtablePanel 的舊 InlineCell 在 409 後直接 load，輸入遺失問題仍存在。
- 本次基準：Application 89/89、WebApi 57/57、前端 node --test 47/47，Vite build 成功。Infrastructure 初跑 4/34 通過、30 項因預設 5432 缺密碼失敗；啟動既有 5433 測試叢集並指定 TABLEMINT_TEST_CONNECTION 後 34/34 通過。未重置資料庫。
- 環境：沙箱中的 .NET 存取 Windows Service Control Manager 被拒，經授權在沙箱外跑測試。前端第一次從錯誤工作目錄建置找不到 index.html，改在 tablemint-web 執行後成功，非程式缺陷。
- 尚未驗證：本次瀏覽器 A–C 回歸、viewer UI、Docker Compose。下方 2026-10-30 紀錄為歷史紀錄，不代表本次執行。
- 下一步：先 D1 表單排版，再 D2 儲存檢視、D3 報表、E1 簽核、E2 自動化，最後修正子表衝突；每包驗證與更新文件後再往下。
- D1 決策：tables 增 nullable FormLayout jsonb，項目只保存 FieldId／寬度或區塊標題，沿用 Table Version 與 ManageSchema；不改 FieldKey、Field.Position 或 records.Data。空設定沿用舊版面，新欄位自動附加，停用／刪除欄位不顯示。

## 0. 基準盤點（2026-10-30）

> 以下為交接歷史；最新狀態以本文件最前方「最新狀態」為準。

### 環境

| 項目 | 狀態 |
|---|---|
| .NET SDK | 10.0.401，可建置 |
| Node.js | PATH 上沒有。改用可攜版 Node 22.20.0（`%LOCALAPPDATA%\TableMintTools\node-v22.20.0-win-x64`），未改系統設定 |
| Docker | CLI 在，daemon 未啟動，無法用 `docker compose` 驗證 |
| PostgreSQL | 本機服務 18 需要密碼。另以 `initdb` 建立臨時叢集：`%LOCALAPPDATA%\TableMintTools\pgdata`，port 5433，使用者 `tablemint`，trust 驗證 |

整合測試指令：

```powershell
$env:TABLEMINT_TEST_CONNECTION='Host=localhost;Port=5433;Database=tablemint_test;Username=tablemint'
dotnet test TableMint.slnx
```

### 基準測試結果（未修改程式前）

| 專案 | 結果 |
|---|---|
| `dotnet build TableMint.slnx` | 0 警告、0 錯誤 |
| TableMint.Application.Tests | 72/72 通過 |
| TableMint.WebApi.Tests | 50/50 通過（記憶體 repository） |
| TableMint.Infrastructure.Tests | 23/23 通過（臨時叢集）。空資料庫第一次執行時，兩個測試類別同時套 migration，偶發 `42P07 relation "workspaces" already exists`，第二次執行即通過 |
| 前端 `npm test`（`node --test`） | 20/20 通過 |
| 前端 `npm run build` | 成功，輸出到 `TableMint.WebApi/wwwroot` |

### 既有未提交修改

開工時工作目錄已有一批未提交的 Formula／InlineCell 相關修改（32 個檔案修改、8 個新檔）。本次工作直接在其上延伸，不還原、不覆蓋。

### 功能盤點（以程式碼為準）

| 功能 | 狀態 | 證據與缺口 |
|---|---|---|
| Table／Field／Record CRUD、軟刪除 | 已驗證 | `TableManagement`、`RecordManagement`；WebApi 與 Infrastructure 測試 |
| Text／Number／Date／SingleSelect 驗證 | 已驗證 | `DynamicValidator` 與測試 |
| Link | 已驗證 | `LinkTargetValidator`；FK `fields.LinkedTableId` |
| Lookup（讀取時計算） | 已驗證 | `LookupReader`；不寫入 data |
| 子表（明細嵌在母表） | 已實作 | `SubtablePanel.vue`、`subtables.js`；沿用子表 Record API |
| 工作區、角色、邀請 | 已驗證 | `WorkspaceResolutionMiddleware`、授權政策 `ReadData`/`EditRecords`/`ManageSchema` |
| Version 樂觀鎖 | 已驗證 | `PostgresRecordRepository.UpdateAsync` 以 Version 條件更新 |
| Formula 運算式（`+ - * /`、括號） | 已實作 | `FormulaExpression`（自寫遞迴下降解析器，沒有 eval）、`FormulaApplier`；寫入時計算。**沒有 IF、沒有比較運算** |
| 子表加總（SUM） | 部分完成 | `FormulaApplier.RefreshParentsAsync`。只有 SUM，沒有 COUNT；母表重算**不在同一交易**，子表寫成功、母表重算失敗時會不一致 |
| 公式設定修改 | 尚未實作 | `Expression` 建立後不可改，沒有修改公式後重算的流程 |
| 公式前端預覽 | 已實作 | `formula.js`（前端另寫一套運算），與後端不是共用邏輯 |
| InlineCell 格子編輯 | 部分完成 | 雙擊或按鉛筆圖示，Enter/點外面儲存、Esc 取消；409 時整頁重載並**丟掉輸入**。沒有選取格、方向鍵、Tab、儲存狀態、同筆依序儲存、Link 編輯、新增列、貼上、欄寬 |
| 批次建欄 | 部分完成 | `TableManagement.AddFieldsAsync` 逐欄呼叫 `AddFieldAsync`，**不是交易**；中途失敗會留下前面的欄位 |
| 顯示名稱（Link 顯示哪個欄位） | 部分完成 | 前端固定用目標表第一個文字欄，不可設定 |
| 篩選／排序 | 部分完成 | 單一欄位等值篩選、依建立／修改時間排序；沒有多條件、沒有依欄位排序 |
| 檢視保存 | 部分完成 | 只有「顯示欄位」存在瀏覽器 `localStorage`，不是共用檢視 |
| 報表、條件格式 | 尚未實作 | |
| 單筆表單排版 | 尚未實作 | |
| 簽核 | 尚未實作 | |
| 自動化 | 尚未實作 | |
| 批次寫入 API | 尚未實作 | README 明載「不提供批次寫入」 |
| Excel 匯入建新表 | 已驗證 | `TableImport`、`XlsxGridReader` 與測試 |

文件與程式不一致處：README 說「Link 與 Lookup 不在格子裡編輯」與現況一致；ARCHITECTURE 把 `FormulaApplier` 列為寫入步驟屬實，但沒有提到母表重算缺少交易。

## 1. 本週工作包

| 工作包 | 內容 | 狀態 |
|---|---|---|
| A | 試算表式編輯、批次輸入、貼上、批次交易 API | 已驗證（見第 3 節） |
| B | 批次建欄、關聯精靈、明細精靈、表單排版 | 已驗證（表單排版設計器**尚未實作**，見第 5 節） |
| C | 公式（IF）、共用計算、跨表 SUM／COUNT、交易化重算 | 已驗證（見第 6 節） |
| D | 共用檢視（多條件篩選、欄位排序）、報表、條件格式 | 未開始 |
| E | 單關卡簽核、同筆自動化 | 未開始 |
| 文件 | README、ARCHITECTURE、DEMO、TODO_NEXT、CODE_WALKTHROUGH | 已建立，隨每包修正 |

## 2. 工作包 A 計畫

後端：

1. `IUnitOfWork`：Application 定義、Infrastructure 以 EF Core 交易實作；單筆寫入與母表重算放進同一交易。
2. `POST /api/tables/{tableId}/records/batch`：建立與更新混合，上限 200 列；先全部驗證，再在單一交易寫入；`dryRun` 只回逐列錯誤。
3. 權限沿用 `EditRecords`，viewer 收到 403。

前端：

1. `grid.js`：選取移動、Excel TSV 解析、貼上對應、儲存佇列（純邏輯，可測）。
2. `DataGrid.vue`：選取格、編輯器、Tab／Enter／Esc、儲存狀態、409 重新套用、欄寬、固定表頭、新增列草稿、貼上預覽。
3. `RecordList.vue` 改用 `DataGrid.vue`；保留「開啟」按鈕進入整筆。

## 3. 工作包 A 結果

### 已完成

| 項目 | 實作位置 |
|---|---|
| 交易抽象 | `Application/Abstractions/IUnitOfWork.cs`、`Infrastructure/Persistence/EfUnitOfWork.cs`；`PostgresTableRepository.UpdateAsync` 在外層已有交易時沿用 |
| 單筆寫入與母表重算同一交易 | `RecordManagement.CreateAsync／UpdateAsync／DeleteAsync` 改走 `WriteNewAsync`／`WriteUpdateAsync` |
| 批次 API | `POST /api/tables/{tableId}/records/batch`（`RecordsController.Batch` → `RecordManagement.BatchAsync`）。上限 200 列；先逐列驗證、再單一交易寫入；`dryRun` 只驗證；422 `batch_validation_failed`、409 `batch_version_conflict` 帶 `rows[].index` |
| 格線 | `components/DataGrid.vue`、`components/GridEditor.vue`、純邏輯 `grid.js` |
| 貼上預覽 | `components/PastePreview.vue`：前端解析型別 → 後端 dryRun → 確認後批次寫入 |
| 列表 | `RecordList.vue` 改用 DataGrid；依建立時間遞增排序（存檔後列不跳動）；每頁 50 筆 |
| 本機啟動 | `scripts/run-local.ps1`（臨時 PostgreSQL + 關閉登入 + 範例資料） |
| 既有缺陷修正 | `Program.cs`：關閉登入時在全新資料庫啟動會因先插入 workspace、後套 migration 而失敗；改為先 migrate |
| 測試穩定 | `Infrastructure.Tests/AssemblyInfo.cs` 關閉測試平行，消除首次 migration 競態 |

### 已驗證

- 後端：Application 72、Infrastructure 27（新增 `BatchRecordTransactionTests` 4 個：成功提交、驗證失敗不寫入、**寫第二列時失敗第一列也回復**、過期版本 409）、WebApi 55（新增 5 個：dryRun 不寫入、逐列錯誤、批次大小、批次 409、viewer 403）。
- 前端：`npm test` 36（新增 `grid.test.js` 16 個：TSV 解析、型別轉換、貼上對應、伺服器錯誤合併、選取移動、同筆依序儲存、過期資料不覆蓋）；`npm run build` 成功。
- 瀏覽器實測：`tablemint-web/e2e/grid.e2e.mjs`（Edge 無頭模式）14 個步驟全部通過，見第 4 節。

### 規則與決策

- Enter 存檔後往下一列；Tab／Shift+Tab 等存檔成功才左右移動；失敗時留在原格。
- 直接打字（文字、數字）會開始編輯並帶入第一個字；Delete 清空非必填格。
- 單擊只選取。整筆檢視改由列首「⤢」進入；Link 格子內的「↗」才開啟連結資料。
- 409：該格保留輸入並標紅，上方出現「載入最新版本並重新套用我的輸入」或「放棄我的輸入」。重新套用只送出這一格，不覆蓋別人改的其他欄位。
- 貼上：既有列的空白格代表清空；新列的空白格代表不填。Link、Lookup、Formula 第一版不能貼上，預覽會標示原因。
- 欄寬存在瀏覽器 `localStorage`（`tablemint.column-widths.{tableId}`），屬個人偏好，不進資料庫。

### 尚未驗證或已知問題

- 角色為 viewer 的**介面**未實測（本機展示模式關閉登入，所有人都是 admin）。後端 403 已由測試證明；前端在 viewer 時不顯示草稿列、不進入編輯。
- 子表（`SubtablePanel.vue`）仍使用舊的 `InlineCell`，沒有改成新格線。
- 貼上不支援 Link（需要以名稱比對目標資料，留到下一階段）。
- 分頁時，草稿列新增的資料若不在目前頁，只提示「新資料在最後一頁」。

## 4. 手動驗收（可重現）

1. `powershell -ExecutionPolicy Bypass -File scripts/run-local.ps1`，開 <http://localhost:5080>。
2. 進「客戶名單」：單擊「姓名」第一格 → 不會跳出視窗，格子出現綠框。
3. 按 Enter，改名，按 Tab → 格子短暫出現「儲存中…」再顯示 ✓，選取移到「電話」。重新整理後值仍在。
4. 雙擊同格，輸入後按 Esc → 值不變。清空必填欄按 Enter → 編輯器下方顯示紅字，輸入保留。
5. 另開分頁改同一筆的「常用縣市」，回原分頁改「姓名」→ 出現衝突列；按「載入最新版本並重新套用我的輸入」→ 兩個修改都保留。
6. 底部「＋ 在這裡輸入新資料」只填姓名按「建立這一列」→ 提示缺「電話」；補上後建立成功。
7. 從 Excel 複製兩列兩欄（姓名、電話），點草稿列第一格按 Ctrl+V → 預覽顯示「新增 2 筆」→ 確認貼上。
8. 在「性別」欄貼上不存在的選項 → 預覽標紅且「確認貼上」不能按。
9. 拖曳欄位標題右緣調整欄寬，重新整理後寬度保留。
10. 「訂單主檔」的「客戶」格按 Enter → 出現搜尋選單，方向鍵選取後 Enter 儲存；「客戶姓名」（帶入）立即更新。
11. 「訂單明細」的「小計」（公式）雙擊 → 提示由系統計算，不能修改。

自動化版本：

```powershell
cd tablemint-web
$env:PLAYWRIGHT_CORE="$env:LOCALAPPDATA\TableMintTools\e2e\node_modules\playwright-core"
node e2e/grid.e2e.mjs http://localhost:5080
```

## 5. 工作包 B 結果

### 已完成

- **批次建欄是交易**：`TableManagement.AddFieldsAsync` 包進 `IUnitOfWork`，逐欄沿用單欄驗證；任何一欄失敗，前面已建的欄位一起回復。上限 50 欄（`too_many_fields`）。
- **顯示欄位可設定**：`tables.DisplayFieldId`（migration `20261030120000_AddTableDisplayField`，可為 null；回復＝`dotnet ef database update 20261015073000_AddFormulaFields` 或直接 drop 欄位，不影響 records）。`PATCH /api/tables/{id}` 接受 `displayFieldId`；刪除該欄位時自動清回 null。前端 `displayFieldOf` 先用設定值，否則第一個文字欄。
- **新增欄位對話框**（`AddFieldDialog.vue`）四個分頁：
  - 一般欄位（`BatchFieldForm.vue` + `FieldDraftRows.vue`）：多列、貼上多行或 Excel 標題列、上移／下移／移除、同名與單選缺選項即時提示、識別碼自動產生（`fieldBatch.js`）。表內已有資料時不提供必填（避免缺預設值整批失敗）。
  - 連結其他資料表（`RelationWizard.vue`）：選表 → 選顯示名稱 → 勾選帶入欄位 → 用真實資料預覽 → 一次送出 Link＋Lookup（`/fields/batch`，Lookup 以 `lookupSourceFieldKey` 指向同批的 Link）。畫面說明帶入是「即時顯示，不是複製」。
  - 明細表（`DetailWizard.vue`）：建立新表，第一欄是必填 Link 指回母表；之後在母表詳細資料下方直接增刪改明細（沿用 `SubtablePanel`，Link 欄自動隱藏）。
  - 進階：原本的單欄表單（公式、帶入）。
- **表頭「⋯」欄位設定**（`FieldSettingsDialog.vue`）：改名稱、左右移、設為代表一筆資料的欄位、修改公式、刪除。取代 A 階段暫時對應的改名對話框。
- `scripts/run-local.ps1` 加 UTF-8 BOM，Windows PowerShell 5.1 才能解析中文註解。

### 已驗證

- Infrastructure（真 PostgreSQL）新增 3 項：Link＋Lookup 同批建立；第三欄失敗時前兩欄與 Version 都回復；顯示欄位寫入後重讀仍在、指定別表欄位被拒。
- 前端 `fieldBatch.test.js` 6 項。
- 瀏覽器 `e2e/fields.e2e.mjs` 8/8：後端批次失敗不留欄位、貼上建欄與排序、關聯精靈預覽與建立、Link 選單顯示指定名稱且帶入欄即時出現、表頭改名與移動、明細表精靈與母表內明細區、重新整理後仍在。

### 尚未實作或已知問題

- **單筆表單拖拉排版設計器尚未實作**（需新的版面設定儲存，排在 D/E 之後，見 TODO_NEXT.md）。
- 關聯精靈的「顯示名稱」是改目標表的設定，與建立欄位是兩個請求；建立欄位失敗時顯示名稱的變更會保留（無害，畫面會說明）。
- 精靈不支援連到自己這張表（自我關聯）。

## 6. 工作包 C 結果

### 計算策略（決策）

- **公式在寫入時計算並存進 data**（沿用既有設計）。理由：列表、排序、篩選、報表可以直接讀 jsonb，不必每次讀取都重算；代價是公式或來源改變時要主動重算。Lookup 維持讀取時計算（顯示用，不存）。
- 計算順序：使用者輸入 → 驗證 → 子表統計（SUM／COUNT）→ 帶入數字 → 公式依相依順序（拓撲排序，循環即拒絕）→ 寫入 → 重算引用它的母表（深度上限 8）。全部在同一個交易。

### 已完成

- `FormulaExpression` 新增比較（`= <> != < <= > >=`，成立為 1）、`IF(條件, 是, 否)`（只算選到的分支）、`ROUND(值, 位數)`（四捨五入、遠離零、最多 10 位）、巢狀深度上限 50、溢位回報 `formula_overflow`。仍是自寫語法樹，沒有 eval。
- **COUNT**：統計明細表時，「來源欄位＝連結欄位本身」代表數筆數，不需要新資料欄位。新增、修改連結、刪除明細都會重算。
- **修改公式並重算**：`PUT /api/tables/{id}/fields/{fieldId}/formula`（ManageSchema）。驗證與建立時相同（語法、引用、自我與循環引用），在同一個交易更新定義並逐頁重算所有資料、連帶更新母表；任何一筆失敗（例如除以零）就全部回復，舊公式與舊值保留（`formula_recompute_failed`）。
- **共用計算邏輯**：前端不再自行計算公式。
  - `POST /api/tables/{id}/records/preview`（EditRecords）：表單輸入時用 `FormulaApplier.ApplyAsync` 試算，不寫入。
  - `POST /api/tables/{id}/formulas/preview`（ManageSchema）：設計公式時檢查語法，用前幾筆資料試算。
- **公式編輯器**（`FormulaEditor.vue`、`formulaText.js`）：畫面顯示 `[數量] * [單價]`，點欄位與符號按鈕插入；儲存時才換成內部識別碼。錯誤訊息翻成中文。
- 原 `formula.js`（前端自寫的計算）已不再被引用；檔案屬於開工前的未提交修改，**保留未刪**，待你確認後可刪。

### 已驗證

- Application：`FormulaExpressionTests` 擴充為 21 項（比較、IF、ROUND、IF 避開除以零、空白條件、溢位、拒絕不支援的函式與過深巢狀）。
- Infrastructure（真 PostgreSQL）新增 4 項：修改公式重算兩筆；除以零時公式與值都不變；改成循環引用被拒；COUNT＋SUM 在新增、改連結、刪除後都正確。
- WebApi 新增 2 項：預覽用伺服器計算且不寫入、語法錯誤回報；viewer 不能改公式（403）。
- 前端 `formulaText.test.js` 5 項。
- 瀏覽器 `e2e/formula.e2e.mjs` 6/6：點選組公式並即時試算、錯誤提示、建立後值正確、表單修改數量時伺服器預覽（不存檔）、表頭修改公式重算 2 筆、會除以零的修改被整批拒絕。

### 已知限制

- 統計明細表（rollup）建立後不能改設定，只能刪除重建。
- 引用的欄位被停用時，公式會把它當空白；刪除被引用欄位會被擋（`formula_source_in_use`）。
- 重算是同步的；資料量很大（上萬筆）時請求會久，尚未做背景工作。

## 7. 目前測試總覽（2026-10-30）

| 項目 | 結果 |
|---|---|
| `dotnet build TableMint.slnx` | 0 警告、0 錯誤 |
| Application.Tests | 89/89 |
| Infrastructure.Tests（臨時叢集） | 34/34 |
| WebApi.Tests | 57/57 |
| 前端 `npm test` | 47/47 |
| 前端 `npm run build` | 成功 |
| 瀏覽器 E2E（本機 Edge） | grid 14/14、fields 8/8、formula 6/6 |

E2E 會在本機展示資料庫建立名為「B驗收…／C驗收…／廠商…」的測試表；那是臨時叢集裡的資料，不影響其他環境。

## 最後完成項目與下一步

- 最後完成：工作包 B（缺表單排版設計器）、工作包 C，與上述驗證；交付文件已完成：README（重寫）、ARCHITECTURE（重寫並併入原 GLOSSARY，GLOSSARY.md 已刪除）、DEMO、TODO_NEXT（含 AI 提案與給教授的問題）、CODE_WALKTHROUGH（22 題問答）。
- 下一步：工作包 D——新增 `views` 資料表（migration），在 `PostgresRecordRepository.QueryAsync` 加入多條件 AND 篩選與依欄位型態排序，再做報表彙總 API；設計要點見 TODO_NEXT.md 第 2 節。之後 E（簽核、自動化，見 TODO_NEXT.md 第 3 節）。

## D1 表單排版（2026-10-31）

- 已完成：固定兩欄格線拖拉／按鈕排序、單欄／雙欄寬度、區塊標題、沿用 RecordForm 的即時預覽與正式表單顯示。管理者在「表單排版」分頁保存；讀取者皆使用保存版面。
- 保存：PUT /api/tables/{id}/form-layout，{items:[{fieldId,width},{title,width:2}],expectedVersion}，回完整 TableView。新增 nullable FormLayout jsonb migration 20261031090000_AddFormLayout；只增加 Table Version，不改 SchemaVersion、FieldKey、欄位 Position、Record 或列表設定。
- 驗證：欄位須同表且啟用、不得重複；寬度 1/2，標題非空且最多 200 字／50 段。400 無效設定、403 editor/viewer、404 異工作區、409 版本過期。失敗保留草稿，409 可明確放棄草稿載入最新設定。
- 本次測試：Application 89/89、Infrastructure 36/36、WebApi 58/58、前端 49/49；前後端編譯通過。真 PostgreSQL 驗證保存、版本鎖、資料不變、模型與 snapshot 一致。
- 瀏覽器：e2e/layout.e2e.mjs，Edge 實際拖拉、預覽、保存、重整、衝突、正式單筆顯示均通過（4 組）。初次 Edge 在沙箱內無法啟動，授權外執行；腳本拖拉起點及開啟按鈕定位修正後全過。
- 限制：新增欄位自動附加；停用／刪除欄位不顯示。衝突不自動合併兩份排版。viewer 真實登入 UI、Docker Compose 尚未驗證。
- 下一步：D2 共用檢視，後端多條件 AND、型別比較／排序、保存顯示欄位與順序，再進行 D3。

## D2 共用檢視（2026-10-31）

- 已完成：AND 多條件（最多 20）、型別適用比較、最多 10 個欄位排序、名稱／條件／排序／顯示欄位與順序保存、修改／另存／刪除。admin/editor 管理、viewer 使用，工作區共用。
- 後端：POST records/query 驗證 FieldId 與型別，PostgresRecordRepository 使用參數化 SQL，在分頁前篩選排序；空值最後，Id 穩定排序。views 資料表透過 20261031100000_AddSavedViews migration 新增；修改與刪除有版本鎖。
- 已驗證：Infrastructure 38/38（新增跨頁數字排序、AND、特殊字元、空值、隔離、非法條件、檢視往返與版本衝突）；Application 89/89；WebApi 58/58（含檢視寫入 viewer 403、查詢與檢視異工作區 404）；前端 50/50、Vite build；瀏覽器 views.e2e.mjs 3 組通過。
- A–C 本次瀏覽器回歸：grid 14/14、fields 8/8、formula 6/6 通過。
- 限制：Lookup 可顯示但不能篩選排序；Link 條件第一版輸入資料 Id；選擇檢視不記住個人最後選擇，重新整理後可再選共用檢視。ne 不包含 null；空值需明確用 empty。失效欄位條件回 400，需修正檢視。
- 下一步：D3 報表聚合全部符合條件資料、分類長條圖與條件格式。

## D3 報表與條件格式（2026-10-31）

- 已完成：筆數、數字／公式加總、文字／日期／單選／Link 分組、長條圖；沿用目前檢視及搜尋條件，聚合全部符合資料。條件格式支援數字低於／高於門檻，在共用檢視 Definition JSONB 保存，不需新 migration。
- 已驗證：Application 89、Infrastructure 39、WebApi 58、前端 51 全通過，前後端建置成功；views.e2e.mjs 擴充為 5 組通過，確認 56 筆加總 2100、56 組圖表、醒目格式、0 筆狀態。
- 報表使用單一 SQL statement 取得所有分組，總計由完整分組算出，避免總計／分組不同快照。超過 200 組回 400，無部分結果。載入／無資料／錯誤均有 UI。
- 限制：Link 分組顯示 Id，未保存報表的分組／加總選擇；負數長條以絕對值長度、紅色及數值標示，並明示圖例。viewer 真實登入 UI、Docker 仍未驗證。
- 下一步：E1 單關卡簽核，交易內保護狀態與子表寫入。

## E1 單關卡簽核（2026-11-01）

- 已完成：草稿→待審→核准／退回，退回可修改再送；editor/admin 可提交、admin 可審核，可自審。每次轉換記錄 actor、UTC 時間與意見，退回必填意見。
- 保存：records.Approval nullable jsonb（migration 20261031110000_AddApproval），不在 Data 裡；轉換增加 Record Version。一般欄位 API 不能寫簽核狀態。
- 鎖定：待審／核准不能改或刪，子表新增、更新、刪除、搬移都檢查新舊 Link 及祖先。PostgresRecordRepository 的寫入入口與簽核共用工作區 advisory transaction lock；同時審核只成功一次。會影響資料的 schema 變更也檢查受影響 records。
- 已驗證：Application 89、Infrastructure 41、WebApi 58 通過；前端建置通過；approval.e2e.mjs 實際提交、鎖定、退回、再送、核准與刷新後 4 筆歷史通過。新增 API 角色測試再驗證中。
- 限制／決策：第一版所有資料皆可送審，未做逐表啟用或指定個別審核人；管理者為審核角色，允許自審。核准後不可重新開啟；Link 都按母資料參照保守鎖定（不是只有 UI 明細）；祖先最多 16 層。工作區內寫入序列化，效能尚未負載驗證。
- 下一步：E2 有限同筆自動化，再修子表舊編輯器衝突。

## E2 有限自動化（2026-11-01）

- 已完成：資料新增／一般欄位值改變觸發，eq/gt/lt/empty AND 條件，同筆一般欄位常數更新，可啟用／停用、修改，管理者管理規則，讀者可查紀錄。每表最多 50 規則、每規則 10 條件與 10 動作。
- 寫入順序：既有驗證→AutomationEngine（原始使用者輸入決定條件／觸發，每規則最多一次）→公式→既有 repository／簽核鎖→母表重算。規則不遞迴觸發，不能寫 Formula／Lookup／簽核狀態。
- 保存：migration 20261101090000_AddAutomations 新增 automation_rules、automation_logs；規則有版本鎖。規則失敗略過該規則且保留錯誤；紀錄與資料同交易，整體寫入回復時紀錄也回復，不留下假成功。
- 已驗證：Infrastructure 43/43（含觸發、條件、停用、防循環、公式、錯誤記錄、跨工作區、批次紀錄回復、簽核不可繞過），WebApi 58/58；前端建置；automation.e2e.mjs 實際 UI 建規則、表單觸發、成功紀錄、停用與刷新通過。
- 限制：動作為固定值／清空，不支援算式、外部系統、跨表或排程；執行依 Rule Id，條件只看原始使用者輸入，不看前一條規則產生的值。規則錯誤紀錄只隨成功提交的資料保存；整體交易失敗由 API 回報，不另開交易寫紀錄。UI 最近 100 筆，未做紀錄保留期限管理。
- 下一步：修正子表舊編輯器輸入遺失，完整回歸與文件一致性整理。

## 2026-11-01 整合修正與環境驗證

- 子表 InlineCell 遇到型別錯誤、伺服器錯誤與版本衝突保留 raw 輸入；明確重套用／修改／放棄。明細表單也保留草稿並只 PATCH 修改欄位。subtable-conflict.e2e.mjs 2 組真實版本衝突通過，另一人更新的數量保留。
- viewer.e2e.mjs 使用真實工作區 viewer 會員及 Development 的既有測試認證，UI 無新增／刪除／排版／送審／規則保存控制，API 寫入 403。只替換外部 Authgear 初始化，沒有驗證外部登入。
- Docker：既有 tablemint 專案在 8080，未動它；另以 tablemint-verify-20261101、專用 volume、127.0.0.1:18080 驗證 Dockerfile、Compose、PostgreSQL 17 健康、全新 migration、4 張範例表及 API。重建沿用該驗收 volume，無資料庫重置。
- 環境問題已排除：沙箱 Vite 無法讓外部瀏覽器連線，改以授權本機程序啟動；舊驗收 API 鎖住 DLL 導致一次 build 失敗，停止該本次程序後重跑成功。不是功能測試通過的替代說法。
- 最終回歸完成：後端全套 89+43+58 通過、前端 51 通過；新增自我 Link 簽核後針對 ApprovalTests 3/3 通過，最終 Compose 映像八套瀏覽器回歸全部通過，詳見本文件首節。
