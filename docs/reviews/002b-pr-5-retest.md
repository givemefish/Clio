# 002B · PR #5 複驗

**驗收結果：通過**

受驗提交 [2169cff9cee3af1fdee6324930e3b39473760af1](https://github.com/givemefish/Clio/commit/2169cff9cee3af1fdee6324930e3b39473760af1)。[初驗 R1](002b-pr-5.md) 已修正。DuckDB 以 BIGINT 儲存 UTC ticks，保留 100 奈秒精度，查詢按原值排序並還原 UTC。原始補測中，14:00:00.0000001 正確排在 14:00:00.0000002 前，讀回值與原值相等。新增的回歸測試也涵蓋同時刻、缺值置末、分頁與明細往返。

Windows 本機 .NET SDK 10.0.403 執行 `dotnet build Clio.slnx -c Release`，0 警告、0 錯誤。執行 `dotnet test tests/Clio.Storage.Tests -c Release --no-restore`，27 項儲存測試加上 1 項原始補測全部通過，涵蓋 B1–B8，0 失敗、0 略過。原始補測從[初驗文件](002b-pr-5-probe.cs.txt)複製至獨立工作目錄。受驗提交的 src 與 tests 和交付方受驗提交 `bdb785d` 一致。 [交付方 Windows 紀錄](https://github.com/givemefish/Clio/actions/runs/53149967071)

本次未啟動 Actions，僅重跑儲存測試。Windows 大量資料與磁碟不足仍待驗證。

002B 的驗收前置條件已滿足。002C 可使用包含此修正的版本整合匯入。 [002C 任務書](../tasks/002c-import.md)
