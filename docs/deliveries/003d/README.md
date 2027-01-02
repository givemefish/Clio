# 003D 交付說明 · 分組比較

**狀態**　待 Codex 驗收。依[任務書](../../tasks/003d-breakdown.md)、[操作稿](../../design/003-ux.md)與[架構](../../design/003-architecture.md)實作，以含 PR #25 的 `main`（`3c43261`）為基礎。「查看符合請求」、請求頁連動與返回留給 003E。

## 變更摘要

| 位置 | 內容 |
| --- | --- |
| `Clio.Presentation/GroupListViewModel.cs` | 分組方式、三種排序、每頁 50 組的分頁與選取 |
| `AnalysisViewModel.cs` | 套用此組、回上一步，以及「未記錄 URL」條件 |
| `SourceSelectionViewModel.cs` | 只保留指定檔案，以及整批還原勾選 |
| `Clio.Desktop/AnalysisView.xaml` | 分析頁下方的分組區 |
| `OffsetConverter.cs` | 水平捲動時讓名稱欄留在左側 |

資料層與 003A、003B 的契約沒有修改，也沒有新增套件。

## 做法

- **套用此組**　選取一列不改變條件，按下按鈕才套用。URL 組取代 URL 條件並同步輸入欄。主機或站台組只留下目前已勾選的該組檔案，來源樹一起更新。套用後範圍不會改變時按鈕停用。
- **回上一步**　每次套用記下來源、URL、狀態、時段、分組方式、排序、頁碼與該組。還原時只重查一次，並重新選取原本那一組。套用之後另外改過的條件也會一併還原。顯示時區不還原。
- **新的工作階段**　匯入成功後沒有上一步可回。匯入取消則保留。
- **分頁**　換排序、分組或任何條件都回到第一頁。換頁時先清空舊列，晚到的回應一律捨棄。只換頁、排序或分組時，圖與摘要不重查。
- **缺 URL**　顯示為「（未記錄 URL）」，套用後標籤為「URL：未記錄」，與「不限」不同。
- **長路徑**　表格截短，下方唯讀欄以原字串完整顯示，不解碼，可用鍵盤到達並捲動。
- **窄視窗**　左右鍵水平捲動表格，名稱欄固定不動。

## 驗收對照

| 編號 | 測試 | 畫面 |
| --- | --- | --- |
| D1 | `AnalysisTests.D1_D2_*`（真實檔案與 DuckDB）、`T_D1_D2_D4_*` | [第二分鐘的 /pay](02-before-url-1360x820.png)、[依主機比較](04-hosts-1360x820.png) |
| D2 | `AnalysisTests.D1_D2_*`、`D2_sites_*`、`GroupListTests.D2_*`、`T_D1_D2_D4_*` | [全時段主機](01-all-hosts-1360x820.png)、[套用 WEB02](05-narrowed-1360x820.png)、[返回 URL 分組](06-back-1360x820.png) |
| D3 | `AnalysisTests.D3_*`（134 組、三種排序）、`GroupListTests.D3_*`、`T_D3_*` | [長路徑](07-long-path-1360x820.png)、[最後一頁](08-last-page-1360x820.png) |
| D4 | `T_D1_D2_D4_*` | 見下表，URL 套用[前](02-before-url-1360x820.png)、[後](03-after-url-1360x820.png) |

`D` 開頭的狀態測試在 `Clio.Presentation.Tests/GroupListTests.cs`，`T_D` 開頭的測試在 `Clio.Desktop.Tests/GroupWindowTests.cs`，以系統鍵盤輸入操作真實視窗。

| 尺寸 | 樣本 T 第二分鐘依主機比較 | 系統縮放 125% |
| --- | --- | --- |
| 1360 × 820 | [圖](04-hosts-1360x820.png) | [圖](sys125-04-hosts-1360x820.png) |
| 1024 × 700 | [圖](04-hosts-1024x700.png) | [圖](sys125-04-hosts-1024x700.png) |
| 560 × 480 | [圖](04-hosts-560x480.png)、[捲到最右](09-scrolled-right-560x480.png)、[返回後](06-back-560x480.png) | [圖](sys125-04-hosts-560x480.png)、[捲到最右](sys125-09-scrolled-right-560x480.png) |

[高對比](hc-2-groups.png)由實際執行的 Clio.exe 擷取，只匯入一個合成檔，所以數字與樣本 T 不同。

## 鍵盤步驟

1. Tab 到 URL、主機或站台，按空白鍵切換。排序以上下鍵選擇。
2. Tab 進入表格會選取第一組，上下鍵換列，左右鍵水平捲動。
3. 「套用此組」按 Enter，焦點移到「回上一步」。
4. 「回上一步」按 Enter，焦點回到原本套用的那一組。
5. 上一頁與下一頁到底時，焦點移到另一個按鈕。

## 重現步驟

```powershell
dotnet build Clio.slnx -c Release
dotnet test Clio.slnx -c Release --no-build
```

只看本次的畫面測試，可在 `tests/Clio.Desktop.Tests` 加上 `--filter FullyQualifiedName~T_D`。執行期間請勿操作滑鼠與鍵盤，測試視窗需要在前景。

## 測試結果

[Windows Server 2025 x64](https://github.com/givemefish/Clio/actions/runs/53232135019)，Release 建置 0 警告、0 錯誤，各專案失敗與略過皆為 0。

| 專案 | 通過 |
| --- | ---: |
| Desktop，系統縮放 100%（新增 5） | 74 |
| Desktop，系統縮放 125%，只跑 `T_D` | 5 |
| Presentation（新增 9） | 125 |
| Import（新增 5） | 90 |
| Application | 58 |
| Storage | 56 |

W3c 沒有修改，未執行。Windows 受測提交為 `fd5fa27`，`src` 與 `tests` 和本次交付相同，只多了暫時的工作流程與腳本，執行後已移除。

### GitHub Actions 紀錄

儲存庫為公開，使用標準執行器，估計不產生費用。分支皆為 `claude/project-thread-n4opt7`，日期為 2027-01-02（台北時間），當日累計 15 次。

| 執行 | 目的 | 結果 |
| --- | --- | --- |
| [53230187738](https://github.com/givemefish/Clio/actions/runs/53230187738) | 首次畫面驗證 | 3 項失敗，測試對來源標籤的預期寫錯 |
| [53230826639](https://github.com/givemefish/Clio/actions/runs/53230826639) | 加入固定名稱欄 | 3 項失敗，測試沒有計入標題列 2 DIP 的內距 |
| [53231326665](https://github.com/givemefish/Clio/actions/runs/53231326665) | 複驗 | 3 項失敗，測試找到匯入畫面的同名按鈕 |
| [53231936019](https://github.com/givemefish/Clio/actions/runs/53231936019) | 只跑這 3 項，記錄焦點 | 依設計失敗並輸出紀錄，確認上述原因 |
| [53232135019](https://github.com/givemefish/Clio/actions/runs/53232135019) | 按鈕改名後完整驗證 | 全部通過 |

## 未驗證項目

- 朗讀程式實際讀出的內容。
- 實體電腦上的 125% 縮放與高對比。以上都在雲端桌面執行。
- 大量分組的畫面反應。查詢耗時見 [003B](../003b/README.md)，整體量測留給 006。
