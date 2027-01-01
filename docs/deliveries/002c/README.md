# 002C 交付說明 · 實際匯入與取消

**狀態**　驗收問題 [R1、R2](#驗收修正-r1r2) 已修正，待 Codex 複驗。對應[任務書](../../tasks/002c-import.md)與[架構契約](../../design/002-architecture.md)。以合併 PR #5 後的 `main`（`eca9be9`）為基礎。正常啟動時已改用真實檔案與 DuckDB，不再出現示範資料。

![匯入後發現主機衝突，逐一列出變動的來源](c7-changed-1360x820.png)

## 變更摘要

| 專案 | 內容 |
| --- | --- |
| `src/Clio.Import`（新增） | `net10.0`，相依 `Clio.Application` 與 `Clio.W3c`，不相依 WPF 或 DuckDB。包含列出來源、有限預覽、主機與站台辨識、遮罩、分批匯入，以及規則檔 |
| `src/Clio.Application` | 增補契約，見下表 |
| `src/Clio.Storage` | `sources` 新增 `has_site_conflict`。釋放工作階段時略過 DuckDB 檢查點，因為檔案隨即刪除 |
| `src/Clio.Presentation` | 可取消的準備階段、匯入後的變動提示、已儲存規則、釋放被取代的結果、關閉前清理 |
| `src/Clio.Desktop` | 系統選檔與選資料夾對話框、真實服務的組裝、關閉視窗時先取消並清理。移除示範選單、標籤與對 `Clio.Demo` 的參考 |
| `tests/Clio.Import.Tests`（新增） | 以實際檔案與真實 DuckDB 驗證 C1–C8 |

`Clio.Demo` 保留作為測試替身，只由測試專案參考。

### 契約增補

既有的建構方式都不受影響。

| 契約 | 新增 |
| --- | --- |
| `SourceAttribution` | `HasSiteConflict`，代表檔案含有多個 `s-sitename` |
| `LogSource` | `DetectHost`、`IsSiteManual`、`ServerIp`，讓匯入時知道哪些值不可取代 |
| `SourcePreparation` | `Rules`、`RulesUnavailable` |
| `ImportRequest` | `ServerIpRulesToSave`、`Rules` |
| `ImportOutcome.Completed` | `ChangedSources`、`RulesNotSaved` |
| `ISourceRuleStore` | 讀取、儲存與移除本機規則 |
| `SkipReason`、`ImportFailureReason` | 檔案連結、使用中、其他讀取錯誤 |

## 匯入流程

1. **準備**　背景列出檔案，每檔最多預覽 200 筆或 256 KB，同時預覽 8 檔。超過 200 毫秒才顯示「正在檢查檔案」，可以取消。截斷處可能不完整的最後一筆不參與辨識。
2. **解析與寫入**　一批最多 10,000 筆或估計 8 MiB。寫入一批的同時只解析下一批，前一批寫完才會送出。過大的單筆獨立成批。
3. **核對**　讀完整個檔案後，以相同或更強的依據更新歸屬。手動值不變，只補上衝突標記。
4. **發布**　`CompleteAsync` 成功後再檢查一次取消，之後才儲存規則並發布。舊結果先停止查詢，再釋放暫存。

暫存位於 `%LOCALAPPDATA%\Clio\Sessions`，規則位於 `%LOCALAPPDATA%\Clio\rules.json`。規則檔只含使用者選擇儲存的資料夾對應與 IP 對照，以先寫暫存檔再取代的方式更新。

## 驗收對照

| 編號 | 測試 | 說明 |
| --- | --- | --- |
| C1 | `C1_*`（三個測試類別） | 單檔 3／1，多選、資料夾、拖放與重複路徑皆為 4／3。逐列核對行號與數值 |
| C2 | `C2_*` | 兩個目錄的同名檔、遞迴開關、排序、非 Log 檔、目錄連結、無可用檔案保留舊結果 |
| C3 | `C3_*`、`Access_denied_by_the_file_system_is_reported`、`Closing_during_an_import_*` | 在第一批後、寫入中、末批後與完成後取消。另測無權限、檔案消失、檔案鎖定、磁碟不足與儲存失敗。逐項確認舊 4／3、暫存已刪除、來源檔可獨占開啟，並可再次匯入 |
| C4 | `C4_*` | 批次為 2、2、1。寫入停住時，批次大小 10 的解析停在 20 筆以內 |
| C5 | `C5_*` | Query、Cookie、授權、使用者名稱、Referer、User-Agent、自訂欄位與三種問題列。檢查送往儲存層的資料、明細與暫存檔。以雜湊及修改時間確認來源未變 |
| C6 | `C6_*`、`Server_ip_*`、`Unc_server_*` | 依序移除較強的依據。UNC 為字串模擬 |
| C7 | `C7_*`、`Names_found_beyond_the_preview_*`、`Host_conflict_*` | 預覽範圍外換欄序並出現第二台主機與站台 |
| C8 | `C8_*`、`Unreadable_rules_*` | 返回、取消、失敗、未勾選都不寫入。勾選後只留選定的規則，可套用與移除。規則無法寫入時結果仍可用 |

畫面：[匯入完成](c1-results-1360x820.png)、[匯入中](c3-importing-1360x820.png)、[已取消](c3-canceled-1360x820.png)、[儲存規則](c8-rules-1360x820.png)、[已儲存規則](c8-saved-1360x820.png)。560 × 480：[變動提示](c7-changed-560x480.png)、[儲存規則](c8-rules-560x480.png)、[已儲存規則](c8-saved-560x480.png)。

## 重現步驟

```powershell
dotnet build Clio.slnx -c Release
dotnet test Clio.slnx -c Release --no-build
dotnet run --project src/Clio.Desktop -c Release
```

取消的操作步驟：

1. 將 [001 固定樣本](../../tasks/001-w3c-parser.md)存成 A.log、B.log，拖入視窗後匯入，得到 4／3。
2. 以下列指令產生 100 萬筆合成資料，按 Ctrl+O 選取後開始匯入。

   ```powershell
   $w = [IO.StreamWriter]::new("$env:TEMP\large.log")
   $w.WriteLine('#Fields: date time cs-uri-stem sc-status')
   1..1000000 | % { $w.WriteLine("2026-08-01 06:00:00 /item/$_ 200") }
   $w.Close()
   ```

3. 按 Tab 移到「取消匯入」，按 Enter。畫面回到 4／3，並顯示「匯入已取消」。
4. 確認 `%LOCALAPPDATA%\Clio\Sessions` 只剩一個子目錄。關閉視窗後，該子目錄也會刪除。

## 測試結果

Release 建置 0 警告、0 錯誤。

| 專案 | Windows Server 2025 x64 | Ubuntu 24.04 x64，SDK 10.0.116 |
| --- | --- | --- |
| Import | 通過 50 | 通過 50 |
| Storage | 通過 28，含未修改的 002B 獨立補測 1 項 | 通過 26、略過 1（需要 Windows 檔案鎖定） |
| Presentation | 通過 64 | 通過 64 |
| W3c | 通過 60 | 通過 60 |
| Desktop | 通過 46，含未修改的 002A 獨立補測 9 項 | 未執行，需要 Windows |

失敗皆為 0。兩項檢查依平台不同：拒絕讀取的 ACL 只在 Windows 驗證；直接搜尋暫存檔內容只在 Linux 驗證，因為 DuckDB 在 Windows 會獨占鎖定檔案。Linux 的鎖定檔案只核對匯入失敗，不核對原因。隨示範選單移除一項 Desktop 測試。

| 執行（2027-01-01，`claude/project-thread-gweaf8`） | 結果 | 時間 |
| --- | --- | --- |
| [53152119796](https://github.com/givemefish/Clio/actions/runs/53152119796) | Import 通過 49、失敗 1，其餘全部通過。失敗的測試嘗試讀取 DuckDB 鎖定的檔案，已改為只在 Linux 執行該項檢查 | 3 分 4 秒 |
| [53152622283](https://github.com/givemefish/Clio/actions/runs/53152622283) `584d689` | 全部通過，同時量測大量資料與磁碟不足 | 3 分 4 秒 |

執行前核對儲存庫為公開、使用標準執行器，每次限時 5 分鐘。當日（台北時間）為第 23 次與第 26 次，依公開儲存庫計價估算為 0 元。執行時 002D 的分支另有一項工作進行中。暫時的驗證流程與量測程式已移除，可在 `584d689` 查閱。

## 大量資料與取消量測

8 個檔案、每筆 15 個欄位的合成資料。單次量測，只供參考，正式基準留給 006。Linux 為 4 核心容器，Windows 為 GitHub 標準執行器。

| 項目 | Windows，100 萬筆 | Linux，100 萬筆 | Linux，500 萬筆 |
| --- | ---: | ---: | ---: |
| 來源檔大小 | 176 MB | 175 MB | 880 MB |
| 準備 8 個檔案 | 0.14 秒 | 0.06 秒 | 0.05 秒 |
| 匯入到發布 | 22.0 秒 | 12.2 秒 | 68.1 秒 |
| 程序記憶體峰值 | 401 MB | 870 MB | 1,074 MB |
| 約 50 萬筆時取消，到資源釋放 | 26 ms | 27–47 ms | 未量測 |

- **畫面回應**　按下取消後立即切換為「正在取消」。Linux 以 ViewModel 量測為 0.01–0.22 ms，不含 WPF 繪製。
- **清理時間**　略過檢查點前，Windows 為 1,505 ms、Linux 為 865 ms。
- **批次大小**　Linux 匯入 100 萬筆，批次上限 1,000 筆為 18.9 秒、5,000 筆為 14.0 秒、10,000 筆為 12.2 秒，再加大沒有改善。這組資料的批次在 10,000 筆之前會先達到 8 MiB 上限。
- **磁碟不足**　Windows 以 60 MB 的磁碟區存放暫存，匯入 100 萬筆得到 `DiskFull`，暫存目錄已刪除。這一項為手動驗證。

## 採用的解讀

- **無法讀取的檔案**　準備時就無法開啟的檔案列入略過清單並顯示原因，其餘檔案仍可匯入。確認後才無法開啟時，整次匯入失敗。
- **連結**　直接選取的目錄連結也會略過。檔案的符號連結同樣略過，但使用重解析點的重複資料刪除檔案仍可讀取。
- **資料夾規則**　只套用到同一資料夾，不含子資料夾。規則中未指定的主機或站台不阻擋較弱的依據。站台依架構順序判定，規則只在 `s-sitename` 與直屬 `W3SVC數字` 資料夾都沒有結果時填補。
- **IP 對照**　手動指定主機且預覽中只有一個 `s-ip` 時，勾選「儲存對應規則」會一併列出，可個別移除。辨識時忽略本機迴路位址。
- **遮罩**　除架構列出的欄位外，`s-computername` 與 `s-sitename` 屬於來源標籤，因此顯示原值。`s-ip`、`s-port`、`cs-host` 等其餘欄位只留名稱。
- **變動提示**　主機、站台或衝突標記改變時才提示。只有辨識依據改變時不提示。

## 未驗證項目

- **真實的 UNC 共用與網路中斷**　測試環境沒有檔案伺服器，只驗證路徑判斷。
- **系統對話框的人工操作**　自動測試從選檔結果開始，沒有操作 Windows 的對話框。也未從檔案總管實際拖放，測試直接觸發視窗的拖放事件。
- **登出或關機時的清理**　程式會限時 5 秒清理，未實際登出測試。
- **當機後的殘留暫存**　依架構規格另議。
- **Windows 上 500 萬筆以上的匯入**　Windows 只量測 100 萬筆。

## 驗收修正 R1、R2

依[驗收報告](https://github.com/givemefish/Clio/blob/126a7ab1a738f31a48b0cb1759b75fcec7a42899/docs/reviews/002c-pr-7.md)修正。

- **R1**　站台判定改回架構契約的順序：手動、一致的 `s-sitename`、直屬 `W3SVC數字` 資料夾、未指定。已儲存規則的站台只填補原本未指定的情況。檔案位於 `W3SVC數字` 資料夾時，規則中的自訂站台名稱因此不會套用。回歸測試為 `R1_direct_site_folder_wins_over_the_folder_rule`，核對準備與匯入結果，修正前失敗、修正後通過。
- **R2**　`Access_denied_by_the_file_system_is_reported` 只讀寫存取清單，結束時移除測試加入的拒絕規則，並確認檔案可再次匯入。只改測試，產品程式碼不變。

[執行 53155917488](https://github.com/givemefish/Clio/actions/runs/53155917488)（2027-01-01，`30f0fcc`，2 分 42 秒）在 Windows Server 2025 以新建的標準使用者執行，該使用者沒有 `SeSecurityPrivilege`：

| 版本 | 結果 |
| --- | --- |
| 受驗提交 `5a4e3cd`，只跑權限測試 | 重現 `PrivilegeNotHeldException`，失敗 1 |
| 修正後，全部 Import 測試 | 通過 51，失敗與略過 0，暫存資料夾沒有遺留測試檔 |

同一次執行另以預設帳號重跑全部專案：Import 51、Storage 27、Presentation 64、W3c 60、Desktop 37 項通過，失敗與略過皆為 0。Ubuntu 24.04 為 Import 51、Storage 26（略過 1）、Presentation 64、W3c 60 項通過。Release 建置 0 警告、0 錯誤。

執行前核對儲存庫為公開、沒有進行中的工作，限時 5 分鐘。當日（台北時間）第 28 次，依公開儲存庫計價估算為 0 元。
