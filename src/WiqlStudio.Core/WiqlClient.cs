using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WiqlStudio.Core;

/// <summary>
/// WIQL を実行し、Boards のクエリ画面と同じ列・同じ並びで結果を返す。
///   1. POST _apis/wit/wiql            … ID 一覧と列定義
///   2. POST _apis/wit/workitemsbatch  … 200 件ずつフィールド値
/// </summary>
public sealed class WiqlClient(HttpClient httpClient, IAccessTokenProvider tokenProvider)
{
    private const string ApiVersion = "7.1";
    public const int BatchSize = 200;        // workitemsbatch の上限
    public const int MaxResults = 20_000;    // WIQL の上限

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public async Task<QueryResult> RunAsync(
        AdoConnectionSettings settings,
        string wiql,
        int top = MaxResults,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wiql);
        if (!settings.IsComplete)
            throw new InvalidOperationException("接続設定が未入力です。");

        var orgBase = settings.OrganizationUrl.TrimEnd('/');
        var projectBase = $"{orgBase}/{Uri.EscapeDataString(settings.Project)}";
        var teamBase = string.IsNullOrWhiteSpace(settings.Team)
            ? projectBase
            : $"{projectBase}/{Uri.EscapeDataString(settings.Team)}";

        var token = await tokenProvider.GetAccessTokenAsync(cancellationToken);

        // 1. クエリ実行
        var wiqlResponse = await SendAsync<WiqlResponse>(
            $"{teamBase}/_apis/wit/wiql?$top={Math.Clamp(top, 1, MaxResults)}&api-version={ApiVersion}",
            new { query = wiql },
            token,
            cancellationToken);

        // 2. 表示順を保ったまま行を組み立てる（ツリー/リンクは親子関係も保持）
        var links = wiqlResponse.WorkItems is not null
            ? wiqlResponse.WorkItems.Select(w => (Id: w.Id, ParentId: (int?)null, Rel: (string?)null)).ToList()
            : (wiqlResponse.WorkItemRelations ?? [])
                .Select(r => (Id: r.Target.Id, ParentId: r.Source?.Id, Rel: r.Rel))
                .ToList();

        var columns = wiqlResponse.Columns
            .Select(c => new QueryColumn(c.ReferenceName, c.Name))
            .ToList();
        var fields = columns.Select(c => c.ReferenceName).ToArray();

        // 3. 200 件ずつフィールド値を取得
        var items = new Dictionary<int, Dictionary<string, JsonElement>>();
        foreach (var chunk in links.Select(l => l.Id).Distinct().Chunk(BatchSize))
        {
            var batch = await SendAsync<WorkItemBatchResponse>(
                $"{orgBase}/_apis/wit/workitemsbatch?api-version={ApiVersion}",
                new { ids = chunk, fields, errorPolicy = "omit" },
                token,
                cancellationToken);

            foreach (var item in batch.Value)
            {
                if (item is not null)
                    items[item.Id] = item.Fields ?? [];
            }
        }

        var rows = links.Select(l =>
        {
            items.TryGetValue(l.Id, out var itemFields);
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in fields)
            {
                values[field] = field.Equals("System.Id", StringComparison.OrdinalIgnoreCase)
                    ? l.Id.ToString(CultureInfo.InvariantCulture)
                    : itemFields is not null && itemFields.TryGetValue(field, out var v) ? FormatValue(v) : "";
            }
            return new QueryRow(l.Id, l.ParentId, l.Rel, values);
        }).ToList();

        return new QueryResult(wiqlResponse.QueryType, columns, rows);
    }

    /// <summary>フィールド値を表示用の文字列にする。ユーザー項目は表示名を使う。</summary>
    public static string FormatValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.Object when value.TryGetProperty("displayName", out var name) => name.GetString() ?? "",
        JsonValueKind.True => "True",
        JsonValueKind.False => "False",
        _ => value.GetRawText(),
    };

    private async Task<T> SendAsync<T>(string url, object body, string token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(body, options: JsonOptions),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new AdoApiException(response.StatusCode, ExtractMessage(text) ?? response.ReasonPhrase ?? "Request failed", text);
        }

        return await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken)
               ?? throw new AdoApiException(response.StatusCode, "Empty response", null);
    }

    private static string? ExtractMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("message", out var m) ? m.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ---- REST DTOs ----
    private sealed record WiqlResponse(
        QueryType QueryType,
        List<WiqlColumn> Columns,
        List<WorkItemRef>? WorkItems,
        List<WorkItemLink>? WorkItemRelations);

    private sealed record WiqlColumn(string ReferenceName, string Name);

    private sealed record WorkItemRef(int Id);

    private sealed record WorkItemLink(WorkItemRef? Source, WorkItemRef Target, string? Rel);

    private sealed record WorkItemBatchResponse(List<WorkItemDto?> Value);

    private sealed record WorkItemDto(int Id, Dictionary<string, JsonElement>? Fields);
}
