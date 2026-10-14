# TableMint 專案進度

更新日期：2026-10-13

MVP 到第三批已完成。四層（Domain／Application／Infrastructure／WebApi）維持不變；資料仍是 `tables`／`fields` 加上 `records` 的 PostgreSQL `jsonb`。

啟動方式與 API 範例見 [README.md](README.md)。原始驗收見 [SPEC.md](SPEC.md)。用語見 [GLOSSARY.md](GLOSSARY.md)。

## 已完成

Table、Field、Record 可建立與軟刪除。欄位型別有 Text、Number、Date、SingleSelect、Link。寫入依 Schema 嚴格驗證；Record 列表可分頁、依時間排序、單一欄位等值篩選。Schema Version 與樂觀鎖定、Tenant 隔離、Problem Details、Docker Compose 與 migrations 都在。

文字未設 `maxLength` 時有預設上限，單筆 JSON 有大小上限；舊資料超長時拒絕收緊 Schema。Schema 變更分批掃描既有 Record。`records.data` 有 GIN 索引。正式環境不能關閉登入。

工作台在 `tablemint-web`，建置進 `TableMint.WebApi/wwwroot`。可登入、切換 Workspace、管理 Table／欄位／資料、選 Link、邀請成員。欄位可拖曳，也可上／下移，呼叫既有 `POST /api/tables/{tableId}/fields/reorder`；版本衝突回 `409` 時提示重新整理。訂單是一張 Table，在工作台選客戶、填日期與金額後存檔。Razor `/orders` 已移除。選客戶後帶出地址留到查找欄位，尚未做。

第三批讓工作台只填看得到的名稱。新增欄位與建立 Table 時不填代號，Field Key 由前端產生（英文字母開頭，避免 GUID 以數字開頭），清單不再顯示代號。欄位清單只留顯示名稱、型態、必填、操作；連結的目標 Table 寫在型態上，數字可選整數或小數。已有資料時仍可把新欄位設成必填，但要依型態填預設值，沿用既有 `defaultValue` 回填。登入後若自己的 `DisplayName` 是空的，用 userinfo 的名稱、沒有再用 Email 寫回 `workspace_members.DisplayName`；右上角與成員名單讀這份名稱，不顯示 `sub`。邀請按下前說明會產生連結，按下後保留連結與複製。工作區選單收進「成員與權限」和「建立新工作區」；表格標題右側不再重複「＋ 新增資料」；歡迎頁是置中的卡片。

角色在 `workspace_members`：`admin` 管結構與資料，`editor` 管資料，`viewer` 只讀。畫面上是「管理者」「可編輯」「可檢視」。權限不看 JWT 裡的角色字串。自己那一列沒有角色下拉。邀請只能選可編輯或可檢視，登入導向會留住 `invite`。

可上傳 `.xlsx`，確認前改欄位與資料，確認後建立新 Table。常用欄位存在 `field_presets`。沒選表時顯示在右側，點進表之後主內容滿版，改由左側「常用欄位」打開同一個管理視窗。建表時每個欄位按一次「匯入」，不回溯已建立的 Table。沒選表時是工作區儀表板：工作區名稱、建立、匯入，以及現有表的卡片。標語「一起把資料填成表。」留在儀表板。欄位順序用箭頭。自己的個人工作區維持「我的工作區」；加入別人、而對方仍是這個預設名稱時，清單顯示對方名稱，例如「mamaqwe487的工作區」。

## 下一步

第四批已完成。從「尚未定案」選下一個能力。

## 第四批：匯入、常用欄位與權限

已完成。

使用者要能從既有 Excel 建表，並在存檔前改欄位與資料；工作區要有一組常用欄位，建新 Table 時直接帶入。歡迎頁用這兩個入口和一句標語填起來。邀請文案縮短。畫面上的角色改成「管理者」「可編輯」「可檢視」。

### 1. 匯入 Excel，存檔前可改欄位與資料

上傳 `.xlsx`，讀第一個工作表。第一列是欄位名稱，其餘是資料。確認前可改顯示名稱、型態（Text、Number、Date、SingleSelect）、必填，可改每一格的值，也可拿掉欄或列。空的標題欄略過。確認後建立一張新 Table 與對應 Records。Field Key 仍由系統產生。驗證仍走 `DynamicValidator`。不從 Excel 產生 Link。不寫進已經存在的 Table。

### 2. 常用欄位

常用欄位屬於 Workspace，不屬於某一張 Table。一筆含顯示名稱、型態、必填，以及該型態既有的設定（單選選項、數字的整數或小數）。能改表單結構的人在工作台右側的「常用欄位」框建立、查看與刪除。建立新 Table 時按一次「匯入」複製到欄位草稿；既有 Table 新增欄位時也可帶入。存檔前仍可改，Field Key 到建立時才產生。之後改常用欄位，不回溯已建立的 Table。

### 3. 歡迎頁與欄位順序

沒選表時是工作台首頁：左側大標「一起把資料填成表。」、建立 Table，右側預覽欄位；下面並排資料表與常用欄位，再加建立、設定欄位、填入資料三步。匯入 Excel 在左側選單。點進表之後主內容滿版，常用欄位改由左側打開。標語只此一句，要改字再換。欄位順序的「上移」「下移」改成箭頭按鈕，按鈕上不寫這四個字；輔助說明仍留給讀螢幕軟體。拿掉「拖曳左側把手，或按上／下，調整欄位順序。」拖曳把手保留。

### 4. 邀請文案

「按下後會產生一組一次性邀請連結，不會寄信。請把連結交給對方。」改成「按下後產生邀請連結，請交給對方。」邀請仍是一次性權杖，仍不寄信，文案不寫這兩件事。「成員角色決定誰能改表單結構、誰只能填資料。」刪除。

### 5. 角色顯示為管理者、可編輯、可檢視

另一個帳號登入後右上角顯示管理者，是因為那裡顯示的是目前工作區的角色。每個帳號第一次登入都會有個人工作區（名稱如「某某的工作區」），在那裡固定是 `admin`。邀請時選的 `editor` 只寫在發出邀請的那個 Workspace。接受邀請是多一個 Workspace，不取代個人工作區。同一個畫面用「目前工作區」切換；兩邊的 Table 與資料各自隔離。個人工作區裡這個人是管理者，能改結構與資料。被邀請的工作區裡，角色是邀請時選的可編輯或可檢視。對方若尚未登入就打開 `/?invite=`，登入會導向 Authgear，回來時網址上的 `invite` 沒被留住，邀請不會套上，於是只看得到個人工作區。

權限差在表單結構：`admin` 能建表、改欄位、調順序、邀請與改他人角色，也能改資料；`editor` 只能新增、修改、刪除資料；`viewer` 只能看。

畫面上的名稱：`admin` 為「管理者」，`editor` 為「可編輯」，`viewer` 為「可檢視」。右上角與成員名單都用這三個詞，顯示的是這個人在目前工作區的角色。自己那一列是純文字，沒有角色下拉：管理者看到「管理者」，可編輯看到「可編輯」，可檢視看到「可檢視」。邀請時只能選「可編輯」或「可檢視」。其他成員的角色，只有管理者能在這兩個之間改。不能從畫面把人改成管理者，也不能改自己的角色。至少留下一位 `admin` 的規則維持不變。登入導向要把 `invite` 留住；接受邀請後進入該工作區，右上角顯示「可編輯」或「可檢視」。切回個人工作區時，右上角回到「管理者」。

### 依賴的現有檔

- 匯入預覽與建表：`tablemint-web` 的歡迎頁、建立 Table 流程；後端沿用 `TableManagement`、`RecordManagement`、`DynamicValidator`。確認時一次寫入，不把預覽存進資料庫
- 常用欄位：新的 Workspace 層資料，與 `fields` 分開。套用時進入 `TableForm.vue` 的欄位草稿
- 歡迎頁與箭頭：`WelcomePanel.vue`、`FieldList.vue`、`styles.css`
- 文案與角色名稱：`MembersPanel.vue`、`store.js` 的 `roleNames`；登入留住邀請：`App.vue`
- 角色資料仍在 `workspace_members.Role`，允許值仍是 `admin`、`editor`、`viewer`

### 資料怎麼存

匯入確認前只在畫面上。確認後 Records 仍進 `records.data`。常用欄位單獨存，含 Workspace、顯示名稱、型態、必填與型態設定；不寫進 `fields`，也不佔 Field Key。角色不新增枚舉值。

### 不算在這一段

- CSV、匯入到既有 Table、從 Excel 建立 Link
- 常用欄位事後連動已建立的 Table
- 讓「可編輯」的人改表單結構或邀請成員
- 寄送邀請信
- 新的 Logo 圖檔


## 第三批：工作台可讀性

已完成。使用者只填看得到的名稱與選項。代號、使用者主鍵、邀請方式留在系統裡。必填仍是欄位結構規則。本批不加欄位型別、不加 `jsonb` 鍵、不加備註欄。

### 1. 代號改由系統產生

新增欄位、建立 Table 時只填顯示名稱。Field Key 由前端產生，須英文字母開頭、其後為英數或底線，並在同一張 Table 內唯一。GUID 可能以數字開頭，不能直接當 Key。建立後仍不可改，API 仍接收 `fieldKey`。欄位清單拿掉代號欄。

### 2. 清單不再把型態複述成「說明」

「說明」目前是規則摘要：沒有額外規則的文字顯示「一般文字」，數字因送出時寫死 `numberMode: decimal` 而顯示「小數」。清單改留顯示名稱、型態、必填、操作。連結的目標 Table 寫在型態上。彈窗的數字改為可選整數或小數，沿用既有 `numberMode`。已存在的長度、範圍仍可用 API 表達；畫面上沒有額外規則時不另開一欄。

### 3. 已有資料時，必填要填預設補值

後端已支援：表格有 Record、新欄位又是必填、且沒帶 `defaultValue` 時回 `default_value_required`；有帶則驗證後回填每一筆舊資料。畫面可勾必填，並依型態要求預設補值（文字、數字、日期、單選、連結各一種），再把該值放進既有的 `defaultValue`。必填繼續由 `DynamicValidator` 在新增與修改時檢查。

### 4. 成員與右上角顯示名稱

成員名單的 `userId` 是 Authgear 的 `sub`。`workspace_members.DisplayName` 只在建立個人工作區與接受邀請時，從當時 JWT 的 `name` 或 `email` 寫入一次；兩個 claim 都沒有就存空值，名單因而露出 `sub`。右上角讀 `/api/auth/me`，`name` 與 `email` 都空時用寫死的「使用者」。前端已呼叫 `fetchUserInfo()`，結果沒有用來顯示。

本批：登入後若自己的 `DisplayName` 是空的，用 userinfo 的名稱，沒有名稱再用 Email，寫回 `workspace_members.DisplayName`。右上角與成員名單都讀這份名稱。介面不顯示 `sub`。

### 5. 邀請維持連結，先講清楚

不寄信。邀請仍是一次性權杖，資料庫只存雜湊，網址仍是 `/?invite=`。按下之前就要寫明會產生連結；按下之後保留連結與複製。

### 6. 導覽與重複按鈕

工作區選單收進「成員與權限」和「建立新工作區」，拿掉選單旁的「人」與「＋」。資料表標題旁的「＋」仍是建立 Table。表格標題右側的「＋ 新增資料」刪除，留下搜尋列那顆；沒有資料時仍用空狀態的「新增第一筆資料」。歡迎頁改為置中的卡片。資料列表外層已有卡片，本批不重做那個框。

### 依賴的現有檔

- 代號與數字子格式：`tablemint-web/src/components/FieldForm.vue`、`TableForm.vue`、`FieldList.vue`、`store.js`
- 必填回填：同上欄位表單；後端沿用 `TableMint.Application/Tables/TableManagement.cs` 與 `CreateFieldRequest.DefaultValue`
- 顯示名稱：`tablemint-web/src/App.vue`、`MembersPanel.vue`；`/api/auth/me`（`TableMint.WebApi/Program.cs`）；`WorkspaceResolutionMiddleware`、`PostgresWorkspaceProvisioner`、`PostgresWorkspaceMembership`。空的 `DisplayName` 要有一條寫回路徑，資料仍在 `workspace_members.DisplayName`
- 邀請文案：`MembersPanel.vue`
- 導覽與版面：`WorkspaceSwitcher.vue`、`TableWorkspace.vue`、`RecordList.vue`、`WelcomePanel.vue`、`styles.css`

### 資料怎麼存

Field Key 仍是 `fields` 的不可變欄位，也是 `records.data` 的鍵。必填與預設值沿用欄位定義和既有 `defaultValue` 回填，不加欄位。顯示名稱沿用 `workspace_members.DisplayName`，不新增使用者資料表。邀請不加 Email 欄位。

### 不算在這一段

- 欄位備註、自訂說明文字
- 把必填改成只驗證新表單、舊資料可永遠空著
- 寄送邀請信、邀請時輸入對方 Email
- 強制填寫暱稱的註冊步驟，或可編輯的個人資料頁
- 歡迎頁的預設 Table 範本（客戶名單、訂單管理）
- 查找帶出、子表格、公式、簽核、新欄位型別

## 尚未定案

往表單平台靠近時，一次只做一個可驗收的能力。第三批不做下表這些項目。

| 方向 | 現有基礎 | 現在不開工的原因 |
|---|---|---|
| 子表格／明細列 | 第二張 Table 加 Link 已能表示「訂單 → 明細」 | 缺的是畫面上嵌一層子表 |
| 查找／帶出 | Link 與 `recordLabel` | 要做成通用「從連結紀錄讀欄位」，不要再寫死「訂單」「客戶」 |
| 公式欄 | 無 | 要先定計算時機、循環參照、與驗證器的關係 |
| 簽核／流程 | 無 | 狀態機與權限，不塞進 `DynamicValidator` |
| 報表與彙總 | 等值篩選與 GIN | 需要聚合查詢與權限 |
| 多選、附件、人員 | `FieldType` 列舉 | 每種型別都要跨 Domain、驗證與 Vue 表單 |
| 看板、日曆 | 目前只有表格列表 | 純前端檢視可先做；要保存檢視設定才動後端 |

## 持續不做

- 不把後端換成 Laravel、JSP 或 PHP。
- 不為訂單、庫存各建一張 SQL 資料表。
- 不在核心引入 AI。Schema Suggestion 仍是選用能力，沒有 AI provider 時系統必須能運作。
- 不把「訂單」業務規則寫進 `Table` 類別。
