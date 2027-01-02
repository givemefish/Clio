# Clio 協作指引

Clio 是離線分析多台 IIS W3C Log 的 Windows 桌面工具。Codex 規劃與驗收，Claude 實作與修正，專案負責人決定合併。

## 開始工作

- 閱讀指定的 `docs/tasks/` 任務書及相關架構文件。每次只做指定範圍，規劃衝突先詢問負責人。
- 使用 C#、.NET 10、WPF、MVVM。DuckDB 僅限 `Clio.Storage`，`Clio.W3c` 不依賴 WPF 或 DuckDB。新增專案加入 `Clio.slnx`。
- 串流解析、分批寫入、分頁查詢，支援取消。每段 `#Fields:` 重新對應並保留來源與行號。缺值用 NULL，時間以 UTC 儲存與排序。
- 保留原始 `c-ip`，依可信代理規則判讀並標示推估及未知。暫存與介面先遮罩。

## 測試與安全

- 建置 `dotnet build Clio.slnx -c Release`，測試 `dotnet test Clio.slnx -c Release --no-build`。避免在使用者桌面啟動視窗測試，優先核對同版 Windows 測試紀錄。
- 僅用合成資料，不提交真實 Log、Cookie、Token 或憑證，也不將其寫入診斷與報告。
- Actions 須符合 [執行細則](docs/guides/github-actions.md)，確認免費額度、獨立分支、每次最多 5 分鐘、每日最多 30 次，並記錄目的、結果及額度。超出範圍先取得授權。
- 不降低安全防護，不直接修改或自行合併 main。

## 交付與驗收

- Claude 提供變更摘要、重現指令、通過／失敗／略過數與未驗證原因。效能數字註明環境及樣本。
- Codex 獨立建置、重跑非桌面測試並補驗邊界。初驗與複驗整合在原 PR 分支的一份報告，不另開驗收 PR。
- 依 [驗收交接](docs/guides/acceptance-handoff.md)在原 PR 留言，首行為「驗收結果：通過」或「驗收結果：需修正」，附 commit 與報告連結。需修正時逐項列出重現及預期。
- 通過後更新下一階段任務與交接順序。README 和里程碑僅在負責人要求時更新。
