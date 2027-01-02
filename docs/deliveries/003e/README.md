# 003E 交付說明 · 回查與整體驗收

**狀態**　待 Codex 驗收。依[任務書](../../tasks/003e-drilldown.md)、[操作稿](../../design/003-ux.md)與[架構](../../design/003-architecture.md)實作，以含 PR #27 的 `main`（`3f4c250`）為基礎。這是 003 的最後一個階段。

## 變更摘要

| 位置 | 內容 |
| --- | --- |
| `Clio.Presentation/ExplorerViewModel.cs` | 請求頁套用分析條件、符合筆數、取消查詢與返回 |
| `AnalysisViewModel.cs` | 「查看符合請求」與條件改變的通知 |
| `Clio.Desktop/ExplorerView.xaml` | 請求頁上方的條件列 |
| `AnalysisView.xaml` | 「查看符合請求」按鈕 |

資料層與 003A、003B 的契約沒有修改，也沒有新增套件。

## 做法

- **查看符合請求**　以已套用的條件開啟請求頁，尚未套用的輸入不列入。分析頁的條件、圖、分組頁碼與選取都留在原處，返回時不重查，焦點回到這個按鈕。
- **條件列**　可逐項移除、全部清除或返回分析。由頁籤切換到請求頁時，有條件才顯示。由「查看符合請求」開啟時，清除條件後仍可返回。
- **筆數**　請求頁籤顯示符合筆數，尚未查出時為「…」。解析問題只依來源，在該頁改來源時另查一次摘要，補上請求頁籤的筆數。
- **沒有條件時**　使用 002 原本的查詢、排序與總數。
- **取消**　套用條件的查詢進行中可取消，再按重試。
- **矮視窗**　560 × 480 時條件列與清單一起捲動，清單至少保留 150 DIP。捲到清單時條件列會離開畫面，下方仍顯示「已套用分析條件」。

## 驗收對照

| 編號 | 測試 | 畫面 |
| --- | --- | --- |
| E1 | `DrilldownTests.E1_*`（真實檔案與 DuckDB）、`MatchListTests.E1_*`、`T_E1_E4_*` | [查看前](01-before-1360x820.png)、[明細](02-detail-1360x820.png)、[Esc 回原列](03-matches-1360x820.png)、[返回分析](04-returned-1360x820.png)、[只限 WEB02](05-web02-1360x820.png) |
| E2 | `DrilldownTests.E2_*`（三個檔案、600 筆同時間、450 筆符合）、`MatchListTests.E2_*` | [清除條件後](09-plain-list-1360x820.png) |
| E3 | `DrilldownTests.E3_*`、`MatchListTests.E3_*`、`T_E3_*`，以及既有的遮罩與剪貼簿測試 `DetailWindowTests.E3_*` | [查詢中](06-loading-1360x820.png)、[已取消](07-canceled-1360x820.png)、[無符合](08-no-matches-1360x820.png) |
| E4 | `T_E1_E4_*`，由 Ctrl+O 到返回分析 | 見下表 |
| E5 | [measure.cs](measure.cs) | 見「效能量測」 |

`MatchListTests.cs` 在 `Clio.Presentation.Tests`，`T_E` 開頭的測試在 `Clio.Desktop.Tests/DrilldownWindowTests.cs`。

| 尺寸 | 明細 | 符合請求 | 返回分析 | 系統縮放 125% |
| --- | --- | --- | --- | --- |
| 1360 × 820 | [圖](02-detail-1360x820.png) | [圖](03-matches-1360x820.png) | [圖](04-returned-1360x820.png) | [明細](sys125-02-detail-1360x820.png)、[符合](sys125-03-matches-1360x820.png) |
| 1024 × 700 | [圖](02-detail-1024x700.png) | [圖](03-matches-1024x700.png) | [圖](04-returned-1024x700.png) | [明細](sys125-02-detail-1024x700.png)、[符合](sys125-03-matches-1024x700.png) |
| 560 × 480 | [圖](02-detail-560x480.png) | [圖](03-matches-560x480.png)、[已取消](07-canceled-560x480.png) | [圖](04-returned-560x480.png) | [明細](sys125-02-detail-560x480.png)、[符合](sys125-03-matches-560x480.png) |

高對比由實際執行的 Clio.exe 擷取：[符合請求](hc-2-matches.png)、[明細](hc-3-detail.png)。只匯入一個合成檔，所以數字與樣本 T 不同。

### A 至 E 對照

| 階段 | 證據 |
| --- | --- |
| 003A 契約與分桶 | [交付](../003a/README.md)、PR #18 |
| 003B 查詢與分頁 | [交付](../003b/README.md)、PR #22 |
| 003C 趨勢與框選 | [交付](../003c/README.md)、PR #25 |
| 003D 分組比較 | [交付](../003d/README.md)、PR #27 |
| 003E 回查與整體驗收 | 本文件 |

## 實測與模擬

| 項目 | 方式 |
| --- | --- |
| 鍵盤流程 | 雲端 Windows 桌面的系統鍵盤輸入，操作真實視窗、真實匯入與 DuckDB |
| 選檔 | 測試以程式回傳路徑。高對比那次使用真正的系統檔案對話方塊 |
| 主機與站台名稱 | 測試由程式填入確認表，填寫的鍵盤操作屬於 002 的測試 |
| 查詢延遲 | 包裝真實查詢，延後回應並忽略取消，模擬晚到的結果 |
| 匯入失敗 | 在寫入時擲出儲存例外 |
| 125% 與高對比 | 切換雲端 Windows 的系統設定，不是實體螢幕 |
| 輔助工具名稱 | 核對 UI Automation 可讀的名稱，沒有實際朗讀 |

## 鍵盤步驟

1. Ctrl+O 選檔，Enter 開始匯入。
2. Shift+Tab 到頁籤列，按右鍵到「趨勢與統計」。
3. Tab 到圖，左右鍵移到時段，Enter 套用。Shift+Tab 到「只看 5xx」，按 Enter。
4. 選擇分組並套用後，到「查看符合請求」按 Enter，焦點移到清單。
5. 上下鍵選列，Enter 看明細，Esc 回原列。
6. Shift+Tab 到「返回分析」，按 Enter。

## 效能量測

[measure.cs](measure.cs) 產生 100 萬筆合成請求：8 個檔案共 52 MiB、4 台主機、20,000 條 URL，分布於 24 小時。約 2% 為 5xx，1% 缺時，1% 缺狀態，5% 缺耗時。環境為 GitHub 標準執行器，Windows Server 2025、AMD EPYC 9V45（4 個邏輯處理器）、16 GB 記憶體。

同一程序內重新匯入 3 次，每次匯入後先量首次，再重複 10 次。首次查詢時資料可能仍在記憶體中，不代表重新開機後的冷啟動。計時從操作開始到畫面資料就緒，不含 WPF 繪圖。

| 操作 | 首次（3 次，ms） | 其後 30 次中位數 | 最大 |
| --- | --- | ---: | ---: |
| 首次可用圖表 | 100、73、75 | 72 | 82 |
| 圖、摘要與主機分組都完成 | 111、73、75 | 72 | 82 |
| 改依 URL 分組 | 29、23、21 | 24 | 29 |
| 1 小時內套用 5xx 到請求首頁 | 15、14、13 | 14 | 16 |
| 取消到資料庫查詢全部結束 | 13、10、5 | 1 | 10 |

| README 的既有目標 | 本次 |
| --- | --- |
| 百萬筆篩選，套用條件到首頁低於 500 ms | 最大 16 ms，不含繪圖，且只量一種條件 |
| 取消在 1 秒內生效 | 分析查詢最大 13 ms。匯入取消沒有重新量測 |
| 千萬筆統計低於 2 秒 | 未量測，不由百萬筆推估 |

匯入本身需 12.1 至 15.3 秒，包含解析、遮罩與寫入，不能與「原始 W3C 解析」目標直接比較。

## 重現步驟

```powershell
dotnet build Clio.slnx -c Release
dotnet test Clio.slnx -c Release --no-build
dotnet run -c Release docs/deliveries/003e/measure.cs -- 1000000 3
```

只看本次的畫面測試，可在 `tests/Clio.Desktop.Tests` 加上 `--filter FullyQualifiedName~T_E`。執行期間請勿操作滑鼠與鍵盤，測試視窗需要在前景。

## 測試結果

[Windows Server 2025 x64](https://github.com/givemefish/Clio/actions/runs/53244614040)，Release 建置 0 警告、0 錯誤，各專案失敗與略過皆為 0。

| 專案 | 通過 |
| --- | ---: |
| Desktop，系統縮放 100%（新增 5） | 79 |
| Desktop，系統縮放 125%，只跑 `T_E` | 5 |
| Presentation（新增 6） | 131 |
| Import（新增 5） | 95 |
| Application | 58 |
| Storage | 56 |

W3c 沒有修改，未執行。Windows 受測提交為 `d6fefb2`，`src` 與 `tests` 和本次交付相同，只多了暫時的工作流程與腳本，執行後已移除。

既有測試有三處預期跟著改變：請求頁籤改為符合筆數（`D1_D2_*`、`T_D1_D2_D4_*`），沒有條件時不再顯示「只依來源」（`T_C1_C4_*`）。

### GitHub Actions 紀錄

儲存庫為公開，使用標準執行器，估計不產生費用。分支皆為 `claude/003e-drilldown-17988616542857`，日期為 2027-01-02（台北時間），當日累計 17 次。

| 執行 | 目的 | 結果 |
| --- | --- | --- |
| [53244614040](https://github.com/givemefish/Clio/actions/runs/53244614040) | 完整驗證、125%、高對比與截圖 | 全部通過 |
| [53245137561](https://github.com/givemefish/Clio/actions/runs/53245137561) | 百萬筆操作耗時 | 完成 |

## 未驗證項目

- 朗讀程式實際讀出的內容。
- 實體電腦上的 125% 縮放與高對比。
- WPF 繪圖時間、百萬筆以上的資料與重新開機後的冷啟動，留給 006。
