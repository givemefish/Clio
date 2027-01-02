using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Text;

namespace Clio.GeoIp.Tests;

/// <summary>
/// 依 <see href="https://github.com/maxmind/MaxMind-DB/blob/main/MaxMind-DB-spec.md">MaxMind DB 2.0 規格</see>寫出小型合成資料庫。
/// 與待測程式和讀取套件無關，只支援測試需要的型別。量測程式也使用這份檔案。
/// </summary>
internal sealed class MmdbWriter(int ipVersion = 6)
{
    private const int NoData = -1;

    /// <summary>節點的左右兩側。0 以上為節點編號，<see cref="NoData"/> 為無資料，其餘為資料位置。</summary>
    private readonly List<(int Left, int Right)> _nodes = [(NoData, NoData)];
    private readonly MemoryStream _data = new();
    private readonly Dictionary<string, int> _records = [];

    public string Type { get; init; } = "Clio-Test-City";

    public int MajorVersion { get; init; } = 2;

    public static readonly DateTimeOffset BuiltAt = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    /// <param name="network">網段。IPv6 資料庫中的 IPv4 放在 <c>::/96</c> 之下。</param>
    /// <param name="key">相同的值共用同一筆資料。</param>
    /// <param name="record">字串、整數、清單或字典。</param>
    public MmdbWriter Add(string network, string key, object record)
    {
        if (!_records.TryGetValue(key, out var offset))
        {
            _records[key] = offset = (int)_data.Length;
            Write(_data, record);
        }

        var parsed = IPNetwork.Parse(network);
        var bytes = parsed.BaseAddress.GetAddressBytes();
        var length = parsed.PrefixLength;
        if (ipVersion == 6 && bytes.Length == 4)
        {
            bytes = [.. new byte[12], .. bytes];
            length += 96;
        }

        var node = 0;
        for (var bit = 0; bit < length; bit++)
        {
            var right = (bytes[bit / 8] >> (7 - bit % 8) & 1) == 1;
            var next = right ? _nodes[node].Right : _nodes[node].Left;
            if (bit == length - 1)
            {
                next = -2 - offset;
            }
            else if (next < 0)
            {
                next = _nodes.Count;
                _nodes.Add((NoData, NoData));
            }

            _nodes[node] = right ? _nodes[node] with { Right = next } : _nodes[node] with { Left = next };
            node = next;
        }

        return this;
    }

    public MmdbWriter Place(string network, string code, string country, string? region = null)
    {
        var record = new Dictionary<string, object>
        {
            // 放在前面，確認略過不需要的欄位。
            ["city"] = new Dictionary<string, object> { ["names"] = new Dictionary<string, object> { ["en"] = "SECRET-CITY" } },
            ["country"] = new Dictionary<string, object>
            {
                ["iso_code"] = code, ["geoname_id"] = 1u, ["names"] = new Dictionary<string, object> { ["de"] = "x", ["en"] = country },
            },
        };
        if (region is not null)
        {
            record["subdivisions"] = new List<object>
            {
                new Dictionary<string, object> { ["iso_code"] = "R1", ["names"] = new Dictionary<string, object> { ["en"] = region } },
                new Dictionary<string, object> { ["names"] = new Dictionary<string, object> { ["en"] = "SECRET-SECOND" } },
            };
        }

        return Add(network, $"{code}|{country}|{region}", record);
    }

    /// <summary>查詢樹的長度，其後為 16 個 0 與資料區。</summary>
    public int TreeLength => _nodes.Count * 8;

    public byte[] ToArray()
    {
        using var file = new MemoryStream();
        Span<byte> word = stackalloc byte[4];
        foreach (var (left, right) in _nodes)
        {
            foreach (var side in new[] { left, right })
            {
                BinaryPrimitives.WriteUInt32BigEndian(word, (uint)(side >= 0 ? side : side == NoData ? _nodes.Count : _nodes.Count + 16 + (-2 - side)));
                file.Write(word);
            }
        }

        file.Write(new byte[16]);
        _data.WriteTo(file);
        file.Write([0xAB, 0xCD, 0xEF, .. "MaxMind.com"u8]);
        Write(file, new Dictionary<string, object>
        {
            ["node_count"] = (uint)_nodes.Count,
            ["record_size"] = (ushort)32,
            ["ip_version"] = (ushort)ipVersion,
            ["database_type"] = Type,
            ["languages"] = new List<object> { "en" },
            ["binary_format_major_version"] = (ushort)MajorVersion,
            ["binary_format_minor_version"] = (ushort)0,
            ["build_epoch"] = (ulong)BuiltAt.ToUnixTimeSeconds(),
            ["description"] = new Dictionary<string, object> { ["en"] = "合成\u0007資料" },
        });
        return file.ToArray();
    }

    private static void Write(Stream output, object value)
    {
        switch (value)
        {
            case string text:
                var bytes = Encoding.UTF8.GetBytes(text);
                Control(output, 2, bytes.Length);
                output.Write(bytes);
                break;
            case ushort number:
                Number(output, 5, number);
                break;
            case uint number:
                Number(output, 6, number);
                break;
            case ulong number:
                Number(output, 9, number);
                break;
            case Dictionary<string, object> map:
                Control(output, 7, map.Count);
                foreach (var (key, item) in map)
                {
                    Write(output, key);
                    Write(output, item);
                }

                break;
            case List<object> list:
                Control(output, 11, list.Count);
                list.ForEach(item => Write(output, item));
                break;
            default:
                throw new NotSupportedException();
        }
    }

    private static void Number(Stream output, int type, ulong value)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(bytes, value);
        var trimmed = bytes.TrimStart((byte)0);
        Control(output, type, trimmed.Length);
        output.Write(trimmed);
    }

    private static void Control(Stream output, int type, int size)
    {
        var high = type <= 7 ? type << 5 : 0;
        var extended = size switch { < 29 => Array.Empty<byte>(), < 285 => [(byte)(size - 29)], _ => throw new NotSupportedException() };
        output.WriteByte((byte)(high | (size < 29 ? size : 29)));
        if (type > 7)
        {
            output.WriteByte((byte)(type - 7));
        }

        output.Write(extended);
    }
}
