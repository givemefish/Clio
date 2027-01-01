# 002C 增補交付說明 · 已儲存的站台名稱

**狀態**　待 Codex 驗收。對應[任務書](../../tasks/002c-site-rule.md)與[架構規格](../../design/002-architecture.md#已儲存的站台規則)。以合併 PR #7、PR #8 後的 `main`（`3072063`）為基礎。

確認表：第一個檔案的主機與資料夾都符合規則，採用 SHOP。第二個資料夾也有 WEB01 的規則，但檔案主機是 WEB02，因此維持 W3SVC9。

![確認表](site-rule-table-1360x820.png)

匯入後的來源明細：

![明細](site-rule-detail-1360x820.png)

## 變更摘要

| 專案 | 內容 |
| --- | --- |
| `Clio.Application` | 新增 `SiteCandidates`，集中判定站台順序。`LogSource` 新增選用的 `SiteCandidates`，`SourceAttribution` 新增選用的 `IsSiteFromRule` |
| `Clio.Import` | 準備時與讀完整個檔案後，都以同一份依據判定。是否套用規則有變時列入變動來源 |
| `Clio.Presentation` | 在確認表修改主機後立即重新判定站台。辨識依據附上「站台套用已儲存的規則」，變動提示說明規則的套用或撤回 |
| `Clio.Storage` | 暫存的 `sources` 新增 `is_site_from_rule` |
| `Clio.Desktop` | 確認表的欄名「主機辨識依據」改為「辨識依據」，因為內容也包含站台 |

規則檔格式不變。

## 驗收對照

測試位於 `tests/Clio.Import.Tests/SiteRuleTests.cs`，使用實際檔案與真實 DuckDB。

| 案例 | 測試 | 核對內容 |
| --- | --- | --- |
| 1 | `S1_same_host_and_folder_*`、`S1_S3_manual_edits_*`、Desktop 的 `Saved_site_rule_is_labelled_*` | 準備與發布都是 SHOP，確認表與明細都有標示，路徑與主機大小寫不同也符合 |
| 2 | `S2_*` | WEB02、未指定主機、其他資料夾的同名檔、子資料夾、主機只來自同一條規則，都維持 W3SVC 資料夾名稱 |
| 3 | `S3_*`、`S1_S3_manual_edits_*` | 手動站台、清空、`s-sitename` 與其衝突優先。規則沒有站台或互相矛盾時維持原順序 |
| 4 | `S4_*` | 預覽符合，完整檔案才出現主機衝突、不同站台或同名的 `s-sitename`，撤回標示並列出變動。另測完整檔案才出現相符主機 |
| 5 | `S5_existing_rule_files_are_still_read` 與全部既有測試 | 可讀取 PR #7 格式的規則檔，C1–C8 全部通過 |

## 重現步驟

1. 建立 `W3SVC9\u_ex.log`，內容為以下兩行：

   ```
   #Fields: s-computername cs-uri-stem
   WEB01 /a
   ```

2. 執行 `dotnet run --project src/Clio.Desktop -c Release` 並開啟該檔案。站台改為 SHOP，勾選「儲存對應規則」後匯入。
3. 再次開啟同一檔案。站台為 SHOP，辨識依據顯示「s-computername，站台套用已儲存的規則」。
4. 將主機改為 WEB02，站台立即變回 W3SVC9，標示消失。

## 測試結果

```powershell
dotnet build Clio.slnx -c Release
dotnet test tests/Clio.<專案>.Tests -c Release --no-build
```

建置 0 警告、0 錯誤，所有測試失敗數為 0。

| 專案 | Windows Server 2025 x64 | Ubuntu 24.04 x64 |
| --- | --- | --- |
| Import | 通過 66 | 通過 66 |
| Storage | 通過 27 | 通過 26、略過 1（需要 Windows 檔案鎖定） |
| Presentation | 通過 81 | 通過 81 |
| W3c | 通過 60 | 通過 60 |
| Desktop | 通過 47 | 未執行，需要 Windows |

Windows 為[執行 53162919233](https://github.com/givemefish/Clio/actions/runs/53162919233)（台北時間 2027-01-02，`claude/project-thread-gweaf8`，`a46f8cc`，2 分 34 秒），目的為全部測試與截圖。執行前核對儲存庫為公開、使用標準執行器、沒有進行中的工作，限時 5 分鐘。當日第 1 次，依公開儲存庫計價估算為 0 元。暫時的流程已移除，產品與測試程式碼和受測提交相同。

## 採用的解讀

- **獨立依據**　`s-computername`、UNC 伺服器名稱與 IP 對照都算。資料夾規則提供的主機，只有在這些依據或手動輸入也得到同一台主機時才算確認。因此沒有 `s-computername` 也沒有 IP 對照的本機檔案，需在確認表手動輸入主機才會採用規則站台。
- **標示範圍**　只要站台值來自已儲存的規則就顯示標示，包含原本只憑資料夾填補未指定站台的情況。
- **名稱相同但來源改變**　`s-sitename` 在預覽範圍外才出現，且與規則站台同名時，站台不變，仍提示「站台不再套用已儲存的規則，名稱相同」。
- **同一資料夾多台主機**　介面仍沿用一個資料夾一條規則。手動編輯的規則檔若有多條，採用主機相符的那一條，站台互相矛盾時都不採用。

## 未驗證項目

- **真實的 UNC 共用**　測試環境沒有檔案伺服器，沒有以 UNC 主機執行規則比對。
- **人工操作**　本次未在實體 Windows 電腦手動操作，由視窗自動測試與截圖驗證。
- **窄視窗的標示**　560 × 480 已執行同一項測試，但標示需捲動才看得到，未附截圖。
