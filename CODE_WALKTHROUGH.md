# 一天讀懂 TableMint 程式

給要在教授面前說明這份程式的人。照順序讀，每個主題都有：情境、要打開的檔案與呼叫順序、真實的 API 範例、資料庫發生什麼、驗證與失敗、為什麼這樣設計、怎麼自己追。架構總覽見 [ARCHITECTURE.md](ARCHITECTURE.md)。

**標記**：★ 必懂（教授一定會問）；☆ 有時間再深入。

## 建議時程

| 時段 | 主題 | 標記 |
|---|---|---|
| 09:00–09:30 | 0. 技術名詞對照、1. 定位 | ★ |
| 09:30–11:00 | 2. 一筆資料從畫面到資料庫（讀與改） | ★ |
| 11:00–12:00 | 3. 資料表、欄位、jsonb | ★ |
| 13:00–14:30 | 4. 連結、帶入、明細、統計 | ★ |
| 14:30–15:30 | 5. 公式 | ★ |
| 15:30–15:45 | 6. 版本、交易、批次 | ★ |
| 15:45–16:00 | 7. 權限與工作區 | ★ |
| 16:00–17:15 | 12–16. D1–E2 實際路徑（與權限／交易一起追） | ★ |
| 17:15–18:00 | 11. 與各節 Q23–Q34 教授問答 | ★ |

## 0. 技術名詞對照 ★

| 名詞 | 在這個專案是什麼 | 你可以這樣說 |
|---|---|---|
| C# | 後端語言 | 有型別的語言，編譯時就抓到很多錯 |
| ASP.NET Core | C# 的 Web 框架，`TableMint.WebApi` | 接 HTTP 請求、做驗證與授權、回 JSON |
| API | 前端與後端之間的約定：網址＋方法＋JSON | 「`PATCH /api/tables/{id}/records/{rid}` 改一筆資料」 |
| Vue | 前端框架，`tablemint-web/src` | 畫面與互動；資料改變畫面自動更新 |
| EF Core | C# 存取資料庫的工具（ORM） | 用 C# 物件與 LINQ 寫查詢，產生參數化 SQL |
| Migration | EF Core 的資料庫結構版本檔 | 每次改系統資料表結構都有一個檔，可升級也可回復 |
| PostgreSQL | 資料庫 | 關聯式資料庫，支援 jsonb |
| jsonb | PostgreSQL 的二進位 JSON 欄位型態 | 一個欄位裡放一整份 JSON，可建索引查詢 |

分層（`TableMint.*` 四個專案）：Domain 放規則與模型 → Application 放使用案例（驗證、計算）→ Infrastructure 放資料庫實作 → WebApi 放 HTTP。上層依賴下層的**介面**（例如 `IRecordRepository`），所以測試可以換成記憶體版本。

## 1. 定位 ★

**情境**：教授問「這跟一般的訂單系統有什麼不同？」

- 一般系統：工程師寫 `CREATE TABLE orders (...)`，加欄位要改程式與資料庫。
- TableMint：使用者在畫面上建「資料表」與「欄位」；系統只有固定幾張系統表（`tables`、`fields`、`records`…），使用者的資料放在 `records.Data` jsonb。
- 範例的四張訂單相關表是 `DemoDataSeeder.cs` 用**一般的建表 API** 建出來的，程式裡沒有任何 `if (table == "訂單")`。

**怎麼證明**：搜尋整個 `TableMint.Application`，找不到「訂單」「客戶」等業務字；只有 `TableMint.WebApi/Runtime/DemoDataSeeder.cs` 有。

## 2. 一筆資料從畫面到資料庫 ★

### 2.1 讀取：打開「客戶名單」

呼叫順序：

1. `RecordList.vue` → `load()` 呼叫 `GET /api/tables/{tableId}/records?page=1&pageSize=50&sortBy=createdAt&sortDirection=ascending`。
2. `RecordsController.List` → `RecordManagement.ListAsync`。
3. `PostgresRecordRepository.QueryAsync`：`WHERE TenantId = 目前工作區 AND TableId = … AND DeletedAt IS NULL`，分頁。
4. `LookupReader.ReadAsync`：替這一頁所有資料一次讀出帶入值（不是每筆查一次）。
5. 回到前端，`DataGrid.vue` 畫出格線；連結欄由 `RecordList.resolveLinks` 批次取得對方的顯示名稱。

回應（節錄）：

```json
{
  "items": [
    { "id": "3c1e…", "version": 2, "data": { "name": "溫立誠", "phone": "0928033939", "gender": "male" }, "lookups": {} }
  ],
  "page": 1, "pageSize": 50, "totalCount": 4
}
```

### 2.2 修改：在格子裡把姓名改掉，按 Tab

1. `DataGrid.vue`：`GridEditor` 送出 `commit` → `grid.js` 的 `parseCellInput` 依型態轉值（例如數字去掉千分位、日期補零）→ 有錯就留在格子裡顯示紅字，不送出。
2. `grid.js` 的 `createSaveQueue`：**同一筆資料依序送出**（前一個請求回來才送下一個），並記住最新的 `version`。
3. `PATCH /api/tables/{tableId}/records/{recordId}`：

   ```json
   { "data": { "name": "溫立誠（新）" }, "expectedVersion": 2 }
   ```

4. `RecordsController.Update` → `RecordManagement.UpdateAsync`：
   1. 讀出現有資料，`record.Version != expectedVersion` → 409。
   2. `FormulaApplier.RejectClientValues`：請求裡不能有公式欄。
   3. `Merge`：把送來的欄位合併進現有資料（PATCH 只送改的欄位）。
   4. `DynamicValidator.Validate`：對**合併後的完整資料**驗證型態、必填、長度、選項。
   5. `LinkTargetValidator.FindMissingTargetsAsync`：連結的目標要存在且同工作區。
   6. `transaction.ExecuteAsync(WriteUpdateAsync)`：在交易裡重讀、算公式（`FormulaApplier.ApplyAsync`）、寫入、重算母表（`RefreshParentsAsync`）。
5. `PostgresRecordRepository.UpdateAsync`：`UPDATE records SET … WHERE Id = … AND Version = 2`，影響 0 列 → 409 `record_version_conflict`。
6. 前端收到新的 `version: 3`，格子顯示 ✓，選取移到下一格（Tab 只在成功後移動）。

**資料庫發生什麼**：`records` 那一列的 `Data` 換成合併後的 JSON，`Version` 2 → 3，`UpdatedAt` 更新。

**失敗時**：

| 狀況 | 回應 | 畫面 |
|---|---|---|
| 必填清空 | 422，`errors[].fieldKey` | 格子紅字，輸入保留 |
| 別人先改 | 409 | 衝突列：「載入最新版本並重新套用我的輸入」或「放棄」 |
| viewer | 403 | 根本不會進入編輯；就算直接打 API 也被擋 |

**怎麼自己追**：在 `RecordManagement.UpdateAsync` 下中斷點，在畫面改一格；或開瀏覽器開發者工具 Network 看 PATCH 的請求與回應。

## 3. 資料表、欄位、jsonb ★

**情境**：建立「器材借用」表，欄位：器材名稱（文字、必填）、數量（整數）。

```http
POST /api/tables
{ "name": "器材借用", "fields": [
  { "fieldKey": "f8c1…", "label": "器材名稱", "type": "text", "required": true },
  { "fieldKey": "f2d7…", "label": "數量", "type": "number", "numberMode": "integer" } ] }
```

呼叫順序：`TablesController.Create` → `TableManagement.CreateAsync` → `Table.Create` ＋ `FieldDefinition.CreateText／CreateNumber`（Domain 檢查 FieldKey 格式）→ `PostgresTableRepository.AddAsync`（一次 `SaveChanges`，`tables` 一列＋`fields` 兩列）。

**沒有發生的事**：資料庫沒有 `CREATE TABLE 器材借用`。之後新增資料：

```json
{ "data": { "f8c1…": "投影機", "f2d7…": 2 } }
```

存進 `records.Data`。**FieldKey 為什麼是亂碼？** 它是 jsonb 的鍵，建立後不能改；使用者看到與修改的是 label。前端 `fieldKey.js` 自動產生，避免使用者取名衝突或用到中文鍵。

**驗證在哪裡**：`DynamicValidator`（Application/Validation）依 `fields` 的定義檢查每個值。前端也會先檢查（例如 `grid.js` 的 `parseCellInput`、`fieldBatch.js` 的 `batchProblems`），但那只是讓使用者早點知道；**最後一定以伺服器為準**，因為任何人都可以繞過畫面直接打 API。

**改結構的保護**：`TableManagement.UpdateFieldAsync` 在收緊規則（例如最大長度變小）前掃描既有資料，會讓舊資料失效就回 409 並帶 `affectedRecordCount`。

**替代方案與限制**：可以每張使用者表做真的 DDL（動態 `CREATE TABLE`），查詢較快、能用資料庫約束；但每個工作區的結構都不同、要動態改表與鎖表、migration 難管理。jsonb 的代價是型態檢查在應用程式、唯一性等約束要自己做。

## 4. 連結、帶入、明細、統計 ★

### 4.1 連結（Link）

**情境**：訂單主檔的「客戶」欄連到客戶名單。

- 定義：`fields.LinkedTableId` = 客戶名單的 Id（建立後不能改）。
- 資料：`records.Data` 裡 `"customer_id": "3c1e…"`（目標資料的 Id）。
- 驗證：`LinkTargetValidator` 寫入時確認目標存在、未刪除、同工作區。

**為什麼不是資料庫外鍵？** 外鍵要建在固定欄位上；這個值在 jsonb 裡，而欄位是使用者動態建的。限制：資料庫沒有 JSONB 外鍵，但 RecordManagement.EnsureNotReferencedAsync 會阻擋被 Link 引用的 Record 刪除。

### 4.2 顯示名稱

選單上顯示「溫立誠」而不是 Id：`tables.DisplayFieldId` 指定代表欄位（migration `20261030120000_AddTableDisplayField`），前端 `store.js` 的 `displayFieldOf`。未設定時用第一個文字欄。

### 4.3 帶入（Lookup）

**情境**：訂單上「客戶電話」自動出現。

- 定義：`LookupSourceFieldId`（本表的連結欄）＋`LookupTargetFieldId`（客戶名單的電話）。
- **不存**進 `records.Data`；`LookupReader.ReadAsync` 在讀取時批次查出。所以客戶改電話，所有訂單立刻顯示新電話。
- 想保留下單當時的值（例如成交價）就要另建一般欄位。

### 4.4 關聯精靈（一次建立連結＋帶入）

`RelationWizard.vue` → `fieldBatch.js` 的 `relationPayloads` →

```http
POST /api/tables/{訂單}/fields/batch
{ "expectedVersion": 5, "fields": [
  { "fieldKey": "fa…", "label": "客戶", "type": "link", "linkedTableId": "{客戶名單}" },
  { "fieldKey": "fb…", "label": "客戶的電話", "type": "lookup", "lookupTargetFieldId": "{電話}", "lookupSourceFieldKey": "fa…" } ] }
```

Lookup 用 `lookupSourceFieldKey` 指向**同一批**還沒有 Id 的連結欄；`TableManagement.AddFieldsAsync` 建好連結後用 `BindLookupSource` 換成真正的 Id。整批在同一個交易。

### 4.5 明細表與統計

- 明細表就是另一張一般資料表，第一欄是指回母表的連結（`DetailWizard.vue` 建立）。母表單筆畫面下方的明細區是 `SubtablePanel.vue`，用 `GET /records?filterField=所屬訂單&filterValue={訂單Id}` 讀。
- 母表「總金額」是公式：`RollupLinkFieldId` = 明細的「所屬訂單」，`RollupSourceFieldId` = 明細的「小計」→ SUM。**來源等於連結本身** → COUNT（筆數）。
- 明細新增／修改／刪除時，`FormulaApplier.RefreshParentsAsync` 找出受影響的母表資料（改連結時新舊兩張都算），用 `ApplyAsync` 重算後寫回，母表 Version 也會遞增。全部在明細寫入的同一個交易。

**怎麼證明正確**：`TableMint.Infrastructure.Tests/Persistence/FormulaRecomputeTests.cs` 的 `Count_rollup_follows_create_delete_and_relink`。

## 5. 公式 ★

**情境**：明細「折扣後小計」= 數量大於 1 打九折。

畫面（`FormulaEditor.vue`）：`IF([數量] > 1, [小計] * 0.9, [小計])`，點欄位按鈕插入；`formulaText.js` 的 `toStored` 存成 `IF({quantity} > 1, {subtotal} * 0.9, {subtotal})`。

1. 輸入時：`POST /api/tables/{id}/formulas/preview` → `RecordManagement.PreviewExpressionAsync`：`FormulaExpression.Parse` 檢查語法、確認引用的欄位是數字／公式／帶入，再用前 3 筆資料 `FormulaApplier.EvaluateAsync` 試算。
2. 建立：`TableManagement.EnsureFormulaAsync` 再檢查一次（自我引用、循環引用 `ExpressionCycle`）。
3. 每筆資料寫入時：`FormulaApplier.ApplyAsync` 依相依順序計算並寫進 `records.Data`。
4. 表單裡改數量：`POST /records/preview` 用同一個 `ApplyAsync` 試算但不寫入。**前端完全不算公式**，所以預覽與存檔結果不會不一致。

**`FormulaExpression` 怎麼運作**：遞迴下降解析器，`ParseExpression`（比較）→ `ParseAdditive`（加減）→ `ParseTerm`（乘除）→ `ParseFactor`（數字、`{欄位}`、括號、負號、`IF`、`ROUND`）。先建成語法樹（`BinaryNode`、`IfNode`…），計算時走訪樹。**沒有 eval**，使用者輸入不可能變成程式執行；不認得的函式名稱直接拒絕。

**規則**：欄位空白 → 結果空白；除以零或溢位 → 拒絕存檔（不存錯誤值）；`IF` 只算選到的一邊（所以 `IF({b}=0, 0, {a}/{b})` 安全）；不自動四捨五入。

**修改公式**：`PUT /api/tables/{id}/fields/{fieldId}/formula` → `TableManagement.ChangeFormulaAsync`：同一交易裡更新定義、逐頁重算所有資料、連帶重算母表；任一筆失敗（例如新公式會除以零）整批回復，舊公式與舊值都保留。

**為什麼寫入時計算**：列表、排序、篩選、報表直接讀 jsonb，不用每次讀都算。代價：公式或來源改變要主動重算（就是 `ChangeFormulaAsync` 與 `RefreshParentsAsync` 的工作）。替代方案是讀取時計算（像 Lookup），寫入簡單但查詢與排序變慢、也不能直接用資料庫篩選。

## 6. 版本、交易、批次 ★

**樂觀鎖**：每筆資料有 `Version`。以版本檢查處理使用者衝突，E1 另外使用工作區交易鎖保障簽核／明細一致性；寫入時檢查「我讀到的版本還是最新的嗎」：`UPDATE … WHERE Version = 2`。被別人先改就 409。前端保留使用者輸入，按「載入最新版本並重新套用」→ 用新版本號再送一次。適合「衝突少、不想讓人等鎖」的情境。

**交易**：`IUnitOfWork`（`TableMint.Application/Abstractions/IUnitOfWork.cs`）→ `EfUnitOfWork`（Infrastructure）。一個交易裡的寫入要嘛全部成功、要嘛全部回復。已經在交易裡時沿用外層交易（批次裡的每一列共用同一個）。

**批次貼上**：從 Excel 貼上 → `grid.js` 的 `parseClipboard`、`buildPastePlan` 逐格解析 → `PastePreview.vue` 先送 `dryRun: true`：

```http
POST /api/tables/{id}/records/batch
{ "dryRun": true, "operations": [
  { "data": { "name": "林小美", "phone": "0911000111" } },
  { "recordId": "3c1e…", "expectedVersion": 3, "data": { "city": "台中市" } } ] }
```

`RecordManagement.BatchAsync`：先驗證**全部列**（型態、必填、連結、版本、公式能否算），任一列有錯回 422（或版本錯 409），`rows[].index` 指出第幾列哪個欄位；全部通過才在單一交易寫入。使用者確認後再送一次 `dryRun: false`。上限 200 列。

**證明**：`BatchRecordTransactionTests.Failure_while_writing_rolls_back_rows_already_written`（真 PostgreSQL，模擬第二筆寫入時資料庫出錯，第一筆也不見）。

## 7. 權限與工作區 ★

- 前端每個請求帶 `X-Workspace-Id`（`api.js`）。
- `WorkspaceResolutionMiddleware` 確認登入者是這個工作區的成員，取出角色。
- Controller 方法標 `[Authorize(Policy = AuthorizationPolicies.EditRecords)]` 等；viewer 打寫入 API 一律 403。
- Repository 查詢都帶 `TenantId`；就算知道別人的資料 Id，也查不到。
- 本機展示模式（`Authgear:Enabled=false`）沒有登入，所有人都是 admin，只能用於展示。

**證明**：`TablesApiTests` 的 `Viewer_cannot_write_through_the_batch_endpoint`、`Viewer_cannot_change_a_formula`、`Authenticated_users_receive_isolated_personal_workspaces`。

## 8. D1–E2 與簽核自動化（已實作） ★

讀本文末的表單排版、檢視、報表、簽核與自動化實際路徑。說明時強調三點：狀態不放在使用者可寫的 `records.Data`；狀態轉換在伺服器以 Version 條件更新（重複點擊只成功一次）；自動化在「驗證之後、公式之前」執行，且規則造成的更新不再觸發規則。

## 9. AI 會怎麼重用現有流程 ☆

AI 只產生**草稿**（例如欄位清單），顯示在現有的批次建欄畫面讓使用者修改；按下建立時走一樣的 `POST /fields/batch`：一樣的權限、驗證（`batchProblems`、`AddFieldsAsync`）、交易。AI 不會有自己的寫入路徑，所以不會繞過任何規則。詳見 [TODO_NEXT.md](TODO_NEXT.md) 第 4 節（範例是模擬輸出，目前沒有接上 AI）。

## 10. 怎麼自己追任何功能

1. 在畫面操作，開瀏覽器開發者工具 → Network，找到請求網址。
2. 在 `TableMint.WebApi/Controllers` 搜尋那個網址，找到 Controller 方法 → 它呼叫的 `TableManagement`／`RecordManagement` 方法。
3. 找對應的測試：`TableMint.*.Tests` 搜尋方法名稱；跑單一測試 `dotnet test --filter 名稱`。
4. 前端：`tablemint-web/src/components` 找畫面元件；純邏輯在 `src/*.js`，有 `*.test.js`。

---

## 11. 教授可能的提問

先遮住答案自己回答。

### ★ 必懂

**Q1. 為什麼不幫每張使用者的表 CREATE TABLE？**

使用者會隨時新增、改名、刪除欄位；如果每張表都是真的資料表，每次都要動態改結構、鎖表，且每個工作區結構不同，migration 無法管理。用 `tables`／`fields` 存定義、`records.Data` jsonb 存內容，系統只需要固定幾張表。代價是型態檢查在應用程式（`DynamicValidator`），以及唯一值等約束要自己做。

**Q2. jsonb 存資料，怎麼保證型態正確？**

每次寫入都在伺服器用 `DynamicValidator` 依欄位定義驗證完整資料：數字必須是 JSON number（不接受數字字串）、日期必須 `YYYY-MM-DD`、單選必須是啟用中的選項、未定義的鍵直接拒絕。驗證失敗 422，一次列出所有欄位錯誤。

**Q3. 前端已經檢查了，為什麼後端還要再檢查？**

前端檢查是為了讓使用者早點知道錯誤；但任何人都能用 Swagger 或 curl 直接打 API 繞過畫面。所以最終驗證、權限、計算全部在伺服器。公式甚至連預覽都由伺服器算，避免兩套程式算出不同結果。

**Q4. 連結為什麼不用資料庫外鍵？有什麼風險？**

連結的值在 jsonb 裡，欄位是使用者動態建立的，資料庫外鍵只能建在固定欄位上。我們在寫入時用 `LinkTargetValidator` 確認目標存在且同工作區。JSONB 本身沒有 FK，但 RecordManagement.EnsureNotReferencedAsync 已在應用層阻擋被引用資料刪除（409 record_referenced）。

**Q5. Lookup 與 Formula 的值存在哪裡？為什麼不一樣？**

Formula 寫入時算好存進 `records.Data`，因為要能排序、篩選、加總。Lookup 不存，讀取時由 `LookupReader` 即時讀對方的值，所以對方一改就跟著變，不需要同步更新所有引用它的資料。

**Q6. 兩個人同時改同一筆資料會怎樣？**

樂觀鎖：每筆有 `Version`，更新時 `WHERE Version = 我讀到的版本`。後到的人會收到 409；畫面保留他的輸入，提供「載入最新版本並重新套用我的輸入」。同一個人快速連改，前端 `createSaveQueue` 會同一筆依序送出，避免自己跟自己衝突。

**Q7. 貼上 100 列，第 57 列錯了會怎樣？**

一列都不寫入。`BatchAsync` 先驗證全部列，回 422 並指出第 57 列哪一格錯；畫面預覽把那格標紅，「確認貼上」不能按。全部通過才在單一交易寫入；寫到一半資料庫出錯也會整批回復（有真 PostgreSQL 測試證明）。

**Q8. 交易是怎麼做的？**

Application 定義 `IUnitOfWork` 介面，Infrastructure 的 `EfUnitOfWork` 用 EF Core 的 `BeginTransaction`／`Commit`／`Rollback` 實作。已經在交易中就沿用外層，所以批次寫入、單筆寫入加母表重算、修改公式加全表重算都各自在一個交易裡。

**Q9. 公式怎麼算？會不會被注入程式？**

`FormulaExpression` 是自寫的遞迴下降解析器，把文字轉成語法樹再計算；只認得數字、`{欄位}`、四則、比較、`IF`、`ROUND`，其他一律拒絕。沒有 eval，也不會把輸入交給任何直譯器，所以不能執行程式。另有長度 500 與巢狀 50 層的上限。

**Q10. 公式 A 引用 B、B 又引用 A 會怎樣？**

建立或修改時 `ExpressionCycle` 檢查相依圖，發現循環回 400 `formula_cycle`。寫入時 `OrderExpressions` 做拓撲排序決定計算順序，若仍偵測到循環也會拒絕。

**Q11. 改了公式，舊資料怎麼辦？**

`ChangeFormulaAsync` 在同一個交易裡更新公式並逐頁重算所有資料、連帶更新母表；任何一筆算不出來（例如除以零）就整批回復，舊公式與舊值都在。限制：目前是同步執行，資料量很大時請求會久。

**Q12. 明細加總什麼時候更新？改了明細的所屬訂單呢？**

明細新增、修改、刪除時，`RefreshParentsAsync` 會同時看「修改前」與「修改後」連到的母表，兩邊都重算；所以改所屬訂單時舊訂單減少、新訂單增加。在明細寫入的同一個交易中完成，並有深度上限 8 防止無限連鎖。

**Q13. 權限怎麼做？viewer 改得到資料嗎？**

改不到。每個 API 方法都標授權政策（`ReadData`／`EditRecords`／`ManageSchema`），由 `WorkspaceResolutionMiddleware` 取得此工作區的角色後判斷；viewer 打寫入 API 一律 403，有自動測試。前端隱藏按鈕只是體驗。

**Q14. 不同工作區的資料怎麼隔離？**

每張表有 `TenantId`（指向工作區），所有查詢都帶目前工作區的 `TenantId` 條件；知道別人的資料 Id 也查不到（回 404）。工作區由 `X-Workspace-Id` 指定，並驗證登入者是成員。

**Q15. FieldKey 和欄位名稱差在哪？為什麼使用者看不到 FieldKey？**

FieldKey 是 jsonb 裡的鍵，建立後不可改，否則所有舊資料都要改寫；欄位名稱（label）是顯示用，可以隨時改。使用者不需要知道 FieldKey：建立時自動產生，公式畫面顯示 `[欄位名稱]`，儲存時才轉換。

**Q16. 資料庫結構改變怎麼管理？能回復嗎？**

用 EF Core migration，每次改系統表結構都有一個檔（例如 `20261030120000_AddTableDisplayField` 新增一個可為 null 的欄位），有 `Up` 與 `Down`。啟動時可自動套用；回復可用 `dotnet ef database update <前一個 migration>`。使用者建表、建欄不會產生 migration，因為不改資料庫結構。

### ☆ 有時間再深入

**Q17. jsonb 查詢會不會很慢？**

`records.Data` 有 GIN 索引，等值篩選可以用到；分頁每頁最多 100 筆。依欄位排序、範圍篩選需要運算式索引，目前尚未建立專用運算式索引；共用檢視的範圍查詢與型別排序已實作。沒有做過大資料量的效能測試，這是誠實的限制。

**Q18. 為什麼公式不在資料庫用 SQL 算？**

公式要支援引用帶入欄位（跨表）、空白與除以零的規則、和預覽共用同一段程式；放在 Application 層用 C# 寫，測試容易、規則集中。代價是重算要把資料讀進應用程式。

**Q19. 為什麼 COUNT 用「來源等於連結本身」表示，而不是新增一個欄位？**

不需要改資料庫結構與 API 契約就能區分 SUM 和 COUNT，既有資料不受影響。缺點是語意比較隱晦，所以在 `TableManagement`、`FormulaApplier` 與 ARCHITECTURE 都有註明。若之後要 AVG、MIN、MAX，就應該改成明確的「統計方式」欄位。

**Q20. 前端怎麼避免慢的舊回應蓋掉新的？**

`RecordList` 用遞增的 `loadSeq`，回應回來時若不是最新的請求就丟掉；`FormulaEditor`、`RecordForm` 的預覽也一樣。格子儲存則由 `createSaveQueue` 同一筆依序送出，並只接受版本較新的結果。

**Q21. 簽核要怎麼防止重複核准？**

（已實作）狀態轉換在工作區交易鎖內以 Version 條件更新：兩個人同時按核准，只有一個 `UPDATE … WHERE Version = n` 會成功，另一個收到 409；後端再檢查狀態只能從「待審」到「已核准／已退回」。

**Q22. AI 產生的欄位如果是錯的或不存在怎麼辦？**

（設計）AI 只產生草稿；先用 JSON Schema 檢查形狀，不支援的型態改成文字並標示，引用不存在的欄位直接移除並提示。使用者確認後走既有的批次建欄 API，所以驗證、權限、交易都和手動建立一樣。目前沒有接上任何 AI。

## 12. 表單排版的實際呼叫路徑（D1）

FormLayoutDesigner.vue 收集 `{items:[{fieldId:"欄位 Guid",width:2},{title:"基本資訊",width:2}],expectedVersion:3}`，PUT `/api/tables/{tableId}/form-layout`。TablesController 的 ManageSchema 只允許 admin；TableManagement 先以 TenantId 讀表，再檢查版本與項目。PostgresTableRepository 在交易內以 `WHERE Version=3` 更新 tables.FormLayout、Version=4 與 UpdatedAt；回 200 完整 TableView（含 formLayout）。records.Data 和 fields 不變。

GET TableView 後，RecordForm → formLayout.js 的 layoutItems 依版面順序顯示，未配置的新欄位附加；Lookup、Formula、子表仍走既有流程。400 無效欄位／寬度／標題；403 角色不足；404 他人工作區；409 設定已改，UI 保留草稿。這不是重排 Field.Position，因此不影響列表。

Q23：排版是否會修改資料值或欄位識別碼？不會；真資料庫測試比較保存前後 Record Version／Data、FieldKey／Position 與 SchemaVersion 不變。

Q24：為何使用 JSONB 排版而不建立新的欄位定義？排版只屬呈現設定，沿用既有 FieldId 與 Table Version 即可；新增 nullable 欄位的 migration 保留既有資料，沒有排版時沿用舊行為。

D2 儲存檢視、D3 報表、E1 簽核、E2 自動化已實作並驗證，實際路徑見下節。最新狀態見 [PROGRESS.md](PROGRESS.md)、剩餘需求見 [TODO_NEXT.md](TODO_NEXT.md)、操作見 [DEMO.md](DEMO.md)。最後一天仍依導讀時程保留給閱讀與問答。

## 13. 儲存檢視的呼叫路徑（D2）

ViewPanel 組成 ViewDefinition → POST /views 保存，資料庫 views 新增一列、Version=1；再次 PUT 帶 expectedVersion，成功回 Version+1，409 保留草稿。RecordList 將相同 definition POST /records/query；例如 filters:[{fieldId:數字欄位Id,operator:"gte",value:10}]、sorts:[{fieldId:數字欄位Id,direction:"desc"}]、page:2、pageSize:50。回 RecordPageView（items、totalCount、page、pageSize）。

ViewQueryRules 先驗證目前工作區的表與欄位，數字必須 JSON number、日期必須 ISO 日期、Lookup 拒絕。ViewQuerySql 只將固定運算子拼成 SQL，欄位鍵和值皆傳參數；COUNT 與分頁查詢使用同一 WHERE，不在前端篩目前頁。空值最後，再以 Id 決定同值順序。一般讀取不修改資料庫，保存檢視也不修改 records。

Q25：為何 100 筆中篩選不能只在前端？前端目前只拿 50 筆，會錯漏下一頁；D2 將條件下推 SQL，在 COUNT／排序／分頁前處理，有 65 筆跨頁測試。

Q26：有人把文字欄當數字排序會怎樣？型別由伺服器讀欄位定義決定，不接受客戶端指定 SQL 型別；不適用的比較回 400。公式是已保存數字，可以排序；Lookup 讀取時計算，第一版拒絕篩選排序。

## 14. 報表與條件格式（D3）

ReportPanel → ReportsController → ReportManagement（工作區、欄位型態與條件驗證）→ PostgresReportRepository → ViewQuerySql。POST /reports 帶 definition、sumFieldId、groupFieldId，回 count/sum/groups；讀取不改 DB。共用檢視的 formats 隨 PUT /views 保存，DataGrid 套用黃色樣式，並無資料寫入。

Q27：報表是不是只統計目前頁？不是；單一 GROUP BY SQL 無分頁，39 項整合測試包含 56 筆跨頁符合資料加總 2100，瀏覽器也驗證。

Q28：分組太多會不會只顯示一部分而總計錯誤？查 201 組偵測是否超過 200，超過整個請求回 400，要求縮小條件，不展示截斷總計。這是第一版的明確限制。

## 15. 簽核實際路徑（E1）

ApprovalPanel 的 POST /approval → ApprovalsController（認證 actor、角色）→ PostgresApprovalRepository（工作區交易鎖）→ ApprovalRules（狀態機）→ UPDATE records.Approval、Version、UpdatedAt。例：{action:"submit",expectedVersion:1,comment:"請審核"}，回 {state:"pending",history:[{state:"pending",actor:"登入者sub",at:"UTC時間",comment:"請審核"}]}，再 GET records 得 version:2。一般 Data 不變。第二個相同請求回 409；editor 審核回 403，異工作區 404；退回缺意見 400。

Q29：子表直接打 API 能繞過鎖嗎？不能；所有 PostgresRecordRepository 寫入檢查自己與新舊 Link 祖先，與簽核共用工作區交易鎖。明細搬到另一母表也會檢查原母表。

Q30：誰可審核、能自審嗎？目前 admin 可審核，editor/admin 可送，viewer 不能寫；第一版允許自審，尚未做指定人或多關卡。核准後鎖定，不提供重開。

Q31：工作區鎖的代價？同一工作區的資料寫入會序列化，降低平行吞吐；換得明確的跨資料簽核與明細一致性。後續可在負載測試後改成精確資料列鎖，但必須維持相同競態測試。

## 16. 自動化實際路徑（E2）

POST /automations 例：{name:"新增標記",enabled:true,definition:{trigger:"create",triggerFieldId:null,conditions:[],actions:[{fieldId:文字欄Id,value:"已標記"}]}}。回 AutomationRule（id、version:1）；PUT 帶 expectedVersion 更新。一般資料 POST/PATCH → RecordManagement.WriteNew/WriteUpdate → AutomationEngine → DynamicValidator／LinkTargetValidator／FormulaApplier → PostgresRecordRepository → 母表重算。資料和 automation_logs 一起提交，失敗一起回復。

Q32：如何防規則無限觸發？一次使用者寫入只有一輪，trigger/conditions 用原始輸入快照；動作不再呼叫 Create/Update，因此沒有第二輪。

Q33：規則錯誤會改一半嗎？單規則先組候選完整值並驗證，失敗不採用候選值，記 error；後面的規則仍可執行。若整個資料交易失敗，所有資料與紀錄都回復，API 回錯誤。

Q34：AI 能繞過規則或簽核嗎？目前未接模型；未來 AI 必須沿用一般 HTTP 寫入與建欄 API，不能直接寫 repository 或 DB。相同權限、型別驗證、自動化與簽核鎖仍適用。

## 17. 子表衝突與最後一天驗收

SubtablePanel.commitInline 先保存 raw 輸入至 inlineIssues，版本衝突不再直接 load 丟棄。使用者選重套用後 GET 最新 Record，再 PATCH 單一 fieldKey 和最新 expectedVersion；再次衝突仍保留。明細完整表單從原 Record 比對出 changed-only patch，以同樣方法重套用，所以別人改過的其他欄位不被覆蓋。簽核鎖定錯誤不當成版本衝突自動重試。

最後一天自我練習：用 DEMO 建一個自己的通用表，從 Network 抄一個 GET、PATCH、query、reports、approval、automations 請求；沿上述主要檔案找到驗證、交易與持久化位置，再嘗試填錯型別／過期版本／viewer 寫入，確認錯誤碼。當天保留給理解，不另開新功能包。
