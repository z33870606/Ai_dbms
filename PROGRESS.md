# TableMint 專案進度

更新日期：2026-10-15

MVP 到第四批已完成。四層（Domain／Application／Infrastructure／WebApi）維持不變；資料仍是 `tables`／`fields` 加上 `records` 的 PostgreSQL `jsonb`。

啟動方式、API 範例與行為規則見 [README.md](README.md)。用語見 [GLOSSARY.md](GLOSSARY.md)。

## 已完成

Table、Field、Record 可建立與軟刪除。欄位型別有 Text、Number、Date、SingleSelect、Link。寫入依 Schema 嚴格驗證；列表可分頁、依時間排序、單一欄位等值篩選。Schema Version、樂觀鎖定、Tenant 隔離、Problem Details、Docker Compose 與 migrations 都在。文字與單筆 JSON 有大小上限；收緊 Schema 會掃描既有 Record。`records.data` 有 GIN 索引。正式環境不能關閉登入。

工作台在 `tablemint-web`。可登入、切換 Workspace、管理 Table／欄位／資料、選 Link、邀請成員。角色在 `workspace_members`：`admin`（管理者）管結構與資料，`editor`（可編輯）管資料，`viewer`（可檢視）只讀。權限不看 JWT 角色字串。邀請是一次性連結，不寄信；登入會留住 `invite`。顯示名稱寫在 `DisplayName`，介面不顯示 `sub`。Field Key 由前端產生，清單只顯示名稱。

可上傳 `.xlsx`，確認前改欄位與資料，確認後建立新 Table。常用欄位存在 `field_presets`，建表時複製進草稿，不回溯已建立的 Table。沒選表時是工作區儀表板。

Lookup 欄位從本表的 Link 讀出目標 Record 的一個欄位。值在讀取當下計算，不寫進 `records.data`。

工作台在母表新增、修改與檢視時，會把「有啟用中的 Link 指向這張表」的其他 Table 嵌成子表格。明細沿用子表的 Record API；指向母表的 Link，以及從那個 Link 帶出的 Lookup，不另外顯示。新增母表時可先暫存明細，主表建立後依序寫入。`viewer` 只能看。列表與子表格在欄位變多時橫向捲動，右側操作欄固定在畫面內。點列（避開按鈕與 Link）打開該筆資料。主列表可勾選要顯示的欄位，設定存在瀏覽器 `localStorage`；編輯彈窗仍顯示全部啟用欄位。

`POST /api/demo/orders`（工作台的「匯入訂單範例」，或建立工作區時勾選）在目前 Workspace 建立客戶名單、商品目錄、訂單主檔、訂單明細與範例資料。已有同名表則回 `409`。這仍是一般 Table 與 Record，不另建 SQL 表。

## 下一步

從「尚未定案」選下一個能力。一次只做一個可驗收的能力。

## 尚未定案

往表單平台靠近時，一次只做一個可驗收的能力。

| 方向 | 現有基礎 | 現在不開工的原因 |
|---|---|---|
| 儲存格直接編輯 | 資料在表單裡修改 | 要和版本衝突、Lookup 一起做 |
| 公式欄與子表彙總 | 子表格已能列出明細 | 要先定計算時機、循環參照、與驗證器的關係 |
| 簽核／流程 | 無 | 狀態機與權限，不塞進 `DynamicValidator` |
| 報表與彙總 | 等值篩選與 GIN | 需要聚合查詢與權限 |
| 多選、附件、人員 | `FieldType` 列舉 | 每種型別都要跨 Domain、驗證與 Vue 表單 |
| 看板、日曆 | 目前只有表格列表 | 純前端檢視可先做；要保存檢視設定才動後端 |

## 持續不做

- 不把後端換成 Laravel、JSP 或 PHP。
- 不為訂單、庫存各建一張 SQL 資料表。
- 不在核心引入 AI。Schema Suggestion 仍是選用能力，沒有 AI provider 時系統必須能運作。
- 不把「訂單」業務規則寫進 `Table` 類別。
