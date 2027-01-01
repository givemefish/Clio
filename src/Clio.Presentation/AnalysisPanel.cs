namespace Clio.Presentation;

public enum PanelState
{
    /// <summary>尚未查詢，或沒有可查詢的來源。</summary>
    Idle,
    Loading,
    Ready,
    Failed,

    /// <summary>使用者取消，可用目前條件重試。</summary>
    Canceled,
}

/// <summary>分析頁的一個查詢區塊。開始新的查詢就清除舊值，晚到的成功、失敗與收尾都不會改變畫面。</summary>
/// <param name="name">用於訊息的名稱。</param>
/// <param name="changed">狀態改變後呼叫。</param>
public sealed class AnalysisPanel<T>(string name, Action changed) : ObservableObject
    where T : class
{
    // 權杖來源同時代表「目前這次查詢」。
    private CancellationTokenSource _current = new();

    public PanelState State { get; private set; }

    /// <summary>只有 <see cref="PanelState.Ready"/> 時才有值。</summary>
    public T? Value { get; private set; }

    public bool IsLoading => State == PanelState.Loading;

    public bool IsReady => State == PanelState.Ready;

    public bool CanRetry => State is PanelState.Failed or PanelState.Canceled;

    public string Message => State switch
    {
        PanelState.Loading => $"正在查詢{name}…",
        PanelState.Failed => $"無法取得{name}，請重試。",
        PanelState.Canceled => $"已取消查詢，{name}尚未完成。",
        _ => "",
    };

    internal async Task StartAsync(Func<CancellationToken, Task<T>> query)
    {
        var current = Restart();
        Show(PanelState.Loading, null);
        T? value = null;
        try
        {
            value = await query(current.Token);
        }
        catch (Exception)
        {
            // 例外訊息可能含路徑或 SQL，畫面只提供重試。
        }

        if (current == _current)
        {
            Show(value is null ? PanelState.Failed : PanelState.Ready, value);
        }
    }

    /// <summary>由使用者取消。已完成的結果不受影響。</summary>
    internal void Cancel()
    {
        if (IsLoading)
        {
            Restart();
            Show(PanelState.Canceled, null);
        }
    }

    internal void Reset()
    {
        Restart();
        Show(PanelState.Idle, null);
    }

    private CancellationTokenSource Restart()
    {
        _current.Cancel();
        return _current = new();
    }

    private void Show(PanelState state, T? value)
    {
        State = state;
        Value = value;
        Raise(nameof(State), nameof(Value), nameof(IsLoading), nameof(IsReady), nameof(CanRetry), nameof(Message));
        changed();
    }
}
