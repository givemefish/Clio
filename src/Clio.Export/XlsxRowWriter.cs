using System.Buffers;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Clio.Application;

namespace Clio.Export;

/// <summary>儲存格文字超過 Excel 的上限。</summary>
internal sealed class CellTooLongException() : Exception("文字超過單一儲存格的長度上限。");

/// <summary>
/// 以 .NET 內建的 ZIP 串流寫出 XLSX。文字一律存為 <c>inlineStr</c>，不產生公式、連結或共用字串表，
/// 因此不需把文字留在記憶體。超過列數上限時接續到下一張工作表並重複標題。
/// </summary>
/// <param name="stream">可搜尋的空白檔案。</param>
/// <param name="columns">輸出欄位。</param>
/// <param name="name">第一張工作表的名稱，之後依序加上 <c>_2</c>、<c>_3</c>。</param>
/// <param name="maxRows">單張工作表的列數上限，含標題。</param>
internal sealed class XlsxRowWriter(
    Stream stream, IReadOnlyList<ExportColumn> columns, string name, int maxRows = XlsxRowWriter.MaxRows) : RowWriter
{
    /// <summary>Excel 單張工作表的列數上限，含標題。</summary>
    public const int MaxRows = 1_048_576;

    /// <summary>Excel 單一儲存格的長度上限，以 UTF-16 單位計算。</summary>
    public const int MaxCellLength = 32_767;

    /// <summary>Excel 只保留 15 位有效數字，超出時改存文字。</summary>
    public const long MaxExactInteger = 999_999_999_999_999;

    private const string Declaration = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""";
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml";

    private readonly ArrayBufferWriter<byte> _buffer = new(2 * FlushThreshold);
    private readonly ZipArchive _archive = new(stream, ZipArchiveMode.Create, leaveOpen: true);
    private readonly string[] _letters = [.. columns.Select((_, index) => Letters(index))];
    private Stream? _sheet;
    private int _sheets;
    private int _row;

    public override ValueTask BeginAsync(CancellationToken cancellationToken) => OpenSheetAsync(cancellationToken);

    public override async ValueTask WriteAsync(ExportRow row, CancellationToken cancellationToken)
    {
        if (_row == maxRows)
        {
            await CloseSheetAsync(cancellationToken).ConfigureAwait(false);
            await OpenSheetAsync(cancellationToken).ConfigureAwait(false);
        }

        var number = StartRow();
        for (var index = 0; index < _letters.Length; index++)
        {
            var value = row.Values[index];
            switch (value.Type)
            {
                case null:
                    // 缺值不產生儲存格，與空字串不同。
                    break;
                case ExportValueType.Integer when value.Integer is >= -MaxExactInteger and <= MaxExactInteger:
                    Put($"""<c r="{_letters[index]}{number}" s="1"><v>{value.ToText()}</v></c>""");
                    break;
                default:
                    PutText(index, number, value.ToText()!);
                    break;
            }
        }

        _buffer.Write("</row>"u8);
        if (_buffer.WrittenCount >= FlushThreshold)
        {
            await FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public override async ValueTask CompleteAsync(CancellationToken cancellationToken)
    {
        await CloseSheetAsync(cancellationToken).ConfigureAwait(false);
        var sheets = Enumerable.Range(1, _sheets).ToList();
        await WritePartAsync("xl/workbook.xml",
            $"""<workbook xmlns="{Main}" xmlns:r="{Relationships}"><sheets>"""
            + string.Concat(sheets.Select(n => $"""<sheet name="{(n == 1 ? name : $"{name}_{n}")}" sheetId="{n}" r:id="rId{n}"/>"""))
            + "</sheets></workbook>", cancellationToken).ConfigureAwait(false);
        await WritePartAsync("xl/_rels/workbook.xml.rels",
            $"""<Relationships xmlns="{PackageRelationships}">"""
            + string.Concat(sheets.Select(n => $"""<Relationship Id="rId{n}" Type="{Relationships}/worksheet" Target="worksheets/sheet{n}.xml"/>"""))
            + $"""<Relationship Id="rId{_sheets + 1}" Type="{Relationships}/styles" Target="styles.xml"/></Relationships>""",
            cancellationToken).ConfigureAwait(false);

        // 樣式 1 為整數格式，避免 12 位以上的數字顯示成科學記號。
        await WritePartAsync("xl/styles.xml",
            $"""
            <styleSheet xmlns="{Main}"><fonts count="1"><font><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="2"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="1" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>
            """, cancellationToken).ConfigureAwait(false);
        await WritePartAsync("_rels/.rels",
            $"""<Relationships xmlns="{PackageRelationships}"><Relationship Id="rId1" Type="{Relationships}/officeDocument" Target="xl/workbook.xml"/></Relationships>""",
            cancellationToken).ConfigureAwait(false);
        await WritePartAsync("[Content_Types].xml",
            """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/>"""
            + $"""<Override PartName="/xl/workbook.xml" ContentType="{ContentType}.sheet.main+xml"/><Override PartName="/xl/styles.xml" ContentType="{ContentType}.styles+xml"/>"""
            + string.Concat(sheets.Select(n => $"""<Override PartName="/xl/worksheets/sheet{n}.xml" ContentType="{ContentType}.worksheet+xml"/>"""))
            + "</Types>", cancellationToken).ConfigureAwait(false);

        // 寫出 ZIP 目錄，缺少目錄的檔案無法開啟。
        await _archive.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// XML 不允許的字元依 OOXML 規則寫成 <c>_xHHHH_</c>。CR 會被 XML 讀取器改為 LF，因此同樣處理。
    /// 原文恰好符合此寫法時跳脫開頭的底線，讀回時才不會被誤解。
    /// </summary>
    internal static string Escape(string text)
    {
        if (!text.AsSpan().ContainsAny(Special) && !text.AsSpan().ContainsAnyInRange('\uD800', '\uDFFF'))
        {
            return text;
        }

        var result = new StringBuilder(text.Length + 16);
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (char.IsHighSurrogate(character) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                result.Append(character).Append(text[++index]);
                continue;
            }

            _ = character switch
            {
                '&' => result.Append("&amp;"),
                '<' => result.Append("&lt;"),
                '>' => result.Append("&gt;"),
                '\t' or '\n' => result.Append(character),
                '_' when IsEscape(text.AsSpan(index)) => result.Append("_x005F_"),
                < ' ' or '\uFFFE' or '\uFFFF' => result.Append(CultureInfo.InvariantCulture, $"_x{(int)character:X4}_"),
                _ when char.IsSurrogate(character) => result.Append('\uFFFD'),
                _ => result.Append(character),
            };
        }

        return result.ToString();

        static bool IsEscape(ReadOnlySpan<char> value) =>
            value.Length >= 7 && value[1] == 'x' && value[6] == '_' && !value[2..6].ContainsAnyExcept(HexDigits);
    }

    private static readonly SearchValues<char> HexDigits = SearchValues.Create("0123456789ABCDEFabcdef");

    private static readonly SearchValues<char> Special =
        SearchValues.Create([.. Enumerable.Range(0, 32).Select(n => (char)n), '&', '<', '>', '_', '\uFFFE', '\uFFFF']);

    /// <summary>0 為 A，26 為 AA。</summary>
    private static string Letters(int index) => (index < 26 ? "" : Letters(index / 26 - 1)) + (char)('A' + index % 26);

    /// <summary>
    /// 欄寬，單位約為一個數字的寬度。資料以串流寫出，無法依內容計算，因此依欄位固定。
    /// 數值欄須容納最長的內容，否則 Excel 顯示為 ########。
    /// </summary>
    private static int Width(ExportColumn column) => Math.Max(column.Name.Length + 3, column switch
    {
        { Type: ExportValueType.Timestamp } => 30,
        { Field: ExportField.BytesSent or ExportField.BytesReceived or ExportField.TimeTaken } => 21,
        { Type: ExportValueType.Integer } => 12,
        { Field: ExportField.UriStem } => 50,
        { Field: ExportField.FileName or ExportField.RefererSite } => 30,
        _ => 18,
    });

    private async ValueTask OpenSheetAsync(CancellationToken cancellationToken)
    {
        _sheets++;
        _row = 0;
        _sheet = await _archive.CreateEntry($"xl/worksheets/sheet{_sheets}.xml", CompressionLevel.Fastest)
            .OpenAsync(cancellationToken).ConfigureAwait(false);
        Put($"""{Declaration}<worksheet xmlns="{Main}"><cols>""");
        for (var index = 0; index < columns.Count; index++)
        {
            Put($"""<col min="{index + 1}" max="{index + 1}" width="{Width(columns[index])}" customWidth="1"/>""");
        }

        _buffer.Write("</cols><sheetData>"u8);
        var number = StartRow();
        for (var index = 0; index < columns.Count; index++)
        {
            PutText(index, number, columns[index].Name);
        }

        _buffer.Write("</row>"u8);
    }

    private async ValueTask CloseSheetAsync(CancellationToken cancellationToken)
    {
        _buffer.Write("</sheetData></worksheet>"u8);
        await FlushAsync(cancellationToken).ConfigureAwait(false);
        await _sheet!.DisposeAsync().ConfigureAwait(false);
    }

    private async ValueTask FlushAsync(CancellationToken cancellationToken)
    {
        await _sheet!.WriteAsync(_buffer.WrittenMemory, cancellationToken).ConfigureAwait(false);
        _buffer.ResetWrittenCount();
    }

    private async ValueTask WritePartAsync(string path, string content, CancellationToken cancellationToken)
    {
        var part = await _archive.CreateEntry(path, CompressionLevel.Fastest).OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (part.ConfigureAwait(false))
        {
            await part.WriteAsync(Encoding.UTF8.GetBytes(Declaration + content), cancellationToken).ConfigureAwait(false);
        }
    }

    private string StartRow()
    {
        var number = (++_row).ToString(CultureInfo.InvariantCulture);
        Put($"""<row r="{number}">""");
        return number;
    }

    private void PutText(int column, string number, string text)
    {
        if (text.Length > MaxCellLength)
        {
            throw new CellTooLongException();
        }

        Put($"""<c r="{_letters[column]}{number}" t="inlineStr"><is><t xml:space="preserve">{Escape(text)}</t></is></c>""");
    }

    private void Put(string text) => Encoding.UTF8.GetBytes(text, _buffer);
}
