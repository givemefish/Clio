# Clio 協作指引

Clio 是離線分析多台 IIS 主機 W3C Log 的 Windows 桌面工具，需求與里程碑見 [README](README.md)。Codex 規劃並獨立驗收，Claude 實作、測試及修正，專案負責人指定任務並決定合併。

## 專案與技術棧

- 開始前閱讀指定任務書（`docs/tasks/`）與 [002 架構](docs/design/002-architecture.md)，只交付任務書列出的範圍。
- 使用 C#、.NET 10 LTS、WPF 與 MVVM。
- 不得讓 `Clio.W3c` 相依 WPF 或 DuckDB，DuckDB 只在 `Clio.Storage` 使用。
- 以串流解析、分批寫入、分頁查詢處理 Log，支援取消，不得整檔載入記憶體。
- 每次遇到 `#Fields:` 都重新對應欄位，並保留來源檔案與行號。
- 將缺值存為 `NULL`，不得以 0 代替。
- 以 UTC 儲存與排序，只在顯示時轉換時區。
- 保留原始 `c-ip`，只依可信代理設定判讀轉送來源，並標示未知與推估值。

## 建置與測試指令

- 建置：`dotnet build Clio.slnx -c Release`
- 測試：`dotnet test Clio.slnx -c Release --no-build`
- 在 Windows 執行 `Clio.Desktop.Tests`，其他系統改為逐一執行其餘測試專案，並列為未驗證項目。
- 新增專案時加入 `Clio.slnx`。

## 修改邊界與禁區

- 產品程式碼只經由 PR 進入 `main`，未經專案負責人指示不得合併。
- 遇到需求衝突或規劃變更時，先詢問專案負責人。
- 只用合成資料測試，不得將真實 Log、Cookie、Token 或憑證寫入儲存庫、診斷訊息或報告。
- 在解析層保留原始值，寫入暫存或送往介面前先套用遮罩。
- 執行或重跑 GitHub Actions 前，確認不會產生費用、使用獨立分支、單次限時 5 分鐘、當日不超過 30 次，任一不符先取得專案負責人授權。
- 觸發 Actions 前先讀 [執行細則](docs/guides/github-actions.md)，並在交付或驗收文件記錄每次執行。

## 交付格式

- Claude 交付時列出變更摘要、重現步驟、實際指令、通過／失敗／略過數，以及未驗證項目與原因。
- 提供效能數字時註明環境與樣本，未量測的數字標為目標。
- Codex 驗收時獨立建置、重跑測試並補驗邊界情境，留言前先讀 [驗收後的交接](docs/guides/acceptance-handoff.md)。
