using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WiqlStudio.Core;

/// <summary>保存済みクエリの並び順（フィールドと昇順/降順）</summary>
public sealed record SavedQuerySortColumn(QueryColumn Field, bool Descending);

/// <summary>
/// Boards に保存済みのクエリ、またはそのフォルダ。
/// ルートは「My Queries」（個人）と「Shared Queries」（共有）の 2 つ。
/// </summary>
public sealed record SavedQueryItem(
    string Id,
    string Name,
    string Path,
    bool IsFolder,
    bool HasChildren,
    bool IsPublic,
    bool IsInvalidSyntax,
    string? Wiql,
    QueryType? QueryType,
    IReadOnlyList<QueryColumn> Columns,
    IReadOnlyList<SavedQuerySortColumn> SortColumns,
    IReadOnlyList<SavedQueryItem> Children);

/// <summary>
/// 保存済みクエリの一覧と個別取得。
///   GET {org}/{project}/_apis/wit/queries?$depth=2&amp;$expand=all
///   GET {org}/{project}/_apis/wit/queries/{id}?$expand=all
/// $depth は 1〜2 しか指定できないため、それより深いフォルダは
/// フォルダ単位で取得し直して階層を補う。
/// 認証は <see cref="IAdoAuthenticator"/> 経由なので Entra / PAT の両方で使える。
/// </summary>
public sealed class SavedQueryClient(HttpClient httpClient, IAdoAuthenticator authenticator)
{
    private const string ApiVersion = "7.1";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>個人／共有のルートから、フォルダ階層を含む全クエリを取得する。</summary>
    public async Task<IReadOnlyList<SavedQueryItem>> ListAsync(
        AdoConnectionSettings settings,
        CancellationToken cancellationToken = default)
    {
        var projectBase = ProjectBase(settings);
        var authorization = await authenticator.GetAuthorizationAsync(settings, cancellationToken);

        var response = await GetAsync<QueryListResponse>(
            $"{projectBase}/_apis/wit/queries?$depth=2&$expand=all&api-version={ApiVersion}",
            settings.AuthMethod, authorization, cancellationToken);

        var roots = (response.Value ?? []).Select(ToItem).ToList();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var filled = new List<SavedQueryItem>(roots.Count);
        foreach (var root in roots)
            filled.Add(await FillChildrenAsync(projectBase, settings, authorization, root, visited, cancellationToken));
        return filled;
    }

    /// <summary>
    /// クエリ 1 件を WIQL・列・並び順つきで取得する。
    /// 一覧の応答では深い階層の WIQL が欠けることがあるため、選択時はこれで取り直す。
    /// </summary>
    public async Task<SavedQueryItem> GetAsync(
        AdoConnectionSettings settings,
        string queryId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queryId);
        var projectBase = ProjectBase(settings);
        var authorization = await authenticator.GetAuthorizationAsync(settings, cancellationToken);

        var dto = await GetAsync<QueryItemDto>(
            $"{projectBase}/_apis/wit/queries/{Uri.EscapeDataString(queryId)}?$expand=all&api-version={ApiVersion}",
            settings.AuthMethod, authorization, cancellationToken);
        return ToItem(dto);
    }

    /// <summary>$depth=2 で届かなかったフォルダの中身を、フォルダ単位で取得して補う。</summary>
    private async Task<SavedQueryItem> FillChildrenAsync(
        string projectBase,
        AdoConnectionSettings settings,
        AuthenticationHeaderValue authorization,
        SavedQueryItem item,
        HashSet<string> visited,
        CancellationToken cancellationToken)
    {
        if (!item.IsFolder)
            return item;

        var children = item.Children;
        if (item.HasChildren && children.Count == 0 && visited.Add(item.Id))
        {
            var dto = await GetAsync<QueryItemDto>(
                $"{projectBase}/_apis/wit/queries/{Uri.EscapeDataString(item.Id)}?$depth=2&$expand=all&api-version={ApiVersion}",
                settings.AuthMethod, authorization, cancellationToken);
            children = (dto.Children ?? []).Select(ToItem).ToList();
        }

        if (children.Count == 0)
            return item;

        var filled = new List<SavedQueryItem>(children.Count);
        foreach (var child in children)
            filled.Add(await FillChildrenAsync(projectBase, settings, authorization, child, visited, cancellationToken));
        return item with { Children = filled };
    }

    private static string ProjectBase(AdoConnectionSettings settings)
    {
        if (!settings.IsComplete)
            throw new InvalidOperationException("接続設定が未入力です。");
        // 保存済みクエリはプロジェクト単位（チームは関係しない）
        return $"{settings.OrganizationBaseUrl}/{Uri.EscapeDataString(settings.Project)}";
    }

    private async Task<T> GetAsync<T>(
        string url,
        AuthMethod authMethod,
        AuthenticationHeaderValue authorization,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = authorization;
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await httpClient.SendAsync(request, cancellationToken);
        await AdoResponse.EnsureJsonAsync(response, authMethod, cancellationToken);

        return await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken)
               ?? throw new AdoApiException(response.StatusCode, "Empty response", null);
    }

    private static SavedQueryItem ToItem(QueryItemDto dto) => new(
        dto.Id ?? "",
        dto.Name ?? "",
        dto.Path ?? dto.Name ?? "",
        dto.IsFolder,
        dto.HasChildren,
        dto.IsPublic,
        dto.IsInvalidSyntax,
        dto.Wiql,
        dto.QueryType,
        (dto.Columns ?? []).Select(c => new QueryColumn(c.ReferenceName ?? "", c.Name ?? "")).ToList(),
        (dto.SortColumns ?? [])
            .Select(s => new SavedQuerySortColumn(
                new QueryColumn(s.Field?.ReferenceName ?? "", s.Field?.Name ?? ""), s.Descending))
            .ToList(),
        (dto.Children ?? []).Select(ToItem).ToList());

    // ---- REST DTOs ----
    private sealed record QueryListResponse(List<QueryItemDto>? Value);

    private sealed record QueryItemDto(
        string? Id,
        string? Name,
        string? Path,
        bool IsFolder,
        bool HasChildren,
        bool IsPublic,
        bool IsInvalidSyntax,
        string? Wiql,
        QueryType? QueryType,
        List<QueryColumnDto>? Columns,
        List<SortColumnDto>? SortColumns,
        List<QueryItemDto>? Children);

    private sealed record QueryColumnDto(string? ReferenceName, string? Name);

    private sealed record SortColumnDto(QueryColumnDto? Field, bool Descending);
}
