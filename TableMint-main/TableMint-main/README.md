# TableMint

TableMint 是以中繼資料驅動（Metadata-Driven）的輕量級無程式碼資料庫 API。使用者透過 API 定義 Table 與 Fields，不需要為每個 Table 執行資料庫 DDL；Records 的動態內容保存於 PostgreSQL `jsonb`，並依目前 Table Schema 嚴格驗證。

## MVP 功能

- Table 建立、清單、查詢、改名與軟刪除
- 建立 Table 時一併定義初始 Fields
- Text、Integer／Decimal Number、Date、SingleSelect Fields
- Field label、驗證規則、順序與啟用狀態管理
- Schema Version 與 Table／Record 樂觀並行控制
- Schema 收緊前掃描既有 Records
- 新增 Required Field 時以 Default Value 回填既有 Records
- Record CRUD、軟刪除與完整 PATCH 後驗證
- Record 分頁、建立／修改時間排序與單一 Field 型態化等值篩選
- 登入者個人 Workspace 與 Tenant 資料隔離
- RFC Problem Details 錯誤回應
- PostgreSQL migrations、Docker Compose、Demo Seed
- 薄型操作介面：建立 Table、檢視 Fields、管理 Records
- Swagger UI 技術測試介面
- Authgear 登入、JWT 驗證與 Workspace 角色權限

一般使用者可透過薄型操作介面完成主要流程；Swagger UI 保留給開發與技術測試使用。

## 快速啟動

需要 Docker 與 Docker Compose：

```bash
docker compose up --build
```

服務啟動後：

- TableMint 工作台：<http://localhost:8080>
- Swagger UI：<http://localhost:8080/swagger>
- OpenAPI JSON：<http://localhost:8080/openapi/v1.json>
- Health：<http://localhost:8080/health>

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

## 本機開發

需要 .NET 10 SDK 與 PostgreSQL。預設連線設定位於 `TableMint.WebApi/appsettings.json`：

```text
Host=localhost;Port=5432;Database=tablemint;Username=tablemint;Password=tablemint
```

套用 migration 並啟動：

```bash
./.tools/dotnet-ef database update \
  --project TableMint.Infrastructure \
  --startup-project TableMint.WebApi

dotnet run --project TableMint.WebApi
```

若要在本機啟動時自動 migration／seed，可使用環境變數：

```bash
Database__ApplyMigrationsOnStartup=true \
SeedData__Enabled=true \
dotnet run --project TableMint.WebApi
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

`filterValue` 會依 Field Type 解析。Number 使用 JSON number 比對；Date 只接受 `YYYY-MM-DD`。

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

更完整的決策與驗收條件請參閱 [TableMint-MVP-SPEC.md](TableMint-MVP-SPEC.md) 與 [CONTEXT.md](CONTEXT.md)。
