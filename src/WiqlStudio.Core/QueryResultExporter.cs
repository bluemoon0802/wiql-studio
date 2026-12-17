using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace WiqlStudio.Core;

/// <summary>
/// クエリ結果を CSV / Excel (.xlsx) へ書き出す。
/// 画面表示と同じ列定義・並び順・表示文字列をそのまま出す。
/// ツリー/リンククエリでは、先頭に階層の深さを示す「階層」列を足す
/// （値そのものに字下げ空白を混ぜると集計・再利用しにくいため）。
/// </summary>
public static class QueryResultExporter
{
    private const string DepthColumnName = "階層";

    /// <summary>
    /// UTF-8 BOM 付き CSV を書き出す（Excel で日本語が文字化けしない形式）。
    /// 区切りはカンマ、改行は CRLF、カンマ・引用符・改行を含む値は引用符で囲む。
    /// </summary>
    public static async Task WriteCsvAsync(
        Stream stream, QueryResult result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(result);

        // Excel が UTF-8 と判定できるよう BOM を付ける
        await stream.WriteAsync(Encoding.UTF8.Preamble.ToArray(), cancellationToken);

        await using var writer = new StreamWriter(
            stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            bufferSize: 64 * 1024, leaveOpen: true)
        {
            NewLine = "\r\n",
        };

        await WriteCsvRowAsync(writer, HeaderCells(result));
        foreach (var cells in DataRows(result))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await WriteCsvRowAsync(writer, cells);
        }
        await writer.FlushAsync(cancellationToken);
    }

    /// <summary>
    /// .xlsx を書き出す。外部ライブラリには依存せず、OpenXML (SpreadsheetML) を
    /// 直接生成する。セルはすべて文字列として書き、画面表示と内容を一致させる
    /// （数値・日時への型変換は表示が変わるおそれがあるため行わない）。
    /// </summary>
    public static async Task WriteXlsxAsync(
        Stream stream, QueryResult result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(result);

        // ZipArchive は同期 API のみ。生成は CPU 作業が中心なので、
        // 呼び出し側 (UI) を止めないよう別スレッドで実行する。
        await Task.Run(() => WriteXlsx(stream, result, cancellationToken), cancellationToken);
    }

    private static void WriteXlsx(Stream stream, QueryResult result, CancellationToken cancellationToken)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);

        WriteEntry(zip, "[Content_Types].xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>
            """);
        WriteEntry(zip, "_rels/.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>
            """);
        WriteEntry(zip, "xl/workbook.xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="クエリ結果" sheetId="1" r:id="rId1"/></sheets></workbook>
            """);
        WriteEntry(zip, "xl/_rels/workbook.xml.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>
            """);
        // cellXfs の 1 番目 (index 1) を見出し行の太字に使う
        WriteEntry(zip, "xl/styles.xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border/></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="2"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>
            """);

        var entry = zip.CreateEntry("xl/worksheets/sheet1.xml", CompressionLevel.Optimal);
        using var entryStream = entry.Open();
        using var xml = XmlWriter.Create(entryStream, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = false,
        });

        const string ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        xml.WriteStartDocument(standalone: true);
        xml.WriteStartElement("worksheet", ns);

        var columnCount = HeaderCells(result).Count;
        if (columnCount > 0)
        {
            // 見出し行を固定し、オートフィルターを付ける
            xml.WriteStartElement("sheetViews", ns);
            xml.WriteStartElement("sheetView", ns);
            xml.WriteAttributeString("workbookViewId", "0");
            xml.WriteStartElement("pane", ns);
            xml.WriteAttributeString("ySplit", "1");
            xml.WriteAttributeString("topLeftCell", "A2");
            xml.WriteAttributeString("activePane", "bottomLeft");
            xml.WriteAttributeString("state", "frozen");
            xml.WriteEndElement(); // pane
            xml.WriteStartElement("selection", ns);
            xml.WriteAttributeString("pane", "bottomLeft");
            xml.WriteAttributeString("activeCell", "A2");
            xml.WriteAttributeString("sqref", "A2");
            xml.WriteEndElement(); // selection
            xml.WriteEndElement(); // sheetView
            xml.WriteEndElement(); // sheetViews
        }

        xml.WriteStartElement("sheetData", ns);
        WriteXlsxRow(xml, ns, rowIndex: 1, HeaderCells(result), isHeader: true);
        var rowIndex = 1;
        foreach (var cells in DataRows(result))
        {
            cancellationToken.ThrowIfCancellationRequested();
            WriteXlsxRow(xml, ns, ++rowIndex, cells, isHeader: false);
        }
        xml.WriteEndElement(); // sheetData

        if (columnCount > 0 && rowIndex > 1)
        {
            xml.WriteStartElement("autoFilter", ns);
            xml.WriteAttributeString("ref", $"A1:{ColumnLetters(columnCount - 1)}{rowIndex}");
            xml.WriteEndElement();
        }

        xml.WriteEndElement(); // worksheet
        xml.WriteEndDocument();
        xml.Flush();
    }

    private static void WriteXlsxRow(
        XmlWriter xml, string ns, int rowIndex, IReadOnlyList<string> cells, bool isHeader)
    {
        xml.WriteStartElement("row", ns);
        xml.WriteAttributeString("r", rowIndex.ToString(CultureInfo.InvariantCulture));
        for (var i = 0; i < cells.Count; i++)
        {
            var value = SanitizeXmlText(cells[i]);
            xml.WriteStartElement("c", ns);
            xml.WriteAttributeString("r", $"{ColumnLetters(i)}{rowIndex}");
            if (isHeader)
                xml.WriteAttributeString("s", "1");
            xml.WriteAttributeString("t", "inlineStr");
            xml.WriteStartElement("is", ns);
            xml.WriteStartElement("t", ns);
            // 前後の空白を Excel に落とさせない
            xml.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
            xml.WriteString(value);
            xml.WriteEndElement(); // t
            xml.WriteEndElement(); // is
            xml.WriteEndElement(); // c
        }
        xml.WriteEndElement(); // row
    }

    private static void WriteEntry(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(
            entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    /// <summary>Excel の列名 (0 → A, 25 → Z, 26 → AA)。</summary>
    private static string ColumnLetters(int index)
    {
        var letters = new StringBuilder();
        for (var n = index + 1; n > 0; n = (n - 1) / 26)
            letters.Insert(0, (char)('A' + (n - 1) % 26));
        return letters.ToString();
    }

    /// <summary>XML 1.0 で使えない制御文字を取り除く (タブ・改行は残す)。</summary>
    private static string SanitizeXmlText(string value)
    {
        StringBuilder? builder = null;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            var valid = c is '\t' or '\n' or '\r' || c >= ' ' && c != '\uFFFE' && c != '\uFFFF';
            // サロゲートペアは対で有効。単独サロゲートは落とす
            if (char.IsHighSurrogate(c))
                valid = i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]);
            else if (char.IsLowSurrogate(c))
                valid = i > 0 && char.IsHighSurrogate(value[i - 1]);

            if (valid)
                builder?.Append(c);
            else
                builder ??= new StringBuilder(value[..i]);
        }
        return builder?.ToString() ?? value;
    }

    private static async Task WriteCsvRowAsync(TextWriter writer, IReadOnlyList<string> cells)
    {
        for (var i = 0; i < cells.Count; i++)
        {
            if (i > 0)
                await writer.WriteAsync(',');
            await writer.WriteAsync(EscapeCsvCell(cells[i]));
        }
        await writer.WriteLineAsync();
    }

    private static string EscapeCsvCell(string value)
    {
        // Excel が数式として解釈する先頭文字は、シングルクォートを付けて文字列化する
        // (タイトル等に "=..." と書かれていても数式として実行させない)。
        // ただし "-5" のような数値そのものはそのまま出す。
        if (value.Length > 0
            && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r'
            && !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            value = "'" + value;
        }

        var needsQuotes = value.IndexOfAny([',', '"', '\r', '\n']) >= 0
            || value.StartsWith(' ') || value.EndsWith(' ');
        return needsQuotes ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }

    private static List<string> HeaderCells(QueryResult result)
    {
        var header = new List<string>(result.Columns.Count + 1);
        if (result.QueryType != QueryType.Flat)
            header.Add(DepthColumnName);
        header.AddRange(result.Columns.Select(c => c.Name));
        return header;
    }

    private static IEnumerable<List<string>> DataRows(QueryResult result)
    {
        var depths = result.QueryType == QueryType.Flat ? null : ComputeDepths(result.Rows);
        for (var r = 0; r < result.Rows.Count; r++)
        {
            var row = result.Rows[r];
            var cells = new List<string>(result.Columns.Count + 1);
            if (depths is not null)
                cells.Add(depths[r].ToString(CultureInfo.InvariantCulture));
            foreach (var column in result.Columns)
                cells.Add(row.Values.TryGetValue(column.ReferenceName, out var value) ? value : "");
            yield return cells;
        }
    }

    /// <summary>画面の字下げと同じ規則で階層の深さを求める (親が先に現れる前提)。</summary>
    private static int[] ComputeDepths(IReadOnlyList<QueryRow> rows)
    {
        var depthById = new Dictionary<int, int>();
        var depths = new int[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var depth = row.ParentId is int parent && depthById.TryGetValue(parent, out var d)
                ? d + 1
                : 0;
            depthById.TryAdd(row.Id, depth);
            depths[i] = depth;
        }
        return depths;
    }
}
