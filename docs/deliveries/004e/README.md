# 004E 交付說明 · 明細介面與整體驗收

**狀態**　待 Codex 驗收。依[任務書](../../tasks/004e-desktop.md)與 [004 架構](../../design/004-source-context.md)實作，以含 PR #33 的 `main`（`71ba9f3`）為基礎。這是 004 的最後一個階段，沒有新增套件。

## 變更摘要

| 位置 | 內容 |
| --- | --- |
| `DetailViewModel.cs`、`SourceText.cs` | 明細新增「來源與裝置 · 推估」，每一種缺值、未知、停用與錯誤各有文字 |
| `ExplorerViewModel.cs` | 開啟明細時查詢位置，捨棄晚到的結果。更換或停用資料庫時更新開啟中的明細 |
| `SettingsView.xaml`、`SettingsViewModel.cs` | 工具列新增「來源設定」畫面 |
| `ProxySettingsViewModel.cs` | 可信網段與轉送欄位的驗證、加入、移除與損壞時重建 |
| `GeoDatabaseViewModel.cs`、`JsonGeoSettingsStore.cs` | 地理資料庫的選擇、替換、取消、停用，以及啟動時重新載入 |
| `ShellViewModel.cs`、`App.xaml.cs` | 組裝，並提示設定變更須重新匯入 |

解析、判讀規則與暫存格式都沒有修改。

## 做法

- **明細**　既有的欄位、遮罩與複製限制不變。有位置時一併顯示資料庫類型、建置日期與授權要求的來源標示。
- **代理設定**　加入或移除時先驗證，再立即儲存。儲存失敗時清單維持原狀。
- **重新匯入的提示**　目前結果採用的設定與已儲存的不同時，明細、設定畫面與通知列都會說明。改回相同設定就不再提示。取消或失敗的匯入保留原結果與提示。
- **地理資料庫**　更換後明細立即更新，不需重新匯入。檔案無效或取消載入時沿用原本的資料庫。
- **設定畫面開啟期間**　不能開檔、拖放或匯入，避免匯入途中變更設定。Esc 或「返回」關閉，原本的選取與捲動位置不變。

## 請一併確認的解讀

1. **記住資料庫的位置。** 啟用後把檔案路徑存於 `%LOCALAPPDATA%\Clio\geoip.json`，下次啟動時在背景載入。停用會刪除這個檔案。任務書只要求選擇與停用，沒有提到是否記住。
2. **沒有「儲存」按鈕。** 按下「加入」或「移除」就是明確儲存，因此沒有尚未儲存的狀態。
3. **保留原有的「用戶端 IP」。** 它是未經整理的 `c-ip`，與新區塊的「對端 IP」在一般情況下相同。

## 驗收對照

`SourceDetailTests` 在 `Clio.Import.Tests`，使用真實的匯入、DuckDB 與資料庫讀取。`S_E1_E3_*` 在 `Clio.Desktop.Tests/SourceWindowTests.cs`，以系統鍵盤操作。

| 編號 | 測試 | 畫面 |
| --- | --- | --- |
| E1 | `E1_*`：可信與偽造代理、未知裝置、缺值、私有與保留網段，依行號核對。所有未知原因與位置狀態的文字都不同 | [可信代理](04-proxied-1360x820.png)、[偽造](05-forged-1360x820.png)、[未知](06-unknown-1360x820.png) |
| E2 | `E2_*`：驗證、移除、損壞、儲存失敗、重新匯入提示、取消與失敗的匯入。資料庫的選擇、替換、無效檔案、取消、停用與重新啟動 | [設定](03-settings-1360x820.png)、[輸入無效](01-invalid-1360x820.png)、[停用後](07-disabled-1360x820.png)、[提示重新匯入](08-outdated-1360x820.png) |
| E3 | `S_E1_E3_*`：三種尺寸與 125%，含焦點、可讀名稱與剪貼簿 | 見下表 |
| E4 | `E4_*`：換列、更換資料庫與關閉明細後的晚到結果。002 與 003 的既有測試全部重跑 | |

| 尺寸 | 設定 | 明細 | 系統縮放 125% |
| --- | --- | --- | --- |
| 1360 × 820 | [圖](03-settings-1360x820.png) | [圖](04-proxied-1360x820.png) | [設定](sys125-03-settings-1360x820.png)、[明細](sys125-04-proxied-1360x820.png) |
| 1024 × 700 | [圖](03-settings-1024x700.png) | [圖](04-proxied-1024x700.png) | [設定](sys125-03-settings-1024x700.png)、[明細](sys125-04-proxied-1024x700.png) |
| 560 × 480 | [圖](03-settings-560x480.png)、[資料庫](02-database-560x480.png) | [圖](04-proxied-560x480.png) | [設定](sys125-03-settings-560x480.png)、[明細](sys125-04-proxied-560x480.png) |

高對比由實際執行的 Clio.exe 擷取：[設定](hc-1-settings.png)、[系統選檔視窗](hc-0-dialog.png)、[已啟用](hc-2-database.png)、[明細](hc-3-detail.png)、[檔案遺失後啟動](hc-4-missing.png)。

### 004 A 至 E 對照

| 階段 | 證據 |
| --- | --- |
| 004A 契約與遮罩 | [交付](../004a/README.md)、PR #30 |
| 004B 可信代理判讀 | [交付](../004b/README.md)、PR #31 |
| 004C 裝置與來源頁 | [交付](../004c/README.md)、PR #32 |
| 004D 離線位置 | [交付](../004d/README.md)、PR #33 |
| 004E 明細與整體驗收 | 本文件 |

## 實測與模擬

| 項目 | 方式 |
| --- | --- |
| 鍵盤流程 | 雲端 Windows 的系統鍵盤輸入，操作真實視窗、真實匯入與 DuckDB。轉送欄位的文字由程式填入 |
| 選檔 | 視窗測試由程式回傳路徑。高對比那次使用真正的系統選檔視窗 |
| 地理資料庫 | 合成檔，位置全部是虛構的 |
| 晚到的查詢 | 包裝真實的查詢，延後回應並忽略取消 |
| 125% 與高對比 | 切換雲端 Windows 的系統設定，不是實體螢幕 |
| 輔助工具名稱 | 核對 UI Automation 可讀的名稱，沒有實際朗讀 |

## 重現步驟

```powershell
dotnet build Clio.slnx -c Release
dotnet test Clio.slnx -c Release --no-build
```

只看本次新增的測試，可在 `tests/Clio.Import.Tests` 加上 `--filter FullyQualifiedName~SourceDetailTests`，在 `tests/Clio.Desktop.Tests` 加上 `--filter FullyQualifiedName~S_E1_E3`。視窗測試執行期間請勿操作滑鼠與鍵盤。

## 測試結果

Release 建置 0 警告、0 錯誤，各專案失敗皆為 0。

| 專案 | [Windows Server 2025 x64](https://github.com/givemefish/Clio/actions/runs/53271008269) | Ubuntu 24.04 x64 |
| --- | --- | --- |
| Desktop（新增 3） | 通過 82 | 不適用 |
| Import（新增 10） | 通過 242 | 通過 242 |
| Presentation | 通過 131 | 通過 131 |
| Application | 通過 117 | 通過 117 |
| W3c | 通過 60 | 通過 60 |
| Storage | 通過 57 | 通過 56、略過 1（需要 Windows 檔案鎖定） |
| GeoIp | 通過 47 | 通過 47 |

系統縮放 125% 只跑名稱含 `S_E` 的 7 項視窗測試，全部通過。受測的 `src` 與 `tests` 和本次交付相同，只多了暫時的工作流程與腳本。

### GitHub Actions 執行紀錄

分支皆為 `claude/project-thread-ezwary`，日期為 2027-01-02（台北時間）。使用公開儲存庫的標準執行器，免費。

| 時間 | 目的 | 結果 | 當日次數 |
| --- | --- | --- | --- |
| 16:08 | 新增的視窗測試、125%、高對比 | [未通過](https://github.com/givemefish/Clio/actions/runs/53270261878)，2 分 46 秒。測試把已隱藏的按鈕算成輔助工具可見，改為核對控制項檢視後通過，產品程式沒有修改 | 第 23 次 |
| 16:12 | 同上，重驗並擷取截圖 | [通過](https://github.com/givemefish/Clio/actions/runs/53270634253)，2 分 49 秒 | 第 24 次 |
| 16:15 | Windows 全部測試 | [通過](https://github.com/givemefish/Clio/actions/runs/53271008269)，4 分 7 秒 | 第 25 次 |

## 未驗證

- **真實的 GeoLite 與 DB-IP 檔案**，以及真實 IIS 與代理產生的轉送欄位。
- 朗讀程式實際讀出的內容。
- 實體電腦上的 125% 縮放與高對比。
