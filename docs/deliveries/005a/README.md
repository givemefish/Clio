# 005A 交付說明 · 匯出契約與預覽投影

**狀態**　待 Codex 驗收。依[任務書](../../tasks/005a-contracts.md)與 [005 架構](../../design/005-export.md)實作，以含 PR #35 的 `main`（`c369461`）為基礎。

本階段沒有畫面、沒有寫檔，也沒有新增套件。

## 變更摘要

| 位置 | 內容 |
| --- | --- |
| `Clio.Application/Export.cs` | 匯出範圍、已驗證的要求、有界預覽與查詢介面 |
| `Clio.Application/ExportColumns.cs` | 固定欄位清單、型別、敏感類別與預設選取 |
| `Clio.Application/ExportProjection.cs` | 預覽與後續輸出共用的投影 |
| `Clio.Application/ExportJob.cs` | 目的檔、進度、結果與 `IExportService` 的責任。只有契約，005B 實作 |
| `Clio.Storage` | `DuckDbSessionStore` 實作 `IExportQueryService`。新增的查詢不讀取原始欄位與原始 `c-ip`，條件與排序和 003 共用 |

## 欄位清單

標題固定為下列英文名稱，輸出順序與下表相同，不受選取順序影響。

| 資料集 | 預設選取 | 預設不選 |
| --- | --- | --- |
| 請求 | `source_id` `environment` `host` `site` `file_name` `line_number` `time_utc` `method` `uri_stem` `status` `sub_status` `win32_status` `time_taken_ms` `bytes_sent` `bytes_received` | `peer_ip` `source_ip` `origin_evidence` `origin_unknown_reason` `device_state` `browser` `operating_system` `device_kind` `referer_state` `referer_site` |
| 解析問題 | `source_id` `environment` `host` `site` `file_name` `line_number` `issue_kind` `issue_field` | 無 |

## 安全考量

- 欄位只能從列舉選取，沒有自訂欄名。投影不讀取 `RequestDetail.Fields` 與 `ClientIp`，匯出查詢也不選取這兩項。
- `c-ip` 可能是無效的任意文字，因此只輸出經過驗證的 `peer_ip`。無效時為缺值，原因寫在 `origin_unknown_reason`。
- `issue_field` 只輸出解析器會檢查的六個數值欄名，其他名稱視為缺值。
- 檔名、URI、IP 與來源衍生資訊各有敏感類別，供 005D 顯示提示。首版不提供 IP 匿名化。
- URI stem 依 002 的遮罩規則原樣輸出，路徑本身仍可能含個資。

## 取消、目的檔與工作階段的責任

| 情況 | 責任 |
| --- | --- |
| 取消權杖 | 隨每次呼叫傳入，不存放在要求中，取消後可用同一份要求重試 |
| 目的檔 | `ExportDestination` 先以路徑文字排除輸入 Log 與工作階段暫存。連結、別名與 `\\?\` 寫法由 005B 在寫入前以實際檔案再核對 |
| 覆寫 | 未確認覆寫而檔案存在時，回報失敗且不改動原檔 |
| 寫入 | 005B 先寫同目錄暫存檔，關閉後才取代。取消或失敗時保留原檔並清理，清理失敗以 `LeftoverPath` 提示 |
| 釋放工作階段 | 呼叫端先取消匯出並等待結束，再釋放。讀取期間釋放時，讀取以取消結束。釋放後再讀取則擲出 `InvalidOperationException` |

## 請一併確認的解讀

1. **`device_state` 與 `referer_state`**　規格未列出。004 要求缺值與未知分開，單靠空白的瀏覽器或站點無法分辨，因此加入，預設不選。
2. **來源識別**　包含來源 ID、環境、主機與站台，同名檔案可用 `source_id` 分辨。
3. **判讀依據等類別**　輸出固定英文代碼，例如 `direct_peer`，不隨介面語言改變。
4. **預覽上限**　每次最多 100 列，筆數為全部符合列。
5. **空的來源集合**　視為有效要求，結果為 0 筆。

## 驗收對照

| 編號 | 測試 |
| --- | --- |
| A1 | `ExportTests.A1_*`：資料集、全部與空集合、條件、固定排序、五種拒絕原因與不可變快照 |
| A2 | `ExportTests.A2_*`：完整欄位清單、預設值、缺值與 0、大整數、時間精度、代碼、安全欄名。`ExportPreviewTests.A2_*` 以實際匯入的敏感值核對 |
| A3 | `ExportPreviewTests.A3_*`：樣本 T 的條件、時段端點、缺值、空範圍、來源行號、筆數與上限 |
| A4 | `ExportTests.A4_*`、`ExportPreviewTests.A4_*`：目的檔保護、取消與釋放後讀取。`LifecycleTests.Release_waits_*`：釋放進行中的預覽 |

## 重現步驟

```powershell
dotnet build Clio.slnx -c Release
dotnet test Clio.slnx -c Release --no-build
```

只看本次新增的測試，可加上 `--filter "FullyQualifiedName~Export"`。

## 測試結果

Release 建置 0 警告、0 錯誤。

各專案失敗皆為 0。Windows 通過 751 項。Ubuntu 通過 668 項，略過 1 項。

| 專案 | [Windows Server 2025 x64](https://github.com/givemefish/Clio/actions/runs/53280048675) | Ubuntu 24.04 x64，SDK 10.0.116 |
| --- | --- | --- |
| Application（新增 10） | 通過 127 | 通過 127 |
| Import（新增 5） | 通過 247 | 通過 247 |
| Storage（擴充 1 項既有測試） | 通過 57 | 通過 56、略過 1（需要 Windows 檔案鎖定） |
| Presentation | 通過 131 | 通過 131 |
| W3c | 通過 60 | 通過 60 |
| GeoIp | 通過 47 | 通過 47 |
| Desktop | 通過 82 | 不適用 |

受測的 `src` 與 `tests` 和本次交付相同，只多了已移除的暫時工作流程。

### GitHub Actions 執行紀錄

| 日期（台北） | 目的 | 分支 | 結果 | 額度 |
| --- | --- | --- | --- | --- |
| 2027-01-02 17:43 | Windows 全部測試 | `claude/project-thread-lkngoc` | [通過](https://github.com/givemefish/Clio/actions/runs/53280048675)，3 分 56 秒 | 公開儲存庫的標準執行器，免費。當日第 26 次 |

## 未驗證

- **寫檔、覆寫與暫存清理**　本階段只有契約，屬於 005B。
- **大量資料的預覽耗時**　未量測，005B 一併量測讀取。
- **真實 IIS Log**　只用合成資料。
