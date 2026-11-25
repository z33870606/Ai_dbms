# TableMint 開發規則

適用於整個專案。產品方向見 [PRODUCT_REQUIREMENTS.md](docs/PRODUCT_REQUIREMENTS.md)，現況與下一步見 [ROADMAP.md](ROADMAP.md)。

## 每次接手

- 先讀本文件、ROADMAP、產品方向；按任務讀 [README.md](README.md)、[ARCHITECTURE.md](docs/ARCHITECTURE.md) 與實際程式。
- 檢查 git status 與相關 diff。文件是線索，以目前程式為準。
- 保留未提交變更，不擅自還原、刪檔或重置資料庫。

## 開發方式

- 一個人開發，直接在 `main` 上改。不開分支、不開 worktree、不開 PR，除非使用者要求。
- 改完先建置，並在 5090（`compose.verify.yaml`）實際操作確認，確認過就 commit，不必逐次詢問。commit 說明寫做了什麼、怎麼驗證、哪些沒驗證。
- Push 等使用者說。不強制推送、不改寫歷史、不部署。
- 一個對話做一件事，做完就結束；不自動開其他對話或背景工作。

## 底線

- 先想清楚給誰用、解決什麼事，再動手；整體 UI 與重大產品規則先討論選定，遇到要決定產品規則時停下來問。不以堆功能為目標。
- 沿用分層：Vue 操作、API 授權、Application 規則、Infrastructure 保存。後端驗證工作區、角色、欄位型別與版本，前端隱藏控制項不能代替授權。
- 所有寫入（一般、批次、子表格、規則、AI）走既有的驗證與交易，不開繞過規則的捷徑。
- 篩選、排序、分頁與統計由後端處理，不用目前頁面資料冒充全部結果。
- 資料結構變更用 EF Core migration，保留既有資料。
- 做不到實際確認就說明原因，不宣稱完成。不做假成功提示或只有按鈕的空殼。
- 不提交帳密、真實客戶資料、截圖與建置產物。

## 文件

- README：介紹、安裝與啟動。docs/ARCHITECTURE：架構、資料庫、API 與程式路徑。docs/PRODUCT_REQUIREMENTS：產品方向與原則。ROADMAP：現況與下一步。AGENTS：本文件。只有這五份，不另建 md；每次的結果寫在 commit 說明。
- 文件跟著實際變動更新；私人筆記與草圖放 `local-notes/`（不納入 Git）。
