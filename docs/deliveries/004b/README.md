# 004B 交付說明 · 可信代理判讀

**狀態**　待 Codex 驗收。依[任務書](../../tasks/004b-proxy.md)與 [004 架構](../../design/004-source-context.md)實作，以含 PR #30 的 `main`（`578517d`）為基礎。沒有新增套件。

## 變更摘要

| 位置 | 內容 |
| --- | --- |
| `Clio.Import/ContextDeriver.cs` | 對端可信時由右至左剝除可信跳點，第一個不可信位址為推估來源 |
| `RequestContext.cs` | 移除 004A 的暫時原因 `ChainNotEvaluated` |
| `IProxySettingsStore`、`JsonProxySettingsStore` | 本機設定的讀取與儲存，位置為 `%LOCALAPPDATA%\Clio\proxy.json` |
| `ShellViewModel`、`App` | 每次匯入開始時讀取設定並固定，重試時重新讀取 |

設定與欄位映射的畫面留給 004E。在那之前，設定檔可以手動建立：

```json
{
  "TrustedNetworks": ["10.0.0.0/8"],
  "ForwardedFields": ["X-Forwarded-For"]
}
```

沒有設定檔時不信任任何代理，結果與先前相同。

## 判讀規則

1. 對端不在可信網段時，對端就是來源，完全不讀取轉送欄位。
2. 對端可信時先檢查整條轉送鏈。有空節點、無效 IP 或超過上限，就標示未知與原因，即使右側已有可用的位址也一樣。
3. 由右往左略過可信位址，遇到第一個不可信位址即停止。更左側的內容可能由該來源自行填寫，不採用。
4. 全部可信時標示 `AllHopsTrusted`。

## 請一併確認的解讀

1. **設定檔損壞時仍可匯入。** 任何一項無效就整份不採用，以直接連線判讀，並在匯入完成後提示「無法讀取可信代理設定，這次未套用」。這與既有對應規則無法讀取時的作法相同。
2. **含連接埠的轉送值維持視為無效，** 依 004A 的驗收結論。
3. **「設定已變更，請重新匯入」的提示屬於 004E。** 本階段已可用 `SessionSummary.ProxySettings` 與目前設定比較。

## 驗收對照

測試都在 `Clio.Import.Tests` 的 `ProxyTests`，由合成檔匯入 DuckDB 後依來源與行號回查。

| 編號 | 測試 |
| --- | --- |
| B1 | `B1_*`：不可信對端搭配五種轉送值，含偽造與無效內容。任務書的兩個例子、多層代理 |
| B2 | `B2_*`：缺值、全鏈可信、空節點、無效 IP、跳數上限與超過一個、長度上限。網段首尾與其外側、IPv6、IPv4-mapped IPv6。欄位缺少與重複由 `ContextTests.A2_each_fields_segment_*` 涵蓋 |
| B3 | `B3_changed_settings_*` 以主視窗流程確認設定變更後，舊結果不變，重新匯入才生效。`B3_reading_and_deriving_*` 確認解析、契約與匯入三個組件都沒有參考名稱解析、通訊端或 HTTP 組件。原值不進暫存由 `ContextTests.A2_originals_*` 涵蓋，該測試已改走逐跳判讀 |

## 重現步驟

```powershell
dotnet build Clio.slnx -c Release
dotnet test Clio.slnx -c Release --no-build
```

只看本次新增的測試，可加上 `--filter FullyQualifiedName~ProxyTests`。

## 測試結果

Release 建置 0 警告、0 錯誤，各專案失敗皆為 0。

| 專案 | [Windows Server 2025 x64](https://github.com/givemefish/Clio/actions/runs/53256759304) | Ubuntu 24.04 x64，SDK 10.0.116 |
| --- | --- | --- |
| Import（新增 34） | 通過 147 | 通過 147 |
| Application | 通過 117 | 通過 117 |
| Storage | 通過 57 | 通過 56、略過 1（需要 Windows 檔案鎖定） |
| Presentation | 通過 131 | 通過 131 |
| W3c | 通過 60 | 通過 60 |
| Desktop | 通過 79 | 不適用 |

### GitHub Actions 執行紀錄

| 日期（台北） | 目的 | 分支 | 結果 | 額度 |
| --- | --- | --- | --- | --- |
| 2027-01-02 13:54 | Windows 全部測試 | `claude/project-thread-ezwary` | [通過](https://github.com/givemefish/Clio/actions/runs/53256759304)，3 分 55 秒 | 公開儲存庫的標準執行器，免費。當日第 20 次 |

## 匯入耗時

以 [004A 的量測程式](../004a/measure.cs)重跑 50 萬筆、5 次，一半資料列需要逐跳判讀。4 核心 Linux 容器，耗時 6.0 至 7.8 秒，暫存 40.2 MB。004A 在同一環境為 5.8 至 6.8 秒與 40.0 MB。

## 未驗證

- **真實 IIS 與代理產生的轉送欄位**　只用合成檔。
- **Windows 的匯入耗時**　只在 Linux 量測。
