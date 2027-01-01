using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Clio.W3c;

/// <summary>
/// 串流解析 IIS W3C Log。欄位定義只在單次呼叫內有效，同一個執行個體可依序或同時解析多份檔案。
/// </summary>
public sealed class W3cLogParser
{
    /// <summary>預設的單行長度上限（字元），避免缺少換行的損壞檔案整份載入記憶體。</summary>
    public const int DefaultMaxLineLength = 1024 * 1024;

    private readonly int _maxLineLength;

    /// <summary>建立解析器。</summary>
    /// <param name="maxLineLength">單行長度上限（字元，不含換行）。超過時回報錯誤並從下一行繼續。</param>
    public W3cLogParser(int maxLineLength = DefaultMaxLineLength)
    {
        // 上限避免緩衝區加倍時超出陣列大小。
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLineLength, FieldMap.Directive.Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxLineLength, 256 * 1024 * 1024);
        _maxLineLength = maxLineLength;
    }

    /// <summary>串流解析檔案，以 <paramref name="path"/> 作為檔案識別。可讀取 IIS 仍在寫入的檔案。</summary>
    public async IAsyncEnumerable<W3cParseResult> ParseFileAsync(
        string path,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var stream = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.ReadWrite | FileShare.Delete,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
            BufferSize = 0,
        });
        await using (stream.ConfigureAwait(false))
        {
            await foreach (var result in ParseAsync(stream, path, cancellationToken).ConfigureAwait(false))
            {
                yield return result;
            }
        }
    }

    /// <summary>串流解析 UTF-8 資料，依原始順序逐列傳回成功與錯誤結果。不會關閉 <paramref name="stream"/>。</summary>
    /// <param name="stream">從檔案開頭開始的資料流。</param>
    /// <param name="source">附在每筆結果上的檔案識別。</param>
    /// <param name="cancellationToken">取消時擲出 <see cref="OperationCanceledException"/>。</param>
    public async IAsyncEnumerable<W3cParseResult> ParseAsync(
        Stream stream,
        string source,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var text = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 64 * 1024, leaveOpen: true);
        var lines = new LineReader(text, _maxLineLength);
        FieldMap? fields = null;

        while (true)
        {
            // 緩衝區內的資料不會觸發 I/O，因此每列都要自行檢查取消。
            cancellationToken.ThrowIfCancellationRequested();
            if (!await lines.MoveNextAsync(cancellationToken).ConfigureAwait(false))
            {
                yield break;
            }

            if (ParseLine(lines, source, ref fields) is { } result)
            {
                yield return result;
            }
        }
    }

    private W3cParseResult? ParseLine(LineReader lines, string source, ref FieldMap? fields)
    {
        var line = lines.Line;
        var lineNumber = lines.LineNumber;

        if (!lines.IsTooLong && string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        if (line.StartsWith('#'))
        {
            if (!line.StartsWith(FieldMap.Directive, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            // 定義無效時清除舊對應，避免後續資料列套用錯誤的欄位。
            fields = lines.IsTooLong ? null : FieldMap.TryParse(line);
            if (fields is not null)
            {
                return null;
            }

            return lines.IsTooLong
                ? TooLong()
                : new W3cParseError(source, lineNumber, W3cParseErrorKind.InvalidFieldsDirective, "#Fields: 沒有欄名或欄名重複。");
        }

        if (lines.IsTooLong)
        {
            return TooLong();
        }

        return fields is null
            ? new W3cParseError(source, lineNumber, W3cParseErrorKind.MissingFieldsDirective, "資料列之前沒有有效的 #Fields: 定義。")
            : ParseRow(source, lineNumber, fields, line);

        W3cParseError TooLong() =>
            new(source, lineNumber, W3cParseErrorKind.LineTooLong, $"單行長度超過上限 {_maxLineLength} 字元。");
    }

    private static W3cParseResult ParseRow(string source, long lineNumber, FieldMap fields, string line)
    {
        var ranges = new Range[fields.Names.Count];
        var count = 0;
        foreach (var range in line.AsSpan().Split(' '))
        {
            if (range.Start.Value == range.End.Value)
            {
                continue;
            }

            if (count < ranges.Length)
            {
                ranges[count] = range;
            }

            count++;
        }

        if (count != ranges.Length)
        {
            return new W3cParseError(source, lineNumber, W3cParseErrorKind.FieldCountMismatch, $"欄位數不符，預期 {ranges.Length} 欄，實際 {count} 欄。");
        }

        // 固定檢查順序，一列只回報第一個格式錯誤。
        if (!TryGetTimestamp(out var timestamp))
        {
            return new W3cParseError(source, lineNumber, W3cParseErrorKind.InvalidDateTime, "date 與 time 無法合成有效的 UTC 時間。");
        }

        string? invalid = null;
        var status = Number(fields.Status, int.MaxValue);
        var subStatus = Number(fields.SubStatus, int.MaxValue);
        var win32Status = Number(fields.Win32Status);
        var bytesSent = Number(fields.BytesSent);
        var bytesReceived = Number(fields.BytesReceived);
        var timeTaken = Number(fields.TimeTaken);
        if (invalid is not null)
        {
            return new W3cParseError(source, lineNumber, W3cParseErrorKind.InvalidNumber, $"{invalid} 不是有效的非負整數或超出範圍。", invalid);
        }

        return new W3cLogEntry(source, lineNumber, fields, line, ranges)
        {
            Timestamp = timestamp,
            Status = (int?)status,
            SubStatus = (int?)subStatus,
            Win32Status = win32Status,
            BytesSent = bytesSent,
            BytesReceived = bytesReceived,
            TimeTakenMilliseconds = timeTaken,
        };

        // 欄位未列出或為 "-" 時傳回空範圍。
        ReadOnlySpan<char> Value(int index)
        {
            var value = index < 0 ? default : line.AsSpan(ranges[index]);
            return value is "-" ? default : value;
        }

        long? Number(int index, long max = long.MaxValue)
        {
            var text = Value(index);
            if (text.IsEmpty)
            {
                return null;
            }

            // long.TryParse 會忽略尾端的 NUL，因此先確認全部都是數字。
            if (!text.ContainsAnyExceptInRange('0', '9')
                && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                && number <= max)
            {
                return number;
            }

            invalid ??= fields.Names[index];
            return null;
        }

        bool TryGetTimestamp(out DateTimeOffset? result)
        {
            result = null;
            var dateText = Value(fields.Date);
            var timeText = Value(fields.Time);
            if (dateText.IsEmpty || timeText.IsEmpty)
            {
                return true;
            }

            if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || !TimeOnly.TryParseExact(timeText, "HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                return false;
            }

            result = new DateTimeOffset(date, time, TimeSpan.Zero);
            return true;
        }
    }
}
