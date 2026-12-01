# TableMint 架構

這份文件說明「資料怎麼存、怎麼算、誰能改」，以及要開哪些程式追一條操作路徑（第 16 節）。現況與下一步見 [ROADMAP.md](../ROADMAP.md)。

## 1. 定位

TableMint 是通用的無程式碼資料平台（類似 Ragic、Airtable）。使用者自己定義「資料表」與「欄位」，系統不為每張使用者的表執行 `CREATE TABLE`：欄位定義存在關聯表 `fields`，每筆資料的內容存在 PostgreSQL `records.data`（jsonb）。採購、庫存、客戶、訂單只是範例資料，程式裡沒有任何寫死的業務表。

## 2. 執行時

```mermaid
flowchart TB
  subgraph browser [瀏覽器]
    Vue[Vue 工作台 tablemint-web]
    Swagger[Swagger UI]
  end
  Authgear[Authgear 簽發 JWT]

  subgraph host [TableMint.WebApi 單一程序]
    JWT[JwtBearer 或本機免登入]
    WS[WorkspaceResolutionMiddleware 角色]
    API[Controllers: Tables Fields Records Imports Workspaces Members JobRoles Dashboards Presets Templates Demo]
  end

  subgraph app [TableMint.Application]
    UC[TableManagement RecordManagement TableImport]
    Rules[DynamicValidator LinkTargetValidator FormulaApplier FormulaExpression LookupReader]
    UoW[IUnitOfWork 交易邊界]
  end

  Domain[TableMint.Domain Table FieldDefinition Record]
  Infra[TableMint.Infrastructure EF Core Npgsql EfUnitOfWork]
  PG[(PostgreSQL jsonb)]

  Vue -->|HTTP + X-Workspace-Id| JWT
  Swagger --> JWT
  Vue -.->|登入| Authgear
  Authgear -.->|JWT| JWT
  JWT --> WS --> API --> UC --> Rules
  UC --> UoW
  Rules --> Domain
  UC --> Infra --> PG
```

| 層 | 職責 | 不做什麼 |
|---|---|---|
| Vue 工作台 | 畫面、即時提示、預覽。`api.js` 每個請求帶 token 與 `X-Workspace-Id`，把錯誤碼翻成中文 | 不做最終驗證，不自己算公式 |
| WebApi | HTTP、授權政策、Problem Details 錯誤格式、啟動時套用 migration | 不寫業務規則 |
| Application | 使用案例：驗證、計算、交易邊界 | 不碰 HTTP 與 SQL |
| Domain | `Table`、`FieldDefinition`、`Record` 與不變條件（FieldKey 不能改；型別只能經 FieldConversion 整欄轉換；Version 遞增） | 沒有資料庫或 HTTP 相依 |
| Infrastructure | EF Core repository、jsonb 查詢、樂觀鎖、交易實作 | 不做業務判斷 |

專案參考：`Domain ← Application ← Infrastructure`，`WebApi` 參考 Application 與 Infrastructure；前端只透過 HTTP。

### 匯入關聯與批次匯出

`ImportRelations` 以現有 TableManagement／RecordManagement 讀取工作區完整資料，產生版本指紋與配對統計；套用時在 IUnitOfWork 內取得工作區鎖、重新核對指紋、建 Link 欄，再只更新連結值。失敗由外層交易完整回復。預覽及套用端點要求 ManageSchema。

**冪等重試**：`POST /api/tables/import` 與 `/api/imports/relations/apply` 可帶 `operationId`。`TransferExecution` 在同一 IUnitOfWork 內先取工作區寫入鎖，再查 `transfer_receipts`（主鍵 TenantId＋OperationId，存 Kind、請求 SHA-256 與結果 TableId）。找到相同內容即回傳原資料表，不重建、不重寫連結值；內容不同回 409 `transfer_operation_changed`，結果表已刪回 409 `transfer_result_removed`。收據與建表／套用同交易寫入，收據失敗整批回復，可用同鍵重試。未帶鍵的舊呼叫行為不變。收據沒有保留期限，按工作區隔離。

### 收件匣（2026-11-28，示範版）

員工貼上客戶的 LINE 訊息，系統整理成「對既有紀錄的變更提案」，人確認後才寫進帳本。程式在 `Application/Inbox`，端點 `api/inbox`（`InboxController`）。

- **設定**：`inbox_settings`（一個工作區一份，jsonb）寫明哪張表是往來對象、訂單、訂單明細、品項，以及各用哪些欄位（訂單狀態的「未出貨」「取消」選項、明細的數量與備註、品項的別名欄與「可出貨」欄），另附示範訊息。程式只認這份設定，不寫死業務表。進銷存範本套用時寫入（`TemplateInbox`；工作區已有設定且四張表都在時不覆蓋）；`PUT api/inbox/settings` 也能設，會驗證表與欄位型別。
- **流程**：`InboxManagement.SubmitAsync` → `IInboxInterpreter.UnderstandAsync`（只看訊息：拆句、事件類型下單／改單／補送／取消／不變／無關、品項說法、數量、日期）→ `InboxCandidateSearch`（程式，不是 AI：往來對象依來源或訊息裡的名稱與簡稱；該對象未出貨的單最多 10 張附明細、最近出貨 3 張；每個說法先套別名規則，再比對品項名稱與別名欄）→ `IInboxInterpreter.DecideAsync`（只看候選：唯一候選才直接對到，多個列出讓人選，缺資訊提問）→ 存成 `inbox_items.Proposal`。每一項提案帶依據的原文、候選與理由；改單附當下明細的數量與版本快照（`Known`）。
- **判斷者**：目前是 `SimulatedInboxInterpreter`（以規則模擬，畫面寫「模擬 AI（規則）」）；換成真正的模型只要在 Program.cs 換掉 `IInboxInterpreter` 的註冊。介面只交給它訊息與少量候選。
- **試寫**：`POST items/{id}/preview` 照人的選擇組成寫入計畫（`PlanAsync`：新訂單 → 訂單表；加明細、改數量 → 明細表；取消 → 訂單狀態），在交易裡用 `RecordManagement.BatchAsync` 真的寫一次（驗證、版本、計算、規則都相同，也能跨表：明細連到剛建的新單），讀出品項「可出貨」前後的變化，再丟例外整筆回復。這比單表的 dryRun 多了跨表與影響，但會短暫取得工作區寫入鎖。
- **確認**：`POST items/{id}/confirm` 在同一個交易裡取鎖、核對訊息版本與狀態、重新組計畫（改單的明細版本與分析時不同、訂單已不是未出貨就回 409 `inbox_stale`）、寫入、存規則、把訊息標成已寫入並記下寫了哪些資料（`Written`）。寫入時 `ChangeAmbient.Use("inbox", "inbox:{訊息 Id}")`，所以 `record_changes` 的來源是「收件匣」、`SourceRef` 連回這則訊息；連鎖重算也帶同一個出處。
- **別名規則**：`inbox_alias_rules`（說法 → 任一張表的某筆資料，可限定某個往來對象；同說法、同表、同範圍只留一條）。人在提案上選定品項並勾「記住」時，於確認的交易內存下；找候選時先套這個對象的規則，再套全部適用的。`GET/DELETE api/inbox/rules`（整理規則屬於建置，只有管理者）。
- **權限**：看收件匣要 ReadData；貼上、重新分析、試寫、確認、不處理要 EditRecords（確認時勾「記住」順手存規則，所以可編輯的人也能新增規則）；列出與刪除說法規則、設定要 ManageSchema。所有寫入走一般的批次寫入，不另開捷徑。
- **前端**：使用端上方「收件匣」區（工作區有設定才出現，`#inbox`、`#inbox-{Id}`）；「說法規則」在建置端（`#rules`，同一個 `InboxArea` 以 `mode="rules"` 顯示），`InboxArea.vue` 與純邏輯 `inbox.js`；修改紀錄的「收件匣（看原始訊息）」連回那一則。
- **限制**：批次寫入沒有刪除，所以「只取消某一項」不提議（會提問）；新單號沿用既有單號格式取最大值加一（只看最近 5000 張、不含回收區）；沒有照片、附件與真正的模型。

### 應用範本中心

範本以宣告式資料寫在 `TableMint.Application/Templates`：`TemplateCatalog`（訂單管理、維修工單、活動報名）列出資料表、欄位（一般／Link／Lookup／公式／子表加總或計數）、預設檢視與虛構範例資料；不另建資料庫表或 migration。`GET /api/templates` 回傳預覽（欄位白話類型、連結、檢視、範例筆數，名稱已含衝突編號），`POST /api/templates/{key}/apply {operationId, includeSampleData}` 由 `TemplateCenter` 經 `TransferExecution.ExecuteAsync`（kind=`template`）執行：同一交易內取工作區寫入鎖 → 依目前表名決定編號（任一名稱重複時整組加同一個最小可用「 N」，忽略大小寫與前後空白）→ 依序呼叫 `TableManagement.CreateAsync／AddFieldAsync`（Lookup 在連結建好後補，第一個加總欄位起的欄位延到子表建立後補，保持欄位順序；Lookup 讀的欄位也是延後才建的〔例如明細帶入商品的可出貨〕就等它建好再補，排在那張表最後）→ `SavedViewManagement.SaveAsync` → `RecordManagement.CreateAsync` 寫範例資料（連結值以範本內參照換成新 Id）。任何一步驗證失敗或收據寫入失敗整組回復；同鍵重送回傳第一次的主表，內容不同回 409。兩支 API 都需 ManageSchema。`DemoDataSeeder`（啟動種子、新工作區勾選範例、`/api/demo/orders`）改用同一引擎建立「訂單管理」，但已有同名表時維持不建立、不加編號。

`WorkbookExport` 使用 PostgreSQL repeatable-read 交易，以 RecordManagement 分頁讀取一致快照，再由 ClosedXML 輸出多工作表。端點要求 ReadData，每表均經租戶篩選。上限 20 表與合計十萬筆，超限回驗證錯誤。文字不指派 FormulaA1；數字與計算欄寫數字格、日期寫日期格（yyyy-mm-dd）、單選寫選項名稱、Link 寫對方資料的名稱（`Application/Records/RecordLabels`：代表欄位，否則第一個文字欄；沒有名稱時寫 Id），Lookup 使用顯示值，所以匯出的檔案可直接再匯入。前端入口：資料表工具列「更多 → 匯出 Excel」（單張）與首頁「全部匯出 Excel」。

**匯入到既有資料表（流程七）**：資料表目錄的 ▾ 選單「匯入資料…」→ RecordList → `RecordImportPanel`（純邏輯 `rowImport.js`：依名稱自動對欄位、錯誤轉白話）。`RecordImportController`（EditRecords）`POST /api/tables/{id}/import-rows/file` 讀檔（與 `/api/imports/preview` 共用 `ImportsController.ReadPreviews`），`POST /api/tables/{id}/import-rows {fieldIds, rows, dryRun, operationId}` → `Application/Imports/RecordImport`：檢查對應（啟用、可寫、不重複）→ 逐格轉換（文字原樣；數字與日期沿用 `FieldConversion.Convert`；單選比對啟用中的選項名稱或值；連結以 `RecordLabels` 建「名稱→Id」表，找不到 `link_not_found`、同名多筆 `link_ambiguous`）→ `RecordManagement.ImportRowsAsync`（與 BatchAsync 同一個 `BatchCoreAsync`：預設值、驗證、公式試算、工作區鎖、單一交易；上限 `MaxImportRows` 2000、修改紀錄來源 import）先 dryRun，轉換錯誤與驗證錯誤合併成 `batch_validation_failed`（Index 換回檔案列號），全部沒問題才經 `TransferExecution.ExecuteAsync(kind "rows")` 正式寫入。空白列略過、空白格不送（讓預設值生效）。讀檔上限 `SpreadsheetPreviewBuilder.MaxDataRows` 2000 列、40 欄。

## 3. 資料模型

### 3.1 畫面上的「資料表」不是資料庫的 CREATE TABLE

| 使用者看到 | 資料庫裡 |
|---|---|
| 一張資料表「客戶名單」 | `tables` 一列 |
| 欄位「電話」 | `fields` 一列（`FieldKey`、`Type`、驗證規則、`Position`） |
| 一筆客戶資料 | `records` 一列，內容在 `Data` jsonb：`{"f3a9…": "02-1234"}` |

| 資料表 | 保存 | 重點約束 |
|---|---|---|
| `workspaces` / `workspace_members` / `workspace_invitations` | 工作區、成員角色、邀請；`workspaces.DeletedAt`／`DeletedByUserId` 有值＝已刪除（可還原） | 成員主鍵 `(WorkspaceId, UserId)` |
| `tables` | 資料表中繼資料、`DisplayFieldId`、`FormLayout` jsonb、`ApprovalEnabled`（需要簽核，預設 false）、`HiddenTotalFieldIds` uuid[]（底部不顯示合計的欄） | `TenantId` → workspaces；`Version` 樂觀鎖 |
| `fields` | 欄位定義；`RollupOptions` jsonb（統計方式、條件、期間，見 4.4） | 同表 `FieldKey` 唯一；Link／Lookup／Rollup 以欄位 Id 互相指向（條件欄位在 jsonb 裡，由應用層保護） |
| `records` | 動態內容、獨立 Approval jsonb | `Data` jsonb + GIN 索引；`Version` 樂觀鎖；軟刪除 |
| `field_presets` | 常用欄位範本 | 屬於工作區 |
| `dashboards` | 頁面（原儀表板）：`Name`、`Widgets` jsonb（區塊）、`RoleIds` uuid[]（給哪些職務看，空＝全部）、`Position`（工作區共用的順序，新頁面排最後） | `Version` 樂觀鎖 |
| `job_roles` | 職務（倉管、出貨……）：`Name`、`CanOpenTables` | 同工作區名稱唯一；`Version` 樂觀鎖；工作區刪除時一起刪 |
| `workspace_member_job_roles` | 成員與職務（多對多） | 主鍵 `(WorkspaceId, UserId, JobRoleId)`；成員或職務刪除時一起刪 |

為什麼用 jsonb 而不是每張表 DDL：新增欄位不需要鎖表或改結構、不同工作區互不影響、migration 只有系統本身的幾張表。代價是型態檢查要在應用程式做（`DynamicValidator`），以及跨欄位的資料庫約束（例如唯一值）不能直接用 SQL 約束表達。

### 3.2 欄位型態與儲存

| 型態 | `records.data` 存什麼 | 誰寫入 |
|---|---|---|
| Text | 字串；可設長度、Email 格式 | 使用者 |
| Number | JSON number；整數或小數（C# `decimal`）、可設上下限 | 使用者 |
| Date | `YYYY-MM-DD` 字串，不含時間與時區 | 使用者 |
| SingleSelect | 選項的不可變 `value`；畫面顯示可改的 `label` | 使用者 |
| Link | 目標資料的 Id（Guid 字串） | 使用者 |
| Lookup | **不存**，讀取時計算 | 系統（讀取時） |
| Formula | 計算結果數字 | 系統（寫入時） |

寫入不做隱性轉換（數字字串不會變數字）；未定義的鍵一律拒絕；必填拒絕缺少、`null` 與空白字串。PATCH 先合併再驗證完整資料，驗證失敗回 422 並一次列出全部欄位錯誤。

### 3.3 FieldKey 與畫面名稱

FieldKey 是欄位在 jsonb 裡的鍵，建立後不可改；畫面名稱（label）可以隨時改，不需改寫任何資料。前端建立欄位時自動產生 `f` + 32 位十六進位的 FieldKey（`fieldKey.js`），使用者看不到它。公式在畫面上顯示 `[欄位名稱]`，儲存時才換成 `{FieldKey}`（`formulaText.js`）。

### 3.4 Schema 演進

可新增欄位、改名稱、改驗證規則、調整順序、停用欄位或選項、刪除欄位。影響資料解讀的修改會遞增 `SchemaVersion`，只改名稱或順序不會。規則收緊前掃描既有資料，會讓舊資料失效就拒絕並回報筆數。表內已有資料時新增必填欄位必須給預設值並回填。刪除欄位時在同一交易把該鍵從所有 records 移除。

**規則入口（流程七）**：FieldSettingsDialog 內的 `FieldRules`（純邏輯 `fieldRules.js`）以 `PATCH fields/{id}` 送必填、字數、Email、數字上下限、單選選項；字數與上下限帶 `replaceLimits: true` 時整組取代（null＝不限，能清除），否則 null 表示不改。選項不刪，只改名、新增（新值 `newOptionValue`）或停用。

**改欄位類型（流程七）**：`Application/Tables/FieldConversion`，`POST /api/tables/{id}/fields/{fieldId}/convert {type, expectedVersion, dryRun, clearInvalid}`（ManageSchema）。只限文字／數字／日期／單選互換；被計算欄（運算式、加總來源、帶入後被計算）、檢視篩選／醒目、頁面區塊、規則（觸發、條件、動作、跨表新增對應）、表單條件或預設值用到時回 409 `field_in_use`（Details.usages=[{kind,name}]）。同一交易：掃描試算 → 轉不過去的值需 `clearInvalid`（否則 409 `field_conversion_lossy`），必填欄位有值會被清空時改為選填 → `Table.ReplaceField`（同 Id／FieldKey／位置，`FieldDefinition.ConvertTo`；不再是數字時移出不顯示合計）→ `PostgresTableRepository.UpdateAsync`（會寫 Type；簽核鎖照舊檢查）→ 逐筆改值（修改紀錄來源 schema）。轉單選時不同值建選項（`OptionLabels.ToOptions`，最多 200）。

## 4. 關聯

### 4.1 Link：jsonb 裡的 Id，不是資料庫外鍵

Link 欄位在 `fields.LinkedTableId` 綁定目標表（建立後不能改），每筆資料存目標資料的 Id。寫入時 `LinkTargetValidator` 確認目標存在、未刪除、屬於同一工作區。

不用資料庫外鍵的原因：外鍵只能建在固定的欄位上，而這個值在 jsonb 裡、欄位又是使用者動態建立的。資料庫本身沒有 JSONB 外鍵；目前 RecordManagement.EnsureNotReferencedAsync 會阻擋被 Link 引用的資料刪除（record_referenced，Problem Details 另帶 referencingTableId／referencingTableName／referencingFieldLabel／referencingCount，由 `ConflictException` 的 Details 放入，前端 `api.js` 據此組白話訊息）。這是應用層保護，不是資料庫 FK。

### 4.2 顯示名稱

每張表可指定 `DisplayFieldId`，代表「這筆資料叫什麼」，用在 Link 選單、連結徽章。未設定時用第一個啟用中的文字欄，再沒有就顯示 Id 前 8 碼。刪除該欄位時自動清回未設定。

### 4.3 Lookup（帶入）：讀取時計算

Lookup 指定「本表哪個 Link」與「目標表哪個欄位」（文字、數字、日期、單選，2026-11-29 起也可以是計算欄：值本來就算好存在資料裡，例如出貨明細帶入商品的「可出貨」）。`LookupReader` 在列表與單筆讀取時批次讀出目標值，不寫進 data。所以來源改了，帶入值立刻跟著變（即時，不是快照）。需要保留當下值（例如成交價）時要另建一般欄位。

### 4.4 明細表與統計

明細表只是另一張一般資料表，有一個 Link 指向母表。工作台在母表單筆畫面下方嵌入明細區（`SubtablePanel`），讀寫仍走明細表自己的 Record API（以 Link 欄位篩選母表 Id）。

Link 欄位另有 `fields.IsDetail`（API 欄位 `isDetail`）：true 表示「明細」（這筆屬於被連到的那一筆，例如訂單明細屬於訂單），false 表示「關聯」（只是參考，例如訂單選客戶）。它不影響驗證或計算，只決定介面呈現（明細在母表內可編輯，關聯的反向清單只讀）。建立欄位、建立資料表與批次建欄都可帶 `isDetail`，非 Link 欄位帶 true 回 400 `detail_requires_link`；既有欄位用 `PATCH /api/tables/{tableId}/fields/{fieldId}` `{ isDetail, expectedVersion }` 切換（Version +1、SchemaVersion 不變，版本不符 409）。範本中訂單明細→所屬訂單、維修項目→所屬工單、報名紀錄→活動 標為明細。migration `20261109090000_AddFieldIsDetail` 對既有資料補標記：被任何統計明細欄位當作 `RollupLinkFieldId` 的 Link 設為明細，其餘維持關聯。

母表的「統計明細表」是一種 Formula：`RollupLinkFieldId` 指向明細表上的 Link，`RollupSourceFieldId` 指要加總的數字或公式欄；**來源就是 Link 本身時代表 COUNT（筆數）**。這樣不需要新增資料欄位就能區分 SUM 與 COUNT。

**統計方式、條件與期間**（2026-11-28，migration `20261128090000_AddRollupOptions`）：`fields.RollupOptions` jsonb（Domain `RollupOptions`：`function` sum／avg、`filters`、`periodFieldId`、`periodDays`），null＝加總全部（舊欄位不變）。條件形狀同檢視篩選（eq、ne、gt、gte、lt、lte、contains、empty、notEmpty，日期可填 `today`；2026-12-01 起也可以 `compareFieldId` 和明細表的另一個數字欄比，例如數量 > 帶入的商品現有庫存，兩邊都要有數字，改商品時沿用帶入欄的連帶重算），欄位是明細表的欄位，可以是**帶入欄**（例如出貨明細的「出貨狀態」帶自出貨單）；比對的是來源欄位的原始值（單選比選項值）。期間＝日期欄（或帶出日期的帶入欄）在台灣時間今天往前 N 天內（含今天、不含未來）。平均忽略空白，沒有符合的明細時空白；加總與筆數是 0。存檔時 `RollupRules.Validate` 檢查（錯誤碼 `invalid_rollup`）並整理（連結值統一成小寫 Id），計算時 `RollupRules.FilterAsync` 逐批讀出帶入欄連到的資料再比對。條件或期間用到的欄位不能刪除或停用（`rollup_source_in_use`），也不能改類型（`field_in_use`，含帶入欄讀的來源欄位）。API：建立欄位時帶 `rollup`；FieldView 回傳 `rollup`。前端目前只顯示（數字來源列、明細表單的說明），還沒有設定畫面。

## 5. 計算

### 5.1 策略：寫入時計算

公式結果在寫入時算好存進 data。好處是列表、排序、篩選、報表可直接讀 jsonb；代價是來源或公式改變時要主動重算。Lookup 則是讀取時計算。

### 5.2 一筆資料寫入時的順序

1. 使用者送出的值 → `FormulaApplier.RejectClientValues`（公式欄不能由外部寫入）。
2. 合併 PATCH → `DynamicValidator` 驗證型態與規則 → `LinkTargetValidator`。
3. `AutomationEngine.ApplyAsync`：符合條件的同筆規則，失敗略過並記錄；接著 `FormulaApplier.ApplyAsync`：先算統計明細表（SUM／COUNT），再取 Lookup 的數字，最後依相依順序（拓撲排序）算各公式；循環引用拒絕。
4. `PostgresRecordRepository` 檢查本筆與 Link 祖先簽核鎖，再以 Version 條件更新。正式寫入的連結檢查與計算都在工作區交易鎖內，見第 7 節。
5. `FormulaApplier.RefreshParentsAsync`：找出引用這張表的母表統計欄，重算受影響的母表資料（新舊兩個母表都算，涵蓋「改連結」）；深度上限 8，衝突時重試 3 次。另外，統計條件用到帶入欄時，改單頭（例如出貨單改成已出貨、改出貨日期）雖然明細本身沒變，也會從連到它的明細找到母表一起重算（呼叫端傳 `recordId`）。範本建立範例資料時以 `FormulaApplier.SuspendParentRefresh` 暫停逐筆更新，建完由明細往母表依序 `TableManagement.RecomputeAsync`（同一交易）；統計條件用到「帶入另一張母表的計算欄」的表（例如出貨單的缺貨品項）最後再算一次。

### 5.3 公式語言

`FormulaExpression` 是自寫的遞迴下降解析器，先轉成語法樹再計算，**不使用 eval**。

| 支援 | 規則 |
|---|---|
| `{FieldKey}`、數字、`+ - * /`、括號、負號 | 引用本表 Number、Formula、或讀出數字的 Lookup |
| 比較 `= <> != < <= > >=` | 成立為 1、不成立為 0；不能連續比較（`a < b < c`） |
| `IF(條件, 是, 否)` | 條件非 0 為成立；只計算被選到的那一邊 |
| `ROUND(值, 位數)` | 四捨五入（遠離零），位數 0–10 |
| `IFBLANK(值, 替代值)` | 值空白時改用替代值（例如 `IFBLANK({期初庫存}, 0)`） |
| `BLANK()` | 空白；讓 IF 的一邊留空（例如資料不足時不給數字） |

- 空白：任一用到的欄位空白 → 結果空白（null）；IF 的條件空白 → 結果空白。
- 除以零、溢位：拒絕寫入（`formula_divide_by_zero`、`formula_overflow`），不存錯誤值。
- 精度：C# `decimal`（約 28 位有效數字），不自動四捨五入；計算欄（含加總／筆數）可設 `Decimals`（0–10，fields 欄位，migration `20261111090000_AddFieldDecimals`），`FormulaApplier.RoundTo` 以遠離零四捨五入後存入。`PUT fields/{id}/decimals {decimals, expectedVersion}`（`TableManagement.ChangeDecimalsAsync`）改位數並與改公式共用 `RecomputeAllAsync` 重算整張表與母表。前端 `fieldTypes.fixedNumber` 依位數補零顯示（格線、表單、底部合計、ƒx 試算）。
- 上限：運算式 500 字、巢狀 50 層。

### 5.4 前端預覽與後端最終計算共用同一段程式

前端不自己算公式：

- `POST /api/tables/{id}/records/preview`：表單輸入時，伺服器用 `FormulaApplier.ApplyAsync` 試算，不寫入。
- `POST /api/tables/{id}/formulas/preview`：設計計算欄時檢查語法與引用，用前幾筆資料或請求帶的 `recordIds`（最多 100）試算。回傳 `columns`（可引用的欄位：數字、公式、帶出數字的帶入欄）與每筆 `inputs`，語法錯誤時也回傳，供編輯畫面排試算表；引用不在 `columns` 的欄位（如文字帶入）視為錯誤。

### 5.5 修改公式

`PUT /api/tables/{id}/fields/{fieldId}/formula`：驗證（語法、引用、循環）→ 更新定義 → 逐頁（200 筆）重算所有資料並連帶更新母表，全部在同一交易。任何一筆失敗就全部回復（`formula_recompute_failed`）。統計明細表目前不能修改，只能刪除重建。

### 5.6 自動化的計算順序（已實作，詳見第 14 節）

使用者更新 → 驗證 → 自動化規則（只能改同一筆的可寫欄位，不能碰公式、帶入與簽核狀態；可要求在另一張表新增資料）→ 公式計算 → 寫入 → 新增其他表資料 → 更新母表。規則觸發的更新與新增的資料都不再觸發規則（防迴圈），並寫執行紀錄。送審／核准／退回觸發的規則見第 13、14 節。

### 5.7 隨日期變動的統計：每天重算（2026-11-28）

「近 N 天」與「今天」條件會隨日期移動，但計算欄是存檔時算好的，沒人改資料就會過期。做法是**每天重算**而不是讀取時才算：篩選、排序、頁面數字卡都直接讀 jsonb，讀取時才算就不能由後端篩選「現有庫存低於建議最低庫存」。

- `DailyRecomputeService`（WebApi 背景服務，Testing 環境不啟動）啟動時跑一次，之後每 10 分鐘檢查台灣日期是否換日；上次日期只記在程序內，重啟會再跑一次（值沒變就不寫）。
- `IDateDependentTenants`（`PostgresDateDependentTenants`）列出有 `RollupOptions` 的工作區；`DailyRecompute.RunAsync` 只重算有 `DependsOnToday` 統計的資料表，每張表一個交易並取工作區寫入鎖，值沒變不寫，改了再更新母表。單筆算不出來（已核准鎖定、公式錯誤）就略過。
- 重算在 `ChangeAmbient.Silence()` 內：`PostgresRecordRepository` 不寫修改紀錄，紀錄不會每天被灌滿；Version 仍會加 1（隔夜開著的表單存檔會遇到 409，用「載入最新版本並重新套用」）。
- 同一次重算也會更新該表用到帶入欄的公式（例如商品的「交期天數」帶自供應商），所以改供應商交期，最晚隔天反映到商品。

## 6. 權限與隔離

| 角色 | 政策 | 可以做 |
|---|---|---|
| admin | `ManageSchema`＋以下 | 建表、建欄、改公式、顯示名稱、成員 |
| editor | `EditRecords`＋以下 | 新增、修改、刪除、批次寫入資料，表單預覽 |
| viewer | `ReadData` | 只能讀 |

- `WorkspaceResolutionMiddleware` 依 `X-Workspace-Id` 確認登入者是成員並取出角色；所有 repository 查詢都帶 `TenantId`，用已知 Id 也讀不到別的工作區。
- 權限在伺服器端檢查；前端隱藏按鈕只是體驗，不是防線。
- 本機展示模式（`Authgear:Enabled=false`）沒有登入，所有人共用預設工作區；`LocalWorkspaceMiddleware` 讓沒有身分的請求當 admin。驗證環境另開 `Authentication:BypassAuth`（只限 Development／Testing）：`X-Test-User` 標頭或同名 Cookie 決定身分，並和正式登入一樣走 `WorkspaceResolutionMiddleware`（`X-Workspace-Id` 切換、可建立多個工作區）；啟動時把預設身分 `test-system-user` 補成預設工作區的管理者，並把那個工作區當成他的個人工作區。`/api/auth/config` 回 `workspaces: true` 讓前端列出工作區。只能用於本機展示與驗證。**示範身分**（2026-11-29）：`VerifyMode(bypassAuth)` 決定 `/api/auth/config` 的 `demoIdentities` 與 `DemoIdentitiesController` 是否開放；POST 以一般的邀請＋接受把 `demo-sales`（可編輯，職務「業務」）、`demo-warehouse`（可編輯，職務「倉管」）、`demo-shipping`（可編輯，職務「出貨」）加進目前工作區，並給管理者自己補上「老闆」職務（職務依名稱對到，沒有就不給；另外指派的職務保留），前端右上「示範身分」設定同名 Cookie 後重新整理；老闆＝預設身分（清掉 Cookie）。正式環境 BypassAuth 不能開（Program 啟動檢查），所以選單不出現、端點沒有身分就 401。
- **刪除工作區**（`PostgresWorkspaceProvisioner`）：只有該工作區管理者，個人工作區不能刪（409 `personal_workspace_delete`）。刪除只設 `DeletedAt`，之後 `ListAsync`／`GetAccessAsync`／接受邀請都當它不存在，所以所有 API 都回 403。永久刪除限已刪除的工作區，`name` 要與名稱相同（400 `workspace_name_mismatch`），在一個交易裡依序刪自動化紀錄與規則、修改紀錄、匯入收據、檢視、頁面、資料、欄位（先斷開互相參照）、資料表，最後刪工作區列，成員、邀請、職務、常用欄位隨外鍵 cascade。

**職務與頁面權限**（與上表的權限等級分開）：權限等級管能改什麼，職務管看得到哪些頁面；一個成員一個權限等級、可有多個職務。`DashboardManagement` 以 `IPageViewerContext`（WebApi `CurrentPageViewer`：admin 看全部；其他人讀 `workspace_member_job_roles`）判斷：`GET /api/dashboards` 只列看得到的頁面；`GET /{id}`、`POST /{id}/data`、`POST /{id}/widgets/{widgetId}/records` 看不到回 403 `page_forbidden`；編輯中預覽的 `POST /api/dashboards/data` 改為 ManageSchema。職務的「也能開資料表」只決定前端側欄是否列出資料表與關聯圖。**頁面權限不是資料安全**：成員仍可經資料表 API 讀取工作區資料，資料範圍待「成員」欄位類型。

## 7. 版本、交易與批次

- **樂觀鎖**：Table 與 Record 都有整數 `Version`。寫入時帶 `expectedVersion`，資料庫以 `WHERE Version = expected` 更新；被別人先改就回 409，前端保留使用者輸入並提供「載入最新版本並重新套用」。
- **交易**：`IUnitOfWork`（Application 介面）→ `EfUnitOfWork`（Infrastructure）。已在交易中就沿用，否則開新交易；例外時回復並清掉 EF 追蹤狀態。
- **連結與刪除的並行**：正式資料寫入進交易後先取得同工作區 advisory lock。新增與修改在鎖內驗證目標仍存在，刪除在鎖內檢查仍無引用。批次與單筆修改也比對預先驗證的資料表版本。刪除先完成時，後續新增或修改連結會回欄位錯誤。連結先完成時，後續刪除會回 `record_referenced`。預覽結果可能在正式寫入前改變。
- **批次寫入資料** `POST /records/batch`（最多 200 列）：先驗證全部列（型態、必填、Link、版本、公式能否計算），任一列有錯回 422／409 並帶回每列錯誤；全部通過才在單一交易寫入。`dryRun=true` 只驗證，用於貼上預覽。
- **批次建欄** `POST /fields/batch`（最多 50 欄）：同一交易逐欄建立，任一欄失敗全部回復。Lookup 可用 `lookupSourceFieldKey` 指向同批建立的 Link。
- **單欄新增與刪除欄位**：`TableManagement.AddFieldAsync`（改 Schema、回填預設值、回填公式）與 `DeleteFieldAsync`（逐筆移除鍵、刪欄位定義）各自包在一個交易。回填中某筆失敗（版本衝突、簽核鎖、公式除以零）或欄位定義更新衝突時整個回復，不會留下欄位已建但資料只回填一半，或欄位還在、值卻已清掉。

## 8. API 一覽

```text
POST   /api/tables                                  建表（可帶初始欄位）
GET    /api/tables                                  列出目前工作區的表
GET    /api/tables/{tableId}
PATCH  /api/tables/{tableId}                        改名稱、顯示欄位（displayFieldId / clearDisplayField）、approvalEnabled、hiddenTotalFieldIds（只改設定時 Version 仍 +1）
DELETE /api/tables/{tableId}?expectedVersion=

POST   /api/tables/{tableId}/fields                 單一欄位
POST   /api/tables/{tableId}/fields/batch           多欄位（交易）
PATCH  /api/tables/{tableId}/fields/{fieldId}       名稱、規則（replaceLimits 整組取代上下限）、啟用
PUT    /api/tables/{tableId}/fields/{fieldId}/formula   修改公式並重算
PUT    /api/tables/{tableId}/fields/{fieldId}/decimals  計算欄小數位數並重算
POST   /api/tables/{tableId}/fields/{fieldId}/convert   改欄位類型（dryRun 試算、clearInvalid）
POST   /api/tables/{tableId}/import-rows/file        讀 Excel／CSV（EditRecords）
POST   /api/tables/{tableId}/import-rows             匯入到這張表（dryRun、operationId；EditRecords）
DELETE /api/tables/{tableId}/fields/{fieldId}?expectedVersion=
POST   /api/tables/{tableId}/fields/reorder
POST   /api/tables/{tableId}/formulas/preview       公式語法檢查與試算

GET    /api/tables/{tableId}/records                分頁、排序、單欄等值篩選、文字搜尋
POST   /api/tables/{tableId}/records
POST   /api/tables/{tableId}/records/batch          批次新增／修改（交易、dryRun）
POST   /api/tables/{tableId}/records/preview        表單公式預覽
GET    /api/tables/{tableId}/records/{recordId}
PATCH  /api/tables/{tableId}/records/{recordId}     { data, expectedVersion }
GET    /api/tables/{tableId}/records/{recordId}/delete-check   刪除前檢查：204 可刪；409 record_referenced（與刪除同範圍，含子表格；EditRecords）
DELETE /api/tables/{tableId}/records/{recordId}?expectedVersion=   移到回收區（軟刪除）
GET    /api/tables/{tableId}/records/{recordId}/history     修改紀錄（新到舊，最多 200 筆；ReadData）
GET    /api/tables/{tableId}/records/deleted?page=&pageSize= 回收區（最近刪除在前，每頁最多 100；EditRecords）
POST   /api/tables/{tableId}/records/{recordId}/restore     { expectedVersion } 從回收區還原（EditRecords）
```

頁面與職務：

```text
GET    /api/dashboards?asRole=                      列出看得到的頁面，依 Position（管理者帶 asRole＝以職務預覽）
PUT    /api/dashboards/order                        { pageIds } 整個工作區的頁面順序（ManageSchema；少頁或多頁回 409 page_order_changed）
POST   /api/dashboards                              新增頁面（ManageSchema）
GET    /api/dashboards/{id}                         讀頁面（看不到回 403 page_forbidden）
PUT    /api/dashboards/{id}                         { name, widgets, roleIds?, expectedVersion }（roleIds 沒給＝維持）
DELETE /api/dashboards/{id}?expectedVersion=
POST   /api/dashboards/{id}/data                    已保存頁面的數字卡與長條圖
POST   /api/dashboards/{id}/widgets/{widgetId}/records   清單區塊或資料表來源的數字卡（點數字卡看同條件的資料） { followRecordId?, page, pageSize } → { items, page, pageSize, totalCount, flags? }
POST   /api/dashboards/{id}/widgets/{widgetId}/actions/{actionId}   唯讀摘要上的按鈕 { recordId, expectedVersion }（EditRecords；先查頁面權限）
GET    /api/demo/identities                         驗證環境的示範身分（只有 BypassAuth 才有，否則 404；登入模式沒有身分直接 401）
POST   /api/demo/identities                         管理者把業務、倉管加進目前工作區（ManageSchema；同上只限驗證環境）
POST   /api/dashboards/data                         編輯中的區塊預覽（ManageSchema）
GET    /api/job-roles                               職務清單（ReadData）
POST   /api/job-roles                               { name, canOpenTables }（ManageSchema）
PUT    /api/job-roles/{id}                          { name, canOpenTables, expectedVersion }
DELETE /api/job-roles/{id}?expectedVersion=         有頁面只給這個職務看時回 409 job_role_in_use（Details.pages）
PUT    /api/workspaces/{id}/members/{userId}/job-roles   { jobRoleIds } 整組取代（限該工作區管理者）
```

另有 `/api/workspaces`（GET 列出、POST 建立、DELETE `/{id}` 刪除、GET `/deleted` 自己是管理者的已刪除工作區、POST `/{id}/restore` 還原、POST `/{id}/purge` `{ name }` 永久刪除；後四者以路由上的工作區判斷，不是成員 404、不是管理者 403）、`/api/workspaces/{id}/members`（列出時含 `jobRoleIds`；PUT 改角色、DELETE 移除）、`/api/workspaces/{id}/invitations`（POST 建立〔`role`、`note` 備註名稱最多 60 字、`jobRoleIds` 加入後的職務，必須是這個工作區的，否則 404 `job_role_not_found`〕、GET 列出未用且未過期〔含備註與職務，不含 Token〕、DELETE `/{invitationId}` 作廢、POST `/{invitationId}/renew` 作廢後用同樣的權限、備註與職務產生新連結〔之後被刪的職務略過〕；皆限管理者）、`/api/invitations/accept`（加入時在同一個交易指派邀請帶的職務，只給還存在的）、`/api/imports/xlsx`（讀 Excel 並建議欄位）、`/api/tables/import`（依建議建表並寫入）、`/api/templates`、`/api/templates/{key}/apply`（應用範本）、`/api/demo/orders`（訂單範本種子資料）。錯誤格式為 `application/problem+json`，帶穩定的 `code`；400 參數或結構錯誤、404 不存在、409 版本衝突或會讓既有資料失效、422 資料不符合欄位規則。

## 9. 工作台模組

| 區域 | 主要檔案 | 職責 |
|---|---|---|
| 殼層 | `App.vue`、`store.js`、`api.js`、`fieldTypes.js` | 登入、工作區、對話框與提示（錯誤提示較久且可關閉）、帶 token 的 HTTP、欄位類型白話名稱 |
| 格線 | `RecordList`、`DataGrid`、`GridEditor`、`PastePreview`；純邏輯 `grid.js` | 選取、鍵盤、格子編輯、同筆依序儲存、衝突處理、貼上預覽、欄寬。表頭拖拉（主格線 `canReorder`）emit `reorder` → ViewPanel.moveBefore，改的是顯示欄位順序（選了檢視就是檢視的修改）。中文輸入法：選取格收到 `Process` 鍵時把焦點移到蓋在格子上的 `.grid-ime` 接字框，compositionend 後以那段文字開 GridEditor（`typed` 時游標在最後）。新增列 Enter 跳下一格、最後一格建立；未建立的新增列經 `hasPendingRow` → RecordList.hasViewDraft 參與離表確認；換表時 scrollLeft 歸零 |
| 使用與建置 | `App.vue`（`usingView`）、`store.js`（`building`、`canBuild()`、`canManageSchema()`、`canSeeTables()`） | 2026-11-28 決策：所有人預設在「使用」（頁面、收件匣；職務勾「也能開資料表」的成員另有「資料」），管理者按右上「管理」或頁面「編輯這一頁」進同一個「管理」模式（頁面編輯、資料、流程、成員、說法規則；在頁面上按「管理」也直接編輯這一頁，其他地方到頁面），回去只有右上「回到使用」（2026-11-29 合併）。`canBuild()`＝管理者且沒在預覽；`canManageSchema()`＝`canBuild() && building`，所以所有建置按鈕（新增區塊、區塊工具列、調整版面、欄名選單的結構項目、新增欄位）在使用端自動隱藏；簽核的核准／退回與建立工作區用 `canBuild()`（屬於使用）。`canSeeTables()`：管理者只在建置裡、其他人看職務的 canOpenTables。網址 `#page-`＝使用、`#edit-page-`＝建置裡編輯這一頁，`#table-`／`#relations`／`#flow-`／`#members`／`#rules` 也是建置；`route()` 依網址還原模式。預覽職務時照那個職務的使用端顯示，「結束預覽」回到建置的同一頁。工作區一個頁面都沒有時管理者直接進建置。授權一律在後端 |
| 結構 | 不分模式（2026-11-27）：App 上方四區「頁面／資料／流程／成員」（`area`，hash `#page-`／`#table-`／`#relations`／`#flow-`／`#members`），「資料」與「流程」左邊是樹狀目錄 `TableTabs`（2026-11-29 取代上方分頁；`dataArea.dataDirectory`：明細表〔isDetail 連結〕縮排在主表底下，最上層的表被別的表以一般連結參照〔明細指回主表的不算〕就連同它的明細歸進「基本資料」，分組由連結自動判斷；目前那張的 ▾ 是資料表選單：改名稱〔PATCH tables name〕、匯入、匯出、回收區、規則與簽核、刪除；目前那張底下是它的檢視 `#views-side`，ViewPanel 以 `Teleport defer` 放入；窄螢幕改成下拉選單），下方「新增資料表」「關聯圖」。`TableWorkspace` 是清單頁與表單頁整頁切換（2026-12-01，取代清單＋表單兩欄）：清單頁 `RecordList mode=list` 全寬（名稱加摘要欄位 `dataArea.summaryFields`：表上的 `summaryFieldIds`，最多 8 個；沒設就自動挑最多 7 個：第一個連結欄、必填、日期、單選、數字與計算欄；沒有自己排序時依 `dataArea.newestSort`〔第一個日期欄，必填優先〕新的在前，其餘依建立時間新的在前；篩選、排序、搜尋、分頁同表格，在後端）；點一筆換成全寬的 `RecordPane`（網址 `#table-{表}/{筆}`，打開與回到清單各記一步 pushState，重新整理、瀏覽器上一頁下一頁都回得去；清單用 v-show 保留，回來時篩選、頁數與捲動位置不變；上方「← 〔表名〕清單」與上一筆／下一筆，在目前這頁的順序裡移動）；工具列「清單｜表格」切換（記在 localStorage `tablemint.data-mode`），表格裡打開一筆換成那筆的表單頁，連結格同樣打開。表單在資料區與整頁單筆時計算欄縮成上方一行摘要（`RecordForm compactCalc`，點一個才出現算式），子表格全寬。資料表卡片不裁切（`.panel-card.record-workspace { overflow: visible }`），篩選、排序等彈出框不會被切掉。欄位的事都在 DataGrid 欄名選單：排序、篩選、分組、隱藏這欄，管理者另有欄位設定、設為名稱欄、顯示在清單（摘要欄位，PATCH tables `summaryFieldIds`，最多 4 個；migration `20261201090000_AddSummaryFields`，`tables.SummaryFieldIds uuid[]`，既有表是空的＝自動挑）、不顯示合計、刪除欄位；新增欄位只有表頭最右「＋」（選單以問題描述類型），AddFieldDialog 依入口帶入的類型開對應精靈。名稱欄＝`displayFieldOf`（沒設定時第一個文字欄），`columns.pinNameField` 固定在第一欄、一定顯示、不能拖動，欄名標 ★，取代「代表一筆資料的欄位」設定（後端仍是 `displayFieldId`）。管理者在「全部資料」拖表頭時（`columns.moveIdBefore`）呼叫 fields/reorder 改整張表的欄位順序，選了檢視時改檢視、其他人改自己的顯示順序；原「欄位清單」分頁移除。「流程」區是選定資料表的 AutomationPanel（App `flowRef` 的草稿與忙碌狀態納入離開檢查）。圖示統一用 `AppIcon`（16×16 線條，取代 ⤢ ↗ ▤ ⋯ ✎ ⇔）。`BatchFieldForm`、`FieldDraftRows`、`RelationWizard`、`DetailWizard`、`FieldSettingsDialog`；純邏輯 `fieldBatch.js`、`tableRelations.js` | 批次建欄、關聯精靈、子表格精靈、欄位設定（連結欄寫出對象並補勾自動帶入，走 fields/batch）|
| 計算欄 | `RecordList` 持有計算狀態 → `GridFormulaBar`（格線上方「名稱 = 算式」）與 `DataGrid`（`calc` prop：可點表頭、結果欄）；欄位設定仍用 `FormulaEditor`；純邏輯 `formulaText.js` | 名稱與識別碼互轉、× ÷ 與 * / 互轉、代入過程文字、呼叫伺服器預覽（帶目前頁面 recordIds）。計算列下方依 `subtablesOf` 列出子表格（isDetail）的數字／公式欄與筆數：已有同樣加總欄就放入；新欄算式空白時以 `rollupLinkFieldId／rollupSourceFieldId` 建加總欄；否則 `RecordList.addRollupForCalc` 先走新增欄位 API 補加總欄再放入（加總先算，算式可引用） |
| 使用說明與資料名稱 | `HelpPanel`（右上「使用說明」；`building` 時是「管理說明」，管理者可切回「使用」。使用的說明 7 點照每天的工作講，管理的說明分頁面、資料表、欄位、流程、成員與職務、說法規則）；`recordNames.js`（`recordLabel` 沒有文字欄時用連結名稱與帶入文字組成，`store.js` 轉出） | 畫面不放教學說明；確認框、回收區、詳情頁首共用同一名稱規則 |
| 子表格工具 | `RecordForm` → `SubtablePanel`（上層已存檔時內嵌 `DataGrid`：`fixedData` 帶入指回上層的連結；底部合計以 reports/totals 加「連結＝這一筆」條件由後端算，列首寫筆數；一般連結的反向清單改成名稱膠囊（↗）；上層未存檔時用小表單暫存）。加總／筆數改從主格線最後的「▤ 子表格」欄（DataGrid `detailColumns`，RecordList 依 `subtablesOf` 中的子表格組出，已有的標名稱）表頭加，走 `RecordList.addRollupForCalc(…, insert=false)`，建好後自動選第一筆的新欄讓 ƒx 列示範、`DetailWizard`（表頭＋ → 子表格、關聯圖共用，流程五起表單內不再有「＋ 加子表格」；表頭入口經 `DataGrid add-detail` → `TableWorkspace create-field("detail")`） | 一鍵建上層加總／筆數欄走一般新增欄位 API；更新後 `schema-changed` → `RecordDetailEntry`，`App` 依 `store.tableCache` 版本同步目前資料表 |
| 單筆 | `RecordPane`、`RecordDetailEntry`、`RecordForm`、`SubtablePanel`、`LinkPicker` | 完整表單、明細區、連結選擇；單筆只有一層（麵包屑） |
| 建立 | `CreatePanel`、`TableForm`、`ImportForm`、`TemplateCenter`、`PresetsPanel`；純邏輯 `templatePreview.js` | 共用建立入口、Excel 匯入、應用範本、常用欄位（管理清單）；`BatchFieldForm` 上方列出常用欄位一點就加，FieldSettingsDialog 可「存成常用欄位」 |
| 共用面板 | `SidePanel`、`SchemaPanel` | 側邊容器、焦點、關閉與草稿保護 |
| 關聯圖 | `RelationGraph`；純邏輯 `relationGraph.js` | 由資料表清單推出連結、分層版面、SVG 連線、選取與詳情 |
| 流程 | `AutomationPanel`、`ApprovalPanel`；純邏輯 `flowDiagram.js` | 儲存處理順序、規則「當→如果→就」卡片與交互提示、簽核狀態說明、規則編輯與紀錄 |
| 成員 | `MembersPanel`（上方「成員」區，兩欄：成員與職務卡片，職務卡寫出「看得到」哪些頁面〔限定給它的頁面＋共用頁面〕與人數；下方邀請） | 工作區成員與職務：三種權限等級、移除、邀請連結產生（備註名稱、職務，提示貼到 LINE）／列出（顯示備註與職務）／重新產生／作廢；職務新增、改名、「也能開資料表」、刪除，成員旁的職務按鈕指派（`ModalDialog` 以標題 aria-labelledby 命名）。免登入且有身分時從側欄底部「成員與職務」開啟 |
| 頁面 | `DashboardPage`、`DashboardWidget`、`ListBlock`、`DetailBlock`、`DetailSummary`、`DashboardWidgetEditor`；純邏輯 `dashboard.js`、`dashboardSave.js` | 側欄「頁面」清單（`App.loadPages`、`#page-{id}`；使用端只列我的頁面與共用）、區塊與連動、誰看得到、以職務預覽（建置端）、明細摘要與按鈕、清單欄名與標色 |
| 歷程與復原 | `RecordHistory`、`RecycleBin`；純邏輯 `history.js`、`historyLabels.js` | 單筆修改紀錄（含簽核事件）、回收區列表與還原、白話失敗原因 |

`SubtablePanel` 在上層已存檔時沿用主格線 `DataGrid`（同一套儲存佇列、409 重套、貼上預覽與草稿列；`SidePanel` 在格子編輯中不攔 Esc）；上層未存檔時才用 `InlineCell`／小表單暫存，儲存上層時一起建立。舊的 `formula.js`、`FieldForm`、`LinkedRecordModal` 已刪除。

## 10. 表單設定（排版、群組、條件顯示、預設值）

入口：RecordDetailEntry 的「調整版面」（管理者；layoutMode 時以 FormLayoutDesigner 取代表單，存檔後更新 store.tableCache 並 loadTables，離開有草稿以 confirmAction 確認）；設計頁不再有表單設定分頁。FormLayoutDesigner → PUT /api/tables/{id}/form-layout → TablesController.UpdateFormLayout（ManageSchema）→ TableManagement.UpdateFormLayoutAsync（ValidateFormLayout）→ Table.SetFormLayout → PostgresTableRepository.UpdateAsync。沿用 TenantId 與 Table.Version 樂觀鎖；設定存在 tables.FormLayout jsonb（migration 20261031090000_AddFormLayout）。第 5 階段只在 `FormLayoutItem` 加選填屬性（`VisibleWhen`、`DefaultValue`、`DefaultToday`、`Collapsed`），舊資料直接相容，沒有新 migration。

- **保存驗證**（`ValidateFormLayout`）：欄位為本表啟用且不重複；群組標題寬 2、1–200 字、最多 50 個，不可有預設值；欄位不可收合。條件來源須是排在前面的啟用欄位、不可為 Lookup／公式，運算為 equals／notEquals／filled／empty，值依來源型別檢查（數字、日期、單選選項；Link 只能有填／沒填）。預設值限文字／數字／日期／單選，以 DynamicValidator 單欄驗證；「今天」只限日期。錯誤碼 `invalid_form_layout`。
- **條件判斷**：`TableMint.Domain/Tables/FormRules.HiddenFieldIds` 依順序計算：群組條件不成立整組隱藏；來源被隱藏則依賴者也隱藏；來源停用或不存在時條件不生效（顯示，比較嚴格）。前端 `formLayout.js` 的 `hiddenFieldIds` 與它語意相同，兩邊要一起改。
- **寫入**：`TableSchema` 帶 FormLayout，`DynamicValidator` 對隱藏欄位只略過必填，其他型別／長度／選項驗證照常，值不清空。RecordManagement 的單筆驗證、批次逐列驗證、修改合併驗證，以及自動化結果與欄位規則收緊的既有資料檢查，都用同一個 schema。
- **預設值**：`Application/Records/FormDefaults.Apply` 在新增時只補「沒有送」的鍵（送 null 視為清空）；CreateAsync（LoadValidTableAsync）與 BatchAsync 新增列在驗證前、寫入交易內各套一次，之後才跑自動化與公式。日期「今天」用 `FormRules.Today`（UTC+8）。已失效的預設值（例如選項停用）略過不阻擋新增，設計器以紅字提示。匯入與範本建立的是沒有表單設定的新表，不受影響。
- **前端**：RecordForm 新增時以 `defaultValues` 預填（未改的預設值不算草稿）、以 `hiddenFieldIds` 決定顯示、群組標題是 `aria-expanded` 按鈕；收合群組內有未填必填欄位時先展開並提示，因為瀏覽器無法檢查未渲染的欄位。設計器以 `layoutProblems` 在保存前就近顯示中文問題，預覽是可試填但不保存的 RecordForm。

Field.Position 仍控制列表；RecordForm 與預覽共用 formLayout.js，忽略失效欄位並附加新欄位。409 保留草稿，必須明確放棄後載入最新版本。D2–E2 的實作詳見後續各節。

## 11. 共用檢視

RecordList 透過 ViewPanel 的 search/tools/actions slots 組成同一工具列：搜尋、「篩選」「排序」「顯示欄位」（各在按鈕下方彈出 `PopoverPanel` 的對應段落，點外面或 Esc 關閉；檢視清單在左側，窄螢幕才用工具列的檢視下拉；醒目顯示在顯示欄位裡；沒有篩選時打開「篩選」直接給第一列）、分組統計，右側是「更多」（匯入、匯出、回收區）、「編輯結構」與「＋ 新增〔表名〕」；有勾選時右側換成「已勾選 N 筆／刪除／取消勾選」。條件立即套用：ViewPanel 監看篩選／排序／醒目顯示，300ms 後以 `viewQuery.readyDefinition` 送出（還沒填好的條件略過，不擋其他條件）；「全部資料」且沒有條件時 emit null，RecordList 走 GET records。是否「改過」比較的是已套用的條件（與已存檢視的欄位），不是原始輸入列，所以加了空白條件不算改過；條件只在本人畫面，離開不提示（hasDraft 恆為 false）。要留給大家用才「存成檢視」（POST）；選了檢視再改可「更新」（PUT＋版本）或「另存新檢視」。409 保留條件並停用「更新」，提供另存或「載入最新」。顯示欄位只有一份清單：選了檢視時改的是檢視的 visibleFieldIds；「全部資料」時是個人設定，ViewPanel emit `personal-ids` 由 RecordList 存 localStorage（依順序，可拖拉或在 ⠿ 上按上下鍵）。沒存過時由 `columns.js` 的 visibleFieldKeys 決定：前 12 個啟用欄位（不含 lookup），加上之後所有 formula 欄；自動帶入欄預設不顯示，在「顯示欄位」勾選。DataGrid 表頭「⋯」選單（canSortFilter）emit sort／filter，RecordList 轉給 ViewPanel.sortBy／filterBy；第一個排序在表頭顯示 ▲▼。連結欄篩選值用 LinkPicker 選資料（存 Id），不再要求手打 Id。

ViewPanel → /views（SavedViewManagement、PostgresViewRepository）保存工作區共用設定；表 views 保存 Definition JSONB 與 Version。POST records/query → RecordManagement.QueryViewAsync → ViewQueryRules（FieldId、型別、操作、上限）→ ViewQuerySql（參數化 key/value）→ PostgresRecordRepository 在 SQL 中 COUNT、ORDER、LIMIT/OFFSET → LookupReader → RecordPageView。排序只支援寫入型態（含 Formula），不支援 Lookup；NULLS LAST，最後依建立時間與 Id（`ViewDefinition.newestFirst` 為新到舊，預設舊到新）。日期條件值另有 `monthStart`（台灣時間本月 1 日，查詢時換成日期）。維持既有 GET records 契約供子表／Link／公式使用，避免變更 A–C 路徑。

**工具列搜尋（流程七）**：ViewDefinition.Search → `ViewQueryRules.ParseSearch`（最多 200 字）→ ValidatedQuery.Search（所有啟用中的文字、數字、計算、日期欄以文字 ILIKE；單選以名稱包含的選項值比對）→ ViewQuerySql 加一組 OR。RecordList 有搜尋文字時一律走 POST records/query，合計與分組統計的 definition 也帶 search；`SavedViewManagement.SaveAsync` 存檔時清掉 Search。沒有文字欄時不顯示搜尋框（流程六的決定）。

**簽核狀態篩選**：ViewDefinition.ApprovalStates（draft／pending／approved／rejected）→ ValidatedQuery.ApprovalStates → ViewQuerySql 加 `COALESCE("Approval" ->> 'State','draft') = ANY(@states)`；列表、合計、分組統計共用，可存成檢視。ViewPanel 在表需要簽核（或已選狀態）時顯示「簽核狀態」下拉。

API：GET/POST /api/tables/{id}/views；PUT/DELETE /views/{viewId}（expectedVersion）；POST /records/query 接受 {definition:{filters:[{fieldId,operator,value}],sorts:[{fieldId,direction}],visibleFieldIds:[...]},page,pageSize}。無效條件 400、越區 404、版本衝突 409，viewer 只有讀權限。檢視修改失敗保留草稿。

## 12. 報表與條件格式

ReportPanel → POST /api/tables/{id}/reports（ReadData）→ ReportManagement → ViewQueryRules → PostgresReportRepository。請求 {definition,sumFieldId?,groupFieldId?}，回 {count,sum,groups:[{key,count,sum}]}；SQL COUNT／SUM／GROUP BY 使用 ViewQuerySql 的相同 WHERE，沒有列表 LIMIT/OFFSET。最多 200 組，超過回 too_many_report_groups，不能以截斷的資料假裝總計。依連結欄分組時 key 是資料 Id，前端 `linkNames.fetchRecordNames` 以 `GET records?ids=` 讀名稱（recordLabel 規則，找不到標「已刪除的資料」），分組統計與頁面長條圖共用。

**整欄合計（格線底部合計列）**：列首「合計（N 筆）」；Table.HiddenTotalFieldIds（migration 20261110100000_AddHiddenTotals）裡的欄不送出也不顯示，管理者在表頭「⋯ → 不顯示合計／顯示合計」切換（PATCH tables，只准啟用中的數字／公式欄）。RecordList → POST /api/tables/{id}/reports/totals（ReadData）{definition,fieldIds:[...]} → ReportManagement.TotalsAsync（只准啟用中的數字／公式欄、去重、最多 50 欄）→ PostgresReportRepository.TotalsAsync：一次掃描，`CROSS JOIN LATERAL (VALUES (序號, 欄位值)…)` 依序號 GROUP BY，回 {count,sums:{fieldId:合計}}；沒有資料時全部為 0。definition 與分組統計相同（已套用條件＋搜尋），所以合計是全部符合的資料，不是目前頁面。RecordList 在讀取資料、寫入（reportRevision）與顯示欄位改變時重讀，序號排除舊回應，失敗只是不顯示合計。

**數字來源（ƒx 列）**：表格有計算、帶入或數字欄時，格線上方固定一行 GridSourceBar（固定高度，點格子時格線不跳動）。DataGrid 選取改變或點計算欄表頭時 emit `inspect`；RecordList 只記 {fieldId, recordId, total}，由 `fieldSource.js` 描述：計算欄＝toDisplay 的算式＋用到的本表欄位（表頭標黃 src-ref）＋這一筆的代入（sourceSteps，數值取伺服器存好的結果，不在前端重算）；加總／筆數＝子表格名稱與欄位（點名稱開這一筆的詳情）；帶入＝從哪個連結欄帶入哪一欄。找不到子表格或來源表時先 loadTables 一次再判斷。點底部合計顯示「全部／符合條件的 N 筆『欄』相加」。

ViewDefinition.Formats 保存 {fieldId,operator:lt|gt,threshold}；後端只准數字／公式欄，DataGrid 由 matchesFormat 判斷已保存數字值，null 不當成 0，不改資料。

## 13. 單關卡簽核

ApprovalPanel → POST /api/tables/{t}/records/{r}/approval {action:submit|approve|reject,expectedVersion,comment}。ApprovalsController 以 EditRecords 驗證提交、ManageSchema 驗證審核，actor 從認證 sub 取得，本機模式 local-demo-admin；不能由 body 偽造。Application `ApprovalManagement`（Records/Approvals.cs）以 IUnitOfWork 開交易並取工作區寫入鎖，呼叫 PostgresApprovalRepository（沿用外層交易）讀最新版本、ApprovalRules 檢查合法狀態，再寫 Approval JSONB 與 Version+1；接著執行同一動作的「送審／核准／退回時」規則（見第 14 節），全部同一交易，回 ApprovalInfo，前端再 GET RecordView 更新狀態（規則改值時 Version 會再 +1）。

PostgresRecordRepository.Add/Update 在寫入入口呼叫 ApprovalGuard，與簽核持有相同交易鎖直到 commit；檢查本筆及新舊 Link 祖先（含停用 Link）。避免先檢查可改、核准後才寫入的競態。PostgresTableRepository 也阻擋會影響鎖定 records 的 schema 變更。草稿與退回可編輯；待審／核准不可改刪，核准不可重開。簽核開關：Table.ApprovalEnabled（migration 20261110090000_AddTableApprovalEnabled 預設 false，已有簽核紀錄的表補為 true）；ApprovalManagement 在鎖之前就擋「關閉時送審」（409 approval_disabled），核准／退回／撤回／重新開啟不受開關影響，讓已在流程中的資料能完成。ApprovalRules 另有 withdraw（待審 → 草稿，送審者本人或審核者）與 reopen（已核准 → 草稿，限 ManageSchema，Controller 也先擋）；ApprovalEvent 多記 Action，撤回與重新開啟都回到草稿、靠它分辨。admin 為審核者且允許自審；未指定個別審核人。前端：AutomationPanel 上方「需要簽核」開關（PATCH tables）；關閉時規則編輯器不列送審／核准／退回觸發（既有規則照常顯示）；RecordForm 只在表需要簽核或這筆已有簽核狀態時顯示 ApprovalPanel；DataGrid 列首 `.grid-approval` 標出待審／已核准／已退回。

## 14. 有限自動化

AutomationPanel → /automations GET/POST/PUT、/automations/logs GET → AutomationManagement → PostgresAutomationStore。管理需 ManageSchema、讀取需 ReadData；規則包含 create/update、一般欄位 triggerFieldId、有限 AND 條件、同筆動作、enabled、Version。migration 建 automation_rules／automation_logs。

**觸發與動作（流程設計器第一批）**：Definition 的 trigger 為 create／update／submit／approve／reject；actions 每項可帶 `source:"today"`（台灣時間今天，只限日期欄）；`creates` 最多 3 個「在另一張表新增一筆」，每個 `{tableId, values:[{fieldId, source:value|field|today|record, value?, sourceFieldId?}]}` 最多 20 欄。存檔時 `AutomationRules.Validate` 檢查形狀，`ValidateCreatesAsync` 檢查目標表同工作區且非本表、目標欄可寫不重複、型別相容（同型；單選→文字；公式→數字；連結需指向同一表；`record` 需是指向本表的連結欄）。定義存在既有 jsonb，無 migration。

**執行**：RecordManagement.WriteNewAsync／WriteUpdateAsync 以 "create"／"update"、ApprovalManagement 以簽核動作名稱呼叫 `AutomationEngine.ApplyAsync`，回傳 `AutomationOutcome(Data, Creates)`。評估跨表新增時就完整檢查：依對應組資料（單選依選項名稱轉換）→ 目標表 FormDefaults → DynamicValidator（含表單隱藏規則）→ LinkTargetValidator（略過連到本筆的鍵，因新增觸發時本筆尚未寫入）→ `IRecordRepository.EnsureCanAddAsync`（連結祖先簽核鎖）→ 公式試算；任一失敗整條規則（含同筆動作）略過並記 error，錯誤訊息前加 `[目標表名]`。本筆寫入後 `CommitAsync` 才新增（Record.Create → AddAsync → RefreshParentsAsync），不執行目標表規則；若加總回寫到本筆，RecordManagement 重新讀取本筆回傳正確版本。簽核觸發時 ApprovalManagement 以 `IRecordRepository.ExemptFromApprovalLock(recordId)`（Postgres 存在 AppDbContext.ApprovalExemptions，ApprovalGuard 檢查本筆與祖先時略過）讓規則在同一交易改寫本筆、新增連到本筆的資料與回寫加總；離開後恢復鎖定，之後連到已核准資料的新資料也跟著鎖定。

RecordManagement.WriteNewAsync／WriteUpdateAsync 在既有交易內呼叫 AutomationEngine.ApplyAsync。條件／觸發用使用者輸入快照，規則依 Id 各執行一次；動作驗證沿用 DynamicValidator、LinkTargetValidator、FormulaApplier 試算。規則失敗略過並記 error，成功候選值再走正式公式及 repository 簽核檢查。log 與資料同交易；整批失敗都回復。這是有限資料轉換，不是可執行任意程式的工作流。

## 15. 現行介面與保存責任

- **草稿**：資料表沒有模式與分頁；「流程」區的 AutomationPanel 與 RecordList 的檢視草稿由 App.canLeaveView 一起檢查。useDraftGuard 與 hasDraft/isBusy 向 App 彙整離表與刷新保護；草稿沒有持久化。
- **側邊容器**：SidePanel 管理焦點圈限、Esc、捲動、全幅與返回焦點；SchemaPanel 統一結構與建立面板的草稿／busy 守門，內容元件保留業務邏輯。
- **單筆詳情**（2026-11-29 起單筆只有一層，不疊側欄）：資料區在右欄 `RecordPane`；頁面、收件匣、說法規則的「打開這筆」是 App.detailTarget → 同一個 `RecordPane` 整頁換過去（上方「← 回到〔頁面名〕」，原畫面用 v-show 保留）。表單裡點連結在同一欄換成那一筆，前面幾層保持掛著（未存內容還在），點麵包屑回去，離開有未存內容的那一層先確認。→ RecordDetailEntry（載入、POST/PATCH、409；存檔後以 `ruleChanges.ruleFilledChanges` 比對送出欄位、存前資料與伺服器回傳，寫出「規則填入：…」）→ RecordForm。PATCH 只送本次改動，選填可送 null；409 明確取得最新版本再套回變更。同欄位採本地修改。主筆成功記住 id，只重試失敗明細，不重建主筆；這些請求不是單一交易且無冪等鍵。
- **結構設定**：表頭與欄位列表 → SchemaPanel → AddFieldDialog／FieldSettingsDialog。App.runSchemaAction 管 busy，schemaFailure 留住錯誤；reloadSchema 更新版本但保留元件草稿。RelationWizard 的來源顯示名稱 PATCH 與本表建欄分開交易，部分成功必須明示。
- **分組統計（原「分析」分頁）**：工具列「分組統計」（openGroup(null)）或 DataGrid 表頭選單「分組統計…」（emit group）→ RecordList.openGroup 決定預設（從工具列：分組＝第一個單選或連結欄；從分組欄點：分組＝這欄；從數字欄點：合計＝這欄、分組＝第一個單選或連結欄）→ SidePanel「分組統計」內的 ReportPanel（start prop）。「調整篩選」先關面板再開篩選面板。RecordList.reportDefinition 只用已套用搜尋／篩選，reportRevision 在寫入後更新；不因分頁重算。ReportPanel 選完即算（不可變快照、150ms debounce 與序號避免舊回應覆蓋），沒有「更新報表」按鈕。載入／失敗清除舊統計；圖條只依 API 結果算比例，負值共用零軸。選項不跨刷新保存。「加到頁面」（ManageSchema 才顯示）以目前條件、合計與分組組成區塊（有分組＝長條圖），經 widgetPayload 檢查後由 `dashboardSave.addWidgetToDashboard` 加到最近看的頁面（沒有就建立「總覽」），提示的「查看」帶頁面 Id 經 RecordList → TableWorkspace → App.openPage。
- **流程復原**：AutomationPanel 分開讀寫狀態，loadSeq 排除舊讀取；recover 比較原快照與草稿的名稱、啟用、觸發、條件、動作區段，未改者採最新、已改者留本地，另按儲存才提交。啟停 409 不自動重送。ApprovalPanel 是詳情頁首一行（狀態＋送審／核准／退回）：核准或退回才展開意見框（退回必填），成功以 showToast 提示一次並讓 RecordDetailEntry 清掉「資料已儲存」；refreshRequired 在衝突或提交結果不明／後續 GET 失敗時要求先「載入最新狀態」，保留意見；狀態已不是待審時收起意見框。歷程只在 RecordHistory 時間線。
- **流程設計器第一批**：AutomationPanel 的規則表單加送審／核准／退回觸發、動作「今天」與「在另一張表新增一筆」區塊（目標表取自 store.tables；選表後 `suggestMappings` 依名稱建議對應，`mappingSources`／`sourceFieldsFor`／`compatible` 與後端相容規則一致，`createPayload` 整理送出）。卡片列出新增內容並可 emit `open-table`（TableWorkspace → App.selectTable）；簽核區由 `approvalFlow` 列出每個簽核動作下的規則；`ruleNotes` 加「新增的資料不連鎖」與「連到本筆會跟著鎖定」；`friendlyError` 翻譯跨表新增的常見錯誤。
- **流程頁**：純前端、唯讀推導，沒有新 API 或 migration。AutomationPanel 沿用 `GET /automations` 與 `/automations/logs`（切到流程模式時重讀，失敗顯示「重試」），頁面只放規則卡片；新增／編輯在 SidePanel（`editorOpen`，關閉或換規則時有草稿以 `confirmAction` 確認）。flowDiagram.js 計算：sortRules 依 Id（不分大小寫，等同 AutomationEngine 的 `OrderBy(r => r.Id)` 與資料庫 uuid 排序）給執行編號；describeRule 把觸發、AND 條件（`conditionNames`：等於／不等於／有填／沒填，數字與日期另有大於／小於）與動作寫成白話，並標出已刪除、停用或計算欄位；ruleNotes 說明後者覆蓋前者同欄位、條件只看使用者輸入快照、規則改值不連鎖觸發；logStats 依最近 100 筆紀錄統計，卡片「查看紀錄」列出該規則最近 20 筆（資料名稱經 `linkNames.fetchRecordNames`）。規則與簽核的操作寫在「管理說明」的「流程」段。
- **全站建立**：App.openCreation → CreatePanel → TableForm／MultiImportForm → ImportForm／TemplateCenter＋PresetsPanel。切方式或關閉有草稿須確認，寫入中鎖住。onCreated 記住已建立的表再更新目錄／hash，目錄失敗不重建；TemplateCenter 以 transferRetry 保存 {key, includeSampleData, operationId}，結果不明時鎖住範本與選項，只提供同一操作的「重試建立」或「重新檢查資料表清單」；403、400 與一般 409 直接顯示原因。WelcomePanel 搜尋完整表目錄，並非資料列查詢。換檔讀取失敗保留原預覽。MultiImportForm 保存逐表成功／失敗狀態，ImportForm.submit 回傳本次結果並發出 failed；批次結束定位首個失敗項目。每表 TableImport 使用外層交易，中途寫入失敗時建表與已寫資料一起回復。ImportForm／ImportRelations 經 transferRetry 保存送出快照與 operationId，網路中斷、5xx 或回應不完整時鎖住草稿，只提供同一快照的「重試確認」；400／422 及一般 409 才允許修正後換新鍵。快照只在記憶體，關閉或重新整理即失去。

- **關聯圖**：純前端、唯讀推導，沒有新增 API 或資料結構。App.showRelations（hash `#relations`）→ RelationGraph → loadTables（`GET /api/tables` 已含欄位）→ relationGraph.buildRelations 把每個啟用中的 Link 當一條邊（來源表＝多、目標表＝一），附上同 Link 的 Lookup 與目標表上 `rollupLinkFieldId` 指向它的統計欄 → layoutRelations 依連通分組，層級＝1＋所連目標最大層級（循環截斷），同欄依目標平均位置排序，未連結的表另列。卡片是 HTML 按鈕（可 Tab／Enter），連線是 SVG 路徑（滑鼠點選輔助，鍵盤改用卡片內連結列）。圖上的寫入只是開啟既有入口：App.useSchemaTable 讀最新結構當 selectedTable（不切換畫面），再以 openField('relation'|'detail') 或 openFieldSettings 開 SchemaPanel；保存仍走 fields/batch、POST tables 與欄位 PATCH／DELETE 的既有驗證、版本與交易，成功後 loadTables 讓圖重算。按鈕依 canManageSchema 顯示，授權仍由後端 ManageSchema 決定。流程七：卡片與未連結的表可按住拖到另一張表（pointer 事件，移動超過 6px 才算拖拉、放開後吞掉那次 click；全畫面 SVG 虛線與提示），emit `link-to` → App.graphLinkTo → openField('relation', targetId) → AddFieldDialog／RelationWizard `initialTargetId` 先選好對象。`layoutRelations` 讓子表格（isDetail 連結的來源）與第一個上層同一欄、排在上層正下方，連線為直線。

- **頁面（原儀表板；2026-11-23 第一批頁面與職務）**：「頁面」區左側列出 `GET /api/dashboards` 的結果（App.loadPages，hash `#page-{id}`；舊 `#dashboard` 轉到第一個頁面）→ DashboardPage（pageId、previewRoleId）→ DashboardWidget（數字卡、長條圖）／ListBlock（清單）／DetailBlock（明細，內嵌 RecordDetailEntry）；編輯在 DashboardWidgetEditor，純邏輯在 `dashboard.js`。API 由 DashboardsController → DashboardManagement（Application/Dashboards）→ PostgresDashboardRepository。資料表沿用 `dashboards`（migration 20261107090000_AddDashboards），migration `20261123090000_AddPagesAndJobRoles` 加 `RoleIds uuid[]`（既有列補空陣列＝全部人看得到），並建 `job_roles` 與 `workspace_member_job_roles`。以版本條件更新，衝突回 409 `dashboard_version_conflict`。
  - 區塊 `{id,type:kpi|bar|list|detail,title,tableId,filters,metric,valueFieldId,groupFieldId,size:small|medium|wide|large,sorts,visibleFieldIds,followWidgetId,followFieldId,alert,linkedColumns}`，每頁最多 24 個；寬度 small／medium／wide／large＝三分之一／一半／三分之二／整列（12 欄格線的 4／6／8／12）。`alert` 只准數字卡：大於 0 用警示色、等於 0 淡掉（DashboardWidget）。區塊副標由 `dashboard.filterText` 把條件寫成文字（今天、單選名稱、連結值的名稱）。保存時逐一驗證：表屬於本工作區、篩選（清單另含排序與顯示欄位）沿用 ViewQueryRules、sum／avg 只准數字或公式欄、長條圖分組只准文字／單選／連結／日期；「跟著」只能指向同頁的清單，清單要用本表指向對方表的連結欄；明細沒有 followFieldId 時必須同一張表，有的話是對方清單那張表指向明細這張表的連結欄（點品項看那個商品）；不能繞成一圈。清單的 `linkedColumns:[{linkFieldId,fieldId}]`（最多 8 個）直接顯示連結對方表的欄位：連結欄須是本表的連結、對方欄位須是文字／數字／日期／單選／公式（帶入欄不再往下串），連結欄或對方欄位已刪除時保存會略過不擋（其餘類型錯誤才拒絕）；改類型時連結帶來的欄位與明細跟著的連結欄也算「頁面用到」；`roleIds` 須是本工作區職務。
  - 清單：`POST /{id}/widgets/{widgetId}/records` 先檢查頁面權限，再把區塊的篩選（加上「跟著」的 `連結欄 eq 選的那筆`）、排序、顯示欄位交給 `RecordManagement.QueryViewAsync`（與共用檢視 records/query 同一條查詢），所以篩選、排序、筆數與分頁都在後端；有「跟著」但還沒選時回空清單。區塊有標紅條件時另回 `flags {rows, count, error}`（見下方「使用端只放工作需要的東西」）。日期篩選值 `today` 由 `ViewQueryRules` 在每次查詢時換成台灣時間的今天（共用檢視也適用）。
  - 連結帶來的欄位：值不經頁面 API，由 ListBlock 依每個連結欄以 `linkNames.fetchLinkedRecords`（資料表 `GET records?ids=`，權限同資料表 API）讀出連到的那幾筆，緊接在連結欄後面顯示（`dashboard.listEntries`；連結欄沒顯示時放最後），讀不到時那幾格空白；編輯中預覽也一樣。已刪除的連結欄位在畫面上略過、不算區塊問題。
  - 連動（DashboardPage）：`selection[widgetId]＝recordId`；明細跟著連結時，從被跟著清單這一頁的資料（`listRows`）讀選的那筆的連結欄值當作要顯示的資料，沒填時寫「選的那筆沒有填〔連結欄〕」；ListBlock 點一列 emit select，雙擊或 ↗ 整頁換成那一筆（RecordPane，「← 回到〔頁面〕」）；有東西跟著的清單載入後自動選第一筆；換選取前若跟著的明細有未存修改先確認。明細或詳情面板存檔後（`store.linkedRevision`）清單與數字重讀。
  - 建置按鈕與預覽：`store.canManageSchema()` 只在建置裡、而且沒在預覽時為 true，所以使用端（含管理者）與預覽時，新增區塊、給誰看、區塊工具列、區塊副標（條件說明）、調整版面、子表格表頭的建置選單都隱藏；使用端的管理者另有「編輯這一頁」。預覽選單只在建置裡。授權仍由後端決定。
  - 使用端只放工作需要的東西（2026-11-29）：區塊另有 `detailMode`（明細：`form` 表單、`summary` 唯讀摘要，舊資料沒有＝表單）、`labels:[{key,label}]`（欄名改短；key 是欄位 Id，連結帶來的是「連結欄 Id/對方欄位 Id」）、`highlights:[{key,operator:gt|lt,threshold|compareKey}]`（清單標紅，只比數字／計算欄，可比同一列的另一欄）、`actions:[{id,label,fieldId,value}]`（摘要上的按鈕，最多 3 個，只改本表啟用中的單選欄成啟用中的選項）。後端在 `ResolveAsync` 驗證：摘要至少一個欄位（沿用 visibleFieldIds）、按鈕只在摘要、標色只在清單；欄名或標色指到已不在區塊上的欄時略過不擋（同 linkedColumns），類型不對才拒絕。按鈕執行 `RunActionAsync`：先查頁面權限，再照保存的設定組成 `{欄位: 值}` 呼叫 `RecordManagement.UpdateAsync`（同一般修改的驗證、版本 409、計算、規則與修改紀錄），前端只送哪一筆與看到的版本。前端：`DetailSummary` 顯示選定欄位（計算欄點數字才出現 `explainField` 的算式）、按鈕與「修改」（開單筆詳情）；表單模式在使用端是 `RecordForm simple`（算式點數字才出現、不列「連到這筆的…」、沒有路徑與調整版面）。標紅在後端算（`Application/Dashboards/ListHighlighting`，2026-11-29 起）：`QueryListAsync` 用同一個查詢（區塊篩選加跟著條件）讀出符合的全部資料，連結帶來的欄位每個連結欄分批讀對方那幾筆存好的值，套同一套規則（空白不當 0；存檔後欄被刪或改類型的規則略過），回傳 `flags.rows`（這一頁哪幾列哪幾欄標紅）與 `flags.count`（全部的標紅筆數）。超過 1000 筆（`ListHighlighting.MaxRows`）不算全部，回 `count: null, error: "too_many"`，這一頁的列照樣標色。每次讀取時算，不存成計算欄，所以庫存變了下一次讀取就跟著變。前端 ListBlock 只依回傳上色，底部寫「共 N 筆・M 筆標紅」或「資料太多，無法計算標紅」，emit `flagged`（筆數、讀取中 null、`too_many`、讀取失敗 `error`）；DashboardPage 按按鈕前若跟著同一個清單的其他清單有標紅、還在讀取、資料太多或讀取失敗，先確認（例如「『品項』有 2 項標紅，仍要標為已出貨？」）。編輯區塊時的預覽（還沒保存）不標紅。
  - 數字卡點下去（2026-11-29）：`QueryListAsync` 也接受資料表來源的數字卡，用卡片的篩選（平均另加「數值欄不空白」，筆數才一致）走同一條查詢，篩選、分頁、筆數在後端；前端 `DashboardPage.openCard` 在頁面裡展開（2026-12-01 不開側欄）：放在這排數字卡後面，用 ListBlock 列出（欄位照卡片用途：名稱欄、第一個連結欄、第一個日期欄、條件用到的欄、計算的欄，最多 6 欄），再點一次或「收起」關掉，點一列整頁換成那一筆。
  - 收件匣數字卡（2026-11-29）：區塊 `source:"inbox"`（`tableId` 為空 Guid）只能是數字卡、只算筆數、沒有篩選（`NormalizeSourced`）；`ComputeAsync` 用 `IInboxRepository.CountPendingAsync` 算目前工作區待處理的訊息。點下去打開收件匣。編輯器「算什麼」多一個「收件匣（待確認的訊息）」。
  - 範本需要的小補充（2026-11-29）：寬度多 `quarter`（四分之一，四張數字卡一列）；數字卡 `unit`（數字後面的字，最多 20 字，例如「項低於最低庫存」，沒填＝筆數）；清單也可以有 `actions`（每一列一個按鈕，例如「入庫」，規則與執行同摘要按鈕，`RunActionAsync` 接受清單）；清單 `newestFirst`（其餘依建立時間新到舊，例如「最近出貨」）與 `emptyText`（沒有資料時的一句話，最多 40 字）。同一列的數字卡與清單等高，明細照內容高度。
  - 修正批（2026-12-01）：長條圖分組欄是日期時可 `groupBy:"month"`（`IReportRepository.AggregateAsync(groupByMonth)`，SQL 取 yyyy-MM、依月份排；前端照時間順序全部列出）；日期條件值多 `monthStart-N`（往前 N 個月的 1 日，1–24，例如 monthStart-5＝近 6 個月）；清單 `rowLimit`（1–20，先只列最近幾筆，「看全部」才分頁）；標紅可以 `today:true`（日期欄和今天比，例如出貨日期早於今天＝延遲；後端以日數比）。按鈕前的確認用標紅列的白話（ListBlock `flag-details`，例如「碳粉匣 數量 3、庫存 2，仍要標為已出貨？」）。使用端不放「重新整理」，切回分頁時自動重讀。摘要上只有第一個按鈕是主按鈕。新增一筆的按鈕打開那筆時寫明「已建立，可以直接修改」；單筆標題沒有名稱欄時用連到的資料名稱（例如請購單顯示商品名稱）。表單裡「連到這筆的…」是小表格（新的在前，附日期、狀態等摘要欄，先列 5 筆，「看全部」）。資料區一進去開第一張有明細表的主表（`dataArea.firstMainTable`）；寬螢幕的檢視只在目錄裡，工具列不再有檢視下拉。
  - 新增一筆的按鈕（2026-11-29）：`actions[]` 多 `kind:"create"` 與 `create:{tableId, values:[{fieldId, source:value|field|today|record, value?, sourceFieldId?}]}`，對應與規則的跨表新增相同，存檔時以 `AutomationRules.ValidateCreatesAsync` 檢查（不能新增到自己這張表；目標表或欄位之後被刪就略過那一項）。`RunActionAsync` 讀出這筆、照對應組出資料，呼叫 `RecordManagement.CreateAsync`（預設值、驗證、連結、計算、目標表的規則、修改紀錄都相同），回傳新的那筆，前端打開它讓人補其他欄位。權限：頁面看得到＋EditRecords。改欄位類型會檢查按鈕帶入的來源與目標欄位。
  - 「頁面」區左側：我的頁面 → 共用 → 其他職務（資料表、關聯圖在「資料」區，成員在「成員」區；以職務預覽時上方只剩「頁面」或依職務的「也能開資料表」多一個「資料」）。整條側欄捲動。「建立新工作區」是 WorkspaceSwitcher 下拉的最後一項。
  - 職務與預覽：頁面「給：…」開職務勾選（PUT 帶 roleIds）；管理者在頁面右上「以〔職務〕預覽」→ App.startPreview 以 `?asRole=` 重讀側欄、依該職務的 canOpenTables 決定資料表與關聯圖、頁面不顯示編輯按鈕，並照進入規則跳到該職務的第一頁。`/api/auth/me` 回 `jobRoles`、`canOpenTables`；`canSeeTables()` 為 false 時 #table／#relations 轉回頁面，看不到的頁面顯示「你沒有這個頁面的權限。」（後端 403）。
  - 側欄分區與進入規則（純邏輯 `pageGroups.js`）：`groupPages` 把後端順序的頁面分成我的頁面（限定職務且自己有；預覽時＝那個職務）、共用（沒限定）、其他職務（只有管理者拿得到，旁邊寫職務名）；`landingPage`＝我的頁面第一頁，否則共用第一頁。App.route 沒有網址時走 `firstPage()`，管理者也一樣（沒有職務就是總覽）；都沒有頁面時管理者回資料表首頁，成員看到「還沒有你的頁面，請管理者設定」。頁面順序：管理者在側欄拖拉或 Alt＋↑↓（`movePage` 算出整個工作區的新順序）→ `PUT /api/dashboards/order`，migration `20261126090000_AddPagePosition` 加 `Position`，既有頁面依原本名稱順序編號。
  - 計算不另寫 SQL：`data` 端點對每個元件重用 IReportRepository.AggregateAsync（同一條 COUNT／SUM／GROUP BY，最多 200 組），所以跨表統計就是一頁裡多個元件各算各的表，不做跨表 join。平均＝加總÷有值筆數：後端替該元件多加一個 `notEmpty` 條件，空白不當 0；沒有資料回 null。單一元件的 400／404（表被刪、欄位停用、分組過多）只寫進該元件的 errorCode，不讓整頁失敗；前端也先用 widgetProblem 擋下指向已刪表／欄位的元件不送出。
  - 前端：數字卡與長條圖一次以 `POST /{id}/data` 計算，序號排除舊回應。沒有編輯模式與草稿：管理者的加區塊、修改、往前／往後、⇔ 寬度、移除、改名、誰看得到都經 `dashboardSave.updateDashboard`——讀最新版本、以區塊 Id 套用這個動作、帶版本 PUT（roleIds 沒改就沿用最新的）；409 時再讀一次重做（不會蓋掉別人的修改），仍失敗才提示並重新載入。新增頁面從側欄「頁面」旁的＋直接 POST；刪除先讀最新版本再 DELETE；被其他區塊跟著的清單不能移除。區塊面板即時預覽：數字卡與長條圖用 `POST /api/dashboards/data`，清單用資料表的 records/query（不含「跟著」條件）。上次看的頁面存 localStorage（依工作區），決定分組統計「加到頁面」加到哪個。長條排序、取前 10 組並合併「其他」由 chartRows 計算（平均不合併），連結欄分組顯示名稱。
  - 範本的表單版面：`TemplateTable.Layout` 依序列欄位代號，「# 標題」是群組、「#- 標題」是預設收合的群組；TemplateCenter 建好欄位後經 `TableManagement.UpdateFormLayoutAsync`（與「調整版面」同一條驗證）寫入。
- 範本附職務與頁面（進銷存）：AppTemplate.Roles（職務名稱）與 Pages（`TemplatePage(Name, Roles, Widgets)`，TemplateWidget 以 Key／Follow／FollowField 描述「跟著」，Sorts／Columns 描述清單）。TemplateCenter.BuildAsync 在同一交易內：`JobRoleManagement.EnsureAsync`（同名職務沿用）→ 每頁經 DashboardManagement.SaveAsync 建立（名稱已有時加最小可用編號，排在既有頁面之後）。範例資料的日期可用 `TemplateDays(n)`，套用時換成台灣時間今天加 n 天。範本預覽（`GET /api/templates`）另回 `roles` 與 `pages`；前端套用後若多了頁面，就照進入規則打開頁面。
- 進銷存的倉管、業務、老闆頁（2026-11-29，第一批介面調整）：職務多「業務」「老闆」。倉管頁上方四張四分之一寬的數字卡（今天要進、今天要出〔含逾期〕、快沒了、逾期未到，都有單位），接著是每天要處理的「今天要進」「逾期未到」（2026-12-01 移到前面），再來「快沒了」清單＋「來龍去脈」摘要（現有、在等它的出貨、已叫未到、最低庫存、還能撐幾天、供應商；按鈕「請購」建一筆請購單〔數量＝建議訂購〕、「調整庫存」建一筆庫存調整，都打開那筆），最後是跟著它的「最近出貨」「最近進貨」（新的排前面，狀態用欄顯示，因為帶入欄不能篩選）；「今天要進」「逾期未到」附供應商電話、每列「入庫」。業務頁：收件匣待確認、未出貨、缺貨要跟客戶說、延遲四張卡，「訂單進度」（缺貨的排前面再依出貨日）＋這張單的品項（可出貨負的標紅），「查可出貨」。老闆頁（2026-12-01 修正）：本月出貨金額（出貨單金額＝明細數量 × 單價合計，條件出貨日期 ≥ 本月 1 日）、收件匣待確認、延遲出貨、缺貨品項四張卡，近 6 個月出貨金額長條圖（依月份），下方三種異常並排（庫存不夠出的單、延遲出貨、逾期未到的進貨，各先列 5 筆）。出貨頁加四張卡（要出貨、庫存不夠、延遲、今天已出），要出貨的單逾期的日期與「庫存不夠」標紅；出貨頁統一用「庫存不夠」＝數量比現有庫存多（出貨單統計 `over_items`，明細帶入 `product_on_hand`），品項旁邊寫「所有未出的單共要」。老闆頁趨勢是本月以前的 6 個完整月份。範例資料多了更早的 60 天出貨（獨立亂數，期初庫存加回，今天的數字不變）與「辦公椅」專案單（補平出貨特別少的週）。單價、進價等不顯示合計（範本 `HiddenTotals`）。業務頁延遲的單標紅。倉管頁「快沒了」多「已叫」欄、已叫的排後面，「最近出貨／進貨」先列 5 筆。出貨明細、進貨明細拿掉重複的「商品名稱」帶入欄。缺貨（2026-12-01 確認）＝單裡有商品的可出貨是負的：明細帶入商品的可出貨，出貨單統計「庫存不夠出的品項」（條件另加出貨狀態＝待出貨，已出貨、已取消的單是 0）。新增表：請購單、庫存調整（現有庫存加上調整合計，2026-12-01 確認）；商品加最高庫存（手填）與建議訂購（＝最高 − 現有 − 已叫未到，小於 0 給 0；IF 公式，已叫未到是「未入庫進貨明細」的條件統計）；進貨單加預計到貨日、供應商電話；商品加已叫未到、調整合計；出貨明細加單價、金額。
- 進銷存出貨頁（2026-11-29）：左邊「要出貨的單」（出貨日期≤今天、待出貨，逾期的排前面）與「今天已出貨」，右邊「撿貨單」（唯讀摘要：客戶、電話、地址、出貨日期、單號，按鈕「標為已出貨」）與「品項」（商品、數量、備註，從商品帶來「庫存」，數量大於庫存標紅）。比的是現有庫存不是可出貨（可出貨已扣掉這張單自己）。範例資料今天第二張單多了碳粉匣 3 個（庫存 2）示範標紅。`TemplateWidget` 加 `Summary`、`Labels`（欄位代號，連結帶來的寫「連結欄/對方欄位」）、`Highlights`、`Actions`。
- 進銷存範本（2026-11-28，`TemplateCatalog.Inventory.cs`）：
供應商、商品、客戶、出貨單／明細、進貨單／明細。商品的庫存全是一般欄位組出來的：已入庫合計、已出貨合計是有條件的統計（明細的帶入欄「進貨狀態＝已入庫」「出貨狀態＝已出貨」），現有庫存＝`IFBLANK({期初庫存}, 0) + {已入庫合計} - {已出貨合計}`；示範用的近 90 天出貨量／筆數（期間）、日均用量（近 90 天少於 10 筆時 `BLANK()`）、安全量、建議最低庫存、缺口、還能撐幾天、平均進價（avg）也都是計算欄，程式裡沒有寫死補貨規則。範例資料由 `InventoryHistory` 以固定種子模擬 180 天（出貨不超過庫存、低於叫貨點向主要供應商下單），日期以 `TemplateDays` 依套用當天推算，每次內容相同。TemplateRollup 描述範本統計欄的條件與期間（欄位是子表代號）。
- 範本附頁面（舊）：AppTemplate.Dashboard（TemplateWidget 以範本欄位代號描述）在 TemplateCenter.BuildAsync 的同一交易內經 DashboardManagement.SaveAsync 建立「○○總覽」（與表名相同的編號後綴），驗證與手動建立相同；卡片無效時整組範本回復，同一 operationId 重送不重複建立。

- **歷程與復原**：
  - **記錄**：migration 20261108090000_AddRecordChanges 新增 `record_changes`（TenantId、TableId、RecordId、Kind created／updated／deleted／restored、Source、ActorId、ActorName、At、Version、Changes jsonb `[{field,before,after}]`），另加 records 已刪除資料的部分索引。寫入點只有 `PostgresRecordRepository.AddAsync／UpdateAsync`：與資料同一交易寫一列，UpdateAsync 先讀出舊 Data／DeletedAt，以 `RecordDiff.Compute` 逐欄比較（null 與缺少同義；公式欄變動也記），沒有實際變動且不是刪除／還原時不記。因為所有寫入都經 repository，格線、批次、匯入、範本、規則、母表重算、欄位設定變更與還原都會留下紀錄；簽核狀態不在這裡記（ApprovalInfo 已有歷史，前端合併顯示）。直接 SQL 的欄位刪除清鍵（PostgresTableRepository）不另記，Application 層先逐筆移除的那次會記為「欄位設定變更」。
  - **來源與操作者**：`Application/History/RecordHistory.cs` 的 `ChangeAmbient` 以 AsyncLocal 保存。Program.cs 在 UseAuthentication 之後以中介程式設定操作者（sub、name 或 email；免登入為空）。來源由各服務以 `using var source = ChangeAmbient.Use(...)` 標示，內層優先：FormulaApplier.RefreshParentsAsync＝formula、AutomationEngine.CommitAsync 與簽核觸發規則＝automation、TransferExecution 匯入／關聯＝import、TemplateCenter.BuildAsync＝template、TableManagement 改公式重算與刪欄位＝schema、RecordManagement.BatchAsync＝batch（`UseIfUnset`，被匯入呼叫時保持 import）、RestoreAsync＝restore，其餘為 manual。
  - **回收區與還原**：`RecordHistoryManagement` 檢查表屬於本工作區後呼叫 `PostgresRecordHistoryStore`（ListAsync、ListDeletedAsync；刪除者以「刪除後版本」對到這一次的 deleted 紀錄）。`RecordManagement.DeleteAsync` 在交易內先沿啟用中的子表格連結（`IsDetail`）收集要一起刪的資料（子先於母，最多 2000 列），對每筆檢查是否被範圍外的資料以連結引用（有則 409 `record_referenced`），再以同一個 `DeletedAt`（截到微秒）逐筆刪除並重算母表。`RecordManagement.RestoreAsync` 在交易與工作區鎖內：`IRecordRepository.GetDeletedAsync` 取已刪除資料（未刪除回 409 `record_not_deleted`，版本不符 409 `record_version_conflict`）→ 只留目前存在的非計算欄位 → DynamicValidator（以自身為 existing，停用選項等舊值保留；新的必填仍檢查）＋ LinkTargetValidator（existing＝null，連結舊值也重查目標是否存在）→ FormulaApplier → `Record.Restore` → UpdateAsync（ApprovalGuard 檢查祖先簽核鎖）→ RefreshParentsAsync；接著以 `IRecordRepository.ListDeletedLinkedAsync` 找出同一刪除時間、連到它的子表格資料，依序同樣還原。不執行自動化規則。任何錯誤整筆拒絕，資料留在回收區。
  - **前端**：RecordDetailEntry 底部 `RecordHistory`（`<details>` 展開才讀取；record.version 變動時若已展開就重讀；`timeline` 合併 approval.history；連結值以 `historyLabels.loadLinkLabels` 查名稱）。資料表「更多」選單的「回收區」（TableWorkspace，canEditRecords）呼叫 RecordList.openRecycle 開 `RecycleBin` 側邊面板：後端分頁、還原後 emit restored 讓 RecordList 重新載入並更新報表；422／403 就近顯示 `restoreFailure` 白話原因，409／404 重新整理清單並以提示說明。刪除確認框標題寫出資料名稱、內文「可從回收區還原。」；被其他資料連到時回 `record_referenced`（附 referencingTableId／Name／FieldLabel／Count／RecordId），前端提示附「查看」。主格線改成勾選刪除（`recordSelection.js`：勾選只記 Id、重讀後只保留這一頁還在的、送審中與已核准的不能勾）：RecordList.removeSelected 逐筆先 `delete-check`，被擋的不刪並說明，確認一次後逐筆 DELETE（各自一個交易，不假裝整批成功，結果寫出成功與失敗筆數）；子表格仍是每列 ×，先呼叫 `delete-check`（RecordManagement.CheckDeleteAsync：同 DeleteAsync 的子表格範圍與引用檢查、只讀），會被擋就直接提示、不跳確認框；真正刪除時仍在交易內重查。修改紀錄的系統自動重算（source formula／schema 的 updated）預設收起；連到已刪除資料時顯示「（已刪除的資料 #…）」。

## 16. 程式追讀路徑

建議依序閱讀：先資料模型與一般讀寫，再關聯與公式，最後交易與權限。詳情、結構面板、排版、檢視、報表、簽核與自動化的呼叫路徑見第 10–15 節。

1. **定位與分層**：Domain 的 Table／FieldDefinition／Record；Application 的 TableManagement／RecordManagement；Infrastructure 的 PostgreSQL repository 與 EfUnitOfWork；WebApi 的 Controllers／WorkspaceResolutionMiddleware。Vue 只經 HTTP 操作，資料內容放 records.Data JSONB，使用者建表不做 DDL；DemoDataSeeder 與 TemplateCenter 以一般 API 路徑建立範本。
2. **讀取與查詢**：RecordList → RecordsController → RecordManagement → PostgresRecordRepository → LookupReader → DataGrid。先看 GET records 的既有契約，再看共用檢視 POST records/query 的 QueryViewAsync、ViewQueryRules、ViewQuerySql；篩選、排序、COUNT 與分頁在後端，不能以目前頁面代替全量。
3. **格線修改**：GridEditor → grid.js 的 parseCellInput／createSaveQueue → PATCH records（data 只含改動、expectedVersion）→ RecordManagement.UpdateAsync → 合併與驗證 → WriteUpdateAsync → AutomationEngine → FormulaApplier → repository → RefreshParentsAsync。資料庫以 Version 條件更新；追 422 保留輸入、409 明確重套，以及同筆依序保存。
4. **建表與建欄**：TableForm／AddFieldDialog → TablesController／FieldsController → TableManagement → Domain → PostgresTableRepository。fieldKey.js 產生不可變鍵，label 可改；DynamicValidator 是最終型態規則，規則收緊先驗既有資料。批次 fields/batch 在單一交易，Lookup 用 lookupSourceFieldKey 綁同批 Link。
5. **關聯與明細**：RelationWizard → relationPayloads；LinkTargetValidator 驗證存在／工作區，LookupReader 讀時計算；SubtablePanel 走自己的 Record API。FormulaApplier.RefreshParentsAsync 重算新舊母表，RollupSourceFieldId 等於 Link 表 COUNT，其他合法數值來源表 SUM。
6. **公式與交易**：FormulaEditor／formulaText.js 把名稱轉 FieldKey；FormulaExpression 用遞迴下降解析器，ExpressionCycle／OrderExpressions 處理相依；records/preview 與正式保存共用 FormulaApplier。ChangeFormulaAsync 更新與全表／母表重算同交易。IUnitOfWork → EfUnitOfWork；批次貼上 dryRun 不執行自動化，正式提交仍重驗。
7. **權限與隔離**：api.js 帶 X-Workspace-Id；middleware 驗會員並取角色，Controller 的 ReadData／EditRecords／ManageSchema 授權，repository 帶 TenantId。免登入共用 admin 僅供本機展示。
9. **收件匣**：InboxArea → InboxController → InboxManagement（IInboxInterpreter、InboxCandidateSearch、PlanAsync／WriteAsync → RecordManagement.BatchAsync）→ PostgresInboxRepository；修改紀錄的 SourceRef 由 ChangeAmbient 帶進 PostgresRecordRepository.Track。
8. **頁面與職務**：App.loadPages → DashboardsController → DashboardManagement（`IPageViewerContext` 判斷職務；`QueryListAsync` 轉給 RecordManagement.QueryViewAsync）→ PostgresDashboardRepository；職務 JobRolesController → JobRoleManagement（Application/JobRoles）→ PostgresJobRoleRepository；成員指派 WorkspaceMembersController `members/{userId}/job-roles`。前端 DashboardPage → ListBlock／DetailBlock，MembersPanel 管職務。

**自己驗證**：在瀏覽器 Network 抄一個 GET、PATCH、query、reports、approval 或 automations 請求，搜尋 Controller 路由，順著 Application 介面追 Infrastructure。

前端由 `src/components/` 追入口，純邏輯在 `src/*.js`。

嘗試非法型態、過期版本、viewer 寫入，找到拒絕位置；再刷新確認保存。AI 目前未接模型：收件匣用規則模擬判斷（`IInboxInterpreter`），寫入仍走相同的批次寫入 API。

現況與下一步見 [ROADMAP.md](../ROADMAP.md)。
