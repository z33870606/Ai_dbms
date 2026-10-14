# TableMint 領域用語

使用者看到的說明用這些詞。程式、API 與錯誤碼維持英文識別名。

**Table**
使用者定義的資料集合，擁有一組有順序的 Field Definitions 與其 Records。
避免：Sheet、form、database。

**Table Schema**
目前有效且有順序的 Field Definitions，決定這張 Table 的 Records 可以放哪些值。
避免：Database schema、實體資料表定義。

**Schema Version**
Table Schema 的遞增識別。Record 的解讀或驗證方式改變時才增加。
避免：Record version、應用程式版本。

**Field Definition**
Table 結構裡的一個欄位，定義一個值的意義與可接受的形狀。每個 Field Definition 只屬於一張 Table。
避免：Column、property。

**Field Key**
Field Definition 不可變、可讀的識別，用來在 Record 資料裡定位這個值。
避免：Field label、column name。

**Record**
Table 裡的一筆資料，值以該 Table 的 Field Definitions 定位。
避免：Row、submission。

**Select Option**
SingleSelect 欄位允許的一個值。`value` 不可變，畫面上的 label 可以改。
避免：Choice text、enum member。

**Link**
指向另一張 Table 某一筆 Record 的欄位型別。Field Definition 建立時綁定目標 Table（`LinkedTableId`），之後不可改；Record 存的是目標 Record 的 Id。
避免：把 Guid 塞進文字欄位、資料庫外鍵指向 `jsonb` 裡的某個屬性。

**子表格**
另一張 Table。它有一個啟用中的 Link，目標是目前這張 Table。工作台把它嵌在母表的單筆資料裡，用來維護明細。不另建 SQL 資料表。
避免：明細資料表、把訂單明細寫成母表上的固定欄位。

**Lookup**
從同一張 Table 的某個 Link，讀出目標 Record 上一個欄位的值。這個值在讀取當下計算，不寫進 Record。
避免：把帶出的值再存一份、寫死某一張訂單或客戶表。

**Schema Suggestion**
依欄位名稱與少量樣本值提出的 Field Definitions 建議。使用者接受之前，不會改動 Table。
避免：Automatic schema、自動生成的 Table。

**Tenant**
一個 Workspace 的內部資料隔離邊界。每張 Table 與每筆 Record 只屬於一個 Tenant。
避免：在介面上把 Tenant 叫做使用者、帳號或團隊。

**Workspace**
使用者看到的協作空間。成員共用這裡的 Tables 與 Records，並與其他 Workspace 隔離。
避免：在介面上使用 Tenant 這個詞、把它叫做帳號。

**Workspace Member**
已登入使用者與一個 Workspace 的關聯，並帶有該使用者在此空間的角色。同一人可以加入多個 Workspace，角色各自不同。
避免：Authgear role、帳號。
