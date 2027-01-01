using Clio.Application;

namespace Clio.Import;

/// <summary>
/// 累積一批後在背景寫入，同時繼續解析下一批。前一批寫完之前不會送出下一批，
/// 因此記憶體中最多只有寫入中與累積中的兩批。
/// </summary>
internal sealed class BatchWriter(ISessionWriter writer, ImportOptions options, CancellationToken cancellationToken) : IAsyncDisposable
{
    private List<RequestDetail> _requests = [];
    private List<IssueSummary> _issues = [];
    private long _bytes;
    private Task _writing = Task.CompletedTask;

    public ValueTask AddAsync(RequestDetail request, long bytes) => AddAsync(request, null, bytes);

    public ValueTask AddAsync(IssueSummary issue) => AddAsync(null, issue, 64);

    /// <summary>寫入最後不足一批的資料，並等待全部完成。</summary>
    public async Task FinishAsync()
    {
        await SendAsync().ConfigureAwait(false);
        await _writing.ConfigureAwait(false);
    }

    /// <summary>等待進行中的寫入結束，之後才能放棄工作階段。錯誤已由其他呼叫回報。</summary>
    public async ValueTask DisposeAsync() =>
        await _writing.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    private async ValueTask AddAsync(RequestDetail? request, IssueSummary? issue, long bytes)
    {
        // 加入後會超過大小時先送出既有資料，過大的單筆因此獨立成批。
        if (_bytes + bytes > options.BatchBytes)
        {
            await SendAsync().ConfigureAwait(false);
        }

        if (request is not null)
        {
            _requests.Add(request);
        }
        else
        {
            _issues.Add(issue!);
        }

        _bytes += bytes;
        if (_requests.Count + _issues.Count >= options.BatchRows || _bytes >= options.BatchBytes)
        {
            await SendAsync().ConfigureAwait(false);
        }
    }

    private async ValueTask SendAsync()
    {
        if (_requests.Count + _issues.Count == 0)
        {
            return;
        }

        await _writing.ConfigureAwait(false);
        _writing = writer.WriteAsync(_requests, _issues, cancellationToken);
        _requests = [];
        _issues = [];
        _bytes = 0;
    }
}
