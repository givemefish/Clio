# Task 001 複驗報告 · PR #1

**驗收結果：通過**　[PR #1](https://github.com/givemefish/Clio/pull/1) 的 [受驗提交 fad4361](https://github.com/givemefish/Clio/commit/fad4361be293fd8fe1a14c12c7f7ce9dfd61c8b8) 已修正[初驗](001-pr-1.md)的 R1、R2。與初驗版 `38c4035` 相比，解析器與測試共改動 3 個檔案，新增 80 行、刪除 7 行。未發現新的阻擋項目。

## Standards 與 Spec

| 問題 | 修正與驗證 | 結果 |
| --- | --- | --- |
| R1 原始值及行長 | [LineReader](https://github.com/givemefish/Clio/blob/fad4361be293fd8fe1a14c12c7f7ce9dfd61c8b8/src/Clio.W3c/LineReader.cs#L32-L35) 僅在 LF 前移除一個 CR。檔尾的 `abc\r` 實測長度為 4。補驗 LF、CRLF、無換行、單獨 CR、長度上限與分段讀取。 | 通過 |
| R2 數字尾端 NUL | [W3cLogParser](https://github.com/givemefish/Clio/blob/fad4361be293fd8fe1a14c12c7f7ce9dfd61c8b8/src/Clio.W3c/W3cLogParser.cs#L188-L192) 先檢查 ASCII 數字再轉換。第 2 行的 `12\0` 回報 InvalidNumber，第 3 行仍讀得 9 ms。回歸測試涵蓋數字、日期與時間。 | 通過 |

維持初驗對 PR 說明的七項決定，包含無效欄位定義的復原、行長上限、UTC 缺值、每行單一錯誤、Win32 數值範圍、空白分隔與換行。缺值規則共用及來源位置封裝兩項維護建議仍屬可選。

## 獨立驗證與限制

- 本機 Windows、.NET SDK 10.0.403，獨立工作目錄執行 `dotnet build -c Release`，0 警告、0 錯誤。應用程式控制原則阻擋測試及補測程式載入（`0x800711C7`），保留原設定。
- [Windows Server 2025 執行紀錄](https://github.com/givemefish/Clio/actions/runs/53116914031/job/164483173454)，SDK 10.0.405。Release 建置 0 警告、0 錯誤。`dotnet test -c Release` 通過 60、失敗 0、略過 0，包含原有 44 項和新增 16 項。
- [驗收分支](https://github.com/givemefish/Clio/commit/afd2d04aeabe18ba7d89857d400a57ed06c3ee3c) 僅附加驗收流程和[補測程式](https://github.com/givemefish/Clio/blob/afd2d04aeabe18ba7d89857d400a57ed06c3ee3c/qa001/Program.cs)。執行 `dotnet run --project qa001/Probe.csproj -c Release` 的 13 組檢查全通過，涵蓋固定樣本 A、B（4 筆成功、3 筆問題）、定義切換、遮罩、串流、取消、資源所有權及 R1、R2。接著讀入執行器當場生成的合成 W3C 檔，200、404、UTC、來源與行號皆符合預期。共 14 組通過。
- 初驗版曾以 IIS Express 10 實際寫出的測試檔驗證。本次未重跑該實檔，未使用正式業務資料，亦未量測大型檔效能。

## Actions 用量

2027-01-01（台北時間），Clio 當日第 6 次執行，目的為獨立複驗 PR #1。分支 `acceptance/001-retest-fad4361` 的 [run 53116914031](https://github.com/givemefish/Clio/actions/runs/53116914031) 成功。單一標準 Windows 工作，限時 3 分鐘，流程歷時 45 秒。執行前已確認免費額度足夠。依[計價規則](https://docs.github.com/en/billing/reference/actions-runner-pricing)估計消耗 1 個 Windows 執行分鐘（US$0.01 免費額度）。Timing API 回報 Windows 計費時間 0 ms，實際扣抵以 GitHub 帳單為準。未上傳本機 Log 或成品。

## 後續

001 通過，可供 [002C](../tasks/002c-import.md) 在整合時使用。002C 仍需等解析器可供引用、002A 來源契約與 002B 儲存交付。
