# TableMint 程式導讀

本文件回答「要開哪些程式、如何追一條操作路徑」。技術契約與設計取捨見 [ARCHITECTURE](ARCHITECTURE.md)，操作見 [DEMO](DEMO.md)，最新狀態見 [PROGRESS](../PROGRESS.md)。

## 主要操作路徑

建議依序閱讀：先資料模型與一般讀寫，再關聯與公式，最後交易、權限、排版／檢視／報表、簽核與自動化。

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

前端由 `src/components/` 追入口，純邏輯在 `src/*.js` 與相鄰測試。`e2e/` 的 grid／fields／formula／layout／views／approval／automation／subtable-conflict 覆蓋原路徑，toolbar／record-panel／modes／schema-panel／analysis／workflow／creation 覆蓋整合，transfer／transfer-retry 覆蓋匯入匯出與冪等重試，viewer 補真實會員角色。故障注入與真實 API 的證據範圍見 PROGRESS。

嘗試非法型態、過期版本、viewer 寫入，找到拒絕位置；再刷新確認保存。現有測試不代表外部 Authgear、所有競態或大量資料效能都已通過。AI 目前只有草稿設計，未接模型，未來仍須走相同建表／寫入 API。
