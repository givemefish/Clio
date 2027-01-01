# Clio

Clio 是一套用於排查網站問題的 IIS Log 圖形化分析工具。使用者可以從請求趨勢找出異常時段，再追查受影響的 URL、來源及原始紀錄。

## 分工與交付流程

1. Codex 負責規劃。每項任務列出使用情境、範圍、測試輸入、預期結果及驗收方式。
2. 專案負責人把指定任務交給 Claude。Claude 負責實作、測試與修正，交付變更摘要、重現步驟、測試結果及已知限制。
3. 收到驗收通知後，Codex 檢查實際變更、獨立建置、重跑測試並補驗邊界情境。涉及介面的任務也需實際操作。
4. Codex 逐項標示「通過」、「未通過」或「未驗證」。未通過的項目附重現步驟、預期與實際結果，交由 Claude 修正後再驗。未驗證的項目註明原因。
5. Codex 每次更新規劃、任務書或驗收文件後，將變更同步至 [givemefish/Clio](https://github.com/givemefish/Clio) 的 `main` 分支，核對遠端內容並回報提交連結。
6. 驗收完成後依[驗收後的交接](docs/guides/acceptance-handoff.md)在對應 PR 留下結論、受驗 commit 與驗收文件連結。需修正時逐項列出問題，再接續規劃下一步。

7. PR 建立、驗收或複驗、合併時，更新本頁的 PR 紀錄與受影響的里程碑。記錄任務、最新結果和報告連結，同步至 GitHub。詳細驗證與歷次結果保留在 PR 和驗收報告。

## 第一版里程碑與目前進度

**目前進度為 003A。** 001 與 002A 至 002E 已驗收並合併。003 依序交付 A 至 E，前項驗收並合併後才接下一項。

| 里程碑 | 驗收成果 | 進度 |
| --- | --- | --- |
| [001 W3C 解析器](docs/tasks/001-w3c-parser.md) | 串流解析、欄位切換、缺值、損壞資料與來源行號 | 已通過並合併 |
| [002A WPF 與多主機介面](docs/tasks/002a-shell.md) | 來源確認、多選篩選、請求與解析問題、明細回查 | 已通過並合併 |
| [002B DuckDB 儲存與查詢](docs/tasks/002b-storage.md) | 批次寫入、跨來源時間排序、兩類計數及分頁 | 已通過並合併 |
| [002C 實際匯入與取消](docs/tasks/002c-import.md) | 串接解析與儲存，驗證主機辨識、取消和失敗時保留上次結果 | 已通過並合併 |
| [002D 請求與問題清單](docs/tasks/002d-explorer.md) | 資料庫分頁、來源篩選、時區切換與過期回應防護 | 已通過並合併 |
| [002E 明細與整體驗收](docs/tasks/002e-details.md) | 來源與行號回查、欄位遮罩及 Windows 全流程 | 已通過並合併 |
| [003 趨勢與統計](docs/tasks/003.md) | 選取時段，按主機、站台、URL 和狀態篩選，核對錯誤率、P95 與流量 | 003A 待驗收 |
| 004 來源、裝置與代理 | 判讀可信代理鏈、來源、裝置與離線地理位置 | 已規劃 |
| 005 匯出 | 預覽遮罩，驗證 CSV、Excel 與 JSON | 已規劃 |
| 006 效能與發布 | 跑完整流程、大檔效能、回歸測試與離線部署 | 已規劃 |

[002 任務總覽](docs/tasks/002.md) · [操作設計](docs/design/002-ux.md) · [架構與資料契約](docs/design/002-architecture.md)

## PR 驗收與交接紀錄

| PR | 交付 | 最新結果與紀錄 |
| --- | --- | --- |
| [#1](https://github.com/givemefish/Clio/pull/1) | 001 W3C 解析器 | 複驗通過、已合併 · [報告](docs/reviews/001-pr-1-retest.md) |
| [#2](https://github.com/givemefish/Clio/pull/2) | 002A 原版介面 | 已合併 · [原驗收發現明細裁切](docs/reviews/002a-pr-2.md)，由 #3 修正 |
| [#3](https://github.com/givemefish/Clio/pull/3) | 002A 明細裁切修正 | 複驗通過、已合併 · [報告](docs/reviews/002a-pr-3-retest.md) |
| [#4](https://github.com/givemefish/Clio/pull/4) | 002A 多主機增補 | 複驗通過、已合併 · [報告](docs/reviews/002a-pr-4-retest.md) |
| [#5](https://github.com/givemefish/Clio/pull/5) | 002B 儲存與查詢 | 複驗通過、已合併 · [報告](docs/reviews/002b-pr-5-retest.md) |
| [#6](https://github.com/givemefish/Clio/pull/6) | 協作與 Actions 指引 | 文件已合併 · [交接指引](docs/guides/acceptance-handoff.md) |
| [#7](https://github.com/givemefish/Clio/pull/7) | 002C 實際匯入與取消 | 複驗通過、已合併 · [報告](https://github.com/givemefish/Clio/blob/480130f6de4a6468ab45d404b7e75b1c121f6541/docs/reviews/002c-pr-7-retest.md) |
| [#8](https://github.com/givemefish/Clio/pull/8) | 002D 請求與問題清單 | 通過、已合併 · [報告](docs/reviews/002d-pr-8.md) |
| [#12](https://github.com/givemefish/Clio/pull/12) | 已儲存的站台規則 | 通過、已合併 · [報告](https://github.com/givemefish/Clio/blob/3a555525fb0fc508129635a39bfad084a05959d5/docs/reviews/002c-site-rule-pr-12.md) |
| [#14](https://github.com/givemefish/Clio/pull/14) | 002E 明細與整體驗收 | 複驗通過、已合併 · [報告](docs/reviews/002e-pr-14-retest.md) |
| [#17](https://github.com/givemefish/Clio/pull/17) | 003 趨勢與統計規劃 | 文件已合併 · [任務總覽](docs/tasks/003.md) |
| [#18](https://github.com/givemefish/Clio/pull/18) | 003A 查詢契約與時間分桶 | 待驗收 · [交付說明](docs/deliveries/003a/README.md) |

## 已確認的需求

| 功能 | 預期用途 |
| --- | --- |
| 圖形介面 | 透過圖表與請求明細排查問題 |
| 基礎請求資訊 | 檢視請求時間、站台、主機、HTTP 方法、URL、查詢參數與耗時 |
| 狀態與傳輸量 | 分析 HTTP 狀態、IIS 子狀態、Win32 錯誤碼及收送位元組數 |
| 來源與裝置資訊 | 檢視來源 IP、Referer 與 User-Agent，推估瀏覽器、作業系統及裝置類型 |
| IP 地理位置與反向代理 | 分辨直接連線與代理轉送的來源，查詢概略地理位置 |
| 多元匯出格式 | 讓使用者將排查結果交給同事或其他工具分析 |

## 建議的第一版操作流程

以「下午兩點開始有使用者反映訂單送出失敗」為例。

1. 將多台 IIS 主機的 W3C Log 拖入視窗。依每段 `#Fields` 解析，列出資料時間範圍、缺少的欄位與解析失敗筆數。
2. 切換至本機時區，在趨勢圖框選異常時段，查看請求數、5xx 比例、P95 耗時及傳輸量。
3. 點選 5xx，依 URL 與主機分組，比較各組的錯誤數、請求總數與錯誤率。
4. 開啟單筆請求，核對子狀態碼、原始 IP、代理鏈及原始 Log，並能回到來源檔案與行號。
5. 匯出目前篩選結果，預覽敏感欄位遮罩。首批格式建議採 CSV、Excel 與 JSON。

## 判讀與資料保護原則

- 欄位未記錄時顯示「未記錄」，避免把未知的耗時或傳輸量計為零。
- 保留原始 `c-ip`。僅在已設定可信代理且有轉送欄位時，從最靠近 IIS 的一端逐跳判讀。無法確認時標示未知。
- 地理資訊優先採用離線資料庫，IP 與裝置資訊僅供排查參考。
- IIS 的 `time-taken` 可能包含網路傳輸時間。診斷摘要應區分觀察結果與推測原因。
- 匯出前預設遮罩 Cookie、Token 與敏感查詢參數，並提供 IP 與使用者名稱匿名化選項。

## 第一版技術決策

Clio 採用 C# 與 .NET 10 LTS 開發 Windows 桌面應用程式，使用 WPF 建立介面，以 DuckDB 在本機儲存及分析資料。第一版以離線排查 IIS 問題為主，採用自包含式部署。

| 模組 | 設計 |
| --- | --- |
| 介面 | 使用 WPF 與 MVVM。圖表只取統計結果，明細表按需分頁查詢並啟用列虛擬化。 |
| 解析 | 以 C# 在背景串流讀取 UTF-8 資料，減少字串配置，分批交付解析結果。提供進度與取消操作。 |
| 分析 | 分批寫入 DuckDB，由 SQL 執行篩選、分組、排名與百分位數計算。 |
| 測試 | 使用 xUnit 驗證解析與查詢結果，使用 BenchmarkDotNet 測量解析器的吞吐量與記憶體配置。 |

解析器獨立於 WPF 與 DuckDB，讓同一批測試資料能用來驗證不同解析方式。第一版先以 C# 完成解析。若量測確認解析器是主要瓶頸，且優化後仍無法達標，再評估以 Rust 替換該模組。

## 效能驗證計畫

以下為初步目標，尚未實測。測試時應記錄硬體、檔案大小、欄位組合、資料筆數與快取狀態，並先確認解析結果正確。

| 情境 | 初步目標 |
| --- | --- |
| 原始 W3C 解析 | 100 MB 低於 1 秒、1 GB 低於 10 秒、10 GB 低於 100 秒 |
| 百萬筆資料篩選 | 從套用條件到首頁顯示低於 500 毫秒 |
| 千萬筆資料統計 | 常用分組查詢低於 2 秒 |
| 10 GB 檔案分析 | 程序記憶體峰值低於 2 GB |
| 背景匯入 | 介面保持可操作，取消請求在 1 秒內生效 |

原始解析計時不含 GeoIP、User-Agent 解析、資料庫寫入及統計。另行量測從開檔到首次顯示可用圖表的總時間，以反映實際排查體驗。

## 待評估項目

- 圖表、GeoIP、User-Agent 與匯出套件需確認授權、部署方式及實際效能。
- 後續可評估 URL 正規化、常用查詢、部署前後比較、即時監看、異常偵測及 HTML／PDF 報告。
