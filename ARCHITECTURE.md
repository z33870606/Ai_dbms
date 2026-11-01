# TableMint 架構

依最終程式碼整理，2026-11-01。這份文件說明「資料怎麼存、怎麼算、誰能改」。逐檔閱讀路線見 [CODE_WALKTHROUGH.md](CODE_WALKTHROUGH.md)；進度與驗證紀錄見 [PROGRESS.md](PROGRESS.md)。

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
    API[Controllers: Tables Fields Records Imports Workspaces Members Presets Demo]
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
| Domain | `Table`、`FieldDefinition`、`Record` 與不變條件（FieldKey 與型別不能改、Version 遞增） | 沒有資料庫或 HTTP 相依 |
| Infrastructure | EF Core repository、jsonb 查詢、樂觀鎖、交易實作 | 不做業務判斷 |

專案參考：`Domain ← Application ← Infrastructure`，`WebApi` 參考 Application 與 Infrastructure；前端只透過 HTTP。

## 3. 資料模型

### 3.1 畫面上的「資料表」不是資料庫的 CREATE TABLE

| 使用者看到 | 資料庫裡 |
|---|---|
| 一張資料表「客戶名單」 | `tables` 一列 |
| 欄位「電話」 | `fields` 一列（`FieldKey`、`Type`、驗證規則、`Position`） |
| 一筆客戶資料 | `records` 一列，內容在 `Data` jsonb：`{"f3a9…": "02-1234"}` |

| 資料表 | 保存 | 重點約束 |
|---|---|---|
| `workspaces` / `workspace_members` / `workspace_invitations` | 工作區、成員角色、邀請 | 成員主鍵 `(WorkspaceId, UserId)` |
| `tables` | 資料表中繼資料、`DisplayFieldId`、`FormLayout` jsonb | `TenantId` → workspaces；`Version` 樂觀鎖 |
| `fields` | 欄位定義 | 同表 `FieldKey` 唯一；Link／Lookup／Rollup 以欄位 Id 互相指向 |
| `records` | 動態內容、獨立 Approval jsonb | `Data` jsonb + GIN 索引；`Version` 樂觀鎖；軟刪除 |
| `field_presets` | 常用欄位範本 | 屬於工作區 |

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

## 4. 關聯

### 4.1 Link：jsonb 裡的 Id，不是資料庫外鍵

Link 欄位在 `fields.LinkedTableId` 綁定目標表（建立後不能改），每筆資料存目標資料的 Id。寫入時 `LinkTargetValidator` 確認目標存在、未刪除、屬於同一工作區。

不用資料庫外鍵的原因：外鍵只能建在固定的欄位上，而這個值在 jsonb 裡、欄位又是使用者動態建立的。資料庫本身沒有 JSONB 外鍵；目前 RecordManagement.EnsureNotReferencedAsync 會阻擋被 Link 引用的資料刪除（record_referenced）。這是應用層保護，不是資料庫 FK。

### 4.2 顯示名稱

每張表可指定 `DisplayFieldId`，代表「這筆資料叫什麼」，用在 Link 選單、連結徽章。未設定時用第一個啟用中的文字欄，再沒有就顯示 Id 前 8 碼。刪除該欄位時自動清回未設定。

### 4.3 Lookup（帶入）：讀取時計算

Lookup 指定「本表哪個 Link」與「目標表哪個欄位」。`LookupReader` 在列表與單筆讀取時批次讀出目標值，不寫進 data。所以來源改了，帶入值立刻跟著變（即時，不是快照）。需要保留當下值（例如成交價）時要另建一般欄位。

### 4.4 明細表與統計

明細表只是另一張一般資料表，有一個 Link 指向母表。工作台在母表單筆畫面下方嵌入明細區（`SubtablePanel`），讀寫仍走明細表自己的 Record API（以 Link 欄位篩選母表 Id）。

母表的「統計明細表」是一種 Formula：`RollupLinkFieldId` 指向明細表上的 Link，`RollupSourceFieldId` 指要加總的數字或公式欄；**來源就是 Link 本身時代表 COUNT（筆數）**。這樣不需要新增資料欄位就能區分 SUM 與 COUNT。

## 5. 計算

### 5.1 策略：寫入時計算

公式結果在寫入時算好存進 data。好處是列表、排序、篩選、報表可直接讀 jsonb；代價是來源或公式改變時要主動重算。Lookup 則是讀取時計算。

### 5.2 一筆資料寫入時的順序（全部在同一交易）

1. 使用者送出的值 → `FormulaApplier.RejectClientValues`（公式欄不能由外部寫入）。
2. 合併 PATCH → `DynamicValidator` 驗證型態與規則 → `LinkTargetValidator`。
3. `AutomationEngine.ApplyAsync`：符合條件的同筆規則，失敗略過並記錄；接著 `FormulaApplier.ApplyAsync`：先算統計明細表（SUM／COUNT），再取 Lookup 的數字，最後依相依順序（拓撲排序）算各公式；循環引用拒絕。
4. `PostgresRecordRepository` 取得工作區交易鎖、檢查本筆與 Link 祖先簽核鎖，再以 Version 條件更新。
5. `FormulaApplier.RefreshParentsAsync`：找出引用這張表的母表統計欄，重算受影響的母表資料（新舊兩個母表都算，涵蓋「改連結」）；深度上限 8，衝突時重試 3 次。

### 5.3 公式語言

`FormulaExpression` 是自寫的遞迴下降解析器，先轉成語法樹再計算，**不使用 eval**。

| 支援 | 規則 |
|---|---|
| `{FieldKey}`、數字、`+ - * /`、括號、負號 | 引用本表 Number、Formula、或讀出數字的 Lookup |
| 比較 `= <> != < <= > >=` | 成立為 1、不成立為 0；不能連續比較（`a < b < c`） |
| `IF(條件, 是, 否)` | 條件非 0 為成立；只計算被選到的那一邊 |
| `ROUND(值, 位數)` | 四捨五入（遠離零），位數 0–10 |

- 空白：任一用到的欄位空白 → 結果空白（null）；IF 的條件空白 → 結果空白。
- 除以零、溢位：拒絕寫入（`formula_divide_by_zero`、`formula_overflow`），不存錯誤值。
- 精度：C# `decimal`（約 28 位有效數字），不自動四捨五入。
- 上限：運算式 500 字、巢狀 50 層。

### 5.4 前端預覽與後端最終計算共用同一段程式

前端不自己算公式：

- `POST /api/tables/{id}/records/preview`：表單輸入時，伺服器用 `FormulaApplier.ApplyAsync` 試算，不寫入。
- `POST /api/tables/{id}/formulas/preview`：設計公式時檢查語法與引用，用前幾筆資料試算。

### 5.5 修改公式

`PUT /api/tables/{id}/fields/{fieldId}/formula`：驗證（語法、引用、循環）→ 更新定義 → 逐頁（200 筆）重算所有資料並連帶更新母表，全部在同一交易。任何一筆失敗就全部回復（`formula_recompute_failed`）。統計明細表目前不能修改，只能刪除重建。

### 5.6 自動化的計算順序（已實作，詳見第 15 節）

使用者更新 → 驗證 → 自動化規則（只能改同一筆的可寫欄位，不能碰公式、帶入與簽核狀態）→ 公式計算 → 寫入。規則觸發的更新不再觸發規則（防迴圈），並寫執行紀錄。見 [TODO_NEXT.md](TODO_NEXT.md)。

## 6. 權限與隔離

| 角色 | 政策 | 可以做 |
|---|---|---|
| admin | `ManageSchema`＋以下 | 建表、建欄、改公式、顯示名稱、成員 |
| editor | `EditRecords`＋以下 | 新增、修改、刪除、批次寫入資料，表單預覽 |
| viewer | `ReadData` | 只能讀 |

- `WorkspaceResolutionMiddleware` 依 `X-Workspace-Id` 確認登入者是成員並取出角色；所有 repository 查詢都帶 `TenantId`，用已知 Id 也讀不到別的工作區。
- 權限在伺服器端檢查；前端隱藏按鈕只是體驗，不是防線。
- 本機展示模式（`Authgear:Enabled=false`）沒有登入，所有人共用預設工作區且都是 admin，只能用於本機展示。

## 7. 版本、交易與批次

- **樂觀鎖**：Table 與 Record 都有整數 `Version`。寫入時帶 `expectedVersion`，資料庫以 `WHERE Version = expected` 更新；被別人先改就回 409，前端保留使用者輸入並提供「載入最新版本並重新套用」。
- **交易**：`IUnitOfWork`（Application 介面）→ `EfUnitOfWork`（Infrastructure）。已在交易中就沿用，否則開新交易；例外時回復並清掉 EF 追蹤狀態。
- **批次寫入資料** `POST /records/batch`（最多 200 列）：先驗證全部列（型態、必填、Link、版本、公式能否計算），任一列有錯回 422／409 並帶回每列錯誤；全部通過才在單一交易寫入。`dryRun=true` 只驗證，用於貼上預覽。
- **批次建欄** `POST /fields/batch`（最多 50 欄）：同一交易逐欄建立，任一欄失敗全部回復。Lookup 可用 `lookupSourceFieldKey` 指向同批建立的 Link。

## 8. API 一覽

```text
POST   /api/tables                                  建表（可帶初始欄位）
GET    /api/tables                                  列出目前工作區的表
GET    /api/tables/{tableId}
PATCH  /api/tables/{tableId}                        改名稱、顯示欄位（displayFieldId / clearDisplayField）
DELETE /api/tables/{tableId}?expectedVersion=

POST   /api/tables/{tableId}/fields                 單一欄位
POST   /api/tables/{tableId}/fields/batch           多欄位（交易）
PATCH  /api/tables/{tableId}/fields/{fieldId}       名稱、規則、啟用
PUT    /api/tables/{tableId}/fields/{fieldId}/formula   修改公式並重算
DELETE /api/tables/{tableId}/fields/{fieldId}?expectedVersion=
POST   /api/tables/{tableId}/fields/reorder
POST   /api/tables/{tableId}/formulas/preview       公式語法檢查與試算

GET    /api/tables/{tableId}/records                分頁、排序、單欄等值篩選、文字搜尋
POST   /api/tables/{tableId}/records
POST   /api/tables/{tableId}/records/batch          批次新增／修改（交易、dryRun）
POST   /api/tables/{tableId}/records/preview        表單公式預覽
GET    /api/tables/{tableId}/records/{recordId}
PATCH  /api/tables/{tableId}/records/{recordId}     { data, expectedVersion }
DELETE /api/tables/{tableId}/records/{recordId}?expectedVersion=
```

另有 `/api/workspaces`、`/api/workspaces/{id}/members`、`/api/workspaces/{id}/invitations`、`/api/invitations/accept`、`/api/imports/xlsx`（讀 Excel 並建議欄位）、`/api/tables/import`（依建議建表並寫入）、`/api/demo/orders`（範例資料）。錯誤格式為 `application/problem+json`，帶穩定的 `code`；400 參數或結構錯誤、404 不存在、409 版本衝突或會讓既有資料失效、422 資料不符合欄位規則。

## 9. 工作台模組

| 區域 | 主要檔案 | 職責 |
|---|---|---|
| 殼層 | `App.vue`、`store.js`、`api.js` | 登入、工作區、對話框、帶 token 的 HTTP |
| 格線 | `RecordList`、`DataGrid`、`GridEditor`、`PastePreview`；純邏輯 `grid.js` | 選取、鍵盤、格子編輯、同筆依序儲存、衝突處理、貼上預覽、欄寬 |
| 結構 | `AddFieldDialog`、`BatchFieldForm`、`FieldDraftRows`、`RelationWizard`、`DetailWizard`、`FieldForm`、`FieldSettingsDialog`；純邏輯 `fieldBatch.js` | 批次建欄、關聯精靈、明細精靈、欄位設定 |
| 公式 | `FormulaEditor`；純邏輯 `formulaText.js` | 名稱與識別碼互轉、呼叫伺服器預覽 |
| 單筆 | `RecordForm`、`SubtablePanel`、`LinkPicker`、`LinkedRecordModal` | 完整表單、明細區、連結選擇 |
| 周邊 | `ImportForm`、`PresetsPanel`、`MembersPanel`、`TableForm` | Excel 匯入、常用欄位、成員 |

`SubtablePanel` 保留既有 `InlineCell` 互動；衝突／驗證失敗保留 raw 輸入，重套用只 PATCH 該格。完整明細表單也只重送修改欄位。`formula.js`（舊的前端計算）已不再被引用。

## 10. 名詞解釋

程式與 API 用英文識別名；畫面上給使用者看的用右欄的說法。

| 名詞 | 意思 | 畫面上的說法 |
|---|---|---|
| Table | 使用者定義的資料集合 | 資料表 |
| Field Definition | 表裡的一個欄位，定義值的意義與規則；只屬於一張表 | 欄位 |
| Field Key | 欄位不可變的內部識別，是 jsonb 的鍵 | 不顯示 |
| Label | 欄位顯示名稱，可隨時改 | 欄位名稱 |
| Record | 表裡的一筆資料 | 資料、一列 |
| Table Schema | 目前有效、有順序的欄位定義 | 欄位設定 |
| Schema Version | 欄位定義改變時遞增，Record 記住寫入時的版本 | 不顯示 |
| Version | 每次修改遞增，用於樂觀鎖 | 「別人剛改過」 |
| Select Option | 單選的一個選項，`value` 不可變、`label` 可改 | 選項 |
| Link | 指向另一張表某一筆資料 | 連結其他資料表 |
| Display Field | 代表一筆資料的欄位 | 代表一筆資料的欄位、顯示名稱 |
| Lookup | 透過 Link 即時讀出對方某欄 | 帶入、自動帶入 |
| 明細表／子表格 | 有 Link 指向母表的另一張表，嵌在母表單筆畫面 | 明細表、明細列 |
| Formula | 系統依運算式算出並寫入的欄位 | 公式 |
| Rollup／彙總 | 母表上統計明細表的公式（SUM 或 COUNT） | 統計明細表 |
| Tenant | 工作區在資料層的隔離邊界 | 不顯示 |
| Workspace | 協作空間，成員共用其中的表 | 工作區 |
| Workspace Member | 使用者與工作區的關係，帶角色 | 成員 |
| Schema Suggestion | 匯入時依欄名與樣本提出的欄位建議，使用者接受前不改動 | 建議欄位 |

## 11. 表單排版（D1，已實作並驗證）

FormLayoutDesigner → PUT /api/tables/{id}/form-layout → TablesController.UpdateFormLayout（ManageSchema）→ TableManagement.UpdateFormLayoutAsync → Table.SetFormLayout → PostgresTableRepository.UpdateAsync。沿用 TenantId 與 Table.Version 樂觀鎖；設定存在 tables.FormLayout jsonb（migration 20261031090000_AddFormLayout）。

採最小擴充而不重寫表單：FieldId／width 及 title 項目不帶資料值；Field.Position 仍控制列表。RecordForm 與預覽共用 formLayout.js，忽略失效欄位並附加新欄位。設計器保存時驗證同表啟用欄位、重複、寬度、標題大小。409 保留草稿，必須明確放棄後載入最新版本。D2–E2 的實作詳見後續各節；詳見 [PROGRESS.md](PROGRESS.md)、[TODO_NEXT.md](TODO_NEXT.md)，展示見 [DEMO.md](DEMO.md)。

## 12. 共用檢視（D2，已驗證）

ViewPanel → /views（SavedViewManagement、PostgresViewRepository）保存工作區共用設定；表 views 保存 Definition JSONB 與 Version。POST records/query → RecordManagement.QueryViewAsync → ViewQueryRules（FieldId、型別、操作、上限）→ ViewQuerySql（參數化 key/value）→ PostgresRecordRepository 在 SQL 中 COUNT、ORDER、LIMIT/OFFSET → LookupReader → RecordPageView。排序只支援寫入型態（含 Formula），不支援 Lookup；NULLS LAST 加 Id 平手排序。維持既有 GET records 契約供子表／Link／公式使用，避免變更 A–C 路徑。

API：GET/POST /api/tables/{id}/views；PUT/DELETE /views/{viewId}（expectedVersion）；POST /records/query 接受 {definition:{filters:[{fieldId,operator,value}],sorts:[{fieldId,direction}],visibleFieldIds:[...]},page,pageSize}。無效條件 400、越區 404、版本衝突 409，viewer 只有讀權限。檢視修改失敗保留草稿。

## 13. 報表與條件格式（D3，已驗證）

ReportPanel → POST /api/tables/{id}/reports（ReadData）→ ReportManagement → ViewQueryRules → PostgresReportRepository。請求 {definition,sumFieldId?,groupFieldId?}，回 {count,sum,groups:[{key,count,sum}]}；SQL COUNT／SUM／GROUP BY 使用 ViewQuerySql 的相同 WHERE，沒有列表 LIMIT/OFFSET。最多 200 組，超過回 too_many_report_groups，不能以截斷的資料假裝總計。

ViewDefinition.Formats 保存 {fieldId,operator:lt|gt,threshold}；後端只准數字／公式欄，DataGrid 由 matchesFormat 判斷已保存數字值，null 不當成 0，不改資料。展示流程見 [DEMO.md](DEMO.md)。

## 14. 單關卡簽核（E1）

ApprovalPanel → POST /api/tables/{t}/records/{r}/approval {action:submit|approve|reject,expectedVersion,comment}。ApprovalsController 以 EditRecords 驗證提交、ManageSchema 驗證審核，actor 從認證 sub 取得，本機模式 local-demo-admin；不能由 body 偽造。PostgresApprovalRepository 在交易內取工作區 advisory lock、讀最新版本、ApprovalRules 檢查合法狀態，再寫 Approval JSONB 與 Version+1，回 ApprovalInfo，前端再 GET RecordView 更新狀態。

PostgresRecordRepository.Add/Update 在寫入入口呼叫 ApprovalGuard，與簽核持有相同交易鎖直到 commit；檢查本筆及新舊 Link 祖先（含停用 Link）。避免先檢查可改、核准後才寫入的競態。PostgresTableRepository 也阻擋會影響鎖定 records 的 schema 變更。草稿與退回可編輯；待審／核准不可改刪，核准不可重開。所有表皆可送審，admin 為審核者且允許自審；未指定個別審核人。

## 15. 有限自動化（E2）

AutomationPanel → /automations GET/POST/PUT、/automations/logs GET → AutomationManagement → PostgresAutomationStore。管理需 ManageSchema、讀取需 ReadData；規則包含 create/update、一般欄位 triggerFieldId、有限 AND 條件、同筆動作、enabled、Version。migration 建 automation_rules／automation_logs。

RecordManagement.WriteNewAsync／WriteUpdateAsync 在既有交易內呼叫 AutomationEngine.ApplyAsync。條件／觸發用使用者輸入快照，規則依 Id 各執行一次；動作驗證沿用 DynamicValidator、LinkTargetValidator、FormulaApplier 試算。規則失敗略過並記 error，成功候選值再走正式公式及 repository 簽核檢查。log 與資料同交易；整批失敗都回復。這是有限資料轉換，不是可執行任意程式的工作流。
