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
- 對話依產品主題分三區：TableMint Core（共用平台、品質、UI/UX、架構）、E化競賽（進銷存）、AI for Pets（收容所）。每個對話都可以研究、設計、實作與驗收，全部在本資料夾的 `main` 上；不自動開其他對話或背景工作。
- 同一時間只讓一個對話改檔案。動手前看 `git status`：有不是自己留下的未提交變更，就停下來問使用者；commit 只加自己改的檔案，不用 `git add -A`。
- 已確認的產品決策寫進 PRODUCT_REQUIREMENTS（共用平台規則與各案例分段），開始新主題前先讀；和既有決策衝突時先提出，不自行覆蓋。

## 開發原則

- **探索**：使用者提出想法、疑問或不滿意時，先理解問題、實際調查程式與畫面，研究成熟產品與替代做法；預設不直接修改產品。
- **設計**：重要的產品決策與操作流程先討論，說明原因、取捨與驗收方式；技術細節自己決定，不必逐項詢問。
- **實作**：方向確認後，自主完成程式修改、測試、修正、文件更新與 commit。
- 不以功能數量當進度，不把每個發現的問題直接變成開發任務。
- 不盲目迎合使用者的想法，有更好的方案就提出並說明理由。
- 以完整使用情境與實際產品價值衡量成果。

## 底線

- 先想清楚給誰用、解決什麼事，再動手；遇到要決定產品規則時停下來問。
- 沿用分層：Vue 操作、API 授權、Application 規則、Infrastructure 保存。後端驗證工作區、角色、欄位型別與版本，前端隱藏控制項不能代替授權。
- 所有寫入（一般、批次、子表格、規則、AI）走既有的驗證與交易，不開繞過規則的捷徑。
- 篩選、排序、分頁與統計由後端處理，不用目前頁面資料冒充全部結果。
- 資料結構變更用 EF Core migration，保留既有資料。
- 做不到實際確認就說明原因，不宣稱完成。不做假成功提示或只有按鈕的空殼。
- 不提交帳密、真實客戶資料、截圖與建置產物。

## 文件

- README：介紹、安裝與啟動。docs/ARCHITECTURE：架構、資料庫、API 與程式路徑。docs/PRODUCT_REQUIREMENTS：產品方向與原則。ROADMAP：現況與下一步。AGENTS：本文件。產品與開發文件只有這五份，不另建 md；每次的結果寫在 commit 說明。
- 文件跟著實際變動更新；私人筆記與草圖放 `local-notes/`（不納入 Git）。競賽的官方簡章、規則與研究資料放 `local-notes/competitions/ecomp2027/`、`local-notes/competitions/aiforpets/`。
- 實際需要時可以建立 Claude Code 的 Skills 或其他必要設定，不受上面五份的限制。
- 產品方向（PRODUCT_REQUIREMENTS）是研究基礎；還沒實際驗證過的設計可以重新討論。ROADMAP 目前暫停自動執行，不依它自行開工。
