# Clio 協作指引

Clio 是離線分析多台 IIS 主機 W3C Log 的 Windows 桌面工具。產品流程、需求與效能目標見 [README](README.md)。

## 分工

- 專案負責人指定任務，Codex 規劃並獨立驗收，Claude 實作、測試及修正。
- 合併 PR 依專案負責人指示。

## 技術與資料規則

- C#、.NET 10 LTS、WPF 與 MVVM，自包含式部署。解析器不得相依 WPF 或 DuckDB，需可單獨測試。
- 串流讀取 UTF-8 並支援取消，分批寫入 DuckDB，由 SQL 做統計。介面只載入圖表摘要與當頁明細，不得將整份 Log 留在記憶體。
- 每次遇到 `#Fields:` 都重新對應欄位。保留原始值與來源位置（檔案、行號），區分缺值與數值 0。
- 時間以 UTC 保存，顯示時才轉換。`time-taken` 可能含網路傳輸時間。
- 保留 `c-ip`，僅依可信代理設定判讀轉送來源。標示未知與推估值。
- 只用合成資料測試。正式環境的 Cookie、Token 或完整請求不得寫入診斷訊息及交付報告。

## 開始任務前

閱讀 README 的技術決策與指定任務書（`docs/tasks/`），核對現有程式碼。交付範圍以當次任務書為準。

## 交付（Claude）

列出變更摘要、重現步驟、實際執行的建置與測試指令、通過／失敗／略過數，以及未驗證項目和原因。README 的效能數字是待測目標，量測時註明環境與樣本。

## 驗收（Codex）

- 檢查實際變更，獨立建置、重跑測試並補驗邊界情境。依 [README 的分工與交付流程](README.md#分工與交付流程)回報結果，將更新的規劃、任務書與驗收文件同步到 GitHub。
- 在 PR 留下驗收結果及規劃下一步之前，先讀 [docs/guides/acceptance-handoff.md](docs/guides/acceptance-handoff.md)，並依其格式與順序執行。

## GitHub Actions

每次觸發或重跑前，先讀 [docs/guides/github-actions.md](docs/guides/github-actions.md) 並逐項核對費用、次數、時限、分支與資料限制。全部符合即可直接執行。無法確認費用時優先使用本機，超出任一條件須先取得專案負責人授權。
