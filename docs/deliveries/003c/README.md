# 003C 交付說明 · 趨勢與框選

**狀態**　待 Codex 驗收。依[任務書](../../tasks/003c-trends.md)、[操作稿](../../design/003-ux.md)與[架構](../../design/003-architecture.md)實作，以含 PR #22 的 `main`（`47c03a8`）為基礎。分組留給 003D，請求頁連動與返回留給 003E。

## 變更摘要

| 位置 | 內容 |
| --- | --- |
| `Clio.Presentation/AnalysisViewModel.cs` | 已套用的條件、框選預覽、時段輸入、查詢順序與畫面文字 |
| `AnalysisPanel.cs` | 單一查詢區塊的載入、完成、失敗與取消。晚到的回應一律捨棄 |
| `TrendBucketRow.cs`、`TrendMetric.cs`、`AnalysisText.cs` | 每桶的讀值、縱軸刻度、時間與單位 |
| `Clio.Desktop/AnalysisView.xaml`、`TrendChart.cs` | 分析頁與圖表。只用 WPF 內建繪圖，沒有新增套件 |
| `ExplorerViewModel`、`ExplorerView.xaml` | 新增「趨勢與統計」頁籤。請求與解析問題頁註明「只依來源，不套用分析條件」 |

資料層與 003A、003B 的契約沒有修改。

## 做法

- **查詢時機**　首次開啟分析頁才查詢。來源、URL 或狀態改變時，圖與摘要一起清空重查。只改時段時圖不變，只重查摘要。在其他頁籤改變來源，回到分析頁才查。
- **框選**　滑鼠、圖上的方向鍵與桶資料表共用同一份預覽，套用後為首尾兩桶的完整 UTC 範圍。表格以 Ctrl 造成的不連續選取會補成連續範圍。
- **時段輸入**　接受 `yyyy-MM-dd HH:mm[:ss[.fffffff]]`，可用 T 分隔或以 Z 結尾。帶其他時差會提示錯誤。最大合法終點寫成 `9999-12-31 24:00:00`。
- **URL 與狀態**　共用一個「套用」按鈕，可只改其中一項，也可由標籤個別移除。URL 以原字串比對，不修剪空白。
- **圖形**　請求數與傳輸量用長條，5xx 比例與 P95 用折線。沒有樣本時長條留空、折線中斷，真正的 0 畫在底線上。有狀態條件時，請求數圖以淺色顯示背景。
- **夏令時間**　時間都附時差。圖上出現一種以上時差時，橫軸也附上。

## 驗收對照

| 編號 | 測試 | 畫面 |
| --- | --- | --- |
| C1 | `AnalysisTests.C1_C2_*`（真實檔案與 DuckDB）、`AnalysisViewModelTests.C1_*`、`Missing_values_and_real_zeros_differ`、`T_C1_*` | [首次開啟](02-analysis-1360x820.png)、[5xx](03-metric-1-1360x820.png)、[P95](03-metric-2-1360x820.png)、[送出](03-metric-3-1360x820.png)、[收到](03-metric-4-1360x820.png)、[條件標籤](10-conditions-1360x820.png)、[288 桶](17-dense-requests-1360x820.png)與[折線中斷](18-dense-latency-1360x820.png) |
| C2 | `AnalysisViewModelTests.C2_*`（含夏令時間測試時區）、`T_C2_mouse_*`、`T_C2_C4_*` | [第二分鐘](05-second-minute-1360x820.png)、[拖曳預覽](06-preview-1360x820.png)、[輸入錯誤](08-period-error-1360x820.png) |
| C3 | `AnalysisViewModelTests.C3_*`、`T_C3_*` | [查詢中](11-loading-1360x820.png)、[已取消](12-canceled-1360x820.png)、[失敗](13-failed-1360x820.png)、[空選](14-no-selection-1360x820.png)、[全缺時](15-all-missing-time-1360x820.png)、[無符合](16-no-matches-1360x820.png) |
| C4 | `T_C1_C4_*`、`T_C2_C4_*`、`T_C4_*` | 見下表 |

`T_` 開頭的測試在 `Clio.Desktop.Tests/AnalysisWindowTests.cs`，以系統滑鼠與鍵盤輸入操作真實視窗。

| 尺寸 | 分析頁 | 桶資料表 | 鍵盤框選 | 系統縮放 125% |
| --- | --- | --- | --- | --- |
| 1360 × 820 | [圖](02-analysis-1360x820.png) | [圖](04-table-1360x820.png) | [圖](06-keyboard-chart-1360x820.png) | [分析頁](sys125-02-analysis-1360x820.png)、[桶表](sys125-04-table-1360x820.png) |
| 1024 × 700 | [圖](02-analysis-1024x700.png) | [圖](04-table-1024x700.png) | [圖](06-keyboard-chart-1024x700.png) | [分析頁](sys125-02-analysis-1024x700.png)、[桶表](sys125-04-table-1024x700.png) |
| 560 × 480 | [圖](02-analysis-560x480.png) | [圖](04-table-560x480.png) | [圖](06-keyboard-chart-560x480.png) | [分析頁](sys125-02-analysis-560x480.png)、[桶表](sys125-04-table-560x480.png) |

高對比由實際執行的 Clio.exe 擷取：[已選時段](hc-2-selected.png)、[預覽](hc-3-preview.png)。只匯入一個合成檔，內容為 A 檔的四筆有效請求與 C 檔的一筆缺時請求，所以數字與其他截圖不同。

## 鍵盤步驟

1. 在頁籤列按右鍵到「趨勢與統計」，按 Tab 到圖。
2. 左右鍵移動，Home 與 End 到頭尾，Shift 加左右鍵延伸，Enter 套用，Esc 取消預覽。
3. 「桶資料表」按空白鍵展開，以上下鍵移動，Shift 延伸，Enter 套用。
4. 「編輯時段」按 Enter 開啟，輸入後按 Enter 套用，Esc 放棄。錯誤時焦點移到該欄位。
5. 「清除時段」、條件標籤與「清除分析條件」都可用 Tab 到達並以 Enter 執行。

## 重現步驟

```powershell
dotnet build Clio.slnx -c Release
dotnet test Clio.slnx -c Release --no-build
```

只看本次的畫面測試，可在 `tests/Clio.Desktop.Tests` 加上 `--filter AnalysisWindow|T_C`。執行期間請勿操作滑鼠與鍵盤，測試視窗需要在前景。

## 測試結果

[Windows Server 2025 x64](https://github.com/givemefish/Clio/actions/runs/53182687080)，Release 建置 0 警告、0 錯誤，各專案失敗皆為 0。

| 專案 | 通過 |
| --- | ---: |
| Desktop，系統縮放 100%（新增 11） | 69 |
| Desktop，系統縮放 125%，只跑篩選後的測試 | 13 |
| Presentation（新增 33） | 116 |
| Import（新增 1） | 85 |
| Application | 58 |
| Storage | 56 |

W3c 沒有修改，未執行。Windows 受測提交為 `fbdf909`，`src` 與 `tests` 和本次交付相同，只多了暫時的工作流程與腳本，執行後已移除。

### GitHub Actions 紀錄

儲存庫為公開，使用標準執行器，估計不產生費用。分支皆為 `claude/project-thread-n4opt7`，日期為 2027-01-02（台北時間）。

| 執行 | 目的 | 結果 |
| --- | --- | --- |
| [53181496254](https://github.com/givemefish/Clio/actions/runs/53181496254) | 首次畫面驗證 | 68 項中 5 項新測試失敗，原因為測試操作與摘要的輔助名稱，已修正 |
| [53182023866](https://github.com/givemefish/Clio/actions/runs/53182023866) | 複驗，加入 125% | 全部通過 |
| [53182687080](https://github.com/givemefish/Clio/actions/runs/53182687080) | 矮視窗捲動與 288 桶 | 全部通過 |

## 未驗證項目

- 朗讀程式實際讀出的內容。測試只核對輔助技術看得到的名稱與數值。
- 實體電腦上的 125% 縮放與高對比。以上都在雲端桌面執行。
- 百萬筆以上資料的畫面反應。查詢耗時見 [003B](../003b/README.md)，整體量測留給 006。
