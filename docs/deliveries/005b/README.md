# 005B 交付說明 · 串流讀取、CSV 與 JSON

**狀態**　R1 已修正，待 Codex 複驗。依[任務書](../../tasks/005b-streaming.md)與 [005 架構](../../design/005-export.md)實作，以含 PR #36 的 `main`（`875d427`）為基礎。

本階段沒有畫面，也沒有新增套件。XLSX 屬於 005C，目前要求此格式會擲出 `NotSupportedException`。

## 驗收修正

**R1　CSV 跨區塊的代理對損毀**　[初驗](../../reviews/005b-pr-37.md)發現 `StringBuilder` 逐區塊編碼會把代理對拆成兩個替代字元。現在逐欄把完整字串直接編碼到輸出，不再經過分塊的緩衝。JSON 不受影響。

| 測試 | 內容 |
| --- | --- |
| `B2_surrogate_pair_in_the_first_row_is_kept` | 驗收報告的案例，CSV 與 JSON |
| `B2_text_is_kept_at_every_offset_of_a_new_format` | 每次使用新的格式物件，😀 前分別有 0 至 599 個英文字或中文字，單欄與多欄 |
| `B2_text_survives_every_buffer_boundary` | 同樣的文字連續多列匯出，另含 64 KB 與 1 MB 前後的長度 |

前兩項的 CSV 案例在修正前失敗，修正後通過。第三項在修正前也通過，因為重複使用的緩衝區不會在同一位置分塊，保留作為長文字的回歸測試。量測與對帳資料也加入中文與 😀。

## 變更摘要

| 位置 | 內容 |
| --- | --- |
| `Clio.Export`（新專案） | `ExportService`、CSV 與 JSON 格式、目的檔核對與替換。只相依 `Clio.Application` |
| `Clio.Storage/ExportReader.cs` | 分批讀取全部符合列，投影與預覽共用 |
| `IExportQueryService.ReadAsync` | 新增的讀取契約 |
| `Clio.Export.Tests`（新專案） | 格式、目的檔與對帳測試 |

## 設計

- **分批讀取**　每批 10,000 列，從上一列的時間、來源順序與行號之後接續，不使用 OFFSET。缺時的請求另成一段，排在最後。工作階段完成後不再改變，各批之間因此不會重複或漏列。寫入列數與符合筆數不同時視為失敗。
- **CSV**　UTF-8 BOM、逗號與 CRLF。缺值為空欄，空字串為 `""`。可能成為公式的文字前加單引號，數值與時間不受影響。
- **JSON**　UTF-8 陣列，沒有 BOM，每列一行。缺值為 `null`，64 位元整數以完整數字寫出，文字保持原值。
- **目的檔**　寫入同目錄的 `clio-<識別碼>.tmp`，寫到磁碟並關閉後才更名取代。開始前與取代前各核對一次。
- **實際檔案核對**　Windows 以磁碟區與檔案編號辨識檔案與每一層實際目錄，涵蓋硬連結、連接點、短檔名與 `\\?\` 寫法。

| 情況 | 結果 |
| --- | --- |
| 已存在且未確認覆寫，包含匯出期間才出現 | `DestinationExists`，保留該檔 |
| 輸入 Log 或工作階段暫存的任何別名 | `DestinationProtected` |
| 目的檔由其他程式開啟、唯讀 | `DestinationInUse`、`AccessDenied` |
| 磁碟已滿、無法讀取工作階段 | `DiskFull`、`QueryFailure` |
| 取消，或匯出期間釋放工作階段 | `Canceled` |
| 暫存檔無法刪除 | 重試後以 `LeftoverPath` 提示 |

結果只含原因代碼，不含例外訊息、SQL 或資料內容。`LeftoverPath` 是使用者所選資料夾內的暫存檔路徑。

## 請一併確認的解讀

1. **全形公式符號**　規格列出 `=`、`+`、`-`、`@`。另納入全形的 `＝`、`＋`、`－`、`＠` 與前置的不可見字元，因為部分東亞語系的試算表同樣會解讀為公式。
2. **只選一欄的 CSV**　缺值會形成空行，多數讀取程式會略過而少一筆，因此寫成 `""`。此時無法與空字串區分。
3. **取代連結**　目的檔是指向其他檔案的符號連結，且使用者同意覆寫時，取代的是連結本身，不改動它指向的檔案。
4. **非 Windows 系統**　只核對路徑文字，不辨識連結。產品只在 Windows 執行。

## B4　記憶體與耗時

4 核心 Linux 容器、.NET SDK 10.0.116、8 個來源、全部 25 欄。[量測程式](measure.cs)與[對帳程式](verify.py)可重跑。以下為 R1 修正後的數字。

把 .NET 受控堆積限制在 128 MB（`DOTNET_GCHeapHardLimit=0x8000000`）。兩種筆數同時執行，因此耗時偏高：

| 筆數 | 格式 | 耗時 | 檔案 | 受控堆積增加 | 程序峰值 |
| --- | --- | --- | --- | --- | --- |
| 1,000,000 | CSV | 7.1 秒 | 175 MB | 36 MB | 407 MB |
| 1,000,000 | JSON | 6.5 秒 | 532 MB | 34 MB | 426 MB |
| 4,000,000 | CSV | 42.8 秒 | 706 MB | 36 MB | 837 MB |
| 4,000,000 | JSON | 41.5 秒 | 2,134 MB | 38 MB | 837 MB |

筆數增為 4 倍時，受控堆積維持 34 至 38 MB。程序峰值仍會增加，推測來自 DuckDB 的資料庫快取，沒有單獨量測。該快取由既有的每工作階段 1 GB 設定限制。

不限制堆積、單獨執行時，100 萬筆為 5.5 至 6.4 秒，200 萬筆為 13.2 至 14.0 秒。.NET 會延後回收，受控堆積峰值增加 335 至 395 MB，兩種筆數相近。

**耗時不是線性成長。** 每批都要重新篩選資料表，筆數越多，每批越慢。初期以簡化資料表比較過單一排序查詢的串流讀取，400 萬筆為 0.5 秒，分批為 9.1 秒。前者須先排序全部結果，程序峰值由 100 萬筆的約 340 MB 增為 770 MB，因此依規格採用分批。千萬筆以上尚未量測。

逐列對帳以 Python 標準函式庫的 `csv` 與 `json` 讀回，兩種格式的 1,000,000 列、25 欄全部相符，順序由對帳程式自行推算。

## 驗收對照

| 編號 | 測試 |
| --- | --- |
| B1 | `ExportReaderTests`：六種批次大小、同時刻、缺時、篩選、空範圍、兩批之間取消與釋放 |
| B2 | `ExportServiceTests.B2_*`：CSV 逐位元組核對、公式、JSON 的 `null` 與大整數、零筆、與預覽一致 |
| B3 | `ExportServiceTests.B3_*`：覆寫確認、四個取消時點、磁碟已滿、讀取失敗、清理失敗、別名與使用中的檔案 |
| B4 | `ExportServiceTests.B4_*` 以 20,011 筆跨三批逐列核對，另有上節的量測 |

## 重現步驟

```powershell
dotnet build Clio.slnx -c Release
dotnet test Clio.slnx -c Release --no-build
dotnet run -c Release docs/deliveries/005b/measure.cs -- 1000000 D:\temp\clio-export
python docs/deliveries/005b/verify.py 1000000 D:\temp\clio-export\1000000.csv
```

## 測試結果

Release 建置 0 警告、0 錯誤。

Windows 通過 800 項。Ubuntu 通過 715 項，略過 3 項。R1 只改動 `Clio.Export`，因此只重跑 Export 專案，其餘沿用初次交付的結果。

| 專案 | Windows Server 2025 x64 | Ubuntu 24.04 x64，SDK 10.0.116 |
| --- | --- | --- |
| Export（新增 41） | 通過 41 | 通過 39、略過 2（需要 Windows 檔案系統） |
| Storage（新增 8） | 通過 65 | 通過 64、略過 1（需要 Windows 檔案鎖定） |
| Application | 通過 127 | 通過 127 |
| Import | 通過 247 | 通過 247 |
| Presentation | 通過 131 | 通過 131 |
| W3c | 通過 60 | 通過 60 |
| GeoIp | 通過 47 | 通過 47 |
| Desktop | 通過 82 | 不適用 |

受測的 `src` 與 `tests` 和本次交付相同，只多了已移除的暫時工作流程。

### GitHub Actions 執行紀錄

| 日期（台北） | 目的 | 分支 | 結果 | 額度 |
| --- | --- | --- | --- | --- |
| 2027-01-02 18:15 | Windows 全部測試 | `claude/project-thread-lkngoc` | [通過](https://github.com/givemefish/Clio/actions/runs/53283376340)，3 分 41 秒 | 公開儲存庫的標準執行器，免費。當日第 27 次 |
| 2027-01-02 18:34 | R1 修正，Export 專案 | 同上 | [通過](https://github.com/givemefish/Clio/actions/runs/53285389607)，1 分 4 秒 | 同上，當日第 28 次 |

## 未驗證

- **真實的磁碟已滿**　以模擬的寫入錯誤測試。
- **Windows 的匯出耗時與記憶體**　上表只在 Linux 量測。
- **網路磁碟與雲端同步資料夾**　未測試檔案編號與更名行為。
- **以 Excel 實機開啟 CSV**　未執行。
- **真實 IIS Log**　只用合成資料。
