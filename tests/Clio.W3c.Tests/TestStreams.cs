namespace Clio.W3c.Tests;

/// <summary>每次最多傳回指定位元組數，用來切開多位元組字元與換行。</summary>
internal sealed class ChunkedStream(byte[] data, int chunkSize) : ReadOnlyStream
{
    private int _position;

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var count = Math.Min(Math.Min(chunkSize, buffer.Length), data.Length - _position);
        data.AsMemory(_position, count).CopyTo(buffer);
        _position += count;
        return ValueTask.FromResult(count);
    }
}

/// <summary>先傳回一段資料，之後一直等待到取消，模擬尚未讀完的檔案。</summary>
internal sealed class StallingStream(byte[] data) : ReadOnlyStream
{
    private bool _sent;

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_sent)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        _sent = true;
        data.CopyTo(buffer);
        return data.Length;
    }
}

/// <summary>先傳回開頭，再重複同一段內容直到指定長度，並記錄已讀取的位元組數。</summary>
internal sealed class RepeatingStream(byte[] header, byte[] row, long rowCount) : ReadOnlyStream
{
    private readonly long _length = header.Length + row.Length * rowCount;

    public long BytesRead { get; private set; }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var count = (int)Math.Min(buffer.Length, _length - BytesRead);
        for (var i = 0; i < count; i++)
        {
            var position = BytesRead + i;
            buffer.Span[i] = position < header.Length ? header[position] : row[(position - header.Length) % row.Length];
        }

        BytesRead += count;
        return ValueTask.FromResult(count);
    }
}

/// <summary>只支援非同步讀取，誤用同步讀取或 Seek 會直接失敗。</summary>
internal abstract class ReadOnlyStream : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => throw new NotSupportedException();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
