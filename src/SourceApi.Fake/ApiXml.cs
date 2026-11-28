using System.Globalization;
using System.Xml.Linq;

namespace SourceApi.Fake;

/// <summary>
/// XML shapes of the fake. Paging options (pageSize, pageIndex) travel in the XML body of a POST /select.
/// A response is a &lt;Results&gt; root with one element per row, named after the table, and one child
/// per column. The wire format is isolated here and in the client parser.
/// </summary>
internal static class ApiXml
{
    public const string ContentType = "application/xml; charset=utf-8";

    public static string Rows(string table, IEnumerable<Row> rows) =>
        new XDocument(new XElement("Results", rows.Select(r => RowElement(table, r)))).ToString(SaveOptions.DisableFormatting);

    public static string Error(string description) =>
        new XElement("Error", new XElement("Description", description)).ToString(SaveOptions.DisableFormatting);

    public static string Health() => new XElement("Results", new XElement("Status", "OK")).ToString(SaveOptions.DisableFormatting);

    public static PageOptions ParseOptions(string? body, int maxPageSize)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return new PageOptions(maxPageSize, 0);
        }

        var root = XElement.Parse(body);
        var size = Int(root, "pageSize") ?? maxPageSize;
        var index = Int(root, "pageIndex") ?? 0;
        return new PageOptions(Math.Clamp(size, 1, maxPageSize), Math.Max(index, 0));
    }

    private static XElement RowElement(string table, Row row) =>
        new(table, row.Select(c => c.Value is null
            ? new XElement(c.Key, new XAttribute("isNull", "true"))
            : new XElement(c.Key, c.Value)));

    private static int? Int(XElement root, string name) =>
        root.Element(name) is { } e ? int.Parse(e.Value, CultureInfo.InvariantCulture) : null;
}

internal readonly record struct PageOptions(int Size, int Index);
