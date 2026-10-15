# TableMint 架構

中繼資料驅動的無程式碼資料庫。Schema 存在關聯表，Record 內容存在 PostgreSQL `jsonb`。瀏覽器、Swagger 與資料庫都匯進同一台 `8080` 的 API。

依目前程式庫整理，2026-10-15。

## 執行時

實線是程序內呼叫，虛線是 Authgear 簽發的 JWT。`docker compose` 啟動 PostgreSQL 與這支 API；工作台靜態檔建在映像裡。`compose.ui.yaml` 才會把頁面轉到 Vite。

```mermaid
flowchart TB
  subgraph browser [瀏覽器]
    Vue[Vue 工作台 tablemint-web]
    Swagger[Swagger UI]
  end
  Authgear[Authgear 簽發 JWT]

  subgraph host [TableMint.WebApi :8080]
    JWT[JwtBearer]
    WS[Workspace 角色]
    API[Tables Fields Records Imports Workspaces Members Presets Demo]
  end

  subgraph app [TableMint.Application]
    UC[TableManagement RecordManagement TableImport Presets]
    Rules[DynamicValidator FormulaApplier LookupReader]
  end

  Domain[TableMint.Domain Table Field Record]
  Infra[TableMint.Infrastructure EF Core]
  PG[(PostgreSQL 17 jsonb)]

  Vue -->|HTTP + X-Workspace-Id| JWT
  Swagger --> JWT
  Vue -.->|登入| Authgear
  Authgear -.->|JWT| JWT
  JWT --> WS --> API --> UC --> Rules
  Rules --> Domain
  UC --> Infra --> PG
```

### 各層職責

| 層 | 做什麼 |
|---|---|
| Vue 工作台 | `App.vue` 負責登入、工作區切換與彈窗；`store.js` 保存表格與角色；`api.js` 在每個請求加上 Authgear access token 與 `X-Workspace-Id`。Swagger 走同一台主機的 `/swagger`。 |
| Authgear | 身分不在 TableMint 裡發。前端用 Web SDK 登入，API 用 JwtBearer 驗證同一個 issuer。第一次登入以 JWT 的 `sub` 建立個人 Workspace 並成為 admin。Testing 與 Development 才能打開 BypassAuth。 |
| WebApi | 單一 ASP.NET Core 程序聽 8080，同時提供 API、Swagger 與編譯後的工作台。`WorkspaceResolutionMiddleware` 確認成員並套上 admin、editor、viewer。錯誤用 RFC Problem Details。啟動時可自動套用 migrations。 |
| Application | 使用案例與驗證，不碰 HTTP 與 SQL。`DynamicValidator` 依目前 schema 驗證完整 Record。`FormulaApplier` 在寫入時計算公式並寫進 data；`LookupReader` 在讀取時才算出查找值。 |
| Domain | `Table`、`FieldDefinition`、`Record`，以及 Text、Number、Date、SingleSelect、Link、Lookup、Formula。FieldKey 與欄位型別建立後不能改。沒有資料庫或 HTTP 相依。 |
| Infrastructure | EF Core 與 Npgsql 實作 repository。`records.data` 是 jsonb，等值篩選走 GIN。Table 與 Record 的 Version 是 concurrency token，舊版本寫入回 409。 |
| PostgreSQL 17 | Schema 存在關聯表，動態內容存在 jsonb，不為每張 Table 做 DDL。`tables.TenantId` 指向 `workspaces`，查詢只限目前工作區。資料在 `tablemint-postgres` volume。 |

## 寫入一筆 Record

1. `api.js` 附上 `Authorization` 與 `X-Workspace-Id`。
2. JwtBearer 驗證 Authgear issuer 與期限。
3. Workspace middleware 確認成員，套上 admin / editor / viewer。
4. `RecordsController` 交給 `RecordManagement`。
5. `DynamicValidator` 合併 PATCH 後，依 schema 驗證完整資料。
6. `FormulaApplier` 計算公式寫進 jsonb。Lookup 不在這一步。
7. `PostgresRecordRepository` 以 Version 樂觀鎖定後儲存。

| 欄位 | `records.data` |
|---|---|
| Text、Number、Date、SingleSelect、Link | 請求寫入 |
| Formula | 系統計算後寫入 |
| Lookup | 讀取時計算，不寫入 |

請求若自帶公式鍵，回 `422`，代碼 `formula_readonly`。Lookup 不能必填，也不能當篩選條件。

子表格不是新表。另一張 Table 上有指向母表的 Link 時，工作台把明細嵌在母表畫面。讀寫仍走子表的 Record API，以 Link 欄位等值篩選母表 Record Id。明細小計與母表加總是 Formula，子表寫入時會重算母表並遞增母表 Version。

## 資料表

| 資料表 | 保存 | 約束 |
|---|---|---|
| `workspaces` | 工作區 | `PersonalOwnerUserId` 唯一 |
| `workspace_members` | 成員與角色 | 主鍵 `(WorkspaceId, UserId)` |
| `workspace_invitations` | 邀請 | `TokenHash` 唯一 |
| `tables` | Table 中繼資料 | `TenantId` → workspaces，Version 樂觀鎖 |
| `fields` | 欄位定義 | 同一 Table 內 FieldKey 唯一；Link / Lookup 自參照 |
| `records` | 動態內容 | jsonb + GIN；Version 樂觀鎖；軟刪除 |
| `field_presets` | 欄位預設 | 屬於工作區 |

## 專案參考

箭頭是 `.csproj` 的 `ProjectReference`。前端不參考 .NET，只打 HTTP。

```mermaid
flowchart LR
  Domain[Domain 模型]
  Application[Application 使用案例]
  Infrastructure[Infrastructure EF Core]
  WebApi[WebApi HTTP :8080]
  Web[tablemint-web]

  Domain --> Application
  Domain --> Infrastructure
  Application --> Infrastructure
  Application --> WebApi
  Infrastructure --> WebApi
  Web -->|HTTP| WebApi
```

## 工作台模組

| 區域 | 主要檔案 | 職責 |
|---|---|---|
| 殼層 | `App.vue`、`store.js`、`api.js` | 登入、工作區、彈窗、帶 JWT 的 HTTP |
| 結構 | `TableList`、`TableWorkspace`、`TableForm`、`FieldForm` | 建立與調整 Table、Field |
| 資料 | `RecordList`、`RecordForm`、`InlineCell`、`SubtablePanel` | 列表、表單、格子編輯、子表 |
| 關聯 | `LinkedRecordModal`、`LinkPicker` | 選擇與檢視 Link |
| 周邊 | `ImportForm`、`PresetsPanel`、`MembersPanel` | 試算表匯入、欄位預設、成員 |
| 純邏輯 | `columns`、`formula`、`subtables`、`inlineValue` | 欄位顯示與公式預覽，不發請求 |
