# 003A 交付說明 · 查詢契約與時間分桶

**狀態**　驗收問題 [R1 至 R3](#驗收修正)已修正，待 Codex 複驗。對應[任務書](../../tasks/003a-contracts.md)、[統計定義與架構](../../design/003-architecture.md)與[樣本 T](../../tasks/003.md)。以含 PR #17 的 `main`（`621a388`）為基礎。

本階段只有契約、純函式與測試，沒有接資料庫或畫面，因此沒有截圖。

## 變更摘要

| 位置 | 內容 |
| --- | --- |
| `Clio.Application/Analysis.cs` | 條件型別、查詢頁與 `IAnalysisQueryService` |
| `Clio.Application/AnalysisResults.cs` | 摘要、桶、分組列，以及比例、P95 與傳輸量的值型別 |
| `Clio.Application/BucketLayout.cs` | 粒度選擇、桶範圍、時間所屬的桶與框選 |
| `Clio.Application/Groups.cs` | 群組鍵、來源分組與名稱比對規則 |
| `Clio.Application/Queries.cs` | 新增 `SourceScope.Narrow`，`Ids` 改為唯讀快照 |
| `Clio.Presentation` | 名稱去空白的函式移到 `SourceNames.Clean`，來源樹與分組共用。行為不變 |
| `tests/Clio.Application.Tests`（新專案） | 契約測試，以及樣本 T 產生器 `SampleT` |

002 的 `ILogQueryService`、`PageQuery` 與呼叫端都沒有修改。

## 契約對照

| 規格 | 型別 | 說明 |
| --- | --- | --- |
| 圖表背景 | `AnalysisBackground` | 工作階段、來源範圍、URL |
| 比較基準 | `AnalysisBaseline` | 背景加 `Period`。`null` 為不限，包含缺時列 |
| 符合請求 | `AnalysisCriteria` | 基準加狀態。三者逐層包含，取比例時無法誤用狀態條件 |
| URL | `UriFilter` | `Any`、`Missing`、`Exactly`，以原字串比對 |
| 狀態 | `StatusFilter` | `Any`、`Missing`、`Class(1–5)`、`Code(100–999)` |
| 時段 | `UtcTickRange` | 起點含、終點不含。`MaxEnd` 為最大合法 ticks 加 1 |
| 分桶 | `BucketLayout` | 先算桶數，不配置各桶。`Select` 取首尾兩桶的完整範圍 |
| 群組 | `GroupKey.Uri`、`Host`、`Site` | URL 區分大小寫，來源名稱不分。缺值為 `null` |
| 套用此組 | `SourceGroup.SourceIds`、`SourceScope.Narrow`、`GroupKey.Uri.ToFilter` | 只會收窄目前範圍 |
| 5xx 比例 | `ErrorRatio` | 以原分數比較。沒有有效狀態時 `IsKnown` 為否，降冪時置末 |
| P95 | `P95Latency` | 值與有效筆數。`Rank(n)` 為要取的第幾筆 |
| 傳輸量 | `ByteTotal` | `Int128` 總和，兩個方向各有自己的有效筆數 |
| 缺時 | `Trend.MissingTime` | 背景筆數為各桶筆數加上此值 |

沒有樣本以 `null` 值加 0 筆表示，真零為 0 加實際筆數。兩者矛盾的組合在建立時即拒絕。

### 給 003B 的注意事項

- 規格的「桶內基準」實作為桶內背景（`TrendBucket.Background`）。圖顯示完整背景，所以各桶不受選取的時段影響，`TrendQuery` 也不含時段。
- `SourceGroup.Order` 取該組在整個工作階段中最先匯入的來源，不因目前勾選改變，可作為分組排序的穩定鍵。
- 一個分組的環境、主機與站台採用來源樹同一節點的寫法，也就是最先匯入的大小寫。
- 200 至 299 這類範圍在 SQL 可直接用 `StatusRange.First` 與 `Last`。600 以上或低於 100 的狀態計入有狀態筆數，但不屬於任何一類。
- `BucketLayout.Create` 接受查詢得到的最早與最晚 ticks，兩者皆為 `null` 時傳回 `null`。

## 驗收對照

| 編號 | 測試 |
| --- | --- |
| A1 | `CriteriaTests.A1_*`：空選、全選、未知與重複 ID、建立後修改輸入。倒置與空區間、超出範圍的狀態碼與頁碼均拒絕 |
| A2 | `BucketLayoutTests.A2_*`：分鐘邊界與前後一 tick、首尾合法時間、全缺時、360 與 361 桶、各粒度的切換點、整個曆法範圍為 223 桶、正反向框選 |
| A3 | `GroupTests.A3_*`、`CriteriaTests.A3_*`。`SourceGroupTests` 以樣本 T 與 10 個混合來源比對實際來源樹的主機與站台節點 |
| A4 | `SampleTTests.A4_*`：寫出三個檔案，由既有解析器讀回 8 筆請求與 1 筆問題，再核對六組對帳值與四個分鐘桶。`ResultTests` 核對無樣本與真零 |

`SampleT` 的檔案文字、逐列內容與對帳值分別照任務書手寫，不互相推算。003B 以連結方式加入 `SampleT.cs`，以 `SampleT.Write(目錄)` 產生檔案，歸屬取自 `SampleT.Files`。

## 重現步驟

```powershell
dotnet build Clio.slnx -c Release
dotnet test Clio.slnx -c Release --no-build
```

只看本次新增的測試：

```powershell
dotnet test tests/Clio.Application.Tests -c Release --no-build
dotnet test tests/Clio.Presentation.Tests -c Release --no-build --filter SourceGroupTests
```

## 測試結果

Ubuntu 24.04 x64，SDK 10.0.116。Release 建置 0 警告、0 錯誤。

| 專案 | 通過 | 失敗 | 略過 |
| --- | --- | --- | --- |
| Application（新增） | 57 | 0 | 0 |
| W3c | 60 | 0 | 0 |
| Import | 79 | 0 | 0 |
| Presentation（新增 2） | 83 | 0 | 0 |
| Storage | 26 | 0 | 1，需要 Windows 檔案鎖定 |

未使用 GitHub Actions。

## 驗收修正

對應 [PR #18 的驗收報告](https://github.com/givemefish/Clio/blob/48fc382496f0f18b0d9636f0d4537024205f8888/docs/reviews/003a-pr-18.md)。

| 編號 | 修正 | 回歸測試 |
| --- | --- | --- |
| R1 | `SourceScope.Ids` 改為唯讀集合，不再交出內部陣列 | `A1_scope_ids_cannot_be_rewritten`，既有 002 選取由 Presentation 與 Storage 測試涵蓋 |
| R2 | `SourceGroup` 在建構時複製成唯讀快照。`SourceIds` 沒有 `init`，`with` 無法換入外部清單 | `A1_group_members_are_snapshots_on_every_creation_path` |
| R3 | README 還原為 `main` 的內容 | 本 PR 已無 README 差異 |

同類問題一併修正：`Trend.Buckets` 也改為唯讀快照，測試為 `A1_trend_buckets_are_snapshots`。

## 未驗證

- **`Clio.Desktop.Tests`**　需要 Windows，只確認可以編譯。本次沒有修改 Desktop，Presentation 只有共用函式換位置。
- **真實 DuckDB 的統計結果與效能**　屬於 003B。本階段的對帳以逐列計算代替資料庫。
