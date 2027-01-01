namespace Clio.W3c;

/// <summary>
/// 以固定緩衝逐行讀取，只在 LF 換行並移除其前的 CR。
/// 不用 <see cref="TextReader.ReadLineAsync()"/>，因為它會把單獨的 CR 當成換行而使行號偏移，也沒有單行長度上限。
/// </summary>
internal sealed class LineReader(TextReader reader, int maxLineLength)
{
    private char[] _buffer = new char[32 * 1024];
    private int _start;
    private int _end;
    private bool _endOfInput;

    /// <summary>目前行的內容，不含換行。<see cref="IsTooLong"/> 為真時只保留開頭，供辨識註解。</summary>
    public string Line { get; private set; } = "";

    public long LineNumber { get; private set; }

    public bool IsTooLong { get; private set; }

    /// <summary>移到下一行。沒有更多資料時傳回 <see langword="false"/>。</summary>
    public async ValueTask<bool> MoveNextAsync(CancellationToken cancellationToken)
    {
        string? longLinePrefix = null;
        var scanned = _start;
        while (true)
        {
            var newline = _buffer.AsSpan(scanned, _end - scanned).IndexOf('\n');
            if (newline >= 0)
            {
                newline += scanned;
                // CR 只有在 LF 之前才是換行的一部分，檔尾單獨的 CR 屬於資料。
                var end = newline > _start && _buffer[newline - 1] == '\r' ? newline - 1 : newline;
                Complete(end, longLinePrefix);
                _start = newline + 1;
                return true;
            }

            if (_endOfInput)
            {
                if (_start == _end && longLinePrefix is null)
                {
                    return false;
                }

                Complete(_end, longLinePrefix);
                _start = _end;
                return true;
            }

            // 多保留一個字元給 CRLF 的 CR，讓長度剛好等於上限的行仍可通過。
            if (longLinePrefix is not null || _end - _start > maxLineLength + 1)
            {
                longLinePrefix ??= Prefix(_start, _end);
                _start = _end;
            }

            MakeRoom();
            scanned = _end;
            var read = await reader.ReadAsync(_buffer.AsMemory(_end), cancellationToken).ConfigureAwait(false);
            _end += read;
            _endOfInput = read == 0;
        }
    }

    private void Complete(int end, string? longLinePrefix)
    {
        LineNumber++;
        IsTooLong = longLinePrefix is not null || end - _start > maxLineLength;
        Line = longLinePrefix ?? (IsTooLong ? Prefix(_start, end) : new string(_buffer, _start, end - _start));
    }

    private string Prefix(int start, int end) => new(_buffer, start, Math.Min(end - start, FieldMap.Directive.Length));

    private void MakeRoom()
    {
        if (_start > 0)
        {
            _buffer.AsSpan(_start, _end - _start).CopyTo(_buffer);
            _end -= _start;
            _start = 0;
        }

        if (_end == _buffer.Length)
        {
            Array.Resize(ref _buffer, _buffer.Length * 2);
        }
    }
}
