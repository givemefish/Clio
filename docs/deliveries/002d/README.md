# 002D 交付說明 · 請求與解析問題清單

**狀態**　待 Codex 驗收。對應[任務書](../../tasks/002d-explorer.md)、[操作設計](../../design/002-ux.md)與[架構契約](../../design/002-architecture.md)。已整合含 002C 的 `main`（`812684f`），沒有修改 `Clio.Application`、`Clio.Import` 與 `Clio.Storage`。

![1360 × 820，資料 M 的 18 筆請求依時間合併](08-all-sources-1360x820.png)

## 變更摘要

雙頁籤、多選來源、標籤、分頁與晚到回應的處理已由 002A 建立。這次補上時區切換，修正接上真實資料庫後才出現的問題，並以真實 DuckDB 驗證整個清單。

| 項目 | 內容 |
| --- | --- |
| 時區切換 | 工具列新增「顯示時間」選單，可選本機或 UTC，預設本機。只重寫目前一頁與開啟中明細的時間文字，不重新查詢，因此保留選取、頁碼與捲動位置。重新匯入後沿用所選時區 |
| 換頁後的位置 | 曾捲動的清單翻頁後會停在新頁的末端。現在固定從第一列開始 |
| 重試後的焦點 | 按「重試」後按鈕會消失，改由清單接住焦點，可直接以上下鍵操作 |
| 接上 002C | `ExplorerTests` 以實際檔案匯入 401 筆、A 與 B、資料 M，再操作清單 |
| 測試資料 | `StoredSamples` 將 002B 的合成資料寫入暫存 DuckDB，供 Presentation 與 Desktop 測試共用 |

## 驗收對照

| 編號 | 狀態測試（真實 DuckDB） | 畫面測試與截圖 |
| --- | --- | --- |
| D1 | `D1_*`：200、200、1 筆，401 個路徑依序且不重複，末筆第 402 行 | `D1_D5_*`：第 [1](01-page-1-1360x820.png)、[2](02-page-2-1360x820.png)、[3](03-page-3-1360x820.png) 頁。1024 × 700：第 [1](01-page-1-1024x700.png)、[2](02-page-2-1024x700.png)、[3](03-page-3-1024x700.png) 頁 |
| D2 | `D2_*`：切換來源與頁籤回到第 1 頁並清除選取，0 筆時不能翻頁 | `A3_choosing_b_*`、`A4_*` |
| D3 | `D3_*`：較早的三次查詢最後才回應，仍為 4／3。失敗後只重讀同一頁，匯入次數不變 | `D3_*`：[載入失敗](06-retry-1360x820.png) |
| D4 | `D4_*`：8 月 2 日 04:00:00 與 8 月 1 日 20:00:00 互換，缺時與 0 ms 分別核對，另測夏令時間 | `D4_D7_*`：1360 × 820 [本機](04-local-1360x820.png)、[UTC](05-utc-1360x820.png)。1024 × 700 [本機](04-local-1024x700.png)、[UTC](05-utc-1024x700.png)。560 × 480 [本機](04-local-560x480.png)、[UTC](05-utc-560x480.png) |
| D5 | `D5_*`：翻到第 2 頁時只查詢 2 次、各 200 筆，明細查詢 0 次，點開後才查 1 筆 | `D1_D5_*`：200 筆中只產生可見附近的列（上限 60） |
| D6 | `D6_*`：兩台的回應在清空後才抵達，兩頁籤維持 0／0，明細不重現。清除篩選後為 18／4，匯入次數不變 | `D6_*`：[未選取來源](07-empty-selection-1360x820.png)、[全部來源](08-all-sources-1360x820.png) |
| D7 | `D7_*`：18 筆的完整順序、問題順序、切換時區與收合樹後保留選取及頁碼、重試使用目前來源 | `D4_D7_*`、`Column_headers_never_sort_the_page` |

將「捨棄舊回應」的判斷暫時移除後，D3 與 D6 的 4 個案例都會失敗，確認這些測試能抓到問題。

## 重現步驟

```powershell
dotnet build Clio.slnx -c Release
dotnet test Clio.slnx -c Release --no-build
dotnet run --project src/Clio.Desktop -c Release
```

鍵盤走查：

1. 產生 401 筆的合成檔案，按 Ctrl+O 選取後匯入。

   ```powershell
   $rows = 1..401 | % { "200 /item/$_" }
   [IO.File]::WriteAllText("$env:TEMP\Paging.log", "#Fields: sc-status cs-uri-stem`n" + ($rows -join "`n"))
   ```

2. 捲到清單中段，按 Tab 移到「下一頁」，按 Enter。範圍變為 201–400，清單從第一列開始。再按 Enter 到第 3 頁，只剩 `/item/401`，焦點移到「上一頁」。
3. 將 [001 固定樣本](../../tasks/001-w3c-parser.md)存成 A.log、B.log 並匯入，得到 4／3。選取第一列後按 Enter 開啟明細。
4. 按 Shift+Tab 回到「顯示時間」，按下鍵切換為 UTC。清單與明細的時間同時改變，選取與頁碼不變。

## 測試結果

Release 建置 0 警告、0 錯誤。

整合後的結果，受測提交為 `69ac39e`。之後只更新文件與截圖，並移除暫時的驗證流程。

| 專案 | [Windows Server 2025 x64](https://github.com/givemefish/Clio/actions/runs/53157849089) | Ubuntu 24.04 x64，SDK 10.0.116 |
| --- | --- | --- |
| Import，含 3 項整合測試 | 通過 54 | 通過 54 |
| Presentation | 通過 81 | 通過 81 |
| Storage | 通過 27 | 通過 26、略過 1（需要 Windows 檔案鎖定） |
| Desktop，含未修改的 [002A 獨立補測](../../reviews/002a-pr-4-probe.cs.txt) | 通過 54 | 不適用 |
| W3c | 這次沒有執行 | 通過 60 |

失敗皆為 0，Windows 沒有略過項目。

### GitHub Actions 執行紀錄

2027-01-01，分支 `claude/project-thread-5xqmxf`。執行前核對儲存庫為公開，使用標準執行機，每次限時 5 分鐘，不使用 Artifact 或快取。依公開儲存庫計價估算為 0 元。

| 執行 | 目的與結果 | 時間 |
| --- | --- | --- |
| [53151626465](https://github.com/givemefish/Clio/actions/runs/53151626465) | 首次驗證。Presentation 81 通過，Desktop 通過 35、失敗 16。多數因桌面解析度不足，另發現換頁後的位置問題 | 134 秒 |
| [53151951100](https://github.com/givemefish/Clio/actions/runs/53151951100) | 放大桌面。Desktop 通過 49、失敗 2，都是換頁後的位置 | 120 秒 |
| [53152293080](https://github.com/givemefish/Clio/actions/runs/53152293080) | 只執行 5 個診斷案例，記錄捲動過程。案例刻意以失敗輸出紀錄 | 57 秒 |
| [53152550012](https://github.com/givemefish/Clio/actions/runs/53152550012) | 第二種修正無效。Desktop 通過 49、失敗 2 | 116 秒 |
| [53153055838](https://github.com/givemefish/Clio/actions/runs/53153055838) | 改為重設虛擬化面板的捲動狀態，全部通過 | 107 秒 |
| [53157849089](https://github.com/givemefish/Clio/actions/runs/53157849089) | 整合 002C 後重驗，全部通過 | 110 秒 |

第三、五次執行時，002C 的分支也有工作在執行。整合後的執行為當日第 29 次。

## 採用的解讀

- **日期一律顯示**　設計寫「跨日時加日期」。清單固定顯示完整日期，切換時區或跨日時不會誤認，也沿用 002A 已驗收的格式。
- **本機時區的名稱**　沒有夏令時間的時區顯示時差，例如「本機 · UTC+8」。有夏令時間的時區顯示「本機時區」，實際時差逐筆列在明細。
- **Tab 順序**　「顯示時間」位於「來源」之後。因此從「來源」到來源樹多按一次 Tab，002A 的三處鍵盤測試已依此更新。

## 修改過的既有測試

- `Tab_order_follows_the_design`、`A3_choosing_b_changes_counts_on_screen`、`A7_tree_works_from_the_keyboard`　加入「顯示時間」這一站，其餘斷言不變。

## 未驗證項目

- **實際的 125% 顯示縮放、螢幕助讀程式的語音與高對比佈景主題**　新的時區選單沿用系統色資源與可讀名稱，未在實機確認。
