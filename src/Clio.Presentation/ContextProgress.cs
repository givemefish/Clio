namespace Clio.Presentation;

/// <summary>有 UI 執行緒時轉回該執行緒，否則直接呼叫。</summary>
internal sealed class ContextProgress<T>(Action<T> handler) : IProgress<T>
{
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;

    public void Report(T value)
    {
        if (_context is null)
        {
            handler(value);
        }
        else
        {
            _context.Post(_ => handler(value), null);
        }
    }
}
