# Task 002A · PR #3 明細裁切複驗

**驗收結果：通過**　[PR #3](https://github.com/givemefish/Clio/pull/3) 的 [受驗提交 375ce2daf7a7cd431cd470df31c4016af8311d8e](https://github.com/givemefish/Clio/commit/375ce2daf7a7cd431cd470df31c4016af8311d8e) 已修正 [PR #2 的 R1](002a-pr-2.md)。兩組縮窗案例都能看到並操作關閉按鈕與捲軸，焦點可回到原列。本次結論限於原版 002A 的修正，多主機增補另行驗收。

## R1 修正前後

本機使用 A、B 合成資料，開啟 A.log 第 3 行的明細，將焦點移到分隔線，依序測試以下兩組操作。數值單位均為 DIP，座標由內容區左緣起算。

| 視窗寬度 | 左移次數 | 縮窗後內容寬 | 明細寬度變化 | 按鈕右緣，PR #2 → PR #3 | 結果 |
| --- | ---: | ---: | ---: | ---: | --- |
| 1360 → 1120 | 20 | 1104 | 740 → 570 | 1243 → 1073 | [右側剩 31](https://github.com/givemefish/Clio/blob/375ce2daf7a7cd431cd470df31c4016af8311d8e/docs/deliveries/002a/16-widened-1360-to-1120x820.png) |
| 1600 → 1360 | 32 | 1344 | 980 → 810 | 1483 → 1313 | [右側剩 31](https://github.com/givemefish/Clio/blob/375ce2daf7a7cd431cd470df31c4016af8311d8e/docs/deliveries/002a/16-widened-1600-to-1360x820.png) |

- [修正程式](https://github.com/givemefish/Clio/blob/375ce2daf7a7cd431cd470df31c4016af8311d8e/src/Clio.Desktop/ExplorerView.xaml.cs#L138-L185) 隨可用寬度更新明細欄上限，為清單保留 480、分隔線保留 14。縮小時保留偏好寬度，放大後恢復。分隔線隱藏前若有焦點，改由關閉按鈕接手。
- [三項回歸測試](https://github.com/givemefish/Clio/blob/375ce2daf7a7cd431cd470df31c4016af8311d8e/tests/Clio.Desktop.Tests/MainWindowTests.cs#L245-L324) 在本機 WPF 視窗通過。系統滑鼠點選關閉、重新開啟、Esc、選取與焦點、切換覆蓋模式及還原欄寬皆符合預期。本機重新產生的兩張縮窗截圖與上表連結的檔案逐一比對，內容相同。
- 另以長路徑覆蓋 1101 → 1100 → 1099 → 1024 → 1100 → 1120 → 1360。檢查並排和覆蓋切換、按鈕與捲軸的可見範圍、捲至底部與回頂、恢復 740 寬度及 Esc 焦點。1100 為此受驗版的門檻，後續多主機版應依新版設計重驗。

## 本機測試

2027-01-01，Windows x64、.NET SDK 10.0.403、.NET 10.0.14，96 DPI。獨立工作目錄的 Release 建置均為 0 警告、0 錯誤，`git diff --check` 通過。

| 測試 | 通過 | 失敗 | 略過 |
| --- | ---: | ---: | ---: |
| W3c | 60 | 0 | 0 |
| Presentation | 30 | 0 | 0 |
| Desktop | 18 | 0 | 0 |
| 專案合計 | 108 | 0 | 0 |
| 另計獨立補測 | 6 | 0 | 0 |

此版 `Clio.slnx` 僅含 W3c 與其測試，兩個介面測試專案另行指定。以下指令在受驗提交根目錄執行。桌面測試需測試視窗保持前景。

```powershell
foreach ($target in 'Clio.slnx', 'tests/Clio.Presentation.Tests', 'tests/Clio.Desktop.Tests') {
    dotnet build $target -c Release
    dotnet test $target -c Release --no-build
}
```

- 獨立測試專案重用 [TestWindow](https://github.com/givemefish/Clio/blob/375ce2daf7a7cd431cd470df31c4016af8311d8e/tests/Clio.Desktop.Tests/Ui.cs)。6 項涵蓋原兩組失敗案例、長路徑跨門檻切換、資料夾按鈕與失敗後重試，以及兩組 1.25 倍 WPF 內容縮放。
- **尚未驗證**　實際 Windows 顯示設定 125%（120 DPI）。本機維持 96 DPI，內容縮放只提供模擬結果。後續請以 120 DPI 在 1360 × 820 和 1024 × 700 走查長文字、關閉、焦點與切換頁籤。
- 已核對[交付方的 Windows 執行紀錄](https://github.com/givemefish/Clio/actions/runs/53119795510/job/164492247508)與 `9b48334`，其 `src`、`tests` Git 物件均與受驗版相同。本次 Codex 複驗全程在本機執行，新增 Actions 用量為 0。

## 下一步

R1 結案。接續[002A 多主機增補 A6–A10](../tasks/002a-shell.md)，以包含本次修正的版本為基準，保留 A1–A5 及 R1 回歸測試。來源樹開啟後須以剩餘可用寬度複查明細按鈕、捲軸與焦點。
