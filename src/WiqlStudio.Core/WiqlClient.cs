using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace WiqlStudio.Core;

/// <summary>
/// WIQL を実行し、Boards のクエリ画面と同じ列・同じ並びで結果を返す。
///   1. POST _apis/wit/wiql            … ID 一覧と列定義
///   2. POST _apis/wit/workitemsbatch  … 200 件ずつフィールド値
/// </summary>
public sealed partial class WiqlClient(HttpClient httpClient, IAdoAuthenticator authenticator)
{
    private const string ApiVersion = "7.1";
    private const string LinkFieldPrefix = "System.Links.";
    private const string LinkTypeField = "System.Links.LinkType";
    public const int BatchSize = 200;        // workitemsbatch の上限
    public const int MaxResults = 20_000;    // WIQL の上限

    /// <summary>日時の表示に使うタイムゾーン（既定は PC のローカル時刻）</summary>
    public TimeZoneInfo TimeZone { get; init; } = TimeZoneInfo.Local;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        // asOf などの任意項目は、値がないときは送らない
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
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

        var orgBase = settings.OrganizationBaseUrl;
        var projectBase = $"{orgBase}/{Uri.EscapeDataString(settings.Project)}";
        var teamBase = string.IsNullOrWhiteSpace(settings.Team)
            ? projectBase
            : $"{projectBase}/{Uri.EscapeDataString(settings.Team)}";

        var authorization = await authenticator.GetAuthorizationAsync(settings, cancellationToken);

        // 1. クエリ実行
        var wiqlResponse = await SendAsync<WiqlResponse>(
            $"{teamBase}/_apis/wit/wiql?$top={Math.Clamp(top, 1, MaxResults)}&api-version={ApiVersion}",
            new { query = wiql },
            settings.AuthMethod,
            authorization,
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

        // リンク系の列（System.Links.*）は作業項目のフィールドではないので、バッチ取得の対象から外す
        var itemFields = fields
            .Where(f => !f.StartsWith(LinkFieldPrefix, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        // 3. 200 件ずつフィールド値を取得
        //    ASOF クエリでは、その時点の値を取るため WIQL の結果の asOf をそのまま渡す
        var items = new Dictionary<int, Dictionary<string, JsonElement>>();
        foreach (var chunk in links.Select(l => l.Id).Distinct().Chunk(BatchSize))
        {
            var batch = await SendAsync<WorkItemBatchResponse>(
                $"{orgBase}/_apis/wit/workitemsbatch?api-version={ApiVersion}",
                new { ids = chunk, fields = itemFields, asOf = wiqlResponse.AsOf, errorPolicy = "omit" },
                settings.AuthMethod,
                authorization,
                cancellationToken);

            foreach (var item in batch.Value)
            {
                if (item is not null)
                    items[item.Id] = item.Fields ?? [];
            }
        }

        var rows = links.Select(l =>
        {
            items.TryGetValue(l.Id, out var fetched);
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in fields)
            {
                values[field] =
                    field.Equals("System.Id", StringComparison.OrdinalIgnoreCase) ? l.Id.ToString(CultureInfo.InvariantCulture)
                    : field.Equals(LinkTypeField, StringComparison.OrdinalIgnoreCase) ? l.Rel ?? ""
                    : fetched is not null && fetched.TryGetValue(field, out var v) ? FormatValue(v, TimeZone)
                    : "";
            }
            return new QueryRow(l.Id, l.ParentId, l.Rel, values);
        }).ToList();

        return new QueryResult(wiqlResponse.QueryType, columns, rows);
    }

    /// <summary>
    /// フィールド値を表示用の文字列にする。
    /// ユーザー項目は表示名、日時は指定タイムゾーンの "yyyy/MM/dd HH:mm" にする。
    /// </summary>
    public static string FormatValue(JsonElement value, TimeZoneInfo? timeZone = null) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        JsonValueKind.String => FormatString(value.GetString() ?? "", timeZone ?? TimeZoneInfo.Local),
        JsonValueKind.Object when value.TryGetProperty("displayName", out var name) => name.GetString() ?? "",
        JsonValueKind.True => "True",
        JsonValueKind.False => "False",
        _ => value.GetRawText(),
    };

    private static string FormatString(string text, TimeZoneInfo timeZone)
    {
        if (IsoDateTime().IsMatch(text)
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
        {
            return TimeZoneInfo.ConvertTime(dto, timeZone).ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture);
        }
        return text;
    }

    // ADO が返す日時（例: 2026-12-05T01:23:45.67Z）。タイトルなどの通常の文字列は対象外にするため厳密に判定する
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex IsoDateTime();

    private async Task<T> SendAsync<T>(
        string url,
        object body,
        AuthMethod authMethod,
        AuthenticationHeaderValue authorization,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(body, options: JsonOptions),
        };
        request.Headers.Authorization = authorization;
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await httpClient.SendAsync(request, cancellationToken);
        await AdoResponse.EnsureJsonAsync(response, authMethod, cancellationToken);

        return await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken)
               ?? throw new AdoApiException(response.StatusCode, "Empty response", null);
    }

    // ---- REST DTOs ----
    private sealed record WiqlResponse(
        QueryType QueryType,
        string? AsOf,
        List<WiqlColumn> Columns,
        List<WorkItemRef>? WorkItems,
        List<WorkItemLink>? WorkItemRelations);

    private sealed record WiqlColumn(string ReferenceName, string Name);

    private sealed record WorkItemRef(int Id);

    private sealed record WorkItemLink(WorkItemRef? Source, WorkItemRef Target, string? Rel);

    private sealed record WorkItemBatchResponse(List<WorkItemDto?> Value);

    private sealed record WorkItemDto(int Id, Dictionary<string, JsonElement>? Fields);
}
