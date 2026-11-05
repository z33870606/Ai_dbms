# 開發與驗證歷史（封存）

封存日期：2026-11-04。以下保留整理前的 PROGRESS 與 TODO_NEXT；記載的是各次執行當時的結果、分支與限制，不代表目前狀態或持續授權。最新狀態與待辦以 [PROGRESS.md](../../PROGRESS.md) 為準。舊文件中的章節指稱保留為歷史文字，現行文件已重新編排。

## 原 PROGRESS.md

# TableMint 專案進度

本文件是本週里程碑的唯一進度來源。啟動方式見 [README.md](../../README.md)，架構見 [ARCHITECTURE.md](../ARCHITECTURE.md)。

狀態定義：

- **已驗證**：程式存在，並有自動測試或實際操作紀錄證明可用。
- **已實作**：程式存在，但只有部分驗證（例如只有建置通過、只有單元測試）。
- **部分完成**：只做了需求的一部分，缺口寫在備註。
- **尚未實作**：沒有對應程式。

## 文件核對（2026-11-04）

- 核對七批交接文件與目前入口程式；既有批次紀錄、TODO、UX 規範及操作導讀已更新，保留不重寫。
- 補 README 的四模式與建立入口摘要、架構模組表的 CreatePanel／共用面板，並標明設計提案的原始盤點為歷史內容。
- 僅改 Markdown，檢查本機文件連結與 diff；未重跑功能測試，未修改程式、Commit 或 Push。

## UI/UX 第七批：全站建立與範本入口（2026-11-03，最新）

- 範圍：完成原七批最後切片，整合現有空白建表、Excel、常用欄位與訂單範例；保留前六批未提交變更，未改後端、資料結構、工作區規則，未新增依賴、Commit 或 Push。
- 入口：首頁「建立與範本」與側欄資料表旁的＋開同一 CreatePanel；三種方式為空白資料表、Excel 匯入、範本與常用欄位。移除側欄大型匯入／範例卡片，首頁移除重複介紹及步驟，改以完整資料表清單與名稱搜尋為主。搜尋只針對已完整取得的表目錄，不影響資料列查詢。
- 共用：沿 SchemaPanel／SidePanel 的焦點、關閉及刷新保護；切換建立方式前確認草稿。沿用 TableForm、ImportForm、PresetsPanel，保留所有欄位型態、必填、連結、公式、預覽編輯及常用欄位增刪能力；不新增空殼範本頁。
- 保存與狀態：寫入中禁止重複提交及關閉；API 失敗留在面板。常用欄位載入失敗顯示重試，不冒充空清單；換檔讀取失敗保留原預覽。成功建立後更新表目錄並寫入新表 hash，刷新仍開同表；若原工作區有草稿，保留既有離表確認。範例 409 明示已有範例，不重複建立；已建立但清單讀取失敗可重試開啟。
- 驗證：前端 51/51、Vite build、後端既有建置以專用 tablemint_test 跑 89+44+58=191 通過。creation 瀏覽器 3 組使用獨立會員工作區驗收空首頁、草稿／Esc／刷新保護、真實建表、常用欄位建立套用、真實 xlsx 上傳／匯入／刷新、真實範例建立及 409、搜尋與 390px；403／讀取／匯入失敗採故障注入。
- 回歸：toolbar 6 組、schema-panel 4 組、modes 3 組、workflow 4 組、analysis 5 組與 viewer/editor 會員流程通過；viewer 沒有建立入口，直接建表 API 回 403。外部 Authgear 未驗證。
- 畫面：已檢視同工作區 batch7-before.png／batch7-after.png，以及 batch7-home-mobile.png／batch7-templates-mobile.png；留聊天 visualization 目錄，不納入 Git。工作樹既有 e2e-shots 產物保留，提交時須排除。
- 限制：這是原有功能入口整合，不是完整應用範本中心；仍僅支援現有單一 xlsx 匯入，未新增多檔／CSV／AI 建模。草稿不跨刷新保存，範例沿既有建立及衝突規則，不宣稱可自動回復部分建立。工作區建立、成員管理與外部登入流程未改。
- 結果：原 UI/UX 七批已完成 7/7；後續依廠商驗收及 TODO_NEXT 的 P0 補驗安排，不代表所有長期產品功能已完成。

## UI/UX 第六批：流程草稿與衝突復原（2026-11-03，歷史）

- 範圍：沿既有「流程 → 同筆自動化」與「資料詳情 → 簽核」整理互動；保留前五批未提交變更，未修改後端、migration、權限政策或新增依賴，未 Commit／Push。
- 規則：編輯其他規則／清空草稿先提供「繼續編輯／放棄草稿」，Esc 返回編輯並聚焦名稱；模式切換及離表仍沿原草稿保護。讀取、寫入分開管理狀態，讀取失敗不冒充空規則／空紀錄，允許重新載入，延遲舊讀取不覆蓋新列表。
- 409：規則保存衝突保留草稿並阻止直接再存；「載入最新規則並保留草稿」取得最新版本，未修改區段採最新值，已修改區段保留本地值；明示同區段採本地草稿，檢查後另按儲存。條件、動作各視為一個區段，不做逐條合併。啟停衝突要求重新載入並確認，不自動重送。
- 簽核：資料／狀態衝突保留意見，明確載入最新狀態後才可操作；他人已核准時仍呈現未送出的意見，可自行清除。提交成功但後續 GET 失敗時，要求先讀取狀態，不重送；寫入期間鎖定意見輸入。
- 畫面：規則列表、編輯及歷程使用輕量分隔；說明維持收合，手機條件／動作換行。已查看同資料表 batch6-before.png／batch6-after.png 與 batch6-mobile.png，截圖存聊天 visualization 目錄，不納入 Git。
- 驗證：前端 51/51、Vite build、後端既有建置在專用 tablemint_test 執行 89+44+58=191 通過。新增 workflow 4 組瀏覽器測試：草稿／Esc／焦點、真實多人規則及啟停 409、合併未修改設定、保存刷新、真實簽核資料／審核競態、意見保留、歷程刷新、手機、讀取及 403 故障注入、提交成功後 GET 失敗不重送。
- 回歸：automation、approval、modes 3 組、record-panel 8 組通過；會員 viewer/editor 測試補驗讀取空規則及規則寫入 API 403。外部 Authgear 仍未驗證。
- 限制：草稿不跨刷新保存；同區段衝突由使用者檢查，無逐條差異比較。簽核與明細寫入同時發生的專項驗收仍待補；未增加多關卡、視覺流程圖或新自動化動作。
- 下一步：第七批全站建立／範本入口。原七批已完成六批，剩一批。

## UI/UX 第五批：分析操作與結果狀態（2026-11-03，歷史）

- 範圍：沿「分析」模式整理原報表，保留所有既有能力；未修改後端、資料結構或增加依賴，未 Commit／Push。
- 操作：共用搜尋與已套用篩選；選擇加總／分組後自動更新，可手動更新。數量、加總、分類數以摘要呈現；分類表保留精確數值，負數圖條使用共用零軸，單選顯示名稱、空分類明示。移除重複卡片與常駐教學。
- 狀態：載入與失敗清除舊統計，權限／網路錯誤可重試；超過 200 分類不顯示截斷結果，可開既有檢視設定調整條件。區分空資料與無符合結果。請求快照、序號與延遲更新避免舊回應覆蓋新結果；分頁不重算報表，資料寫入後刷新。
- 驗證：前端 51/51、Vite build、後端專用 tablemint_test 89+44+58=191 通過。analysis 瀏覽器 5 組涵蓋真實 205 筆全量加總 216、正負／零／空分類、真實 200 組限制、搜尋與空表、模式返回、重新整理、手機與鍵盤；403／網路／回應亂序採故障注入。
- 回歸：views 5 組、modes 3 組、grid 14 步（含保存刷新及真實 409）與 viewer/editor 會員測試通過；viewer 可讀取分類統計，寫入仍受 API 限制。外部 Authgear 未驗證。
- 畫面：同資料表 batch5-before.png／batch5-after.png，以及 batch5-groups.png／batch5-groups-390.png 留聊天 visualization 目錄，不納入 Git。
- 限制：報表選擇只保留目前工作區記憶體，刷新重新選擇；Link 分類仍顯示 Id，分組上限仍為 200。沒有新增報表保存或儀表板設計器；唯讀報表沒有新增 409 寫入流程。
- 下一步：第六批流程整理（規則草稿與 409 復原），其後全站建立／範本入口；七批完成五批，剩兩批。

## UI/UX 第四批：欄位與建模入口（2026-11-03，歷史）

- 範圍：使用者授權下一批。表頭新增／設定與「設計 → 欄位」沿同一入口，新增 SchemaPanel 共用 SidePanel 容器；不修改後端、migration 或寫入規則，保留前三批未提交變更，未 Commit／Push。
- 操作：欄位列表的「改名稱」改為「欄位設定」，刪除收進同一設定面板；移動、顯示名稱與公式仍可用。新增面板保留一般批次、關聯精靈、明細表、進階公式／單欄全部能力。關閉成功返回原模式／入口；精靈切換或關閉有草稿時需明確放棄，刷新也提醒。
- 保存與復原：共用 busy 阻止重複提交及寫入中離開；新增、改名、公式和設定內重排的錯誤留在面板。結構 409 不再靜默刷新版本，可「載入最新結構並保留草稿」，檢查後再儲存。設定中會丟失其他名稱／公式草稿的操作須確認。結構已被刪除時保留錯誤，不提供假成功。
- 關聯：選表時讀最新結構，讀取與預覽失敗有重試，預覽失敗不冒充空資料；避免舊預覽回應覆蓋新來源。改來源顯示名稱與建立本表欄位仍是兩個請求；來源成功、本表失敗時保留已更新狀態及明確提示，不宣稱原子交易。
- 文字與手機：一般建欄／明細教學收合，預覽縮為必要的即時更新語意；390px 欄位列重新換行，移動／移除按鈕全部可見。SidePanel 鍵盤焦點包含 summary 說明入口。
- 驗證：前端 51/51、Vite build 通過；後端既有建置以專用 tablemint_test 跑 89+44+58=191 通過。新增 schema-panel 4 組涵蓋關閉／切換／刷新草稿、焦點返回、真實新增及改名 409、明確刷新後重試、名稱草稿跨操作確認、來源與預覽 403／503 故障注入、空資料、手機明細控制項及零瀏覽器執行錯誤。
- 回歸：fields 8 步（含批次失敗全回復、關聯顯示、明細）、formula 6 步（含重算失敗不套用）、toolbar 6 組、modes 3 組、grid 14 步、真實 viewer/editor 會員腳本通過；外部 Authgear 未驗證。
- 畫面：batch4-before.png／batch4-after.png 使用同資料表與 1440px，另有關聯預覽及明細 390px 截圖；已檢視並修正原本被擠出畫面的明細動作按鈕。截圖留聊天 visualization 目錄，不納入 Git。
- 限制：未保存草稿仍只在記憶體；來源顯示名稱與本表結構分開交易；網路回應遺失尚無跨請求冪等保證。未建立新的視覺關聯圖或重寫表單設計器。
- 下一步：第五批分析區深化。七批完成四批，剩分析、流程、全站建立／範本三批。

## UI/UX 第三批：四模式導覽與說明精簡（2026-11-03，歷史）

- 範圍：使用者授權下一批，並要求減少不必要的頁面說明。沿既定第三切片整合入口；不新增後端、資料模型、報表保存或流程設計器。保留前兩批未提交變更，未 Commit／Push。
- 入口對照：資料 → 原格線／搜尋／共用檢視／新增；設計 → 原欄位列表及表單排版（viewer/editor 仍可查欄位、不能改結構）；分析 → 原 ReportPanel，共用資料模式的搜尋與已套用條件；流程 → 原自動化規則及執行紀錄。單筆簽核仍在詳情，刪除表移至「⋯ → 刪除資料表」，沿用確認與 API 權限。
- 文字：移除重複資料表標題、欄位數與預設列表重複摘要；格線快捷鍵、排版與規則說明改按需展開。簽核一般說明收合，待審／核准時仍明示鎖定；錯誤、草稿、權限及保存範圍提示保留。
- 狀態：切換模式保留格線頁碼、查詢、排版與規則草稿，報表欄位選擇留在記憶體。useDraftGuard 保護隱藏的排版／規則草稿，離表與刷新會提醒；保存中阻止離表。流程再開時更新規則／紀錄但不重置草稿。沒有草稿時，排版同步最新表結構。
- 驗證：前端 51/51、Vite build、後端既有建置以專用 tablemint_test 跑 89+44+58=191 通過。新增 modes 瀏覽器 3 組涵蓋四模式、55 筆全量報表加總 1485、第二頁保留、草稿返回／離表取消／刷新提醒、方向鍵 Home/End、390px 四模式、排版保存刷新與刪表取消。
- 回歸：views、layout、toolbar、automation、approval、record-panel、grid 全過；含真實 409、56 筆報表加總 2100、明細部分失敗與重試、簽核及規則保存。真實會員 viewer/editor 驗證通過：viewer 可讀設計欄位與報表，沒有建欄／排版寫入入口，API 寫入 403；外部 Authgear 仍未驗證。
- 畫面：同一資料表的 batch3-before.png／batch3-after.png 及四模式 390px 截圖，存聊天 visualization 目錄，不納入 Git。已查看桌面與手機版面。
- 限制：模式與未保存草稿不跨刷新恢復；報表分組／加總選擇尚未保存到伺服器。規則內部編輯／清空的完整草稿確認與 409 復原仍屬流程切片；沒有宣稱完成後續第 4–7 批。
- 下一步：第四批欄位與建模入口；原七批共剩四批（欄位／建模、分析深化、流程整理、全站建立／範本）。維持一次一個可驗收切片。

## UI/UX 第二批：單筆詳情面板（2026-11-02，歷史）

- 授權與範圍：使用者要求「進行下一批改動」。沿已提出的切片 2 整合單筆詳情；保留第一批未提交變更，沒有修改後端、migration、資料模型或四模式導覽，沒有 Commit／Push。
- 設計與入口：列首 ⤢、格線 Link 來源與「＋ 用表單新增」共用 RecordDetailPanel → SidePanel。桌面 880px（完整表單含兩欄與明細，較設定面板寬），可切全幅；手機全幅。沿用 RecordForm、SubtablePanel、ApprovalPanel、LinkPicker 與伺服器公式預覽。
- 返回與草稿：關聯來源使用單一面板內的堆疊，返回保留上層草稿；關閉／Esc／外點與離開資料表統一保護欄位、明細與簽核意見草稿。刷新有瀏覽器離開提醒；儲存中阻止離開。返回格線保留目前查詢、頁碼、捲動及入口焦點；明細刪除確認期間可 Tab／Shift+Tab／Esc。
- 保存：成功後留在該筆，顯示結果；編輯只 PATCH 本次變更欄位，可用 null 清空選填欄位。409 保留輸入，明確選擇載入最新版本並重新套用；同欄位採本次輸入，其他欄位不覆寫。新主筆與明細仍分開請求，主筆成功後保留失敗明細，可明確重試；不重建主筆，不把部分成功當成全部成功。
- 自動驗證：前端 51/51、Vite build；後端使用既有建置、專用 tablemint_test 執行 `dotnet test TableMint.slnx --no-build --no-restore`，89+44+58=191 全過。
- 瀏覽器：Chrome + 本機 Vite/API；新增 record-panel 8 組通過，含草稿／焦點、真實 409 且保留他人欄位、清空與刷新、全幅／390px、明細部分失敗重試、巢狀返回、讀取失敗／403 重試、刪除確認鍵盤、hash 離開取消、刷新提醒、第二頁位置保留。失敗／403 讀取採故障注入；viewer 另用真實會員 API 驗證詳情唯讀及寫入 403。
- 回歸：approval、subtable-conflict 2 組、formula 6 步、layout 4 組、toolbar 6 組、views 5 組、grid 14 步及 viewer/editor 權限腳本通過。保留簽核歷程、明細衝突輸入、公式預覽、D1 排版、檢視設定與格線流程。
- 畫面：同一資料、1440×1000 的 batch2-before.png／batch2-after.png，及 390px 詳情截圖已擷取檢視；留本聊天 visualization 目錄，不加入 repo。
- 限制：草稿只在記憶體，確認離開或刷新後不恢復。主筆／明細不是跨請求原子交易；網路中斷且伺服器可能已提交時仍缺少冪等鍵，重試前應確認資料，不能宣稱 exactly-once。外部 Authgear、其他 P0 競態／效能仍未補驗；舊 LinkedRecordModal 檔案保留，但 App 不再使用。
- 下一步：第三批四模式導覽，先列舊→新入口對照再實作；不在本批整合欄位設計器、報表或流程頁。

## UI/UX 第一批：工具列與檢視設定（2026-11-02，歷史）

- 授權與範圍：使用者確認開始第一批；整合 RecordList／ViewPanel，保留 A–E 能力。本批沒有修改後端、migration、資料模型或單筆詳情；沒有 Commit／Push。
- 完成：共用檢視、搜尋、報表、新增整合成同一工具列；篩選、排序、顯示欄位／順序、條件格式、共用保存／另存／刪除移入「檢視設定」側面板。原本個人顯示欄位保留在設定內，仍存瀏覽器。
- 復原：關閉／Esc 留住檢視草稿、焦點返回入口；切換檢視、資料表、分頁模式或首頁前確認放棄；重設預設列表及放棄草稿載入最新版本均明確確認。409 保留草稿、禁止沿用舊版本直接覆寫，可另存。資料載入失敗有重試。
- 自動驗證：前端 node 測試 51/51、Vite 建置通過；後端以專用 5433 tablemint_test 執行 `dotnet test TableMint.slnx --no-restore --no-build`，89+44+58=191 全過（後端原始碼未變，使用既有建置）。
- 瀏覽器：Chrome／本機 Vite + 真實 API，grid 14 步、views 5 組、新 toolbar 6 組通過；含 65 筆跨頁篩選排序、56 筆報表加總 2100、條件格式、真實 409、另存、刪除、刷新、個人欄位、載入失敗重試、Esc／焦點、組字事件及 390／1024px。viewer 腳本另以真實會員驗證 viewer 選用／套用檢視與寫入 403、editor 保存共用檢視但無結構權限。
- 畫面：同一驗收資料表的前後 1440px 截圖、1024px／390px 設定面板已擷取並檢視；放本聊天 visualization 目錄，不納入 repo。操作路徑已更新 DEMO，元件及呼叫路徑更新 ARCHITECTURE／CODE_WALKTHROUGH。
- 環境問題：首次沙箱 Vite 無法由驗收瀏覽器連接，改用已授權本機程序；中途自動審核用量限制使一次新驗收指令未執行，恢復後完成。viewer/editor 測試初始化標頭與等待競態已修正後通過，並非產品權限放寬。
- 限制：本次 viewer/editor 使用 Development 測試認證，非外部 Authgear；網路／403 復原部分用故障注入，另有真實會員 403。側面板目前只用於檢視設定；單筆詳情與四模式導覽仍待後續切片。草稿只在記憶體，不跨刷新保存。其他 P0 競態、負載、備份還原缺口保留。
- 下一步：操作驗收此批，再進單筆詳情面板；不順手重構格線／子表或擴充後端能力。

## 全站 UI/UX 設計提案（2026-11-01，歷史）

- 已完成：以 main 9291625 為基準閱讀規範與交接文件，盤點主要 Vue 入口、工具列、彈窗、共用元件及樣式；新增 [UI_UX_DESIGN_PROPOSAL.md](UI_UX_DESIGN_PROPOSAL.md)，包含資訊架構、元件契約、未來功能安置、優先切片與驗收規則。所有方案待使用者確認。
- 原型：獨立於產品程式的互動線框，示意資料、不連接 API。可切換資料／設計／分析／流程，開關詳情與檢視設定。檔案及截圖留在本次聊天的 visualization 目錄，不進產品建置。
- 已驗證：Chrome 無頭模式檢查四模式、詳情、Esc／焦點返回、搜尋及檢視設定；320／390px 無整頁橫向溢出；檢視 1024px 詳情與 320px 截圖。這不是正式產品瀏覽器驗收，沒有真實保存或刷新驗證，未重跑前後端功能測試。
- 問題／限制：現有 ModalDialog 關閉契約、母筆與明細分開保存、共用檢視與本機偏好範圍須在整合時明確保留。P0 競態、外部登入及備份還原缺口仍存在。
- 下一步：使用者確認表中心四模式、詳情側面板及公式歸屬後，先做工具列／檢視整合一個切片；不得把提案當作已實作功能。本批未 Commit／Push。

## GitHub main 同步準備（2026-11-01，歷史）

- 依使用者本次明確授權，將目前文件工作樹整理提交並同步 GitHub main；推送結果以實際遠端核對及交付訊息為準。
- 範圍：三份長期規範、README／TODO_NEXT／本文件，以及既有 GLOSSARY.md 刪除（用語已整合 ARCHITECTURE）；沒有業務程式變動。
- 已驗證：讀取規範與主要程式路徑；fetch 後 main 與 origin/main 同為 29ccc33，沒有分歧；文件相對連結與 diff 檢查通過。未重跑功能測試，191／51 與瀏覽器結果仍為前次紀錄。
- 下一步：先選定主畫面、格子編輯與單筆詳情方案，並補齊 P0 競態、外部登入及備份還原驗收。

## 長期規範與新對話接手（2026-11-01，歷史）

- 已完成：[AGENTS.md](../../AGENTS.md)、[UX_GUIDELINES.md](../UX_GUIDELINES.md)、[PRODUCT_REQUIREMENTS.md](../PRODUCT_REQUIREMENTS.md)，分別規範開發、互動視覺及產品驗收。README 與 TODO_NEXT 已加入接手入口；本次僅修改文件。
- 分支：main 保存最新 A–E 版本 29ccc33，已 Push；master 保存舊版 3d37880。先前兩個 workbench 名稱已移除，下方為歷史紀錄。
- 已驗證：核對現有 styles.css、TableWorkspace 與既有架構、測試紀錄；文件連結及 diff 檢查通過。未重跑功能測試，後端 191、前端 51 與 E 瀏覽器結果為前次驗證。
- 問題：UI/UX 新方案尚未選定或實作；E 競態專項、外部登入、負載及備份還原尚待補強。本次文件尚未 Commit／Push，既有 GLOSSARY.md 刪除保留。
- 下一步：新對話讀三份規範、本文件與 TODO_NEXT，再核對 git status 與程式。第一批先討論資料表主畫面、格子編輯與單筆詳情入口，選定方案後實作及操作驗收；後續依序處理欄位／關聯、檢視／報表、簽核／自動化。每批保留所有既有能力並更新文件。

## 版本保存（2026-11-01，歷史）

- 依使用者授權，將已驗證且相依的 A–E 程式、migration、測試與文件整理為同一個本機提交，目標為 `tablemin-vue-workbench` 新分支。舊 `tablemint-vue-workbench` 與 main 保留。
- 提交排除本機瀏覽器截圖、編譯產物，以及既存但與本次無關的 GLOSSARY.md 刪除。GitHub 登入與遠端分支已確認；Push 結果以實際遠端確認為準。
- 最新驗證為下節 E 核對紀錄；三份長期規範仍為下一步，未宣稱已建立。

## E 重新核對（2026-11-01）

- **範圍**：依本次要求只核對 E；讀取 README、架構、進度、待辦及簽核／自動化的 Controller、Application、Repository、Vue 與測試。分支仍為 `tablemint-vue-workbench`、HEAD `3d37880`；原有未提交修改與 GLOSSARY.md 刪除保留，沒有 Commit／Push。
- **確認實作**：E1 有後端角色、版本與狀態檢查、歷史、工作區隔離、子表與 schema 寫入鎖；E2 已注入正式寫入流程，驗證一般欄位、同筆動作、單次觸發與交易內紀錄。沒有新增功能或改動業務程式。
- **本次重跑**：`dotnet test TableMint.slnx --no-restore`，專用 5433 測試資料庫，Application 89、Infrastructure 44、WebApi 58，合計 191 全部通過、無略過。前端 node 測試 51 通過，Vite 建置成功。
- **實際操作**：對既有獨立 Docker 驗收環境 localhost:18080 重跑 approval、automation、subtable-conflict 三套 Edge 瀏覽器腳本，全部通過；涵蓋提交／退回／再送／核准與歷史保存、UI 建規則／觸發／停用／刷新，以及兩種子表衝突重套用。本次沒有重建 Docker，也沒有重跑所有 A–D 瀏覽器套件。
- **結論**：既定 E 第一版核心已實作且本次測試通過，沒有發現需立即修正的核心失敗；不等同廠商正式上線驗收。尚缺多人修改規則、簽核與明細寫入競態，以及 E 畫面衝突復原的專項驗收；外部登入與負載仍未驗證。
- **下一步**：先建立 AGENTS.md、UX_GUIDELINES.md、PRODUCT_REQUIREMENTS.md，將上述驗收缺口納入產品化優先順序，再討論 UI/UX 整合入口。此三份規範尚未建立。

## 前次完整驗收（2026-11-01）

- **已完成**：沿用 A–C；依序完成 D1 拖拉表單排版、D2 工作區共用檢視、D3 全量報表與條件格式、E1 單關卡簽核、E2 有限同筆自動化，再修正子表格與明細表單的衝突輸入保留。新增結構均用 EF Core migration，未重置資料庫。
- **後端已驗證**：全套 Application 89/89、Infrastructure 43/43、WebApi 58/58；最後新增自我 Link 邊界案例後，ApprovalTests 3/3 通過（包含新增案例，Infrastructure 現有 44 個案例；沒有將局部重跑寫成全套 44 次執行）。
- **前端已驗證**：node 測試 51/51、Vite 建置與最終 Docker 映像建置成功。最終映像在獨立 localhost:18080 完整跑過 grid（14）、fields（8）、formula（6）、layout（4 組）、views（5 組）、approval、automation、subtable-conflict（2 組）八套瀏覽器腳本，全部通過。
- **環境與權限已驗證**：viewer 真實會員角色下的 UI 與 API 403 已通過本機測試認證；獨立 Compose 的 PostgreSQL 17、migration、健康檢查與 API 通過。原有 8080 專案未修改；驗收環境保留於 http://localhost:18080，使用獨立 volume。
- **尚未驗證／限制**：外部 Authgear 登入與 token 更新、大量資料負載與吞吐未驗證。簽核允許 admin 自審、核准後不重開；報表設定未另存、自動化整體交易失敗不另存稽核紀錄。詳見 [TODO_NEXT.md](../../PROGRESS.md)。
- **文件與下一步**：依 [DEMO.md](../DEMO.md) 演練，最後一天保留給 [CODE_WALKTHROUGH.md](../CODE_WALKTHROUGH.md) 的實際呼叫路徑與 34 題問答；架構見 [ARCHITECTURE.md](../ARCHITECTURE.md)。未 commit、push 或部署，原有未提交變更保留。

下方為逐階段紀錄；當時的「下一步」與「未驗證」以本節最終結果為準。

## 接手盤點（2026-10-31，本次工作）

- 已完成：讀取六份交接文件與 A–C 主要程式／測試。分支 `tablemint-vue-workbench`，HEAD `3d37880`；大量未提交修改與既存 GLOSSARY.md 刪除均保留，未 commit、push 或部署。未找到 AGENTS.md。
- 已確認：DataGrid 有同筆儲存佇列、批次預覽及 409 重套用；批次建欄走交易；關聯／明細精靈存在；公式修改及 SUM／COUNT 在交易內重算。SubtablePanel 的舊 InlineCell 在 409 後直接 load，輸入遺失問題仍存在。
- 本次基準：Application 89/89、WebApi 57/57、前端 node --test 47/47，Vite build 成功。Infrastructure 初跑 4/34 通過、30 項因預設 5432 缺密碼失敗；啟動既有 5433 測試叢集並指定 TABLEMINT_TEST_CONNECTION 後 34/34 通過。未重置資料庫。
- 環境：沙箱中的 .NET 存取 Windows Service Control Manager 被拒，經授權在沙箱外跑測試。前端第一次從錯誤工作目錄建置找不到 index.html，改在 tablemint-web 執行後成功，非程式缺陷。
- 尚未驗證：本次瀏覽器 A–C 回歸、viewer UI、Docker Compose。下方 2026-10-30 紀錄為歷史紀錄，不代表本次執行。
- 下一步：先 D1 表單排版，再 D2 儲存檢視、D3 報表、E1 簽核、E2 自動化，最後修正子表衝突；每包驗證與更新文件後再往下。
- D1 決策：tables 增 nullable FormLayout jsonb，項目只保存 FieldId／寬度或區塊標題，沿用 Table Version 與 ManageSchema；不改 FieldKey、Field.Position 或 records.Data。空設定沿用舊版面，新欄位自動附加，停用／刪除欄位不顯示。

## 0. 基準盤點（2026-10-30）

> 以下為交接歷史；最新狀態以本文件最前方「最新狀態」為準。

### 環境

| 項目 | 狀態 |
|---|---|
| .NET SDK | 10.0.401，可建置 |
| Node.js | PATH 上沒有。改用可攜版 Node 22.20.0（`%LOCALAPPDATA%\TableMintTools\node-v22.20.0-win-x64`），未改系統設定 |
| Docker | CLI 在，daemon 未啟動，無法用 `docker compose` 驗證 |
| PostgreSQL | 本機服務 18 需要密碼。另以 `initdb` 建立臨時叢集：`%LOCALAPPDATA%\TableMintTools\pgdata`，port 5433，使用者 `tablemint`，trust 驗證 |

整合測試指令：

```powershell
$env:TABLEMINT_TEST_CONNECTION='Host=localhost;Port=5433;Database=tablemint_test;Username=tablemint'
dotnet test TableMint.slnx
```

### 基準測試結果（未修改程式前）

| 專案 | 結果 |
|---|---|
| `dotnet build TableMint.slnx` | 0 警告、0 錯誤 |
| TableMint.Application.Tests | 72/72 通過 |
| TableMint.WebApi.Tests | 50/50 通過（記憶體 repository） |
| TableMint.Infrastructure.Tests | 23/23 通過（臨時叢集）。空資料庫第一次執行時，兩個測試類別同時套 migration，偶發 `42P07 relation "workspaces" already exists`，第二次執行即通過 |
| 前端 `npm test`（`node --test`） | 20/20 通過 |
| 前端 `npm run build` | 成功，輸出到 `TableMint.WebApi/wwwroot` |

### 既有未提交修改

開工時工作目錄已有一批未提交的 Formula／InlineCell 相關修改（32 個檔案修改、8 個新檔）。本次工作直接在其上延伸，不還原、不覆蓋。

### 功能盤點（以程式碼為準）

| 功能 | 狀態 | 證據與缺口 |
|---|---|---|
| Table／Field／Record CRUD、軟刪除 | 已驗證 | `TableManagement`、`RecordManagement`；WebApi 與 Infrastructure 測試 |
| Text／Number／Date／SingleSelect 驗證 | 已驗證 | `DynamicValidator` 與測試 |
| Link | 已驗證 | `LinkTargetValidator`；FK `fields.LinkedTableId` |
| Lookup（讀取時計算） | 已驗證 | `LookupReader`；不寫入 data |
| 子表（明細嵌在母表） | 已實作 | `SubtablePanel.vue`、`subtables.js`；沿用子表 Record API |
| 工作區、角色、邀請 | 已驗證 | `WorkspaceResolutionMiddleware`、授權政策 `ReadData`/`EditRecords`/`ManageSchema` |
| Version 樂觀鎖 | 已驗證 | `PostgresRecordRepository.UpdateAsync` 以 Version 條件更新 |
| Formula 運算式（`+ - * /`、括號） | 已實作 | `FormulaExpression`（自寫遞迴下降解析器，沒有 eval）、`FormulaApplier`；寫入時計算。**沒有 IF、沒有比較運算** |
| 子表加總（SUM） | 部分完成 | `FormulaApplier.RefreshParentsAsync`。只有 SUM，沒有 COUNT；母表重算**不在同一交易**，子表寫成功、母表重算失敗時會不一致 |
| 公式設定修改 | 尚未實作 | `Expression` 建立後不可改，沒有修改公式後重算的流程 |
| 公式前端預覽 | 已實作 | `formula.js`（前端另寫一套運算），與後端不是共用邏輯 |
| InlineCell 格子編輯 | 部分完成 | 雙擊或按鉛筆圖示，Enter/點外面儲存、Esc 取消；409 時整頁重載並**丟掉輸入**。沒有選取格、方向鍵、Tab、儲存狀態、同筆依序儲存、Link 編輯、新增列、貼上、欄寬 |
| 批次建欄 | 部分完成 | `TableManagement.AddFieldsAsync` 逐欄呼叫 `AddFieldAsync`，**不是交易**；中途失敗會留下前面的欄位 |
| 顯示名稱（Link 顯示哪個欄位） | 部分完成 | 前端固定用目標表第一個文字欄，不可設定 |
| 篩選／排序 | 部分完成 | 單一欄位等值篩選、依建立／修改時間排序；沒有多條件、沒有依欄位排序 |
| 檢視保存 | 部分完成 | 只有「顯示欄位」存在瀏覽器 `localStorage`，不是共用檢視 |
| 報表、條件格式 | 尚未實作 | |
| 單筆表單排版 | 尚未實作 | |
| 簽核 | 尚未實作 | |
| 自動化 | 尚未實作 | |
| 批次寫入 API | 尚未實作 | README 明載「不提供批次寫入」 |
| Excel 匯入建新表 | 已驗證 | `TableImport`、`XlsxGridReader` 與測試 |

文件與程式不一致處：README 說「Link 與 Lookup 不在格子裡編輯」與現況一致；ARCHITECTURE 把 `FormulaApplier` 列為寫入步驟屬實，但沒有提到母表重算缺少交易。

## 1. 本週工作包

| 工作包 | 內容 | 狀態 |
|---|---|---|
| A | 試算表式編輯、批次輸入、貼上、批次交易 API | 已驗證（見第 3 節） |
| B | 批次建欄、關聯精靈、明細精靈、表單排版 | 已驗證（表單排版設計器**尚未實作**，見第 5 節） |
| C | 公式（IF）、共用計算、跨表 SUM／COUNT、交易化重算 | 已驗證（見第 6 節） |
| D | 共用檢視（多條件篩選、欄位排序）、報表、條件格式 | 未開始 |
| E | 單關卡簽核、同筆自動化 | 未開始 |
| 文件 | README、ARCHITECTURE、DEMO、TODO_NEXT、CODE_WALKTHROUGH | 已建立，隨每包修正 |

## 2. 工作包 A 計畫

後端：

1. `IUnitOfWork`：Application 定義、Infrastructure 以 EF Core 交易實作；單筆寫入與母表重算放進同一交易。
2. `POST /api/tables/{tableId}/records/batch`：建立與更新混合，上限 200 列；先全部驗證，再在單一交易寫入；`dryRun` 只回逐列錯誤。
3. 權限沿用 `EditRecords`，viewer 收到 403。

前端：

1. `grid.js`：選取移動、Excel TSV 解析、貼上對應、儲存佇列（純邏輯，可測）。
2. `DataGrid.vue`：選取格、編輯器、Tab／Enter／Esc、儲存狀態、409 重新套用、欄寬、固定表頭、新增列草稿、貼上預覽。
3. `RecordList.vue` 改用 `DataGrid.vue`；保留「開啟」按鈕進入整筆。

## 3. 工作包 A 結果

### 已完成

| 項目 | 實作位置 |
|---|---|
| 交易抽象 | `Application/Abstractions/IUnitOfWork.cs`、`Infrastructure/Persistence/EfUnitOfWork.cs`；`PostgresTableRepository.UpdateAsync` 在外層已有交易時沿用 |
| 單筆寫入與母表重算同一交易 | `RecordManagement.CreateAsync／UpdateAsync／DeleteAsync` 改走 `WriteNewAsync`／`WriteUpdateAsync` |
| 批次 API | `POST /api/tables/{tableId}/records/batch`（`RecordsController.Batch` → `RecordManagement.BatchAsync`）。上限 200 列；先逐列驗證、再單一交易寫入；`dryRun` 只驗證；422 `batch_validation_failed`、409 `batch_version_conflict` 帶 `rows[].index` |
| 格線 | `components/DataGrid.vue`、`components/GridEditor.vue`、純邏輯 `grid.js` |
| 貼上預覽 | `components/PastePreview.vue`：前端解析型別 → 後端 dryRun → 確認後批次寫入 |
| 列表 | `RecordList.vue` 改用 DataGrid；依建立時間遞增排序（存檔後列不跳動）；每頁 50 筆 |
| 本機啟動 | `scripts/run-local.ps1`（臨時 PostgreSQL + 關閉登入 + 範例資料） |
| 既有缺陷修正 | `Program.cs`：關閉登入時在全新資料庫啟動會因先插入 workspace、後套 migration 而失敗；改為先 migrate |
| 測試穩定 | `Infrastructure.Tests/AssemblyInfo.cs` 關閉測試平行，消除首次 migration 競態 |

### 已驗證

- 後端：Application 72、Infrastructure 27（新增 `BatchRecordTransactionTests` 4 個：成功提交、驗證失敗不寫入、**寫第二列時失敗第一列也回復**、過期版本 409）、WebApi 55（新增 5 個：dryRun 不寫入、逐列錯誤、批次大小、批次 409、viewer 403）。
- 前端：`npm test` 36（新增 `grid.test.js` 16 個：TSV 解析、型別轉換、貼上對應、伺服器錯誤合併、選取移動、同筆依序儲存、過期資料不覆蓋）；`npm run build` 成功。
- 瀏覽器實測：`tablemint-web/e2e/grid.e2e.mjs`（Edge 無頭模式）14 個步驟全部通過，見第 4 節。

### 規則與決策

- Enter 存檔後往下一列；Tab／Shift+Tab 等存檔成功才左右移動；失敗時留在原格。
- 直接打字（文字、數字）會開始編輯並帶入第一個字；Delete 清空非必填格。
- 單擊只選取。整筆檢視改由列首「⤢」進入；Link 格子內的「↗」才開啟連結資料。
- 409：該格保留輸入並標紅，上方出現「載入最新版本並重新套用我的輸入」或「放棄我的輸入」。重新套用只送出這一格，不覆蓋別人改的其他欄位。
- 貼上：既有列的空白格代表清空；新列的空白格代表不填。Link、Lookup、Formula 第一版不能貼上，預覽會標示原因。
- 欄寬存在瀏覽器 `localStorage`（`tablemint.column-widths.{tableId}`），屬個人偏好，不進資料庫。

### 尚未驗證或已知問題

- 角色為 viewer 的**介面**未實測（本機展示模式關閉登入，所有人都是 admin）。後端 403 已由測試證明；前端在 viewer 時不顯示草稿列、不進入編輯。
- 子表（`SubtablePanel.vue`）仍使用舊的 `InlineCell`，沒有改成新格線。
- 貼上不支援 Link（需要以名稱比對目標資料，留到下一階段）。
- 分頁時，草稿列新增的資料若不在目前頁，只提示「新資料在最後一頁」。

## 4. 手動驗收（可重現）

1. `powershell -ExecutionPolicy Bypass -File scripts/run-local.ps1`，開 <http://localhost:5080>。
2. 進「客戶名單」：單擊「姓名」第一格 → 不會跳出視窗，格子出現綠框。
3. 按 Enter，改名，按 Tab → 格子短暫出現「儲存中…」再顯示 ✓，選取移到「電話」。重新整理後值仍在。
4. 雙擊同格，輸入後按 Esc → 值不變。清空必填欄按 Enter → 編輯器下方顯示紅字，輸入保留。
5. 另開分頁改同一筆的「常用縣市」，回原分頁改「姓名」→ 出現衝突列；按「載入最新版本並重新套用我的輸入」→ 兩個修改都保留。
6. 底部「＋ 在這裡輸入新資料」只填姓名按「建立這一列」→ 提示缺「電話」；補上後建立成功。
7. 從 Excel 複製兩列兩欄（姓名、電話），點草稿列第一格按 Ctrl+V → 預覽顯示「新增 2 筆」→ 確認貼上。
8. 在「性別」欄貼上不存在的選項 → 預覽標紅且「確認貼上」不能按。
9. 拖曳欄位標題右緣調整欄寬，重新整理後寬度保留。
10. 「訂單主檔」的「客戶」格按 Enter → 出現搜尋選單，方向鍵選取後 Enter 儲存；「客戶姓名」（帶入）立即更新。
11. 「訂單明細」的「小計」（公式）雙擊 → 提示由系統計算，不能修改。

自動化版本：

```powershell
cd tablemint-web
$env:PLAYWRIGHT_CORE="$env:LOCALAPPDATA\TableMintTools\e2e\node_modules\playwright-core"
node e2e/grid.e2e.mjs http://localhost:5080
```

## 5. 工作包 B 結果

### 已完成

- **批次建欄是交易**：`TableManagement.AddFieldsAsync` 包進 `IUnitOfWork`，逐欄沿用單欄驗證；任何一欄失敗，前面已建的欄位一起回復。上限 50 欄（`too_many_fields`）。
- **顯示欄位可設定**：`tables.DisplayFieldId`（migration `20261030120000_AddTableDisplayField`，可為 null；回復＝`dotnet ef database update 20261015073000_AddFormulaFields` 或直接 drop 欄位，不影響 records）。`PATCH /api/tables/{id}` 接受 `displayFieldId`；刪除該欄位時自動清回 null。前端 `displayFieldOf` 先用設定值，否則第一個文字欄。
- **新增欄位對話框**（`AddFieldDialog.vue`）四個分頁：
  - 一般欄位（`BatchFieldForm.vue` + `FieldDraftRows.vue`）：多列、貼上多行或 Excel 標題列、上移／下移／移除、同名與單選缺選項即時提示、識別碼自動產生（`fieldBatch.js`）。表內已有資料時不提供必填（避免缺預設值整批失敗）。
  - 連結其他資料表（`RelationWizard.vue`）：選表 → 選顯示名稱 → 勾選帶入欄位 → 用真實資料預覽 → 一次送出 Link＋Lookup（`/fields/batch`，Lookup 以 `lookupSourceFieldKey` 指向同批的 Link）。畫面說明帶入是「即時顯示，不是複製」。
  - 明細表（`DetailWizard.vue`）：建立新表，第一欄是必填 Link 指回母表；之後在母表詳細資料下方直接增刪改明細（沿用 `SubtablePanel`，Link 欄自動隱藏）。
  - 進階：原本的單欄表單（公式、帶入）。
- **表頭「⋯」欄位設定**（`FieldSettingsDialog.vue`）：改名稱、左右移、設為代表一筆資料的欄位、修改公式、刪除。取代 A 階段暫時對應的改名對話框。
- `scripts/run-local.ps1` 加 UTF-8 BOM，Windows PowerShell 5.1 才能解析中文註解。

### 已驗證

- Infrastructure（真 PostgreSQL）新增 3 項：Link＋Lookup 同批建立；第三欄失敗時前兩欄與 Version 都回復；顯示欄位寫入後重讀仍在、指定別表欄位被拒。
- 前端 `fieldBatch.test.js` 6 項。
- 瀏覽器 `e2e/fields.e2e.mjs` 8/8：後端批次失敗不留欄位、貼上建欄與排序、關聯精靈預覽與建立、Link 選單顯示指定名稱且帶入欄即時出現、表頭改名與移動、明細表精靈與母表內明細區、重新整理後仍在。

### 尚未實作或已知問題

- **單筆表單拖拉排版設計器尚未實作**（需新的版面設定儲存，排在 D/E 之後，見 TODO_NEXT.md）。
- 關聯精靈的「顯示名稱」是改目標表的設定，與建立欄位是兩個請求；建立欄位失敗時顯示名稱的變更會保留（無害，畫面會說明）。
- 精靈不支援連到自己這張表（自我關聯）。

## 6. 工作包 C 結果

### 計算策略（決策）

- **公式在寫入時計算並存進 data**（沿用既有設計）。理由：列表、排序、篩選、報表可以直接讀 jsonb，不必每次讀取都重算；代價是公式或來源改變時要主動重算。Lookup 維持讀取時計算（顯示用，不存）。
- 計算順序：使用者輸入 → 驗證 → 子表統計（SUM／COUNT）→ 帶入數字 → 公式依相依順序（拓撲排序，循環即拒絕）→ 寫入 → 重算引用它的母表（深度上限 8）。全部在同一個交易。

### 已完成

- `FormulaExpression` 新增比較（`= <> != < <= > >=`，成立為 1）、`IF(條件, 是, 否)`（只算選到的分支）、`ROUND(值, 位數)`（四捨五入、遠離零、最多 10 位）、巢狀深度上限 50、溢位回報 `formula_overflow`。仍是自寫語法樹，沒有 eval。
- **COUNT**：統計明細表時，「來源欄位＝連結欄位本身」代表數筆數，不需要新資料欄位。新增、修改連結、刪除明細都會重算。
- **修改公式並重算**：`PUT /api/tables/{id}/fields/{fieldId}/formula`（ManageSchema）。驗證與建立時相同（語法、引用、自我與循環引用），在同一個交易更新定義並逐頁重算所有資料、連帶更新母表；任何一筆失敗（例如除以零）就全部回復，舊公式與舊值保留（`formula_recompute_failed`）。
- **共用計算邏輯**：前端不再自行計算公式。
  - `POST /api/tables/{id}/records/preview`（EditRecords）：表單輸入時用 `FormulaApplier.ApplyAsync` 試算，不寫入。
  - `POST /api/tables/{id}/formulas/preview`（ManageSchema）：設計公式時檢查語法，用前幾筆資料試算。
- **公式編輯器**（`FormulaEditor.vue`、`formulaText.js`）：畫面顯示 `[數量] * [單價]`，點欄位與符號按鈕插入；儲存時才換成內部識別碼。錯誤訊息翻成中文。
- 原 `formula.js`（前端自寫的計算）已不再被引用；檔案屬於開工前的未提交修改，**保留未刪**，待你確認後可刪。

### 已驗證

- Application：`FormulaExpressionTests` 擴充為 21 項（比較、IF、ROUND、IF 避開除以零、空白條件、溢位、拒絕不支援的函式與過深巢狀）。
- Infrastructure（真 PostgreSQL）新增 4 項：修改公式重算兩筆；除以零時公式與值都不變；改成循環引用被拒；COUNT＋SUM 在新增、改連結、刪除後都正確。
- WebApi 新增 2 項：預覽用伺服器計算且不寫入、語法錯誤回報；viewer 不能改公式（403）。
- 前端 `formulaText.test.js` 5 項。
- 瀏覽器 `e2e/formula.e2e.mjs` 6/6：點選組公式並即時試算、錯誤提示、建立後值正確、表單修改數量時伺服器預覽（不存檔）、表頭修改公式重算 2 筆、會除以零的修改被整批拒絕。

### 已知限制

- 統計明細表（rollup）建立後不能改設定，只能刪除重建。
- 引用的欄位被停用時，公式會把它當空白；刪除被引用欄位會被擋（`formula_source_in_use`）。
- 重算是同步的；資料量很大（上萬筆）時請求會久，尚未做背景工作。

## 7. 目前測試總覽（2026-10-30）

| 項目 | 結果 |
|---|---|
| `dotnet build TableMint.slnx` | 0 警告、0 錯誤 |
| Application.Tests | 89/89 |
| Infrastructure.Tests（臨時叢集） | 34/34 |
| WebApi.Tests | 57/57 |
| 前端 `npm test` | 47/47 |
| 前端 `npm run build` | 成功 |
| 瀏覽器 E2E（本機 Edge） | grid 14/14、fields 8/8、formula 6/6 |

E2E 會在本機展示資料庫建立名為「B驗收…／C驗收…／廠商…」的測試表；那是臨時叢集裡的資料，不影響其他環境。

## 最後完成項目與下一步

- 最後完成：工作包 B（缺表單排版設計器）、工作包 C，與上述驗證；交付文件已完成：README（重寫）、ARCHITECTURE（重寫並併入原 GLOSSARY，GLOSSARY.md 已刪除）、DEMO、TODO_NEXT（含 AI 提案與給教授的問題）、CODE_WALKTHROUGH（22 題問答）。
- 下一步：工作包 D——新增 `views` 資料表（migration），在 `PostgresRecordRepository.QueryAsync` 加入多條件 AND 篩選與依欄位型態排序，再做報表彙總 API；設計要點見 TODO_NEXT.md 第 2 節。之後 E（簽核、自動化，見 TODO_NEXT.md 第 3 節）。

## D1 表單排版（2026-10-31）

- 已完成：固定兩欄格線拖拉／按鈕排序、單欄／雙欄寬度、區塊標題、沿用 RecordForm 的即時預覽與正式表單顯示。管理者在「表單排版」分頁保存；讀取者皆使用保存版面。
- 保存：PUT /api/tables/{id}/form-layout，{items:[{fieldId,width},{title,width:2}],expectedVersion}，回完整 TableView。新增 nullable FormLayout jsonb migration 20261031090000_AddFormLayout；只增加 Table Version，不改 SchemaVersion、FieldKey、欄位 Position、Record 或列表設定。
- 驗證：欄位須同表且啟用、不得重複；寬度 1/2，標題非空且最多 200 字／50 段。400 無效設定、403 editor/viewer、404 異工作區、409 版本過期。失敗保留草稿，409 可明確放棄草稿載入最新設定。
- 本次測試：Application 89/89、Infrastructure 36/36、WebApi 58/58、前端 49/49；前後端編譯通過。真 PostgreSQL 驗證保存、版本鎖、資料不變、模型與 snapshot 一致。
- 瀏覽器：e2e/layout.e2e.mjs，Edge 實際拖拉、預覽、保存、重整、衝突、正式單筆顯示均通過（4 組）。初次 Edge 在沙箱內無法啟動，授權外執行；腳本拖拉起點及開啟按鈕定位修正後全過。
- 限制：新增欄位自動附加；停用／刪除欄位不顯示。衝突不自動合併兩份排版。viewer 真實登入 UI、Docker Compose 尚未驗證。
- 下一步：D2 共用檢視，後端多條件 AND、型別比較／排序、保存顯示欄位與順序，再進行 D3。

## D2 共用檢視（2026-10-31）

- 已完成：AND 多條件（最多 20）、型別適用比較、最多 10 個欄位排序、名稱／條件／排序／顯示欄位與順序保存、修改／另存／刪除。admin/editor 管理、viewer 使用，工作區共用。
- 後端：POST records/query 驗證 FieldId 與型別，PostgresRecordRepository 使用參數化 SQL，在分頁前篩選排序；空值最後，Id 穩定排序。views 資料表透過 20261031100000_AddSavedViews migration 新增；修改與刪除有版本鎖。
- 已驗證：Infrastructure 38/38（新增跨頁數字排序、AND、特殊字元、空值、隔離、非法條件、檢視往返與版本衝突）；Application 89/89；WebApi 58/58（含檢視寫入 viewer 403、查詢與檢視異工作區 404）；前端 50/50、Vite build；瀏覽器 views.e2e.mjs 3 組通過。
- A–C 本次瀏覽器回歸：grid 14/14、fields 8/8、formula 6/6 通過。
- 限制：Lookup 可顯示但不能篩選排序；Link 條件第一版輸入資料 Id；選擇檢視不記住個人最後選擇，重新整理後可再選共用檢視。ne 不包含 null；空值需明確用 empty。失效欄位條件回 400，需修正檢視。
- 下一步：D3 報表聚合全部符合條件資料、分類長條圖與條件格式。

## D3 報表與條件格式（2026-10-31）

- 已完成：筆數、數字／公式加總、文字／日期／單選／Link 分組、長條圖；沿用目前檢視及搜尋條件，聚合全部符合資料。條件格式支援數字低於／高於門檻，在共用檢視 Definition JSONB 保存，不需新 migration。
- 已驗證：Application 89、Infrastructure 39、WebApi 58、前端 51 全通過，前後端建置成功；views.e2e.mjs 擴充為 5 組通過，確認 56 筆加總 2100、56 組圖表、醒目格式、0 筆狀態。
- 報表使用單一 SQL statement 取得所有分組，總計由完整分組算出，避免總計／分組不同快照。超過 200 組回 400，無部分結果。載入／無資料／錯誤均有 UI。
- 限制：Link 分組顯示 Id，未保存報表的分組／加總選擇；負數長條以絕對值長度、紅色及數值標示，並明示圖例。viewer 真實登入 UI、Docker 仍未驗證。
- 下一步：E1 單關卡簽核，交易內保護狀態與子表寫入。

## E1 單關卡簽核（2026-11-01）

- 已完成：草稿→待審→核准／退回，退回可修改再送；editor/admin 可提交、admin 可審核，可自審。每次轉換記錄 actor、UTC 時間與意見，退回必填意見。
- 保存：records.Approval nullable jsonb（migration 20261031110000_AddApproval），不在 Data 裡；轉換增加 Record Version。一般欄位 API 不能寫簽核狀態。
- 鎖定：待審／核准不能改或刪，子表新增、更新、刪除、搬移都檢查新舊 Link 及祖先。PostgresRecordRepository 的寫入入口與簽核共用工作區 advisory transaction lock；同時審核只成功一次。會影響資料的 schema 變更也檢查受影響 records。
- 已驗證：Application 89、Infrastructure 41、WebApi 58 通過；前端建置通過；approval.e2e.mjs 實際提交、鎖定、退回、再送、核准與刷新後 4 筆歷史通過。新增 API 角色測試再驗證中。
- 限制／決策：第一版所有資料皆可送審，未做逐表啟用或指定個別審核人；管理者為審核角色，允許自審。核准後不可重新開啟；Link 都按母資料參照保守鎖定（不是只有 UI 明細）；祖先最多 16 層。工作區內寫入序列化，效能尚未負載驗證。
- 下一步：E2 有限同筆自動化，再修子表舊編輯器衝突。

## E2 有限自動化（2026-11-01）

- 已完成：資料新增／一般欄位值改變觸發，eq/gt/lt/empty AND 條件，同筆一般欄位常數更新，可啟用／停用、修改，管理者管理規則，讀者可查紀錄。每表最多 50 規則、每規則 10 條件與 10 動作。
- 寫入順序：既有驗證→AutomationEngine（原始使用者輸入決定條件／觸發，每規則最多一次）→公式→既有 repository／簽核鎖→母表重算。規則不遞迴觸發，不能寫 Formula／Lookup／簽核狀態。
- 保存：migration 20261101090000_AddAutomations 新增 automation_rules、automation_logs；規則有版本鎖。規則失敗略過該規則且保留錯誤；紀錄與資料同交易，整體寫入回復時紀錄也回復，不留下假成功。
- 已驗證：Infrastructure 43/43（含觸發、條件、停用、防循環、公式、錯誤記錄、跨工作區、批次紀錄回復、簽核不可繞過），WebApi 58/58；前端建置；automation.e2e.mjs 實際 UI 建規則、表單觸發、成功紀錄、停用與刷新通過。
- 限制：動作為固定值／清空，不支援算式、外部系統、跨表或排程；執行依 Rule Id，條件只看原始使用者輸入，不看前一條規則產生的值。規則錯誤紀錄只隨成功提交的資料保存；整體交易失敗由 API 回報，不另開交易寫紀錄。UI 最近 100 筆，未做紀錄保留期限管理。
- 下一步：修正子表舊編輯器輸入遺失，完整回歸與文件一致性整理。

## 2026-11-01 整合修正與環境驗證

- 子表 InlineCell 遇到型別錯誤、伺服器錯誤與版本衝突保留 raw 輸入；明確重套用／修改／放棄。明細表單也保留草稿並只 PATCH 修改欄位。subtable-conflict.e2e.mjs 2 組真實版本衝突通過，另一人更新的數量保留。
- viewer.e2e.mjs 使用真實工作區 viewer 會員及 Development 的既有測試認證，UI 無新增／刪除／排版／送審／規則保存控制，API 寫入 403。只替換外部 Authgear 初始化，沒有驗證外部登入。
- Docker：既有 tablemint 專案在 8080，未動它；另以 tablemint-verify-20261101、專用 volume、127.0.0.1:18080 驗證 Dockerfile、Compose、PostgreSQL 17 健康、全新 migration、4 張範例表及 API。重建沿用該驗收 volume，無資料庫重置。
- 環境問題已排除：沙箱 Vite 無法讓外部瀏覽器連線，改以授權本機程序啟動；舊驗收 API 鎖住 DLL 導致一次 build 失敗，停止該本次程序後重跑成功。不是功能測試通過的替代說法。
- 最終回歸完成：後端全套 89+43+58 通過、前端 51 通過；新增自我 Link 簽核後針對 ApprovalTests 3/3 通過，最終 Compose 映像八套瀏覽器回歸全部通過，詳見本文件首節。


## 原 TODO_NEXT.md

# 下一步與已知限制

最後更新：2026-11-03。實際測試見 [PROGRESS.md](../../PROGRESS.md)，實作見 [ARCHITECTURE.md](../ARCHITECTURE.md)，展示見 [DEMO.md](../DEMO.md)，最後一天導讀見 [CODE_WALKTHROUGH.md](../CODE_WALKTHROUGH.md)。

長期規範已建立：[AGENTS.md](../../AGENTS.md)、[UX_GUIDELINES.md](../UX_GUIDELINES.md)、[PRODUCT_REQUIREMENTS.md](../PRODUCT_REQUIREMENTS.md)。新對話先讀三份規範、PROGRESS 與本文件，核對 main 工作樹。原七批工具列／檢視設定、單筆詳情、四模式導覽、欄位建模入口、分析、流程及全站建立入口已完成，後續依廠商驗收與下列缺口安排新切片；保留原能力，每批更新文件。

## 1. 本次完成與驗證範圍

UI/UX 盤點與整體方向見 [UI_UX_DESIGN_PROPOSAL.md](UI_UX_DESIGN_PROPOSAL.md)。原七批已全部實作並完成相關瀏覽器驗收（7/7）；目前未 Commit／Push。接下來優先安排廠商代表情境驗收，以及簽核與明細並行、外部登入、備份還原和效能量測等 P0 補驗。新功能須另定義可驗收切片。

後續沿用「常用操作直接可見，說明按需展開」；必要錯誤、權限、未保存及破壞性操作影響不可隱藏。第三批模式／草稿不跨刷新恢復，報表選擇僅保留在目前工作區記憶體。

第七批已知限制：範本入口整合現有訂單範例與常用欄位，不是完整應用範本中心；Excel 仍是單一 xlsx 匯入，未新增多檔／CSV／AI。未保存草稿不跨刷新恢復，範例建立沿既有規則。

第六批已知限制：規則衝突以名稱、啟用、觸發、條件、動作區段合併；同區段採本地草稿，沒有逐條差異比較。草稿不跨刷新保存，未新增視覺流程圖或多關卡。

第四批已知限制：來源表顯示名稱與本表新增欄位仍分開交易，來源成功後其他寫入失敗不會回滾來源；面板已明示部分成功。草稿不跨刷新保存，沒有新增視覺關聯圖或重寫表單設計器。

第二批已知限制：草稿只在記憶體；主筆及明細為分開交易，失敗明細保留並明確重試。網路回應遺失時尚無冪等鍵，可能無法判定請求是否已提交，需先確認資料再重試；後續若需 exactly-once 應另列後端切片。外部 Authgear 及其餘 P0 補驗不包含在本批。

A–C 沿用並回歸；D1 表單排版、D2 共用檢視、D3 基本報表／條件格式、E1 單關卡簽核、E2 有限同筆自動化均已實作並逐包驗證。子表格與明細表單的衝突輸入遺失已修正，保留既有互動。

Docker Compose 已在獨立專案與 volume 驗證建置、健康、migration、API。viewer 已用真實工作區會員權限及本機測試登入驗證介面與 403；外部 Authgear 登入流程未驗證。A–E 已提交並上傳 main（29ccc33）；規範文件納入本次授權的 main 同步批次，推送結果以遠端核對為準，沒有部署或資料庫重置。

## 2. 明確保留的限制與後續工作

- **E 產品化驗收補強**：本次後端 191 項、前端 51 項與 E 三套瀏覽器流程通過，核心第一版可用；第六批已補同一規則多人修改、啟停及簽核／規則 UI 的真實 409 復原測試；仍須補「簽核與明細寫入同時發生」專項測試。現有測試涵蓋兩人同時審核，不能視為涵蓋所有競態。三份長期規範已建立，後續依產品驗收風險安排補強。
- **查詢／報表**：Lookup 不支援篩選與排序；Link 條件及群組以 Id 顯示。報表分組／加總選擇未保存，共用檢視本身已保存條件、排序、欄位順序及格式。分組上限 200，超過回錯誤；個人預設檢視未做。
- **效能**：尚未測十萬筆資料、並行吞吐或大型同步公式重算。資料寫入使用工作區交易鎖確保簽核／明細一致性；後續先量測，再評估更細粒度鎖與 JSONB 運算式索引。
- **簽核**：第一版所有資料均可送，admin 審核且允許自審；未做逐表啟用、指定審核人、多關卡、代理人及核准後重開。所有 Link 祖先保守受鎖，最多 16 層；會影響鎖定資料的 schema 變更也拒絕。這些是已定義規則，不是未驗證的按鈕。
- **自動化**：固定值／清空同筆一般欄位，無跨表、排程、信件或 Webhook。每表 50 規則，每規則最多 10 條件／動作；執行依 Id，未做使用者排序。紀錄和資料同交易，整體交易失敗不留假成功；若要記錄整體回復事件，需獨立稽核設計。UI 最近 100 筆，未做保留期限管理。
- **批次預覽**：dryRun 驗證既有資料規則與公式，不執行自動化、不保證稍後簽核狀態未改；正式送出仍完整檢查，可能因鎖定失敗並全部回復。
- **A–C 延伸**：貼上尚不支援 Link 名稱比對；rollup 設定仍需刪除重建；大量重算仍同步。子表保留舊 InlineCell，但衝突保存已修正；沒有為外觀統一重寫新格線。
- **環境**：外部 Authgear 登入／token 更新尚未驗證；Compose 正式登入模式需有效 Authgear 設定。本機免登入只用於展示。
- **清理**：既有的 formula.js 與其測試仍保留（正式介面已改伺服器計算）；沒有自行刪除交接檔案。

已修正文件誤記：刪除被 Link 引用的資料已有 RecordManagement.EnsureNotReferencedAsync 阻擋，並非待做功能；JSONB 本身仍無資料庫 FK。

## 3. 最後一天與教授決策

預留一天照 CODE_WALKTHROUGH 閱讀，上午追讀寫、欄位與關聯，下午追 D1–E2、交易、錯誤，再回答 34 題問答。當天不加入新工作包。

請教授確認：是否接受管理者自審、是否需要核准重開與指定人；Link 全部視為母參照的保守鎖定是否符合預期；下一版是否優先做效能、報表保存或 AI。下節 AI 提案保留為研究，不列已完成。

## 4. AI 功能提案（尚未實作）

> 本節所有輸出範例都是**手寫的模擬輸出**，系統目前**沒有接上任何 AI 模型**。

### 4.1 功能：用一句話建立資料表結構

使用者輸入：「我要記錄社團器材借用，要有器材名稱、借用人、借出日期、歸還日期、狀態（借出中／已歸還）」。

模型的結構化輸出（模擬）：

```json
{
  "tableName": "器材借用",
  "fields": [
    { "label": "器材名稱", "type": "text", "required": true },
    { "label": "借用人", "type": "text", "required": true },
    { "label": "借出日期", "type": "date", "required": true },
    { "label": "歸還日期", "type": "date", "required": false },
    { "label": "狀態", "type": "singleSelect", "options": ["借出中", "已歸還"] }
  ]
}
```

### 4.2 驗證模型輸出

1. 以 JSON Schema 檢查形狀；不是合法 JSON 或缺欄位 → 視為失敗，不重試超過 1 次。
2. `type` 只能是系統支援的型態；不認得的型態改成文字並標示「建議人工確認」。
3. 模型提到**不存在的欄位或資料表**（例如公式引用 `[折扣]` 或連結到不存在的表）→ 標紅並移除，不自動建立。
4. 名稱長度、重名、單選至少一個選項：直接套用現有的 `batchProblems`（前端）與 `AddFieldsAsync` 驗證（後端），不另寫一套。

### 4.3 使用者確認、權限與交易

模型的輸出只是**草稿**：顯示在現有的「一次新增多個欄位」畫面，使用者可以修改、刪除、調整順序，按下建立才送出。送出走既有的 `POST /api/tables` 或 `/fields/batch`：同樣的權限檢查（ManageSchema）、同一個交易、同樣的驗證。AI 不得有自己的寫入路徑。

### 4.4 隱私與失敗處理

- 只送使用者輸入的那句話與現有欄位名稱，不送資料內容。
- 工作區可關閉 AI；沒有設定 provider 時功能隱藏，其他功能不受影響。
- 逾時（例如 10 秒）、額度用完、輸出無法解析 → 顯示「AI 暫時無法使用，可以手動建立」，不留半成品。

### 4.5 評估方式

- 準備 30–50 句中文需求描述（不同領域），人工標註「正確的欄位與型態」。
- 指標：欄位召回率與精確率、型態正確率、使用者在送出前修改的次數、無法解析的比例。
- 與「不用 AI、直接用批次建欄」比較完成時間。

### 4.6 數值預測（研究方向）

例：依歷史借用紀錄預測下週各器材的借出次數，或依訂單明細預測下月銷量。

- 資料：以「日期欄＋數字欄（或筆數）」彙總成時間序列；使用者選欄位，不寫死業務。
- 切分：依時間切（前 80% 訓練、後 20% 測試），不可隨機打亂。
- 基準線：上期值、移動平均；模型要贏過基準線才有意義。
- 指標：MAE、MAPE；資料少於約 30 期時只顯示基準線並說明資料不足。
- 結果只當參考顯示，不寫回資料表。

## 5. 想請教授確認的問題

1. 本專案定位為「通用資料平台」而非單一業務系統，評分時是否以此為主軸？範例資料用訂單是否合適？
2. 公式採「寫入時計算並存入 jsonb」、帶入採「讀取時計算」，這個取捨是否符合課程期待？是否需要比較兩種做法的效能？
3. 連結以 jsonb 存 Id，目前由後端阻擋刪除被引用資料；是否需要進一步比較資料庫外鍵設計？
4. 共用檢視、報表、簽核與有限自動化已完成，下一階段優先做效能、保存報表設定，還是 AI？
5. 簽核需要多關卡或代理人嗎？還是單關卡即可？
6. 自動化是否需要跨表動作（例如明細新增時更新庫存表），還是同筆即可？
7. AI 功能是否為必要項目？若要做，可以使用外部雲端模型嗎（資料隱私考量）？
8. 是否需要正式的效能或負載測試（例如十萬筆資料下的篩選與重算時間）？
9. 是否要求部署到雲端，或本機展示即可？
