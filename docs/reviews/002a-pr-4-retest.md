# 002A · PR #4 複驗

**驗收結果：通過**

受驗提交 [1e086b62a69f3ea53a05512c3cc654023f1ae401](https://github.com/givemefish/Clio/commit/1e086b62a69f3ea53a05512c3cc654023f1ae401)。[初驗 R1–R5](002a-pr-4.md) 全數通過。Windows 本機 Release 方案測試通過 158 項（W3C 60、Presentation 64、Desktop 34），失敗與略過均為 0。原有 9 項獨立補測在另一測試專案全數通過，含 128 種來源組合、發布前取消、衝突提示、資料夾規則、路徑大小寫、最小視窗與三欄配置。 [原始補測](002a-pr-4-probe.cs.txt)

新增的 Automation Peer 測試通過，涵蓋請求、問題、篩選列與勾選切換。核對 `a24d37b` 和受驗提交，src、tests 的 Git 物件一致。專案負責人確認先前已在本機以 Windows 125% 顯示縮放實測通過。朗讀程式的實際語音輸出仍待驗證。 [交付方 Windows 執行紀錄](https://github.com/givemefish/Clio/actions/runs/53127971098)

較早版本 `9d62ded` 因本機前景限制，另在獨立分支用公開儲存庫的標準 Windows 執行器驗證。當日第 13 次，限時 5 分鐘，合成資料，歷時 81 秒，163 項通過，計費 0 ms。該版本的額外測試曾觀察到規則預覽展開後，窄視窗的輸入框下緣裁切 6 DIP，文字與焦點仍可操作。本次結論依 `1e086b6` 的完整本機測試。 [較早版本的獨立執行紀錄](https://github.com/givemefish/Clio/actions/runs/53125927362)

002A 驗收完成。002B 的時間排序修正另由 PR #5 追蹤。 [002B 驗收報告](002b-pr-5.md)
