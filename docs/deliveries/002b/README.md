# 002B 交付說明 · DuckDB 儲存與查詢

**狀態**　驗收問題 [R1](#驗收修正-r1)已修正，待 Codex 複驗。對應[任務書](../../tasks/002b-storage.md)與[架構契約](../../design/002-architecture.md)。以 [PR #4](https://github.com/givemefish/Clio/pull/4) 的 `1e086b6` 為基礎，只新增契約，沒有修改 002A 的既有型別與畫面。畫面仍使用示範資料，接入由 002C 處理。

## 變更摘要

| 專案 | 內容 |
| --- | --- |
| `src/Clio.Application` | 新增 `Storage.cs`，定義寫入契約 `ISessionStore`、`ISessionWriter` 與 `StorageException`。仍無相依套件 |
| `src/Clio.Storage` | `net10.0`。`DuckDbSessionStore` 實作 `ISessionStore` 與 002A 的 `ILogQueryService`。DuckDB 只在此專案出現，SQL 集中於 `Sql.cs` |
| `tests/Clio.Storage.Tests` | `net10.0`。以真實暫存 DuckDB 執行，不參考 WPF、解析器或示範專案 |

兩個新專案已加入 `Clio.slnx`。

## 寫入契約

```csharp
await using var store = new DuckDbSessionStore(rootDirectory);
await using var writer = await store.BeginAsync(sources, token);      // 建立暫存
await writer.WriteAsync(requests, issues, token);                     // 一批一筆交易，依序等待
var summary = await writer.CompleteAsync(finalAttributions, token);   // 核對後才可查詢
await store.ReleaseAsync(oldSession);                                 // 結束舊工作階段
```

| 操作 | 語意 |
| --- | --- |
| `BeginAsync` | 每個工作階段各有子目錄與資料庫。完整路徑與預覽路徑不寫入 |
| `WriteAsync` | 請求與問題在同一筆交易寫入，整批成功或整批不寫入。每筆的鍵使用 `writer.Id`。呼叫端須先遮罩，`RawField.Value` 為 `null` 代表已遮罩 |
| `CompleteAsync` | 寫入各來源的最終歸屬，核對各來源筆數，並檢查同一來源的行號沒有重複。未列出的來源沿用開始時的歸屬 |
| 放棄 | 完成前釋放 `writer` 即放棄並刪除暫存。寫入失敗或取消後只能放棄 |
| `ReleaseAsync` | 取消該工作階段仍在執行的查詢，待其結束後關閉資料庫並刪除目錄。可重複呼叫 |
| `UncleanedDirectories` | 無法刪除的暫存目錄。之後每次釋放都會再試，供 002C 顯示提示 |
| `StorageException` | `Reason` 可直接作為 `ImportOutcome.Failed` 的原因，區分磁碟空間不足與其他儲存失敗。訊息不含 SQL、路徑或資料 |

給 002C 的注意事項：

- `CompleteAsync` 成功後、發布前若收到取消，以 `ReleaseAsync(writer.Id)` 放棄。
- `rootDirectory` 由組裝處指定，應位於目前使用者的本機範圍，例如 `%LOCALAPPDATA%\Clio\Sessions`。儲存層只刪除自己建立的子目錄。
- 查詢已釋放的工作階段時，明細傳回 `null`，清單擲出例外。`ExplorerViewModel` 在換成新結果時已取消舊查詢並捨棄晚到的回應。

## 資料表

資料庫檔案本身界定工作階段，因此不存工作階段 ID。完整定義見 [`Sql.cs`](../../../src/Clio.Storage/Sql.cs)。

| 資料表 | 欄位 |
| --- | --- |
| `sources` | `source_id`、`source_order`、`display_name`、`environment`、`host`、`site`、`host_evidence`、`has_conflict`、`request_count`、`issue_count` |
| `requests` | `source_id`、`source_order`、`line_number`、`time_utc_ticks`、`method`、`uri_stem`、`status`、`sub_status`、`win32_status`、`bytes_sent`、`bytes_received`、`time_taken_ms`、`client_ip`、`field_names[]`、`field_values[]` |
| `issues` | `source_id`、`source_order`、`line_number`、`kind`、`field_name` |

- 行號、計數、Win32、位元組與耗時為 `BIGINT`。未記錄為 `NULL`。`time_utc_ticks` 為 `BIGINT`，內容是 .NET 的 UTC ticks（100 奈秒）。
- 欄位明細與摘要放在同一張表。DuckDB 為欄式儲存，清單查詢不會讀取沒有投影的欄位。
- `source_order` 重複存放，排序時不需連結來源表。
- 沒有建立主鍵索引，改在結束寫入時以一次查詢檢查重複，避免索引佔用記憶體並拖慢寫入。

## 驗收對照

| 編號 | 測試 | 證據 |
| --- | --- | --- |
| B1 | `B1_*`、`Every_column_round_trips_without_mixing` | 4／3、3／1、1／2。4294967296、耗時 0 與 `NULL` 分別核對 |
| B2 | `B2_*` | 依序讀第 1、3、2 頁兩輪，逐列核對鍵與路徑 |
| B3 | `B3_*` | 同名同行各自回查。檔名與暫存路徑都含單引號 |
| B4 | `B4_*`、`Canceled_write_*`、`Disposing_the_store_*`、`Locked_directory_*` | 測試移除問題表，使 DuckDB 在第二批寫完請求後真的失敗。整批復原，舊工作階段仍為 4／3，目錄已刪除 |
| B5 | `B5_*` | 見下方執行計畫 |
| B6 | `B6_*` | 18／4、12／2、1／1、0／0，另含重複 ID、未知 ID 與最終歸屬 |
| B7 | `B7_*` | 亂序寫入後跨三頁讀取，與全域排序相同。另以順序與 ID 相反的來源確認依順序排列 |
| B8 | `B8_*` | 歸屬、檔名、行號都相同仍可分別回查。切換來源前後資料庫與 WAL 大小不變 |

選兩個來源時，清單的實際執行計畫如下。只掃描清單欄位與排序鍵，由 DuckDB 取出一頁，`field_names`、`field_values` 與 `client_ip` 都未讀取。

```text
╭─ Top N ──────────────────────────────╮
│ Top: 200                             │
│ Order By: time_utc_ticks ASC,        │
│           #7 ASC, line_number ASC    │
╰───────────────────┬──────────────────╯
╭─ Seq Scan ────────┴──────────────────╮
│ Projections: source_id, line_number, │
│              time_utc_ticks, method, │
│              uri_stem, status,       │
│              time_taken_ms,          │
│              source_order            │
│ Filters: source_id <= 2              │
╰──────────────────────────────────────╯
```

## 驅動套件

| 套件 | 版本 | 授權 |
| --- | --- | --- |
| DuckDB.NET.Data.Full、DuckDB.NET.Bindings.Full | 2.0.1 | MIT |
| DuckDB 原生程式庫，含於 Bindings.Full | 2.0.1 LTS | MIT |
| Apache.Arrow、Apache.Arrow.Scalars，間接相依 | 23.0.0 | Apache-2.0 |

- 選用 2.0.1，因為 [DuckDB 2.0 為 LTS](https://duckdb.org/2026/11/20/announcing-duckdb-201)，支援至少到 2027 年 10 月。前一個 LTS 1.4 已於 2026 年 11 月結束社群支援。
- 以 `win-x64` 自包含發布時，輸出含 `duckdb.dll`（62 MB）。檢查檔案內的 DLL 名稱，未見 Visual C++ 可轉散發套件。
- 已關閉擴充套件的自動下載與載入，也禁止 SQL 存取其他檔案。

## 重現步驟

```powershell
dotnet build Clio.slnx -c Release
dotnet test tests/Clio.Storage.Tests -c Release --no-build
dotnet test Clio.slnx -c Release --no-build
```

## 測試結果

Release 建置 0 警告、0 錯誤。

| 環境 | 專案 | 通過 | 失敗 | 略過 |
| --- | --- | ---: | ---: | ---: |
| Windows Server 2025 x64 | Storage，已封鎖對外連線 | 26 | 0 | 0 |
| Ubuntu 24.04 x64，SDK 10.0.116 | Storage，無網路的命名空間 | 25 | 0 | 1 |
| 同上 | W3c | 60 | 0 | 0 |
| 同上 | Presentation | 64 | 0 | 0 |

Linux 略過的是 `Locked_directory_is_reported_and_retried`，它依賴 Windows 的檔案鎖定，已在 Windows 通過。`Native_library_is_the_recorded_version` 在 Windows 核對實際載入的是輸出目錄內的 `runtimes\win-x64\native\duckdb.dll`，行程為 x64。Desktop 測試這次沒有重跑，Desktop 的程式碼沒有變更。

| 執行（2027-01-01，`claude/project-thread-r6yt77`） | 結果 | 時間 |
| --- | --- | --- |
| [53131018123](https://github.com/givemefish/Clio/actions/runs/53131018123) | 通過 25、失敗 1。測試找不到名為 `duckdb.dll` 的模組，改以完整路徑比對 | 52 秒 |
| [53131185440](https://github.com/givemefish/Clio/actions/runs/53131185440) | 通過 26。連線檢查的指令用法有誤，無法證明已離線，因此重跑 | 59 秒 |
| [53131452484](https://github.com/givemefish/Clio/actions/runs/53131452484) | 同一測試行程在封鎖前可連到 NuGet，以防火牆封鎖 `dotnet` 與 `testhost` 後無法連線，此時 26 項全部通過。另計連線檢查 1 項 | 56 秒 |

執行前核對儲存庫為公開、沒有進行中的工作，每次限時 5 分鐘。執行前當日已有 16 次，共 19 次，依公開儲存庫計價估算為 0 元。

## 大量資料量測

Linux 容器、4 核心、記憶體 15 GB。8 個來源、每筆 14 個欄位，一批 1,000 筆。單次量測，只供參考，正式基準留給 006。

| 項目 | 100 萬筆 | 500 萬筆 |
| --- | ---: | ---: |
| 寫入，含產生測試資料 | 16.3 秒 | 85.3 秒 |
| 結束寫入，含筆數與重複檢查 | 61 ms | 192 ms |
| 第 1 頁，第二次讀取 | 3.5 ms | 4.0 ms |
| 接近最後的深頁 | 24 ms | 109 ms |
| 一筆明細 | 3–9 ms | 3–9 ms |
| 程序記憶體峰值 | 672 MB | 986 MB |

- 首次讀取約 20 ms。DuckDB 的記憶體上限設為 1 GB，超過時寫入該工作階段的暫存目錄。
- 寫入時間主要花在每批提交。40 萬筆的測試中，批次由 1,000 改為 10,000 筆後由 6.0 秒降為 3.8 秒，002C 可據此調整批次大小。
- 以 40 MB 的磁碟寫到空間耗盡，得到 `DiskFull`，暫存目錄也已刪除。這一項為手動驗證。

## 採用的解讀與限制

- **總數**　結束寫入時已核對，查詢直接加總來源摘要，不重新掃描。
- **時間統計**　時間以 ticks 儲存。003 要在 SQL 依時段分組時，可直接對 ticks 做整數運算，或換算為 `TIMESTAMP`。
- **磁碟空間不足**　依失敗當下的剩餘空間是否低於 16 MB 判斷，因為系統錯誤文字會隨 Windows 語言改變。
- **查詢取消**　若取消恰好發生在陳述式啟動的瞬間，DuckDB 可能執行完該次查詢才傳回取消。

## 未驗證項目

- **Windows 上的大量資料與磁碟空間不足**　只在 Linux 量測。
- **真實解析與遮罩**　測試資料為手寫的預期結果，遮罩規則由 002C 套用。
- **當機後的殘留暫存**　依架構規格另議。

## 驗收修正 R1

依[驗收報告](https://github.com/givemefish/Clio/blob/1b795792273d9aedd7c4fcaec66cbc29878fdda0/docs/reviews/002b-pr-5.md)修正微秒截斷改變請求順序的問題。時間改以 UTC ticks 儲存與排序，讀取時還原原值。001 接受的七位小數秒與全部年份都能完整保留。

回歸測試為 `R1_times_one_tick_apart_keep_their_order_and_value`，涵蓋跨來源相差一個 tick、同一 tick、缺時置末、最小與最大時間、跨頁讀取與明細往返。這項測試與驗收補測在修正前都失敗，修正後都通過。

| 環境 | 專案 | 通過 | 失敗 | 略過 |
| --- | --- | ---: | ---: | ---: |
| [Windows Server 2025 x64](https://github.com/givemefish/Clio/actions/runs/53149967071)，`bdb785d` | Storage，含未修改的驗收補測 1 項 | 28 | 0 | 0 |
| Ubuntu 24.04 x64 | 同上 | 27 | 0 | 1 |

Release 建置 0 警告、0 錯誤。重測 100 萬筆，讀取時間與修正前相近（第 1 頁 3.6 ms、深頁 27 ms），資料庫大小不變。此次執行前核對儲存庫為公開、沒有進行中的工作，當日第 20 次，依公開儲存庫計價估算為 0 元。
