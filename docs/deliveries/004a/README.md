# 004A 交付說明 · 來源資訊契約與匯入

**狀態**　待 Codex 驗收。依[任務書](../../tasks/004a-contracts.md)與 [004 架構](../../design/004-source-context.md)實作，兩份文件在 [PR #29](https://github.com/givemefish/Clio/pull/29)。以含 PR #28 的 `main`（`18ca1ff`）為基礎。

本階段沒有改畫面，也沒有新增套件，因此沒有截圖。可信代理的逐跳判讀屬於 004B。

## 變更摘要

| 位置 | 內容 |
| --- | --- |
| `Clio.Application/ProxySettings.cs` | IP 與 CIDR 的嚴格解析、可信代理設定的不可變快照與各項上限 |
| `Clio.Application/RequestContext.cs` | 對端、推估來源、判讀依據與未知原因，以及給 004C 的裝置與來源站點型別 |
| `Clio.Import/ContextDeriver.cs` | 每段 `#Fields` 的轉送欄位映射，在遮罩前衍生結構化值 |
| `RowMapper`、`ImportService` | 把設定快照傳入衍生步驟，並隨工作階段摘要傳回 |
| `Clio.Storage` | `requests` 新增 10 個結構化欄位，可依 `EntryKey` 回查 |
| `ImportRequest`、`SessionSummary`、`RequestDetail` | 各加一個有預設值的屬性，既有呼叫端不變 |

解析器與原始欄位的遮罩清單都沒有修改。

## 契約對照

| 規格 | 型別 | 說明 |
| --- | --- | --- |
| 設定快照 | `ProxySettings` | 只能由 `TryCreate` 建立，任何一項無效就列出全部錯誤。以內容比較，可用來判斷是否需要重新匯入 |
| CIDR | `IpText.TryParseNetwork` | 位址須為網段起點，`10.0.0.1/8` 視為輸入錯誤 |
| 位址正規化 | `IpText.TryParse` | IPv4-mapped IPv6 轉為 IPv4。拒絕 `1`、`010.0.0.1`、`[::1]:80` 這類系統會接受的寫法 |
| 來源 | `ClientOrigin` | `Direct`、`Forwarded`、`Unknown` 三種建立方式，來源、依據與原因不會矛盾 |
| 未知原因 | `OriginUnknownReason` | 對端、欄位映射、轉送值與轉送鏈各有原因 |
| 轉送鏈 | `ForwardedChain.Parse` | 回傳由左至右的位址，或整條不採用的原因 |
| 裝置 | `DeviceInfo` | 尚未判讀、缺值、未知、已辨識分開。名稱上限 40 字元 |
| 來源站點 | `RefererInfo` | 建立時拒絕帳密、路徑、查詢與片段 |
| 判讀版本 | `SessionSummary.ProxySettings` | 這次匯入採用的設定 |

| 上限 | 值 |
| --- | --- |
| 可信網段 | 256 |
| 轉送欄位映射 | 16 個，每個名稱 128 字元 |
| 轉送值 | 2048 字元 |
| 轉送鏈 | 32 個位址，不含對端 |

## 請一併確認的解讀

1. **可信對端加上有效轉送鏈，目前標示 `ChainNotEvaluated`。** 004A 只驗證轉送鏈的格式，逐跳判讀留給 004B。004B 完成後不再產生此原因。
2. **重複欄位有兩種。** 設定中的兩個欄名出現在同一段時，標示 `ForwardedFieldDuplicated`。完全同名的欄位由既有解析器拒絕，該段列入問題清單，這部分沿用 001 的行為。
3. **IIS 以 `+` 取代記錄值中的空白，** 因此拆解轉送鏈時略過位址前後的 `+`。這點來自既有經驗，未以真實 IIS 驗證。
4. **含連接埠的轉送值視為無效，** 例如 `198.51.100.9:5000`。規格把非法 IP 列為未知，而部分代理會附上連接埠。若要支援，請在 004B 補上規則。
5. **`c-ip` 的區域識別碼，** 例如 `fe80::1%12`，比對網段時略過。原始 `c-ip` 仍完整保留。
6. **設定在匯入開始時由呼叫端傳入。** 本機儲存與設定介面留給後續階段，目前程式一律使用空設定。

## 驗收對照

| 編號 | 測試 |
| --- | --- |
| A1 | `ProxySettingsTests`、`RequestContextTests.A1_*`、Import 的 `ContextTests.A1_*`：無設定、無效值、網段首尾與前後一個位址、各上限與超過一個 |
| A2 | `ContextTests.A2_each_fields_segment_*` 涵蓋重排、缺欄位與兩種重複。`A2_originals_never_reach_the_session_files` 直接搜尋暫存檔。Storage 的 `ContextTests` 核對每一種值的回查 |
| A3 | `ContextTests.A3_*`：匯入途中修改設定、取消、寫入失敗、重新匯入、兩個同名檔的來源與行號、暫存清理 |
| A4 | 見下節 |

## A4　套件選型

### User-Agent（004C）

| 方案 | 授權 | 評估 |
| --- | --- | --- |
| **自建小型規則（建議）** | 無相依 | 只需辨識常見瀏覽器、作業系統與裝置類別。順序固定、可逐條測試，規則版本隨程式發布 |
| [MyCSharp.HttpUserAgentParser](https://www.nuget.org/packages/MyCSharp.HttpUserAgentParser) 4.0.1 | MIT | 輕量，但分類與優先順序由套件決定 |
| [UAParser](https://www.nuget.org/packages/UAParser) 3.1.47 | Apache-2.0 | 規則較多。目標框架只到 .NET Standard 1.x 與 .NET Core 2.0 |
| [DeviceDetector.NET](https://www.nuget.org/packages/DeviceDetector.NET) 6.5.2.1 | Apache-2.0 | 涵蓋最廣，另帶入 LiteDB 與 YamlDotNet |

瀏覽器會[固定部分 User-Agent 內容](https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/User-agent_reduction)，例如 `Windows NT 10.0` 與 `Android 10; K`。任何方案都不能據此斷定實際的系統版本或機型，所以 004C 只應顯示作業系統名稱。測試全部使用合成字串。

### 離線 GeoIP（004D）

| 項目 | 建議 |
| --- | --- |
| 讀取套件 | [MaxMind.Db](https://www.nuget.org/packages/MaxMind.Db) 5.3.0，固定版本。Apache-2.0，在 .NET 10 沒有其他相依。以可替換介面包裝 |
| 不採用 | MaxMind.GeoIP2 6.2.0 另含網路服務用戶端，超出離線用途 |
| 資料庫 | 使用者自行下載並指定 `.mmdb`。儲存庫與安裝檔都不附資料庫 |
| 測試資料 | 自建合成資料庫，或取自 [MaxMind-DB](https://github.com/maxmind/MaxMind-DB) 的測試檔（Apache-2.0 或 MIT） |
| 部署 | 讀取套件隨程式發布，查詢全程離線 |

| 資料庫 | 授權重點 |
| --- | --- |
| [DB-IP Lite](https://db-ip.com/db/lite.php) | CC BY 4.0，須標示 DB-IP.com。提供 MMDB，每月更新。涵蓋與精度低於商業版 |
| [GeoLite](https://www.maxmind.com/en/geolite/eula) | MaxMind 條款，須標示來源。新版發布後 30 天內須停用並銷毀舊版 |

004D 顯示資料庫名稱、建置日期與來源標示，並提示授權由使用者確認。**加入 MaxMind.Db 前須由專案負責人核定。** 授權內容於 2027-01-02 查閱，此處為摘要，不是法律意見。

## 重現步驟

```powershell
dotnet build Clio.slnx -c Release
dotnet test Clio.slnx -c Release --no-build
```

只看本次新增的測試，可加上 `--filter "FullyQualifiedName~ContextTests|FullyQualifiedName~ProxySettingsTests"`。

## 測試結果

Release 建置 0 警告、0 錯誤，最終版本各專案失敗皆為 0。

| 專案 | Windows Server 2025 x64 | Ubuntu 24.04 x64，SDK 10.0.116 |
| --- | --- | --- |
| Application（新增 59） | 通過 117 | 通過 117 |
| Import（新增 18） | 通過 113 | 通過 113 |
| Storage（新增 1） | 通過 57 | 通過 56、略過 1（需要 Windows 檔案鎖定） |
| Presentation | 通過 131 | 通過 131 |
| W3c | 通過 60 | 通過 60 |
| Desktop | 通過 79 | 不適用 |

第一次 Windows 執行有 1 項 Import 測試失敗。新的遮罩測試直接讀取暫存檔，而 DuckDB 在 Windows 會獨占鎖定檔案。產品程式沒有問題，測試改為沿用 002C 的作法：所有系統都核對交給儲存層的內容，暫存檔本身只在非 Windows 搜尋。修正後只重跑 Import 專案。

### GitHub Actions 執行紀錄

| 日期（台北） | 目的 | 分支 | 結果 | 額度 |
| --- | --- | --- | --- | --- |
| 2027-01-02 12:32 | Windows 全部測試 | `claude/project-thread-ezwary` | [1 項失敗](https://github.com/givemefish/Clio/actions/runs/53248619835)，3 分 48 秒 | 公開儲存庫的標準執行器，免費。當日第 18 次 |
| 2027-01-02 12:36 | 重跑 Import | `claude/project-thread-ezwary` | [通過](https://github.com/givemefish/Clio/actions/runs/53249093464)，1 分 20 秒 | 同上，當日第 19 次 |

### 匯入耗時與暫存大小

50 萬筆合成資料，連續匯入 5 次，4 核心 Linux 容器。[量測程式](measure.cs)可重跑。

| 版本 | 耗時 | 暫存 |
| --- | --- | --- |
| `main`（`18ca1ff`） | 4.4 至 5.2 秒 | 23.7 MB |
| 004A | 5.8 至 6.8 秒 | 40.0 MB |

這份樣本的匯入時間約增加三成，每筆多用約 34 位元組。曾試過較小的整數型別並省略重複的來源位址，暫存只減少 1.3 MB，耗時沒有改善，因此維持簡單的欄位。

## 未驗證

- **真實 IIS 的自訂轉送欄位**　只用合成檔。
- **Windows 的匯入耗時**　上表只在 Linux 量測。
- **新值的畫面呈現**　屬於 004E。
