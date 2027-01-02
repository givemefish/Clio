# 005C 交付說明 · Excel XLSX

**狀態**　待 Codex 驗收。依[任務書](../../tasks/005c-excel.md)與 [005 架構](../../design/005-export.md)實作，以含 PR #37 的 `main`（`212d07e`）為基礎。

本階段沒有畫面，也沒有新增套件。

## 變更摘要

| 位置 | 內容 |
| --- | --- |
| `Clio.Export/XlsxRowWriter.cs` | 以 .NET 內建的 `ZipArchive` 串流寫出活頁簿 |
| `Clio.Export/RowWriter.cs` | CSV、JSON 與 XLSX 共用的寫入介面。原本在 `ExportService` 的緩衝移到這裡，輸出不變 |
| `ExportFailureReason.CellTooLong` | 文字超過 Excel 儲存格上限 |
| `005b/measure.cs`、`005b/verify.py` | 加入 XLSX，三種格式使用同一份資料與對帳規則 |

讀取、投影、暫存檔、覆寫保護與清理全部沿用 005B。

## C1　寫法評估

採用內建的 ZIP 與 XML 文字寫法，不需套件。活頁簿只有固定的五個組成檔加上各工作表，內容以 UTF-8 逐列寫入壓縮串流。DocumentFormat.OpenXml（MIT）可以達到相同結果，但會多一個相依套件，因此只在開發時用它的驗證器檢查檔案，沒有加入儲存庫。

## 輸出規則

| 資料 | 儲存方式 |
| --- | --- |
| 文字 | 文字儲存格（`inlineStr`），不產生公式、連結或共用字串表。以 `=` 開頭的內容保持原文，不加單引號 |
| 15 位以內的整數 | 數值，套用整數格式，避免顯示成科學記號 |
| 超過 15 位的整數 | 文字，因為 Excel 只保留 15 位有效數字 |
| 時間 | 一律為文字，UTC ISO 8601 七位小數 |
| 缺值 | 沒有儲存格，與空字串不同 |
| XML 不允許的控制字元與 CR | OOXML 的 `_xHHHH_` 寫法。原文恰好相同時另行跳脫，讀回不變 |
| 超過 32,767 字元的文字 | 匯出失敗並回報 `CellTooLong`，保留原目的檔 |
| 超過 1,048,576 列（含標題） | 接續到 `requests_2`、`requests_3`，每張重複標題。解析問題的名稱為 `issues` |

檔案不含作者等文件屬性。

## 請一併確認的解讀

1. **時間全部存為文字**　規格要求高精度時間以文字保存。同一欄混用日期與文字會妨礙排序與篩選，因此整欄一致。
2. **整數的界線為 15 位**　規格未寫明數字。64 位元浮點數可精確到約 16 位，但 Excel 只顯示並保留 15 位。
3. **過長文字使整次匯出失敗**　規格要求回報明確錯誤且不截斷。一筆過長的 URI 就會使整份 XLSX 無法產生，此時可改用 CSV 或 JSON。005D 應在錯誤訊息中提示。

## C4　記憶體與耗時

4 核心 Linux 容器、.NET SDK 10.0.116、8 個來源、全部 25 欄，[量測程式](../005b/measure.cs)可重跑。

受控堆積限制在 128 MB（`DOTNET_GCHeapHardLimit=0x8000000`），兩種筆數與另一項對帳工作同時執行，因此耗時偏高：

| 筆數 | 耗時 | 檔案 | 工作表 | 受控堆積增加 | 程序峰值 |
| --- | --- | --- | --- | --- | --- |
| 1,000,000 | 14.1 秒 | 128 MB | 1 | 34 MB | 430 MB |
| 4,000,000 | 69.9 秒 | 514 MB | 4 | 35 MB | 1,154 MB |

受控堆積不隨筆數成長。程序峰值仍會增加，與 005B 相同，推測來自 DuckDB 快取，沒有單獨量測。不限制堆積、單獨執行時，100 萬筆為 13.2 秒，同次量測的 CSV 為 5.1 秒。

## 獨立檢查

| 工具 | 結果 |
| --- | --- |
| [verify.py](../005b/verify.py)（Python 標準函式庫） | 1,100,000 列、25 欄、2 張工作表，位置、型別與內容全部相符 |
| Open XML SDK 3.3.0 驗證器（Microsoft 365） | 2,000 列與樣本檔皆 0 個錯誤 |
| openpyxl 3.1.5 | 可開啟，內容正確，沒有公式儲存格 |
| LibreOffice | 可開啟並轉成 CSV，2,000 列完整 |
| Python `zipfile` | 另以 .NET 寫出含 4.5 GB 內容的 ZIP 項目，校驗正確 |

**Excel 實機開啟尚未執行**，雲端環境沒有 Excel。[sample.cs](sample.cs) 可產生兩個合成檔案供檢查，一個含公式樣式的文字、大整數與特殊字元，另一個分成兩張工作表。

## 驗收對照

| 編號 | 測試 |
| --- | --- |
| C1 | 見上方評估 |
| C2 | `XlsxTests.C2_*`：組成檔、沒有公式與外部連結、型別、精度、缺值、兩種資料集與預覽一致 |
| C3 | `XlsxTests.C3_*`：1,048,575 與 1,048,576 筆的實際界線、分表、特殊字元、儲存格上限、零筆。`ExportServiceTests.B3_*` 的取消、釋放與磁碟已滿加入 XLSX |
| C4 | 見上方量測 |

## 重現步驟

```powershell
dotnet build Clio.slnx -c Release
dotnet test Clio.slnx -c Release --no-build
dotnet run docs/deliveries/005c/sample.cs -- D:\temp\clio-export
dotnet run -c Release docs/deliveries/005b/measure.cs -- 1100000 D:\temp\clio-export xlsx
python docs/deliveries/005b/verify.py 1100000 D:\temp\clio-export\1100000.xlsx
```

## 測試結果

Release 建置 0 警告、0 錯誤。

Windows 通過 821 項。Ubuntu 通過 736 項，略過 3 項。

| 專案 | [Windows Server 2025 x64](https://github.com/givemefish/Clio/actions/runs/53287363529) | Ubuntu 24.04 x64，SDK 10.0.116 |
| --- | --- | --- |
| Export（新增 21） | 通過 62 | 通過 60、略過 2（需要 Windows 檔案系統） |
| Storage | 通過 65 | 通過 64、略過 1（需要 Windows 檔案鎖定） |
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
| 2027-01-02 18:54 | Windows 全部測試 | `claude/project-thread-lkngoc` | [通過](https://github.com/givemefish/Clio/actions/runs/53287363529)，4 分 0 秒 | 公開儲存庫的標準執行器，免費。當日第 29 次 |

## 未驗證

- **Excel 實機開啟**　原因見上。
- **單張工作表解壓後超過 4 GB**　只驗證 ZIP 格式正確，沒有以 Excel 開啟。需要大量的長 URI 才會發生。
- **Windows 的匯出耗時與記憶體**　上表只在 Linux 量測。
- **真實 IIS Log**　只用合成資料。
