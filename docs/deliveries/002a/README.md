# 002A 交付說明 · WPF 介面與狀態

**狀態**　A1–A5 與 R1 已通過驗收。多主機增補 A6–A10 已依 [PR #4 驗收報告](../../reviews/002a-pr-4.md)修正 R1–R5，待 Codex 複驗。對應[任務書](../../tasks/002a-shell.md)、[操作設計](../../design/002-ux.md)與[架構契約](../../design/002-architecture.md)。

![1440 × 820，只選 WEB01 與 WEB03，右側開啟 WEB03 第 7 行的 500 請求](20-cross-host-1440x820.png)

## 專案

| 專案 | 目標 | 責任 |
| --- | --- | --- |
| `src/Clio.Application` | `net10.0` | 匯入與查詢契約，無相依套件 |
| `src/Clio.Presentation` | `net10.0` | ViewModel 與顯示文字。不參考 WPF，可在任何平台測試 |
| `src/Clio.Demo` | `net10.0` | 以合成資料實作全部契約，不存取檔案系統 |
| `src/Clio.Desktop` | `net10.0-windows` | WPF 畫面、焦點與版面，以及唯一的組裝處 `App.xaml.cs` |
| `tests/Clio.Presentation.Tests` | `net10.0` | 狀態轉換、分頁、晚到的回應 |
| `tests/Clio.Desktop.Tests` | `net10.0-windows` | 開啟真實視窗，以系統按鍵輸入操作 |

全部專案已加入 `Clio.slnx`，共用 `Directory.Build.props` 的設定。

## 實際採用的契約

型別都在 `Clio.Application`。

| 契約 | 語意 | 接手的任務 |
| --- | --- | --- |
| `ISourcePreparer.PrepareAsync(SourceRequest)` | 選檔、資料夾與拖放共用。輸入路徑、`Recursive` 與 `DetectHosts`，傳回待確認的 `LogSource`、`SkippedSource` 與 `HasFolders`。使用者切換選項時會以相同路徑重新呼叫，`FullPath` 相同視為同一來源，畫面據此保留手動值。沒有可用檔案時傳回空清單。 | C |
| `LogSource` | ID、匯入順序、檔名、`FullPath`（開檔與去重）、`PreviewPath`（只供確認表格顯示）與 `SourceAttribution`。`FullPath` 須為正規化的完整路徑，比對時不分大小寫。`Folder` 由它推得，是對應規則的識別。同名檔各有自己的 ID，顯示時由畫面附加序號。 | C |
| `SourceAttribution` | 環境、主機、站台，缺值為 `null`，不傳「未指定」。`Evidence` 為主機的判定依據，列舉順序即優先順序。`HasConflict` 代表同一依據對應多台主機，此時主機為 `null`。手動指定、清空或關閉自動辨識後仍保留標記，重新辨識後不再衝突才清除。 | B、C |
| `IImportService.ImportAsync(ImportRequest, progress, token)` | `ImportRequest` 含確認後的來源快照與 `RulesToSave`。規則只在成功發布後寫入，取消或失敗時不寫入。結果為 `Completed(SessionSummary)`、`Canceled` 或 `Failed(Reason, FileName)`。資源釋放後才結束。發布前須再檢查一次取消。發布後才收到的取消不生效。 | C |
| `SessionSummary` | 工作階段 ID 與各來源的最終歸屬、兩類筆數。來源樹、標籤、統計與頁數都由此計算，切換時不需重新計數。 | B、C |
| `SourceScope` | `All`、`None` 與 `Of(ids)` 分開表示。空集合等於 `None`。不屬於工作階段的 ID 查無資料，不會擴張成全部。 | B、D |
| `ILogQueryService.GetRequestsAsync` | 先依範圍過濾，再以 UTC 時間升冪、來源順序、行號排序，缺時排最後，最後才分頁。 | B、D |
| `ILogQueryService.GetIssuesAsync` | 依來源順序、行號排列後分頁。 | B、D |
| `ILogQueryService.GetRequestDetailAsync(EntryKey)` | 以工作階段、來源 ID、行號取一筆，查無資料傳回 `null`。來源位置由 `SessionSummary` 取得，不需重複查詢。 | B、E |
| `RawField(Name, Value)` | 依原始順序排列。`Value` 為 `null` 代表已遮罩，原值不會送到介面。`-` 原樣保留。 | B、C、E |
| `ImportFailureReason`、`SkipReason`、`IssueKind` | 只傳類別，由畫面轉為文字。例外訊息不顯示。 | B、C |

名稱的去空白、不分大小寫分組與主機、站台計數在 `SourceSelectionViewModel`。儲存層保留使用者確認的原文即可。

尚未定義、留給後續任務的部分：

- **寫入批次與工作階段釋放**　由 B、C 補上。換成新結果時，`ExplorerViewModel` 已先取消舊查詢並捨棄晚到的回應，但目前沒有通知儲存層釋放舊工作階段。
- **關閉視窗時取消匯入並清理**　由 C 處理。
- **本機／UTC 切換**　屬於 D。目前固定以 Windows 本機時區顯示，且一律帶日期。

接入真實服務時，替換 `App.OnStartup` 的組裝，再移除 `Clio.Demo`、`Clio.Desktop/Demo`、工具列的「示範資料」標籤與頁尾說明。

## 重現步驟

需要 Windows 與 .NET 10 SDK。在根目錄執行：

```powershell
dotnet build Clio.slnx -c Release
dotnet test Clio.slnx -c Release --no-build
dotnet run --project src/Clio.Desktop -c Release
```

畫面測試會短暫開啟視窗並送出按鍵，執行時請勿操作鍵盤。視窗不在前景時會先嘗試搶回，兩秒內無法取得就失敗，不會把按鍵送給其他程式。設定環境變數 `CLIO_SCREENSHOTS` 為資料夾路徑，可重新產生本目錄的全部截圖。

### 鍵盤走查

1. 按 Ctrl+O，以上下鍵選「4 筆請求、3 筆解析問題」，按 Enter，再按 Enter 開始匯入。
2. 按下鍵選取列，Enter 開啟明細，Esc 關閉並回到同一列。
3. 按 Shift+Tab 回到頁籤，以左右鍵切換。再按 Shift+Tab 到「來源」按鈕，按 Enter 開啟來源，按 Tab 進入來源樹。以下鍵移到 A.log，按空白鍵取消，總數從 4／3 變成 1／2。
4. 按 Ctrl+O 選「慢速匯入」，開始後按 Tab 到「取消匯入」，按 Enter。約 1.2 秒後回到原結果。
5. 按 Ctrl+O，依序選「沒有讀取權限」、「沒有請求或問題」、「只有解析問題」，核對三種結果畫面。

### 多主機鍵盤走查（A6–A10）

1. 按 Ctrl+Shift+O 選「多主機」，按 Enter 進入確認表格。焦點在「開始匯入」，按 Shift+Tab 往回可修改表格與三個選項。
2. 修改 WEB02 的主機名稱，往回到「自動辨識主機」按空白鍵兩次，手動值不變。勾選「儲存對應規則」會列出即將儲存的規則。
3. 開始匯入後，寬視窗自動展開來源。焦點在來源樹時，上下鍵移動、左右鍵收合或展開，只有空白鍵改變勾選。
4. 在「全部來源」按空白鍵取消全部（0／0），到 Production 按空白鍵（15／3）。
5. 只勾選 WEB01 與 WEB03（12／2）。到頁籤後按 Tab 進入標籤，按 Enter 移除 WEB01（4／1）。再到「清除篩選」按 Enter 回到 18／4。
6. 將視窗縮到 1131 DIP 以下。按「來源」會覆蓋清單，按 Esc 回到原列與捲動位置。

拖放任何檔案或資料夾到視窗時，只檢查名稱，內容以 A.log、B.log 的合成資料代替。

## 驗收對照

| 編號 | 自動測試 | 截圖 |
| --- | --- | --- |
| A1 | `A1_*`（兩個測試專案） | [空白](01-empty-1360x820.png)、[確認來源](02-prepared-1360x820.png) |
| A2 | `A2_*`、`Slow_demo_can_be_canceled_and_waits_for_cleanup` | [匯入中](03-importing-1360x820.png)、[取消中](04-canceling-1360x820.png) |
| A3 | `A3_*` | [全部來源](06-results-1360x820.png)、[B.log](05-source-b-1360x820.png) |
| A4 | `A4_*`、`Tab_order_follows_the_design`、`Narrow_detail_*`、`Resizing_*` | [1360 × 820](07-detail-1360x820.png)、[1024 × 700](07-detail-1024x700.png)、[125% 輸出](07-detail-1024x700-125pct.png)、[長路徑](14-long-path-1024x700.png) |
| A5 | `A5_*` | [失敗保留結果](10-failure-keeps-results-1360x820.png)、[零列](11-no-rows-1360x820.png)、[只有問題](12-issues-only-1360x820.png) |
| A6 | `A6_*` | [窄視窗清單](22-narrow-list-1024x700.png)、[窄視窗來源](23-narrow-source-1024x700.png)、[窄視窗明細](24-narrow-detail-1024x700.png) |
| A7 | `A7_*`、`Expanding_a_node_never_changes_the_filter` | [部分勾選](19-tree-partial-1360x820.png) |
| A8 | `A8_*`、`Scope_never_widens_to_all`、`Late_response_cannot_refill_an_empty_selection` | [跨主機檢視](20-cross-host-1440x820.png)、[未選取來源](21-no-selection-1440x820.png) |
| A9 | `A9_*`、`Same_names_stay_separate_and_conflicts_are_not_guessed` | [確認來源](17-confirm-1360x820.png)、[儲存規則](18-confirm-rules-1360x820.png) |
| A10 | `A10_*`、`A8_A10_cross_host_view` | [跨主機檢視](20-cross-host-1440x820.png) |

## 採用的解讀

- **同時刻排序**　「先顯示 WEB01，再顯示 WEB03」依匯入順序決定，不依主機名稱。
- **手動開關來源**　寬、窄視窗各自記住，避免縮小視窗時來源突然蓋住清單。
- **關閉自動辨識**　只清除推估的主機，環境與站台保留。
- **對應規則**　以資料夾為單位。同一資料夾內的檔案歸屬不一致時，無法以一條規則表示，因此不列出。比較時不分大小寫。移除的規則會維持移除，重新勾選「儲存對應規則」才再次列出。示範版只保留在記憶體，不會套用到下一次匯入。
- **選單來源**　原本的來源下拉選單已由來源樹取代。

## 未驗證項目

- **實際的 125% 顯示縮放**　測試在 100% 縮放的桌面執行。標示 125% 的截圖是以 1.25 倍解析度輸出同一版面，不等於在 Windows 設定 125% 後操作。
- **從檔案總管實際拖放**　測試直接觸發視窗的拖放事件。
- **螢幕助讀程式**　已用 UI Automation 核對清單、篩選列與勾選，未聆聽朗讀程式的實際語音。
- **Windows 高對比模式**　只驗證系統色資源能載入並套用，[截圖](13-system-colors-1360x820.png)使用一般佈景主題的系統色，未切換實際的高對比佈景主題。
- **主機辨識、遞迴搜尋與規則儲存**　都以合成結果模擬，真實行為由 002C 驗證。

## 驗收修正 R1

依[複驗報告](../../reviews/002a-pr-2.md)修正調寬明細後縮小視窗，關閉按鈕與捲軸被裁切的問題。

- 右欄寬度上限改為「可用寬度 − 清單最小 480 − 分隔線 14」，視窗寬度變動時重新計算。調整過的寬度會保留，空間恢復時還原。
- 並排的最小視窗寬度改為 1131 DIP，來源、清單與明細同時展開時仍放得下。低於此寬度沿用覆蓋模式。來源展開時，明細寬度上限會再扣除來源的 258 DIP。
- 回歸測試為 `R1_widened_detail_stays_usable_after_the_window_shrinks`（1360 → 1140、1600 → 1360）與 `R1_widened_detail_survives_the_covering_layout`（1360 → 1024 → 1140 → 1360），以系統滑鼠輸入點選關閉按鈕，並核對 Esc、選取與焦點。多主機增補另加 `R1_widened_detail_stays_usable_beside_the_source_panel`，核對來源展開與收合兩種狀態縮至 1131 DIP。1600 DIP 的案例需要至少同寬的螢幕。

![視窗從 1360 縮至 1140 DIP 後，關閉按鈕與捲軸完整可見](16-widened-1360-to-1140x820.png)

另一組尺寸：[1600 縮至 1360 DIP](16-widened-1600-to-1360x820.png)。調寬後、縮小前：[1360](15-widened-1360x820.png)、[1600](15-widened-1600x820.png)。

### GitHub Actions 執行紀錄

| 項目 | 內容 |
| --- | --- |
| 日期與目的 | 2027-01-01，驗證 R1 修正 |
| 分支與提交 | `claude/project-thread-5vqd0f`，`9b48334` |
| 執行連結 | [53119795510](https://github.com/givemefish/Clio/actions/runs/53119795510)，限時 5 分鐘 |
| 結果 | Presentation 通過 30、Desktop 通過 18，失敗與略過皆為 0 |
| 額度 | 執行 78 秒。無法查詢帳戶免費餘額，專案負責人已在執行前同意這一次。計費資料尚未結算，依執行時間估算為 Windows 2 分鐘 |

### 多主機增補的執行紀錄

執行前核對：儲存庫為公開，使用標準執行機 `windows-2025`，[GitHub 文件](https://docs.github.com/en/billing/concepts/product-billing/github-actions)載明此用法免費。未使用 Artifact 或快取，每次限時 5 分鐘，執行時沒有其他進行中的工作。含先前 7 次，當日共 11 次。

| 執行（2027-01-01，`claude/project-thread-5vqd0f`） | 目的與結果 | 時間 |
| --- | --- | --- |
| [53121627412](https://github.com/givemefish/Clio/actions/runs/53121627412) `2c6b442` | 首次驗證。Presentation 通過 51，Desktop 通過 24、失敗 4。修正確認表格與標籤的鍵盤順序 | 73 秒 |
| [53121820023](https://github.com/givemefish/Clio/actions/runs/53121820023) `af2af56` | 重驗。Presentation 通過 51，Desktop 通過 27、失敗 1。修正清除篩選後的焦點 | 76 秒 |
| [53121997201](https://github.com/givemefish/Clio/actions/runs/53121997201) `56aa6bc` | 重驗並產生截圖。Presentation 通過 51，Desktop 通過 28 | 82 秒 |
| [53122283448](https://github.com/givemefish/Clio/actions/runs/53122283448) `ada4fb3` | 調整欄寬與規則說明後重驗。Presentation 通過 51，Desktop 通過 28，略過 0 | 79 秒 |

計費資料尚未結算，依公開儲存庫的計價估算為 0 元。

## 驗收修正 · PR #4 R1–R5

| 項目 | 修正 | 回歸測試 |
| --- | --- | --- |
| R1 | 新結果準備完畢後、發布前再次檢查取消。原結果與既有規則不變 | `R1_cancel_*`（3 項） |
| R2 | 確認表格分開保存已知衝突。底部提示區分「目前未指定」與「已採用手動指定」 | `R2_*`（2 項） |
| R3 | 以 `LogSource.Folder` 分組，規則顯示完整資料夾。涵蓋所選根目錄與跨根同名相對路徑 | `R3_*`（4 項，共 6 個案例） |
| R4 | 跨次預覽以不分大小寫的完整路徑比對，保留手動值與明確清空 | `R4_*` |
| R5 | 高度不足時整個確認區可捲動，表格保留表頭與至少三列。「返回」與「開始匯入」固定在下方 | `R5_*`（三種尺寸） |

示範資料的完整路徑改為虛構的 `C:\Demo\<情境>\…`，只作為識別，不會開啟。另採納可選建議，預先建立來源樹的 ID 與重名索引。

![560 × 480，顯示規則時仍可編輯第 4 列](26-confirm-edit-560x480.png)

其他尺寸：[1024 × 700](26-confirm-edit-1024x700.png)、[1360 × 820](26-confirm-edit-1360x820.png)。

鍵盤步驟：

1. 將視窗縮到最小，按 Ctrl+Shift+O 選「多主機」。
2. 將 WEB02 的主機改為 WEB05，回到「儲存對應規則」按空白鍵。
3. 持續按 Tab，依序經過「移除」、7 列共 21 個輸入欄、「返回」與「開始匯入」。確認區會自動捲動，讓焦點保持可見。

[執行 53124540084](https://github.com/givemefish/Clio/actions/runs/53124540084)（2027-01-01，`496fbf4`，93 秒）：Presentation 通過 63，Desktop 通過 40，失敗與略過皆為 0。Desktop 含專案測試 31 項，以及未修改的[獨立補測](../../reviews/002a-pr-4-probe.cs.txt) 9 項。執行前核對儲存庫仍為公開、沒有進行中的工作，當日第 12 次，依公開儲存庫計價估算為 0 元。

## 無障礙修正 N1、N2

來自專案負責人電腦上對 `9d62ded` 的本機驗證。

- **N1**　輔助技術讀不到請求清單、問題清單與篩選列。頁籤樣板的內容區改用 WPF 規定的名稱 `PART_SelectedContentHost`，篩選列由 `FilteredTabControl` 的 Automation Peer 補上。
- **N2**　輔助技術切換來源勾選時，篩選沒有跟著改變。核取方塊改為雙向繫結，滑鼠、空白鍵與輔助技術的結果一致。
- **項目名稱**　確認表格、略過項目、規則、標籤與明細改為可讀文字，不再顯示程式型別。

回歸測試為 `AccessibilityTests`（3 項）與 `Setting_the_check_state_changes_the_filter_once`。

| 執行（2027-01-01） | 結果 | 時間 |
| --- | --- | --- |
| [53127489213](https://github.com/givemefish/Clio/actions/runs/53127489213) `0e05d3b` | Desktop 通過 38、失敗 5。自訂頁籤未套用共用樣式，已修正 | 99 秒 |
| [53127717228](https://github.com/givemefish/Clio/actions/runs/53127717228) `f8d79e6` | Desktop 通過 41、失敗 2。測試讀到過期的 Peer 快取，已修正測試 | 99 秒 |
| [53127971098](https://github.com/givemefish/Clio/actions/runs/53127971098) `a24d37b` | Presentation 通過 64，Desktop 通過 43（專案 34 項、未修改的獨立補測 9 項），失敗與略過皆為 0 | 90 秒 |

執行前核對儲存庫為公開、沒有進行中的工作。當日共 15 次，依公開儲存庫計價估算為 0 元。
