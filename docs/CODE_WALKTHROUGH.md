# TableMint 程式導讀

本文件回答「要開哪些程式、如何追一條操作路徑」。技術契約見 [ARCHITECTURE](ARCHITECTURE.md)，操作見 [DEMO](DEMO.md)，最新狀態／研究提案見 [PROGRESS](../PROGRESS.md)。2026-11-04 濃縮，保留 34 題問答；本批未重新執行功能驗證。

## 一天閱讀順序

上午先讀資料模型與一般讀寫，再追關聯與公式；下午讀交易、權限、排版／檢視／報表、簽核與自動化，最後遮住答案練問答。當天保留給理解與驗證，不加入新功能。

1. **定位與分層**：Domain 的 Table／FieldDefinition／Record；Application 的 TableManagement／RecordManagement；Infrastructure 的 PostgreSQL repository 與 EfUnitOfWork；WebApi 的 Controllers／WorkspaceResolutionMiddleware。Vue 只經 HTTP 操作，資料內容放 records.Data JSONB，使用者建表不做 DDL；DemoDataSeeder 提供一般範例。
2. **讀取與查詢**：RecordList → RecordsController → RecordManagement → PostgresRecordRepository → LookupReader → DataGrid。先看 GET records 的既有契約，再看共用檢視 POST records/query 的 QueryViewAsync、ViewQueryRules、ViewQuerySql；篩選、排序、COUNT 與分頁在後端，不能以目前頁面代替全量。
3. **格線修改**：GridEditor → grid.js 的 parseCellInput／createSaveQueue → PATCH records（data 只含改動、expectedVersion）→ RecordManagement.UpdateAsync → 合併與驗證 → WriteUpdateAsync → AutomationEngine → FormulaApplier → repository → RefreshParentsAsync。資料庫以 Version 條件更新；追 422 保留輸入、409 明確重套，以及同筆依序保存。
4. **建表與建欄**：TableForm／AddFieldDialog → TablesController／FieldsController → TableManagement → Domain → PostgresTableRepository。fieldKey.js 產生不可變鍵，label 可改；DynamicValidator 是最終型態規則，規則收緊先驗既有資料。批次 fields/batch 在單一交易，Lookup 用 lookupSourceFieldKey 綁同批 Link。
5. **關聯與明細**：RelationWizard → relationPayloads；LinkTargetValidator 驗證存在／工作區，LookupReader 讀時計算；SubtablePanel 走自己的 Record API。FormulaApplier.RefreshParentsAsync 重算新舊母表，RollupSourceFieldId 等於 Link 表 COUNT，其他合法數值來源表 SUM。對照 FormulaRecomputeTests。
6. **公式與交易**：FormulaEditor／formulaText.js 把名稱轉 FieldKey；FormulaExpression 用遞迴下降解析器，ExpressionCycle／OrderExpressions 處理相依；records/preview 與正式保存共用 FormulaApplier。ChangeFormulaAsync 更新與全表／母表重算同交易。IUnitOfWork → EfUnitOfWork；批次貼上 dryRun 不執行自動化，正式提交仍重驗。對照 BatchRecordTransactionTests。
7. **權限與隔離**：api.js 帶 X-Workspace-Id；middleware 驗會員並取角色，Controller 的 ReadData／EditRecords／ManageSchema 授權，repository 帶 TenantId。看 TablesApiTests 的 viewer 與工作區案例；免登入共用 admin 僅供本機展示。
8. **詳情與草稿**：App.detailTarget → RecordDetailPanel（來源堆疊）→ SidePanel（焦點）→ RecordDetailEntry（讀寫）→ RecordForm／SubtablePanel／ApprovalPanel。追 changed-only PATCH、選填 null、409 重套、saveChildren 部分失敗。主筆與明細是分開請求；useDraftGuard／hasDraft／isBusy 只是記憶體守門。
9. **欄位與建立面板**：App.openField/openFieldSettings → SchemaPanel → 原建欄元件；runSchemaAction、schemaFailure、reloadSchema 保留草稿與明確版本。來源顯示名稱 PATCH 不與本表建欄共用交易。App.openCreation → CreatePanel → TableForm／MultiImportForm → ImportForm／PresetsPanel；onCreated 記住已建結果，目錄讀取失敗不重建。MultiImportForm 以 ImportForm.submit 的結果定位首張失敗預覽，重試略過已建立表；TransferTests 注入第二筆寫入故障驗證整表交易回復。ImportRelations 元件由同名欄位提出候選，後端 ImportRelations 預覽／交易套用；WelcomePanel 多選透過 downloadWorkbook → TransferController → WorkbookExport 讀取完整快照並下載。
10. **模式與排版**：TableWorkspace.modes／visited 保留已開元件與草稿。FormLayoutDesigner → PUT form-layout → TableManagement.UpdateFormLayoutAsync → Table.SetFormLayout → PostgresTableRepository。formLayout.js 共用詳情與預覽，只改 tables.FormLayout，不改 Field.Position 或資料。
11. **檢視與報表**：ViewPanel → SavedViewManagement／PostgresViewRepository 保存 Definition／Version；RecordList 以相同條件 query。ReportPanel → ReportsController → ReportManagement → PostgresReportRepository／ViewQuerySql 全量聚合；請求快照／序號防舊回應。formats 存共用檢視，由 DataGrid 顯示，不改資料值。
12. **簽核**：ApprovalPanel → ApprovalsController → PostgresApprovalRepository → ApprovalRules。actor 來自認證，Approval 獨立於使用者 Data；與一般寫入共用工作區交易鎖，ApprovalGuard 檢查本筆及新舊 Link 祖先。refreshRequired 防結果不明時重送，讀最新仍保留意見。
13. **自動化**：AutomationPanel → AutomationManagement → PostgresAutomationStore；WriteNewAsync／WriteUpdateAsync 在既有交易呼叫 AutomationEngine。條件用使用者原始快照，每規則一次；候選值驗證失敗略過，紀錄與資料同提交／回復。recover 按名稱、啟用、觸發、條件、動作區段比對草稿與最新版本。

## 如何自己驗證

在瀏覽器 Network 抄一個 GET、PATCH、query、reports、approval 或 automations 請求，搜尋 Controller 路由，順著 Application 介面追 Infrastructure；再搜尋對應測試，以 README 的專用測試資料庫執行 `dotnet test --filter 名稱`。

前端由 `src/components/` 追入口，純邏輯在 `src/*.js` 與相鄰測試。`e2e/` 的 grid／fields／formula／layout／views／approval／automation／subtable-conflict 覆蓋原路徑，toolbar／record-panel／modes／schema-panel／analysis／workflow／creation 覆蓋整合，viewer 補真實會員角色。故障注入與真實 API 的證據範圍見 PROGRESS。

嘗試非法型態、過期版本、viewer 寫入，找到拒絕位置；再刷新確認保存。現有測試不代表外部 Authgear、所有競態或大量資料效能都已通過。AI 目前只有草稿設計，未接模型，未來仍須走相同建表／寫入 API。

## 教授問答（Q1–Q22）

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


## 教授問答（Q23–Q34）

Q23：排版是否會修改資料值或欄位識別碼？不會；真資料庫測試比較保存前後 Record Version／Data、FieldKey／Position 與 SchemaVersion 不變。

Q24：為何使用 JSONB 排版而不建立新的欄位定義？排版只屬呈現設定，沿用既有 FieldId 與 Table Version 即可；新增 nullable 欄位的 migration 保留既有資料，沒有排版時沿用舊行為。

Q25：為何 100 筆中篩選不能只在前端？前端目前只拿 50 筆，會錯漏下一頁；D2 將條件下推 SQL，在 COUNT／排序／分頁前處理，有 65 筆跨頁測試。

Q26：有人把文字欄當數字排序會怎樣？型別由伺服器讀欄位定義決定，不接受客戶端指定 SQL 型別；不適用的比較回 400。公式是已保存數字，可以排序；Lookup 讀取時計算，第一版拒絕篩選排序。

Q27：報表是不是只統計目前頁？不是；單一 GROUP BY SQL 無分頁，39 項整合測試包含 56 筆跨頁符合資料加總 2100，瀏覽器也驗證。

Q28：分組太多會不會只顯示一部分而總計錯誤？查 201 組偵測是否超過 200，超過整個請求回 400，要求縮小條件，不展示截斷總計。這是第一版的明確限制。

Q29：子表直接打 API 能繞過鎖嗎？不能；所有 PostgresRecordRepository 寫入檢查自己與新舊 Link 祖先，與簽核共用工作區交易鎖。明細搬到另一母表也會檢查原母表。

Q30：誰可審核、能自審嗎？目前 admin 可審核，editor/admin 可送，viewer 不能寫；第一版允許自審，尚未做指定人或多關卡。核准後鎖定，不提供重開。

Q31：工作區鎖的代價？同一工作區的資料寫入會序列化，降低平行吞吐；換得明確的跨資料簽核與明細一致性。後續可在負載測試後改成精確資料列鎖，但必須維持相同競態測試。

Q32：如何防規則無限觸發？一次使用者寫入只有一輪，trigger/conditions 用原始輸入快照；動作不再呼叫 Create/Update，因此沒有第二輪。

Q33：規則錯誤會改一半嗎？單規則先組候選完整值並驗證，失敗不採用候選值，記 error；後面的規則仍可執行。若整個資料交易失敗，所有資料與紀錄都回復，API 回錯誤。

Q34：AI 能繞過規則或簽核嗎？目前未接模型；未來 AI 必須沿用一般 HTTP 寫入與建欄 API，不能直接寫 repository 或 DB。相同權限、型別驗證、自動化與簽核鎖仍適用。
