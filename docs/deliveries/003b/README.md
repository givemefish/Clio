# 003B 交付說明 · DuckDB 統計與分頁

**狀態**　驗收問題 [R1 至 R3](#驗收修正)已修正，待 Codex 複驗。依[任務書](../../tasks/003b-queries.md)與 [PR #21](https://github.com/givemefish/Clio/pull/21) 的補充條件實作，以含 PR #18 的 `main`（`b60090d`）為基礎。只交付資料層與測試，沒有改畫面。

## 變更摘要

| 位置 | 內容 |
| --- | --- |
| `Clio.Storage/AnalysisSql.cs` | 統計用的全部 SQL。四支 API 共用同一份條件 |
| `Clio.Storage/AnalysisReader.cs` | 執行查詢、補空桶、轉成 003A 的契約型別 |
| `DuckDbSessionStore` | 實作 `IAnalysisQueryService`，沿用既有的工作階段檢查、連線與取消 |
| `Sql.cs`、`DuckDbExtensions.cs` | 請求清單的 SQL 與讀取方式抽出共用，002 的查詢文字不變 |

資料表沒有修改。003A 的契約只有兩處小幅補強：`GroupQuery` 建立時拒絕未知的分組與排序，`SourceGroup.Create` 可選擇傳入取消權杖。

## 做法

- **參數與白名單**　來源、URL、時段、狀態與群組對應都以參數傳入。分組與排序由列舉對應到固定文字。未知值在建立 `GroupQuery` 時即拒絕，空選來源也不例外。
- **P95**　使用 `quantile_disc(…, 0.95)`。常數為 DECIMAL，取第 ceil(95 × n / 100) 筆，不插值。測試對 1 至 130 筆逐一核對。
- **傳輸量**　DuckDB 加總 `BIGINT` 得到 128 位元整數，讀取時轉為 `Int128`。
- **比例排序**　以長除法取比例的前兩位（2^63 進位），兩個排序鍵依序比較。64 位元範圍內的任何兩個不同分數都能區分，不使用浮點數，中間值也不會超出 `HUGEINT`。
- **背景準備**　掃描來源、建立群組與組成參數都在 `StorageSession` 的背景工作內進行，讀取每個來源前檢查取消。
- **來源分組**　由 `SourceGroup.Create` 把來源對應到群組順序，再交給 DuckDB 聚合、排序與分頁。
- **總數**　分組頁以一次查詢同時取得總組數與該頁，頁碼超出範圍時仍回報總數。符合請求先計數再取頁，使用相同條件。

## 驗收對照

| 編號 | 測試 |
| --- | --- |
| B1 | `Clio.Import.Tests` 的 `AnalysisTests.B1_*`：`SampleT.Write` 寫出檔案，經既有匯入流程進入 DuckDB。核對六組對帳值、四個分鐘桶與缺時、三種分組、逐頁順序 A3 與 B2、A4 的最後一 tick、500、4xx、未記錄、空選、未知來源、空桶，以及問題數 |
| B2 | `Clio.Storage.Tests` 的 `AnalysisTests.B2_*`：19 與 20、重複值、零、全缺、兩個方向各自的缺值與零、總和超過 `Int64.MaxValue`、合併後重算 |
| B3 | `AnalysisTests.B3_*`：134 組含 130 組並列，每頁 50 組共三頁。三種排序、比例的完整精度、未知比例、缺值與同名文字、來源順序、特殊字元的 URL。正式與測試的 WEB01 在 `B1_groups_*` |
| B4 | `AnalysisTests.B4_*`：執行計畫確認條件在取頁之前，且未讀取欄位明細與 `client_ip`。來源準備不在呼叫端執行，取消後不再讀取其餘來源，同一工作階段仍可查。兩個同來源 ID 的工作階段互不影響。002 的既有測試全數通過 |

取消測試涵蓋已取消與執行途中取消。途中取消時查詢可能已經完成，所以該測試只確認之後仍可查。陳述式會中途停止，由既有的 `Canceled_query_stops_a_running_statement` 驗證，兩者使用同一條執行路徑。

## 重現步驟

```powershell
dotnet build Clio.slnx -c Release
dotnet test Clio.slnx -c Release --no-build
dotnet run -c Release docs/deliveries/003b/measure.cs
dotnet run -c Release docs/deliveries/003b/measure.cs -- 201
```

只看本次新增的測試，可在 Storage 與 Import 測試專案加上 `--filter AnalysisTests`。

## 測試結果

Release 建置 0 警告、0 錯誤，各專案失敗皆為 0。

| 專案 | [Windows Server 2025 x64](https://github.com/givemefish/Clio/actions/runs/53175500492) | Ubuntu 24.04 x64，SDK 10.0.116 |
| --- | --- | --- |
| Storage（新增 29） | 通過 56 | 通過 55、略過 1（需要 Windows 檔案鎖定） |
| Import（新增 5） | 通過 84 | 通過 84 |
| Application（新增 1） | 通過 58 | 通過 58 |
| Presentation | 通過 83 | 通過 83 |
| W3c | 未執行，本次沒有修改 | 通過 60 |
| Desktop | 通過 58 | 不適用 |

Windows 受測提交為 `23c0c23`，`src` 與 `tests` 和修正提交 `80c2790` 相同，只多了暫時的工作流程檔，執行後已移除。

## 查詢耗時

[measure.cs](measure.cs) 產生 100 萬筆合成請求，含 8 個來源、4 台主機、20,000 條 URL，分布於 24 小時。約 2% 為 5xx，1% 缺時，1% 缺狀態，5% 缺耗時。每項執行 11 次，以下為毫秒，格式為首次／其後 10 次的中位數。首次查詢是在匯入後立即執行，資料可能仍在記憶體中，不代表冷啟動。

| 查詢 | Windows Server 2025 | Ubuntu，4 核心、16 GB |
| --- | --- | --- |
| 摘要，不限 | 45／35 | 26／20 |
| 摘要，1 小時與 5xx | 13／12 | 8／5 |
| 趨勢，不限 | 66／55 | 35／25 |
| URL 分組，按 5xx 數，首頁 | 37／35 | 15／14 |
| URL 分組，按比例，末頁 | 44／43 | 19／19 |
| 主機分組 | 44／18 | 28／8 |
| 符合請求首頁，1 小時與 5xx | 23／16 | 9／8 |
| 符合請求最後一頁，不限 | 120／124 | 81／85 |
| 取消趨勢查詢 | 5 | 10 |

只代表這個規模與環境，不推估更大的資料。

## 驗收修正

對應 [PR #22 的驗收報告](https://github.com/givemefish/Clio/blob/b3662e6179ccdfdfa5b48857ef08a0151b3ea0ca/docs/reviews/003b-pr-22.md)。

| 編號 | 修正 | 驗證 |
| --- | --- | --- |
| R1 | 比例改用兩個精確的整數鍵，仍由 DuckDB 排序與分頁 | `B3_ratio_sort_is_exact` 含報告的反例，以及接近 `Int64.MaxValue` 的分子與分母。`B3_equal_ratios_*` 確認相等的比例仍依基準筆數與鍵排序。兩者執行正式的排序文字 |
| R2 | 四支 API 的來源掃描、群組與參數準備移到背景，並檢查取消 | `B4_sources_are_prepared_off_the_caller_*`：讓來源清單在讀取途中停住，確認呼叫端已取回未完成的工作、讀取的執行緒不同，取消後不再讀取，之後仍可查 |
| R3 | 末頁依實際總數計算，URL 分組也一併修正。非正整數的筆數會提示並結束 | 1、199、200、201、20,001 筆都取得有資料的末頁。199 筆為第 1 頁 199 筆，201 筆為第 2 頁 1 筆，Windows 也執行了這兩項 |
| 非阻擋項目 | 未知的分組與排序改在建立 `GroupQuery` 時拒絕 | `Unknown_grouping_and_sorting_are_rejected` |

## GitHub Actions 執行紀錄

| 日期（台北） | 目的 | 分支 | 結果 | 額度 |
| --- | --- | --- | --- | --- |
| 2027-01-02 01:34 | Windows 回歸測試與耗時量測 | `claude/project-thread-n4opt7` | [通過](https://github.com/givemefish/Clio/actions/runs/53174075447)，3 分 19 秒 | 公開儲存庫的標準執行器，免費。當日第 6 次 |
| 2027-01-02 01:46 | R1 至 R3 的複測與耗時量測 | `claude/project-thread-n4opt7` | [通過](https://github.com/givemefish/Clio/actions/runs/53175500492)，3 分 19 秒 | 同上，當日第 7 次 |

## 未驗證

- **大檔效能與記憶體**　P95 會在記憶體中保留該範圍的全部耗時值，超過 100 萬筆的情況尚未量測，屬於 006。
- **畫面**　屬於 003C 至 003E。
