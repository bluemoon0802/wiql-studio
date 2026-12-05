namespace WiqlStudio.Core;

public enum QueryType
{
    Flat,
    Tree,
    OneHop,
}

public sealed record QueryColumn(string ReferenceName, string Name);

/// <summary>結果の 1 行。ツリー/リンククエリでは親 ID とリンク種別を持つ。</summary>
public sealed record QueryRow(
    int Id,
    int? ParentId,
    string? LinkType,
    IReadOnlyDictionary<string, string> Values);

public sealed record QueryResult(
    QueryType QueryType,
    IReadOnlyList<QueryColumn> Columns,
    IReadOnlyList<QueryRow> Rows);
