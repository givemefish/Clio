# 005E 交付說明 · 匯出整體驗收

**狀態**　初驗 R1、R2 已補齊授權來源與次數，待 Codex 複驗。依[任務書](../../tasks/005e-regression.md)與 [005 架構](../../design/005-export.md)驗證，以含 PR #38、#40 的 `main`（`2803287`）為基礎。這是 005 的最後一個階段。

整體驗證沒有發現產品問題，`src` 與 005D 完全相同，也沒有新增套件。

## 變更摘要

| 位置 | 內容 |
| --- | --- |
| `tests/Clio.Import.Tests/ExportRegressionTests.cs` | 5 項端到端測試，組裝與 Clio.exe 相同的服務，從合成 Log 匯入，經匯出畫面的狀態寫出檔案 |
| [large.py](large.py) | 產生大型合成 Log，並以 Python 標準函式庫核對匯出檔 |
| `AGENTS.md`、[Actions 細則](../../guides/github-actions.md) | 依專案負責人 2027-01-02 20:45（台北）的決定，移除每日 30 次的限制。公開儲存庫、標準執行器與單次 5 分鐘的限制保留 |

## 驗收對照

| 編號 | 本次新增 | 既有證據 |
| --- | --- | --- |
| E1 內容 | `E1_every_format_*`：兩台主機、同時刻、缺時、缺值、16 位整數、七位小數時間，套用狀態與來源條件，另含解析問題。預期列全部手寫，三種格式以不依賴產品程式的讀法核對全部 25 欄 | 時段與 URL 條件：`ExportPreviewTests.A3_*` |
| E2 遮罩 | `E2_secrets_never_reach_any_file`：查詢字串、Cookie、授權、使用者名稱、User-Agent、Referer 與轉送欄位的測試字串，不在預覽或任何檔案中，XLSX 含解壓後的每個部分 | `A2_preview_never_shows_*` |
| E2 公式 | E1 的樣本含 `=1.log` 檔名與 `=1+1` 路徑。CSV 加單引號，XLSX 為文字且沒有公式 | `B2_csv_guards_*`、`C2_*` |
| E2 分頁 | `E2_all_pages_*`：清單停在第 2 頁 200 筆時，三種格式都匯出全部 20,005 筆 | `ExportReaderTests` |
| E2 空結果、分表 | | `B2_no_rows_*`、`C3_no_rows_*`、`C3_real_excel_row_limit` |
| E2 覆寫、取消、鎖定 | 100 萬筆匯出約 27% 時取消，見下節 | `B3_*`、`D2_destination_*`、`D3_*`、`X_D3_*`，皆核對原檔與暫存 |
| E3 切換與晚到 | `E3_switching_sessions_*`：預覽未回應時改匯入其他檔案，舊回應不影響新結果，匯出只含新檔 | `D2_late_preview_*`、`E4_*`（004） |
| E3 分析、GeoIP | `E3_analysis_detail_*`：由分析回查、匯出後返回，條件與列不變，明細仍能查詢位置，位置不進入檔案 | 002 至 004 的既有測試全部重跑 |
| E4 | 125% 縮放下執行全部 87 項視窗測試，以及下節的大檔 | 高對比與系統存檔對話框：[005D](../005d/README.md)，程式相同，沒有重跑 |

曾刻意改錯預期列與遮罩字串，確認 E1、E2 遮罩與 E3 分析三項測試會失敗。

## Windows 大檔

實際執行 Clio.exe，匯入一個 187 MB、1,000,000 筆的合成 Log，以系統存檔對話框匯出預設的 15 欄。雲端 Windows Server 2025，4 核心、16 GB。以下是[最後一次執行](https://github.com/givemefish/Clio/actions/runs/53301673586)的數字。

| 動作 | 耗時 | 檔案 | UI 回應最久 | 程序峰值 |
| --- | --- | --- | --- | --- |
| 匯入 | 23.7 秒 | | 107 ms | 514 MB |
| CSV | 7.7 秒 | 93 MB | 18 ms | 454 MB |
| XLSX | 9.5 秒 | 72 MB | 23 ms | 448 MB |
| JSON | 7.6 秒 | 297 MB | 21 ms | 476 MB |
| 匯出中取消 | 44 ms 內清除暫存檔 | 沒有留下檔案 | 14 ms | 457 MB |

- UI 回應是每 15 毫秒送一個空訊息給視窗，量到它回覆的時間。前一次執行在不同的處理器上，三種格式最久為 121 ms、程序峰值最高 596 MB。
- 匯入的耗時含腳本固定等待的 0.8 秒與每 0.25 秒一次的輪詢。
- 三個檔案各 1,000,000 列，以 [large.py](large.py) 核對行號、時間、路徑、狀態、耗時與位元組，全部相符。
- 畫面：[匯出中](large-busy.png)、[完成](large-completed.png)、[取消前](large-cancel.png)。

### 筆數增加時的記憶體

Windows、受控堆積限制 128 MB、全部 25 欄，使用 [005B 的量測程式](../005b/measure.cs)。

| 筆數 | 格式 | 耗時 | 受控堆積增加 | 程序峰值 |
| --- | --- | --- | --- | --- |
| 1,000,000 | CSV | 9.7 秒 | 37 MB | 271 MB |
| 1,000,000 | JSON | 9.4 秒 | 36 MB | 287 MB |
| 1,000,000 | XLSX | 14.2 秒 | 32 MB | 285 MB |
| 3,000,000 | CSV | 51.4 秒 | 37 MB | 584 MB |
| 3,000,000 | JSON | 57.4 秒 | 36 MB | 592 MB |
| 3,000,000 | XLSX | 53.5 秒 | 35 MB | 585 MB |

受控堆積不隨筆數增加。**耗時不是線性成長**，筆數 3 倍時約需 4 至 6 倍時間，原因是每批都要重新篩選，005B 已說明。可列入 006 的效能工作。3,000,000 筆的 XLSX 分為 3 張工作表，在 Linux 匯出後以 [verify.py](../005b/verify.py) 逐列核對，全部相符。

## 005 A 至 E 對照

| 階段 | 證據 |
| --- | --- |
| 005A 契約與預覽 | [交付](../005a/README.md)、[驗收](../../reviews/005a-pr-36.md)、PR #36 |
| 005B CSV 與 JSON | [交付](../005b/README.md)、[驗收](../../reviews/005b-pr-37.md)、PR #37 |
| 005C XLSX | [交付](../005c/README.md)、[驗收](../../reviews/005c-pr-39.md)、PR #39 |
| 005D 匯出畫面 | [交付](../005d/README.md)、[驗收](../../reviews/005d-pr-40.md)、PR #40 |
| 005E 整體驗收 | 本文件 |

## 重現步驟

```powershell
dotnet build Clio.slnx -c Release
dotnet test Clio.slnx -c Release --no-build
python docs/deliveries/005e/large.py write 1000000 D:\temp\large.log
# 以 Clio 匯入 large.log，用預設欄位匯出後核對
python docs/deliveries/005e/large.py check 1000000 D:\temp\large.csv D:\temp\large.xlsx D:\temp\large.json
```

只看本次新增的測試，可在 `tests/Clio.Import.Tests` 加上 `--filter FullyQualifiedName~ExportRegression`。操作 Clio.exe 與量測 UI 回應的腳本是暫時檔，保留在提交 [`232631e`](https://github.com/givemefish/Clio/blob/232631e546464dc9711fd28177f581d0f5cbe3b7/.github/large.ps1)。

## 測試結果

Release 建置 0 警告、0 錯誤。Windows 通過 841 項。Ubuntu 通過 751 項，略過 3 項。

| 專案 | [Windows Server 2025 x64](https://github.com/givemefish/Clio/actions/runs/53300593989) | Ubuntu 24.04 x64，SDK 10.0.116 |
| --- | --- | --- |
| Desktop | 通過 87，[125% 縮放](https://github.com/givemefish/Clio/actions/runs/53299969516)另通過 87 | 不適用 |
| Import（新增 5） | 通過 261 | 通過 261 |
| Export | 通過 63 | 通過 61、略過 2（需要 Windows 檔案系統） |
| Storage | 通過 65 | 通過 64、略過 1（需要 Windows 檔案鎖定） |
| Application | 通過 127 | 通過 127 |
| Presentation | 通過 131 | 通過 131 |
| W3c | 通過 60 | 通過 60 |
| GeoIp | 通過 47 | 通過 47 |

### GitHub Actions 執行紀錄

公開儲存庫的標準執行器，免費。分支皆為 `claude/project-thread-lkngoc`，日期為 2027-01-02（台北）。

| 時間 | 目的 | 結果 | 當日累計 |
| --- | --- | --- | --- |
| 20:52 | Windows 全部測試 | [1 項失敗](https://github.com/givemefish/Clio/actions/runs/53299969518)。新測試在背景刪除舊暫存前就核對，改為等待刪除完成 | 36 |
| 20:52 | 125% 縮放的全部視窗測試 | [通過](https://github.com/givemefish/Clio/actions/runs/53299969516)，3 分 34 秒 | 37 |
| 20:52 | 大檔，實際程式 | [失敗](https://github.com/givemefish/Clio/actions/runs/53299969526)。腳本在視窗出現前就開始操作 | 38 |
| 20:52 | 100 萬與 300 萬筆量測 | [逾時](https://github.com/givemefish/Clio/actions/runs/53299969521)。超過 5 分鐘而中止，前五項數字有效 | 39 |
| 20:58 | Windows 全部測試 | [通過](https://github.com/givemefish/Clio/actions/runs/53300593989)，4 分 52 秒 | 40 |
| 20:58 | 大檔，實際程式 | [逾時](https://github.com/givemefish/Clio/actions/runs/53300593996)。匯出都完成，取消的檢查腳本以檔案大小判斷時機，一直沒有等到條件成立 | 41 |
| 20:58 | 300 萬筆 XLSX 量測與讀回 | [逾時](https://github.com/givemefish/Clio/actions/runs/53300594000)。量測完成，讀回未完成，改在 Linux 核對 | 42 |
| 21:08 | 大檔，實際程式，含取消與逐列核對 | [通過](https://github.com/givemefish/Clio/actions/runs/53301673586)，3 分 23 秒 | 43 |

同一時間啟動的執行依表格順序編號。當日含其他階段共 43 次，包含失敗與中止。

#### 次數的授權來源

| 範圍 | 授權 |
| --- | --- |
| 第 1 至 30 次 | 當時的常態授權，每日 30 次 |
| 第 31 至 35 次 | 專案負責人 20:16 選擇「今天再開放 5 次」，只限當日的 005D，見 [005D 紀錄](../005d/README.md) |
| 第 36 至 43 次 | 專案負責人 20:45 取消每日上限，早於 20:52 的第 36 次 |

專案負責人 20:45 在專案對話回覆「今天額外開放的 5 次已經用完」的說明，原文為：「我現在的repo應該是設成public應該可以不用再管那個限制了吧」。Claude 當時確認儲存庫為公開，並回覆之後不再受每日 30 次限制，保留單次 5 分鐘與標準執行器，改回私人時先詢問。

因此後續規則是：不限每日次數，其餘條件不變，仍逐次記錄。

## 未驗證

- **桌面版 Excel**　只用 Excel 網頁版看過 005C 的樣本，調整後的欄寬沒有用 Excel 開過。
- **真實 IIS Log、真實代理與真實地理資料庫**　依規定只用合成資料。
- **300 萬筆以上**　Windows 沒有量測。Linux 在 005B 量過 400 萬筆的 CSV 與 JSON。
- **真正的磁碟已滿、網路磁碟與雲端同步資料夾**　磁碟已滿以模擬的寫入錯誤測試。
- **登出或關機時的清理、朗讀程式實際讀出的內容、實體螢幕**　沒有實測。
