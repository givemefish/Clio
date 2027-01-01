# 002A 交付說明 · WPF 介面與狀態

**狀態**　已實作，待 Codex 驗收。對應[任務書](../../tasks/002a-shell.md)、[操作設計](../../design/002-ux.md)與[架構契約](../../design/002-architecture.md)。

![1360 × 820，清單右側開啟 A.log 第 5 行的明細](07-detail-1360x820.png)

## 專案

| 專案 | 目標 | 責任 |
| --- | --- | --- |
| `src/Clio.Application` | `net10.0` | 匯入與查詢契約，無相依套件 |
| `src/Clio.Presentation` | `net10.0` | ViewModel 與顯示文字。不參考 WPF，可在任何平台測試 |
| `src/Clio.Demo` | `net10.0` | 以合成資料實作全部契約，不存取檔案系統 |
| `src/Clio.Desktop` | `net10.0-windows` | WPF 畫面、焦點與版面，以及唯一的組裝處 `App.xaml.cs` |
| `tests/Clio.Presentation.Tests` | `net10.0` | 狀態轉換、分頁、晚到的回應 |
| `tests/Clio.Desktop.Tests` | `net10.0-windows` | 開啟真實視窗，以系統按鍵輸入操作 |

未新增 `Clio.slnx` 與 `Directory.Build.props`，避免與 PR #1 衝突。整合時再加入方案。

## 實際採用的契約

型別都在 `Clio.Application`。

| 契約 | 語意 | 接手的任務 |
| --- | --- | --- |
| `ISourcePreparer.PrepareAsync(paths)` | 選檔、資料夾與拖放共用。傳回 `LogSource`（ID、順序、顯示名稱、完整路徑）與 `SkippedSource`（名稱、原因）。同名檔案由此處產生可區分的顯示名稱。沒有可用檔案時傳回空清單。 | C |
| `IImportService.ImportAsync(sources, progress, token)` | 結果為 `Completed(SessionSummary)`、`Canceled` 或 `Failed(Reason, FileName)`。資源釋放後才結束，畫面以此解除「正在取消」。發布後才收到的取消不生效，仍傳回 `Completed`。不可阻塞呼叫端。進度的合併頻率由實作負責。 | C |
| `SessionSummary` | 工作階段 ID 與各來源的兩類筆數。來源選單、頁籤數字與頁數都由此計算，切換時不需重新計數。 | B、C |
| `ILogQueryService.GetRequestsAsync`、`GetIssuesAsync` | 輸入工作階段、來源（`null` 為全部）、頁碼（從 1 開始）、頁量。依來源順序、實體行號排列。 | B、D |
| `ILogQueryService.GetRequestDetailAsync(EntryKey)` | 以工作階段、來源 ID、行號取一筆，查無資料傳回 `null`。問題的摘要已含全部可顯示內容，因此沒有另設問題明細查詢。 | B、E |
| `RawField(Name, Value)` | 依原始順序排列。`Value` 為 `null` 代表已遮罩，原值不會送到介面。`-` 原樣保留。 | B、C、E |
| `ImportFailureReason`、`SkipReason`、`IssueKind` | 只傳類別，由畫面轉為文字。例外訊息不顯示。`IssueKind` 與 Task 001 的錯誤類別一一對應。 | B、C |

尚未定義、留給後續任務的部分：

- **寫入批次與工作階段釋放**　由 B、C 補上。換成新結果時，`ExplorerViewModel` 已先取消舊查詢並捨棄晚到的回應，但目前沒有通知儲存層釋放舊工作階段。
- **關閉視窗時取消匯入並清理**　由 C 處理。
- **本機／UTC 切換**　屬於 D。目前固定以 Windows 本機時區顯示，且一律帶日期。

接入真實服務時，替換 `App.OnStartup` 的組裝，再移除 `Clio.Demo`、`Clio.Desktop/Demo`、工具列的「示範資料」標籤與頁尾說明。

## 重現步驟

需要 Windows 與 .NET 10 SDK。在根目錄執行：

```powershell
dotnet test tests/Clio.Presentation.Tests -c Release
dotnet test tests/Clio.Desktop.Tests -c Release
dotnet run --project src/Clio.Desktop -c Release
```

畫面測試會短暫開啟視窗並送出按鍵，執行時請勿操作鍵盤。視窗不在前景時測試會失敗，不會把按鍵送給其他程式。設定環境變數 `CLIO_SCREENSHOTS` 為資料夾路徑，可重新產生本目錄的編號 01 到 14 截圖。

### 鍵盤走查

1. 按 Ctrl+O，以上下鍵選「4 筆請求、3 筆解析問題」，按 Enter，再按 Enter 開始匯入。
2. 按下鍵選取列，Enter 開啟明細，Esc 關閉並回到同一列。
3. 按 Shift+Tab 回到頁籤，以左右鍵切換。再按一次 Shift+Tab 到來源選單，以上下鍵選 B.log，總數從 4／3 變成 1／2。
4. 按 Ctrl+O 選「慢速匯入」，開始後按 Tab 到「取消匯入」，按 Enter。約 1.2 秒後回到原結果。
5. 按 Ctrl+O，依序選「沒有讀取權限」、「沒有請求或問題」、「只有解析問題」，核對三種結果畫面。

拖放任何檔案或資料夾到視窗時，只檢查名稱，內容以 A.log、B.log 的合成資料代替。

## 驗收對照

| 編號 | 自動測試 | 截圖 |
| --- | --- | --- |
| A1 | `A1_*`（兩個測試專案） | [空白](01-empty-1360x820.png)、[準備匯入](02-prepared-1360x820.png)、[示範選檔](20-app-picker.png) |
| A2 | `A2_*`、`Slow_demo_can_be_canceled_and_waits_for_cleanup` | [匯入中](03-importing-1360x820.png)、[取消中](04-canceling-1360x820.png) |
| A3 | `A3_*` | [全部來源](06-results-1360x820.png)、[B.log](05-source-b-1360x820.png) |
| A4 | `A4_*`、`Tab_order_follows_the_design`、`Narrow_detail_*`、`Resizing_*` | [1360 × 820](07-detail-1360x820.png)、[1024 × 700](07-detail-1024x700.png)、[125% 輸出](07-detail-1024x700-125pct.png)、[長路徑](14-long-path-1024x700.png) |
| A5 | `A5_*` | [失敗保留結果](10-failure-keeps-results-1360x820.png)、[零列](11-no-rows-1360x820.png)、[只有問題](12-issues-only-1360x820.png) |

## 未驗證項目

- **實際的 125% 顯示縮放**　測試在 100% 縮放的桌面執行。標示 125% 的截圖是以 1.25 倍解析度輸出同一版面，不等於在 Windows 設定 125% 後操作。
- **從檔案總管實際拖放**　測試直接觸發視窗的拖放事件。
- **滑鼠操作與螢幕助讀程式**　未以實際裝置測試。
- **Windows 高對比模式**　只驗證系統色資源能載入並套用，[截圖](13-system-colors-1360x820.png)使用一般佈景主題的系統色，未切換實際的高對比佈景主題。

## 驗收修正 R1

依[複驗報告](../../reviews/002a-pr-2.md)修正調寬明細後縮小視窗，關閉按鈕與捲軸被裁切的問題。

- 右欄寬度上限改為「可用寬度 − 清單最小 480 − 分隔線 14」，視窗寬度變動時重新計算。調整過的寬度會保留，空間恢復時還原。
- 視窗寬度 1100 DIP 以上時，明細至少有 550 DIP 可用，並排一定放得下。低於 1100 DIP 沿用原本的覆蓋模式。
- 回歸測試為 `R1_widened_detail_stays_usable_after_the_window_shrinks`（1360 → 1120、1600 → 1360）與 `R1_widened_detail_survives_the_covering_layout`（1360 → 1024 → 1120 → 1360），以系統滑鼠輸入點選關閉按鈕，並核對 Esc、選取與焦點。1600 DIP 的案例需要至少同寬的螢幕。

![視窗從 1360 縮至 1120 DIP 後，關閉按鈕與捲軸完整可見](16-widened-1360-to-1120x820.png)

另一組尺寸：[1600 縮至 1360 DIP](16-widened-1600-to-1360x820.png)。調寬後、縮小前：[1360](15-widened-1360x820.png)、[1600](15-widened-1600x820.png)。

### GitHub Actions 執行紀錄

| 項目 | 內容 |
| --- | --- |
| 日期與目的 | 2027-01-01，驗證 R1 修正 |
| 分支與提交 | `claude/project-thread-5vqd0f`，`9b48334` |
| 執行連結 | [53119795510](https://github.com/givemefish/Clio/actions/runs/53119795510)，限時 5 分鐘 |
| 結果 | Presentation 通過 30、Desktop 通過 18，失敗與略過皆為 0 |
| 額度 | 執行 78 秒。無法查詢帳戶免費餘額，專案負責人已在執行前同意這一次。計費資料尚未結算，依執行時間估算為 Windows 2 分鐘 |
