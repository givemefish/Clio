# 004C 交付說明 · 裝置與來源頁資訊

**狀態**　待 Codex 驗收。依[任務書](../../tasks/004c-device.md)與 [004 架構](../../design/004-source-context.md)實作，以含 PR #31 的 `main`（`a49b21a`）為基礎。採用 004A 建議的自建規則，沒有新增套件，也沒有改畫面。

## 變更摘要

| 位置 | 內容 |
| --- | --- |
| `IDeviceDetector` | 可替換的裝置判讀介面，含規則版本。由 `ImportService` 的建構參數傳入 |
| `RuleDeviceDetector` | 內建規則，**版本 1** |
| `RefererParser` | 只取出 http/https 的 scheme、host 與非預設 port |
| `ContextDeriver` | 在遮罩前判讀 `cs(User-Agent)` 與 `cs(Referer)`。同一檔案內重複的 User-Agent 只判讀一次 |
| `SessionSummary.DeviceRulesVersion` | 這次匯入採用的規則版本 |

004A 已建立儲存欄位，本次沒有修改資料表。

## User-Agent 規則（版本 1）

依下列順序判斷，每組採用第一個相符的項目。比對不分大小寫，且須由字首開始。

1. **Bot**　以 bot、spider、crawler 結尾的字，以及常見的監測服務與程式用戶端，例如 curl 和 python-requests。Bot 常模擬一般瀏覽器，因此不記錄它宣告的瀏覽器與作業系統。
2. **作業系統**　Windows Phone、iPadOS、iOS、Android、ChromeOS、Tizen、Windows、macOS、Linux。
3. **類別**　Android 有 `Mobile` 為手機，沒有則為平板。電視不歸類。
4. **瀏覽器**　LINE、Facebook、Edge、Opera、Samsung Internet、Vivaldi、Yandex、UC Browser、Internet Explorer、Firefox、Chrome、Chromium、Safari。較特定的名稱在前，因為多數瀏覽器也宣告 Chrome 與 Safari。

只保存規則中的固定名稱，不保存版本號碼，也不會保存 User-Agent 的任何片段。全部無法辨識或超過 2048 字元時為未知，欄位缺少或 `-` 為缺值。

## Referer 規則

- 帳密、路徑、查詢與片段一律捨棄，不論長度。
- 其他 scheme、含反斜線或跳脫字元的 host、無效 port、超過 253 字元的 host 均為未知。
- `http://1/` 這類會被系統改寫成其他 IP 的寫法為未知。
- 非 ASCII 的 host 為未知。瀏覽器送出的是已轉換的 `xn--` 寫法，可正常保留。

## 已知限制

- User-Agent 由用戶端自行填寫，結果都是推估，不代表真實裝置。
- iPad 的 Safari 預設以桌面網站模式瀏覽，會宣告為 Mac，因此判為 macOS 桌面。
- 瀏覽器[固定部分內容](https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/User-agent_reduction)，無法區分 Windows 10 與 11，所以只記錄作業系統名稱。
- Brave 等與 Chrome 宣告相同的瀏覽器判為 Chrome。
- 只讀取 IIS 的標準欄名，不支援以自訂欄名記錄的 User-Agent 或 Referer。

## 驗收對照

測試在 `Clio.Import.Tests` 的 `DeviceTests`。

| 編號 | 測試 |
| --- | --- |
| C1 | `C1_*`：桌面 11 種、手機與平板 14 種、bot 9 種、電視 2 種、未知 5 種，以及長度上限。每個已辨識的例子另以 `+` 取代空白、全大寫與全小寫各測一次 |
| C2 | `C2_*`：15 種合法與 23 種無法採用的寫法、50 萬字元的路徑與 host、2 萬組固定種子的特殊字元組合 |
| C3 | `C3_*`：缺欄位、每段重排、欄名大小寫、未知值、依行號回查、取消後保留舊結果、替換判讀實作 |
| 遮罩 | `ContextTests.A2_originals_*` 已加入可辨識的 Referer，核對交給儲存層的內容。暫存檔本身在非 Windows 核對 |

## 重現步驟

```powershell
dotnet build Clio.slnx -c Release
dotnet test Clio.slnx -c Release --no-build
```

只看本次新增的測試，可加上 `--filter FullyQualifiedName~DeviceTests`。

## 測試結果

Release 建置 0 警告、0 錯誤，各專案失敗皆為 0。

| 專案 | [Windows Server 2025 x64](https://github.com/givemefish/Clio/actions/runs/53259595146) | Ubuntu 24.04 x64，SDK 10.0.116 |
| --- | --- | --- |
| Import（新增 85） | 通過 232 | 通過 232 |
| Application | 通過 117 | 通過 117 |
| Storage | 通過 57 | 通過 56、略過 1（需要 Windows 檔案鎖定） |
| Presentation | 通過 131 | 通過 131 |
| W3c | 通過 60 | 通過 60 |
| Desktop | 通過 79 | 不適用 |

### GitHub Actions 執行紀錄

| 日期（台北） | 目的 | 分支 | 結果 | 額度 |
| --- | --- | --- | --- | --- |
| 2027-01-02 14:22 | Windows 全部測試 | `claude/project-thread-ezwary` | [通過](https://github.com/givemefish/Clio/actions/runs/53259595146)，3 分 40 秒 | 公開儲存庫的標準執行器，免費。當日第 21 次 |

## 匯入耗時

以 [004A 的量測程式](../004a/measure.cs)重跑 50 萬筆、5 次，4 核心 Linux 容器。

| 版本 | 耗時 | 暫存 |
| --- | --- | --- |
| 004B | 6.0 至 7.8 秒 | 40.2 MB |
| 004C | 6.6 至 7.4 秒 | 36.6 MB |

樣本的 User-Agent 全部相同，沒有量測大量相異值的情況。

## 未驗證

- **真實流量的辨識率**　只用依常見格式合成的字串。
- **Windows 的匯入耗時**　只在 Linux 量測。
