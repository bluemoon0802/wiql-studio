using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using WiqlStudio.Core;

namespace WiqlStudio.Core.Tests;

public class QueryResultExporterTests
{
    private static QueryResult FlatResult(params (int Id, string Title)[] rows) => new(
        QueryType.Flat,
        [new QueryColumn("System.Id", "ID"), new QueryColumn("System.Title", "Title")],
        rows.Select(r => new QueryRow(r.Id, null, null, new Dictionary<string, string>
        {
            ["System.Id"] = r.Id.ToString(),
            ["System.Title"] = r.Title,
        })).ToList());

    private static async Task<byte[]> ExportCsvAsync(QueryResult result)
    {
        using var stream = new MemoryStream();
        await QueryResultExporter.WriteCsvAsync(stream, result);
        return stream.ToArray();
    }

    private static async Task<XDocument> ExportSheetXmlAsync(QueryResult result)
    {
        using var stream = new MemoryStream();
        await QueryResultExporter.WriteXlsxAsync(stream, result);
        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
        Assert.NotNull(zip.GetEntry("xl/workbook.xml"));
        var sheet = zip.GetEntry("xl/worksheets/sheet1.xml");
        Assert.NotNull(sheet);
        using var reader = new StreamReader(sheet.Open());
        return XDocument.Parse(await reader.ReadToEndAsync());
    }

    private static List<List<string>> SheetRows(XDocument sheet)
    {
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        return sheet.Descendants(ns + "row")
            .Select(row => row.Elements(ns + "c")
                .Select(cell => cell.Descendants(ns + "t").Single().Value)
                .ToList())
            .ToList();
    }

    [Fact]
    public async Task Csv_HasUtf8Bom_AndHeaderAndRowsInColumnOrder()
    {
        var bytes = await ExportCsvAsync(FlatResult((1, "日本語タイトル"), (2, "Second")));

        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Equal("ID,Title\r\n1,日本語タイトル\r\n2,Second\r\n", text);
    }

    [Fact]
    public async Task Csv_EscapesCommaQuoteAndNewline()
    {
        var bytes = await ExportCsvAsync(FlatResult(
            (1, "a,b"), (2, "say \"hi\""), (3, "line1\nline2"), (4, " padded ")));

        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Equal(
            "ID,Title\r\n1,\"a,b\"\r\n2,\"say \"\"hi\"\"\"\r\n3,\"line1\nline2\"\r\n4,\" padded \"\r\n",
            text);
    }

    [Fact]
    public async Task Csv_NeutralizesFormulaLikeValues_ButKeepsNumbers()
    {
        var bytes = await ExportCsvAsync(FlatResult((1, "=SUM(A1:A2)"), (2, "-5"), (3, "@Me")));

        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Equal("ID,Title\r\n1,'=SUM(A1:A2)\r\n2,-5\r\n3,'@Me\r\n", text);
    }

    [Fact]
    public async Task Csv_TreeQuery_AddsDepthColumn()
    {
        var result = new QueryResult(
            QueryType.Tree,
            [new QueryColumn("System.Title", "Title")],
            [
                new QueryRow(10, null, null, new Dictionary<string, string> { ["System.Title"] = "Epic\u0001" }),
                new QueryRow(11, 10, "System.LinkTypes.Hierarchy-Forward",
                    new Dictionary<string, string> { ["System.Title"] = "Story" }),
                new QueryRow(12, 11, "System.LinkTypes.Hierarchy-Forward",
                    new Dictionary<string, string> { ["System.Title"] = "Task" }),
            ]);

        var bytes = await ExportCsvAsync(result);
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Equal("階層,Title\r\n0,Epic\r\n1,Story\r\n2,Task\r\n", text);
    }

    [Fact]
    public async Task Csv_MissingValue_BecomesEmptyCell()
    {
        var result = new QueryResult(
            QueryType.Flat,
            [new QueryColumn("System.Id", "ID"), new QueryColumn("System.Title", "Title")],
            [new QueryRow(1, null, null, new Dictionary<string, string> { ["System.Id"] = "1" })]);

        var bytes = await ExportCsvAsync(result);
        Assert.Equal("ID,Title\r\n1,\r\n", Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
    }

    [Fact]
    public async Task Xlsx_ContainsHeaderAndRows_AsInlineStrings()
    {
        var sheet = await ExportSheetXmlAsync(FlatResult((1, "日本語 <&> \"タイトル\""), (2, "Second")));

        Assert.Equal(
            [["ID", "Title"], ["1", "日本語 <&> \"タイトル\""], ["2", "Second"]],
            SheetRows(sheet));
    }

    [Fact]
    public async Task Xlsx_HeaderRow_IsBoldFrozenAndFiltered()
    {
        var sheet = await ExportSheetXmlAsync(FlatResult((1, "One")));
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

        var headerCells = sheet.Descendants(ns + "row").First().Elements(ns + "c");
        Assert.All(headerCells, cell => Assert.Equal("1", cell.Attribute("s")?.Value));
        Assert.Equal("frozen", sheet.Descendants(ns + "pane").Single().Attribute("state")?.Value);
        Assert.Equal("A1:B2", sheet.Descendants(ns + "autoFilter").Single().Attribute("ref")?.Value);
    }

    [Fact]
    public async Task Xlsx_TreeQuery_AddsDepthColumn_AndStripsInvalidXmlChars()
    {
        var result = new QueryResult(
            QueryType.Tree,
            [new QueryColumn("System.Title", "Title")],
            [
                new QueryRow(10, null, null, new Dictionary<string, string> { ["System.Title"] = "Epic" }),
                new QueryRow(11, 10, null, new Dictionary<string, string> { ["System.Title"] = "Story" }),
            ]);

        var sheet = await ExportSheetXmlAsync(result);
        Assert.Equal([["階層", "Title"], ["0", "Epic"], ["1", "Story"]], SheetRows(sheet));
    }

    [Fact]
    public async Task Xlsx_MoreThan26Columns_UsesTwoLetterColumnNames()
    {
        var columns = Enumerable.Range(1, 28)
            .Select(i => new QueryColumn($"Custom.Field{i}", $"Field {i}"))
            .ToList();
        var result = new QueryResult(
            QueryType.Flat,
            columns,
            [new QueryRow(1, null, null,
                columns.ToDictionary(c => c.ReferenceName, c => "v"))]);

        var sheet = await ExportSheetXmlAsync(result);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var lastCell = sheet.Descendants(ns + "row").Last().Elements(ns + "c").Last();
        Assert.Equal("AB2", lastCell.Attribute("r")?.Value);
        Assert.Equal("A1:AB2", sheet.Descendants(ns + "autoFilter").Single().Attribute("ref")?.Value);
    }

    [Fact]
    public async Task Export_20000Rows_Completes()
    {
        var result = FlatResult(
            Enumerable.Range(1, 20_000).Select(i => (i, $"Title {i}")).ToArray());

        var csv = await ExportCsvAsync(result);
        Assert.Contains("20000,Title 20000", Encoding.UTF8.GetString(csv));

        var sheet = await ExportSheetXmlAsync(result);
        Assert.Equal(20_001, SheetRows(sheet).Count);
    }
}
