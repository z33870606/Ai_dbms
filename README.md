# TableMint

TableMint 是以中繼資料驅動（Metadata-Driven）的輕量級無程式碼資料庫 API。使用者透過 API 定義 Table 與 Fields，不需要為每個 Table 執行資料庫 DDL；Records 的動態內容保存於 PostgreSQL `jsonb`，並依目前 Table Schema 嚴格驗證。

## MVP 功能

- Table 建立、清單、查詢、改名與軟刪除
- 建立 Table 時一併定義初始 Fields
- Text、Integer／Decimal Number、Date、SingleSelect、Link、Lookup Fields
- Field label、驗證規則、順序與啟用狀態管理
- Schema Version 與 Table／Record 樂觀並行控制
- Schema 收緊前掃描既有 Records
- 新增 Required Field 時以 Default Value 回填既有 Records
- Record CRUD、軟刪除與完整 PATCH 後驗證
- Record 分頁、建立／修改時間排序與單一 Field 型態化等值篩選
- 登入者個人 Workspace 與 Tenant 資料隔離
- RFC Problem Details 錯誤回應
- PostgreSQL migrations、Docker Compose、Demo Seed
- 薄型操作介面：建立 Table、檢視 Fields、管理 Records，並在母表的單筆畫面嵌子表格
- Swagger UI 技術測試介面
- Authgear 登入、JWT 驗證與 Workspace 角色權限

一般使用者可透過薄型操作介面完成主要流程；Swagger UI 保留給開發與技術測試使用。

## 快速啟動

需要 Docker 與 Docker Compose：

```bash
docker compose up --build
```

這是開啟專案的方式。映像檔建置時會在容器裡編譯 Vue 與 ASP.NET，本機只要有 Docker。

服務啟動後：

- TableMint 工作台：<http://localhost:8080>
- Swagger UI：<http://localhost:8080/swagger>
- OpenAPI JSON：<http://localhost:8080/openapi/v1.json>
- Health：<http://localhost:8080/health>

## 改工作台介面

上面的指令用的是映像裡已經編譯好的畫面。改 Vue 之後，要重新 `docker compose up --build` 才會出現在 <http://localhost:8080>。

改介面時改用下面的指令。瀏覽器還是開 <http://localhost:8080>，Authgear 的重新導向不用改。存檔後重新整理即可。

```bash
docker compose -f compose.yaml -f compose.ui.yaml up --build
```

第一次會在容器裡安裝前端套件。API 與資料庫沿用原來的設定。回到一般映像：

```bash
docker compose -f compose.yaml -f compose.ui.yaml down
docker compose up --build
```

## 登入與權限

前端使用 Authgear Web SDK 登入，API 會驗證 Authgear 簽發的 JWT。設定位於
`TableMint.WebApi/appsettings.json`，Docker Compose 也提供相同環境變數。

Authgear Application 的 Authorized Redirect URIs 至少要包含：

```text
http://localhost:8080/
```

使用者第一次登入時，TableMint 會用 JWT 內的 Authgear `sub` 建立個人 Workspace，
並將該使用者加入為 `admin`。使用者也可以建立多個 Workspace，透過左側選單切換。
Tables、Fields 與 Records 只會從目前 Workspace 查詢，因此其他登入者無法透過清單
或已知 ID 讀取這些資料。

Workspace 角色權限如下：

| Role Key | 權限 |
|---|---|
| `admin` | 管理 Tables、Fields 與所有 Records |
| `editor` | 查看 Tables／Fields，新增、修改與刪除 Records |
| `viewer` | 僅查看 Tables、Fields 與 Records |

角色保存在 PostgreSQL 的 `workspace_members`，Authgear 負責驗證使用者身分。
Swagger 測試受保護的 API 時，將 JWT access token 貼到頁面頂端的欄位並按「套用」。
需要指定工作區時，請在 API 請求加入 `X-Workspace-Id` 標頭；後端會確認登入者是該
Workspace 的成員。工作區 API 如下：

```text
GET  /api/workspaces   列出登入者加入的工作區
POST /api/workspaces   建立工作區，建立者成為 admin
```

Compose 會：

1. 啟動 PostgreSQL。
2. 等待資料庫健康。
3. 啟動 TableMint API。
4. 自動套用 EF Core migrations。
5. 使用者第一次登入時建立個人 Workspace。

PostgreSQL 資料保存在 `tablemint-postgres` named volume；一般的 `docker compose down` 與重新啟動不會刪除資料。若確定要清除全部本機資料，使用：

```bash
docker compose down --volumes
```

## 核心操作流程

### 1. 建立 Table 與初始 Fields

```http
POST /api/tables
Content-Type: application/json

{
  "name": "專案追蹤",
  "fields": [
    {
      "fieldKey": "name",
      "label": "專案名稱",
      "type": "text",
      "required": true,
      "maxLength": 100
    },
    {
      "fieldKey": "budget",
      "label": "預算",
      "type": "number",
      "required": false,
      "numberMode": "decimal",
      "min": 0
    },
    {
      "fieldKey": "due_date",
      "label": "到期日",
      "type": "date",
      "required": false
    },
    {
      "fieldKey": "status",
      "label": "狀態",
      "type": "singleSelect",
      "required": true,
      "options": [
        { "value": "planned", "label": "規劃中", "isActive": true },
        { "value": "active", "label": "進行中", "isActive": true },
        { "value": "done", "label": "已完成", "isActive": true }
      ]
    }
  ]
}
```

### 2. 新增 Record

```http
POST /api/tables/{tableId}/records
Content-Type: application/json

{
  "data": {
    "name": "TableMint MVP",
    "budget": 100000,
    "due_date": "2026-12-31",
    "status": "active"
  }
}
```

### 3. 查詢、排序與篩選

```http
GET /api/tables/{tableId}/records?page=1&pageSize=20&sortBy=updatedAt&sortDirection=descending&filterField=status&filterValue=active
```

`filterValue` 會依 Field Type 解析。Number 使用 JSON number 比對；Date 只接受 `YYYY-MM-DD`；Link 比對目標 Record Id 的標準小寫 Guid。

### 4. 使用 Version 更新

```http
PATCH /api/tables/{tableId}/records/{recordId}
Content-Type: application/json

{
  "data": { "status": "done" },
  "expectedVersion": 1
}
```

若版本已被其他請求更新，回傳 `409 Conflict`。

Table、Field、Record 的端點：

```text
POST   /api/tables
GET    /api/tables
GET    /api/tables/{tableId}
PATCH  /api/tables/{tableId}
DELETE /api/tables/{tableId}

POST   /api/tables/{tableId}/fields
PATCH  /api/tables/{tableId}/fields/{fieldId}
DELETE /api/tables/{tableId}/fields/{fieldId}
POST   /api/tables/{tableId}/fields/reorder

POST   /api/tables/{tableId}/records
GET    /api/tables/{tableId}/records
GET    /api/tables/{tableId}/records/{recordId}
PATCH  /api/tables/{tableId}/records/{recordId}
DELETE /api/tables/{tableId}/records/{recordId}
```

不提供批次寫入，也不提供還原已刪除資料的 API。

## 行為規則

用語見 [GLOSSARY.md](GLOSSARY.md)。

### 欄位型別

- **Text**：JSON string。可設 `minLength`、`maxLength`。格式只有 `Plain` 與 `Email`。
- **Number**：`numberMode` 為 `Integer` 或 `Decimal`。可設 `min`、`max`。小數以 `decimal` 保存。
- **Date**：只接受 `YYYY-MM-DD`，不含時間或時區。
- **SingleSelect**：每個選項有不可變的 `value` 與可改的 `label`。Record 存 `value`。改 label 不改寫既有 Record。已被使用的選項可以停用；既有 Record 仍保留原值，之後的寫入不能再選停用的選項。拿掉選項若會使既有資料失效，變更會被拒絕。
- **Link**：Record 存目標 Record 的 Id。建立時綁定目標 Table，之後不能改。目標必須是同一個 Workspace 裡未刪除的 Record。
- **Lookup**：從本表某個 Link 所指的 Record，讀出目標 Table 上一個 Text、Number、Date 或 SingleSelect。SingleSelect 顯示 label。值在讀取當下計算，不寫進 `records.data`，也不能必填、給預設值或拿來等值篩選。把查找鍵寫進 `data` 會被拒絕。停用被讀取的欄位時，查找顯示空值。刪除或停用還被查找欄指著的 Link 會被拒絕。

### 驗證

寫入不做隱性型態轉換。Number 不接受數字字串。未定義的 Field 一律拒絕。必填欄位拒絕 missing、JSON `null` 和空白文字。非必填欄位允許 missing 或 JSON `null`。

PATCH 先把送入的欄位合併進現有資料，再對完整 Record 重新驗證，通過後才儲存。驗證失敗回 `422`，並一次帶回全部可辨識的欄位錯誤。

### Schema 演進

可以建立 Table、一次帶初始 Fields、之後新增 Field、改 Table 名稱、改 Field label、改驗證規則、調整順序、停用 Field 或選項。

`FieldKey` 與 Field Type 建立後不能改。每個 Field 只屬於一張 Table。影響 Record 解讀或驗證的修改會增加 Schema Version。只改 Table 名稱、Field label 或欄位順序時，Schema Version 不變。Record 保存寫入時的 Schema Version。重排必須送出這張 Table 的全部 Field Id，每個恰好一次。

規則變嚴之前會掃描既有 Record。新規則會使既有資料失效時，拒絕修改並回報受影響筆數。Table 已有 Record 時，新增必填 Field 必須提供預設值，系統用它回填舊資料。刪除 Field 時，先從既有 Record 拿掉該鍵，再移除欄位定義。Table 與 Record 都是軟刪除，一般查詢不再回傳。

### 查詢

Record 列表可分頁，每頁 1 到 100 筆。可依建立時間或修改時間排序，並對單一 Field 做等值篩選；比較方式依 Field Type。篩選指定不存在、已停用或型態不符的 Field 時回 `400`。Lookup 不能拿來篩選。Link 的篩選值是目標 Record Id。

### 子表格

子表格不是新的欄位型別，也不另建 SQL 資料表。同一 Workspace 裡，另一張 Table 若有啟用中的 Link，且目標是目前這張 Table，工作台就在母表的新增、修改與檢視畫面下方嵌一層明細。讀寫仍走子表的 Record API：`filterField` 是那個 Link 的 Field Key，`filterValue` 是母表 Record Id。指向母表的 Link，以及從那個 Link 帶出的 Lookup，不在明細裡再顯示。新增母表時可先留下明細，主表建立成功後依序寫入。`viewer` 只能看明細。欄位很多時，列表與子表格橫向捲動，儲存格文字保持同一行，右側的編輯與刪除固定在表格右緣。點列（避開按鈕與 Link）打開該筆資料。主列表搜尋框旁可勾選要顯示的欄位，設定存在這個瀏覽器；編輯彈窗仍顯示全部啟用欄位。

### 訂單範例

管理者可在工作台按「匯入訂單範例」，或在建立工作區時勾選帶入範例。兩者都呼叫 `POST /api/demo/orders`，在目前 Workspace 建立四張一般 Table：客戶名單、商品目錄、訂單主檔、訂單明細，並寫入互相連結的範例資料。訂單明細用 Link 指向訂單主檔，所以打開一筆訂單就能看到底下的商品列。Lookup 只在讀取時計算，不寫進 `records.data`。這四張表只要已有任何一張同名表，就回 `409`，代碼 `demo_already_present`。`SeedData:Enabled` 為 true 且關閉登入時，啟動也會對預設 Tenant 做同一件事。

### 並行與隔離

Table 與 Record 用整數 `Version` 做樂觀鎖定。用舊 Version 修改回 `409`。不同 Workspace 不能讀取彼此的 Table 與 Record。

沒有設定 AI provider 時，建立 Table、驗證與查詢仍完整運作。

## 核心驗收

1. 建立名為「專案追蹤」的 Table。
2. 定義 Text、Integer Number、Decimal Number、Date 與 SingleSelect Fields。
3. 取得 Table Schema，確認 Field 順序、規則及 Schema Version。
4. 成功新增合法 Record，並以 `fieldKey` 儲存動態資料。
5. 一次送入多個錯誤值，收到包含全部欄位錯誤的 `422` 回應。
6. PATCH Record 後，系統以合併完成的完整資料重新驗證。
7. 使用 Field 等值條件查詢 Record，Number 與 Date 依正確型態比較。
8. 使用舊 Version 修改 Record，收到 `409 Conflict`。
9. 修改 Field label，不影響既有 JSON 資料。
10. 停用正在使用的 SingleSelect 選項，既有 Record 仍可解讀。
11. 收緊 Schema 規則並使既有 Record 失效時，系統拒絕變更並回報受影響筆數。
12. 軟刪除 Record 與 Table 後，一般查詢不再回傳它們。
13. 不同 Workspace 無法讀取彼此資料。
14. PostgreSQL 重啟後資料仍存在，migration 可在全新資料庫重建結構。
15. Swagger 能完整重現上述主要流程。

## HTTP 狀態與錯誤格式

| 狀態 | 用途 |
|---|---|
| `400` | 請求、分頁、排序或篩選參數不合法 |
| `404` | Table、Field 或 Record 不存在 |
| `409` | Version 衝突，或 Schema 變更會使既有資料失效 |
| `422` | Record 不符合 Table Schema |

錯誤使用 `application/problem+json`，並包含穩定的 `code`。Record 驗證錯誤另包含所有可辨識的欄位錯誤；Schema 變更被拒絕時包含 `affectedRecordCount`。

## 測試

```bash
dotnet test TableMint.slnx
```

測試分為：

- Domain／Application 行為測試
- PostgreSQL `jsonb`、型態化查詢與並行控制整合測試
- Web API、狀態碼與 Problem Details 測試

PostgreSQL 測試預設使用：

```text
Host=localhost;Database=tablemint_test;Username=hui
```

可用環境變數覆寫，不需要修改測試原始碼：

```bash
TABLEMINT_TEST_CONNECTION='Host=localhost;Database=tablemint_test;Username=tablemint;Password=tablemint' \
dotnet test TableMint.Infrastructure.Tests
```

## 專案結構

```text
TableMint.Domain/          核心領域模型與規則
TableMint.Application/     Use cases、DTO、DynamicValidator 與 seams
TableMint.Infrastructure/  EF Core、PostgreSQL、jsonb 與 migrations
TableMint.WebApi/          HTTP endpoints、OpenAPI、Problem Details
```

進度見 [PROGRESS.md](PROGRESS.md)。領域用語見 [GLOSSARY.md](GLOSSARY.md)。
