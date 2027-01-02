# 004D 交付說明 · 離線 IP 地理資訊

**狀態**　待 Codex 驗收。依[任務書](../../tasks/004d-geoip.md)與 [004 架構](../../design/004-source-context.md)實作，以含 PR #32 的 `main`（`530fcd0`）為基礎。

**套件核定**　專案負責人於 2027-01-02 核定 MaxMind.Db 5.3.0（Apache-2.0，在 .NET 10 沒有其他相依）。版本固定為 `[5.3.0]`，只有 `Clio.GeoIp` 使用。

## 變更摘要

| 位置 | 內容 |
| --- | --- |
| `Clio.Application/GeoLocation.cs` | 可替換的 `IGeoLocator`、查詢狀態、資料庫資訊與授權提示 |
| `Clio.GeoIp`（新專案） | `MmdbLocator` 讀取 MaxMind DB 格式，`AddressRanges` 分類私有與保留網段 |
| `tests/Clio.GeoIp.Tests`（新專案） | 測試與 `MmdbWriter` 合成資料庫產生程式 |

查詢在檢視單筆明細時才進行，不在匯入時進行，也不寫入暫存。因此更換資料庫不需重新匯入，沒有資料庫也不影響匯入與其他欄位。

**本階段還沒有接到程式畫面。** 檔案選擇、記住選擇的檔案、停用按鈕與明細顯示都屬於 004E，任務書把這些列在 E1 與 E2。

## 行為

- **啟用**　驗證格式、版本與類型，並試讀前 1000 筆。通過後才取代使用中的資料庫，失敗或取消時沿用原本的。
- **檔案**　整個讀入記憶體後立即關閉，使用者可隨時更新或刪除檔案。上限 1 GB。
- **授權提示**　依檔案宣告的類型辨識 GeoLite、GeoIP 與 DB-IP Lite，提供來源標示與條款重點。其他資料庫沒有提示，須由使用者自行確認。
- **結果**　國家代碼、國家名稱與第一層行政區，名稱採用資料庫的英文。不讀取城市與座標。

| 狀態 | 情況 |
| --- | --- |
| `Disabled` | 沒有啟用資料庫 |
| `SourceUnknown` | 判讀後的來源未知。不會改查對端 |
| `InvalidAddress` | `c-ip` 不是有效的 IP |
| `PrivateAddress` | 私有網段，含 IPv6 的 `fc00::/7` |
| `ReservedAddress` | 本機、連結本機、文件範例、電信業者共用、群播、Teredo 與 6to4 等 |
| `NotFound` | 沒有這個位址，或沒有國家與地區 |
| `Failed` | 資料庫內容損壞 |
| `Found` | 找到位置 |

## 請一併確認的解讀

1. **命中的測試使用公開網段的位址。** 總任務要求使用保留測試位址，但規格也要求保留網段不查詢，兩者無法同時用於命中案例。測試改用 `1.2.3.0/24` 等位址，位置全為虛構，也不連外。
2. **只接受類型名稱含 Country 或 City 的資料庫。** 其他類型，例如 ASN，會回報不支援。

## 驗收對照

| 編號 | 測試（`MmdbLocatorTests`） |
| --- | --- |
| D1 | `D1_*`：預設停用、版本與授權資訊、拒絕其他類型與版本。`Clio.GeoIp` 與讀取套件都沒有參考名稱解析、通訊端或 HTTP 組件 |
| D2 | `D2_*`：26 個無位置的位址，含各網段邊界。每一種未知原因都不會改查對端 |
| D3 | `D3_*`：IPv4、IPv6、無匹配、只有 IPv4 的資料庫、截斷與空白檔案、單筆損壞、2000 份隨機損壞的檔案、移除與重新載入、讀取途中取消、切換時同時查詢 |

測試以獨占方式重新開啟檔案，確認啟用、失敗與取消後都沒有遺留控制代碼。

## 重現步驟

```powershell
dotnet build Clio.slnx -c Release
dotnet test Clio.slnx -c Release --no-build
dotnet run -c Release docs/deliveries/004d/measure.cs -- create geo.mmdb
dotnet run -c Release docs/deliveries/004d/measure.cs -- geo.mmdb
```

## 測試結果

Release 建置 0 警告、0 錯誤，各專案失敗皆為 0。

| 專案 | [Windows Server 2025 x64](https://github.com/givemefish/Clio/actions/runs/53266475981) | Ubuntu 24.04 x64 |
| --- | --- | --- |
| GeoIp（新增 47） | 通過 47 | 通過 47 |
| Import | 通過 232 | 通過 232 |
| Application | 通過 117 | 通過 117 |
| Storage | 通過 57 | 通過 56、略過 1（需要 Windows 檔案鎖定） |
| Presentation | 通過 131 | 通過 131 |
| W3c | 通過 60 | 通過 60 |
| Desktop | 通過 79 | 不適用 |

### GitHub Actions 執行紀錄

| 日期（台北） | 目的 | 分支 | 結果 | 額度 |
| --- | --- | --- | --- | --- |
| 2027-01-02 15:30 | Windows 全部測試 | `claude/project-thread-ezwary` | [通過](https://github.com/givemefish/Clio/actions/runs/53266475981)，3 分 49 秒 | 公開儲存庫的標準執行器，免費。當日第 22 次 |

## 查詢耗時與記憶體

4 核心 Linux 容器，52.3 MB 的合成資料庫，含約 583 萬個 /24 網段，每輪隨機查詢 20 萬次。

| 項目 | 結果 |
| --- | --- |
| 啟用 | 30 ms（檔案已在系統快取） |
| 每次查詢 | 2.5 至 2.7 µs |
| 使用中的記憶體 | 增加 53 MB，約等於檔案大小 |
| 停用後 | 增加 1 MB |

## 未驗證

- **真實的 GeoLite 與 DB-IP 檔案**　只用合成資料庫，沒有下載任何真實資料庫。
- **Windows 的耗時與記憶體**　只在 Linux 量測。
