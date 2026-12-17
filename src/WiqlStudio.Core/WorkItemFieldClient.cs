using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace WiqlStudio.Core;

/// <summary>WIQL の補完候補に使う作業項目フィールド。</summary>
public sealed record WorkItemField(
    string ReferenceName,
    string Name,
    string Type,
    bool IsQueryable,
    bool ReadOnly);

/// <summary>
/// プロジェクトの作業項目フィールド一覧を取得する。
///   GET {org}/{project}/_apis/wit/fields?api-version=7.1
/// 認証は <see cref="IAdoAuthenticator"/> 経由なので Entra / PAT の両方で使える。
///
/// キャッシュ方針: フィールド定義は頻繁には変わらないため、組織＋プロジェクトを
/// キーにメモリ内へ保持し、既定で 30 分間再利用する（アプリ再起動で消える。
/// ディスクへは保存しない）。プロセス定義を変更した直後などは
/// <c>forceRefresh</c> で取り直せる。取得に失敗した結果はキャッシュしない。
/// </summary>
public sealed class WorkItemFieldClient(HttpClient httpClient, IAdoAuthenticator authenticator)
{
    private const string ApiVersion = "7.1";

    /// <summary>キャッシュの有効期間（テストで差し替えられるよう internal）。</summary>
    internal TimeSpan CacheLifetime { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>現在時刻の取得方法（テストで差し替えられるよう internal）。</summary>
    internal Func<DateTimeOffset> UtcNow { get; init; } = () => DateTimeOffset.UtcNow;

    private readonly SemaphoreSlim gate = new(1, 1);
    private string? cacheKey;
    private IReadOnlyList<WorkItemField>? cached;
    private DateTimeOffset cachedAt;

    /// <summary>
    /// フィールド一覧を取得する。参照名のない項目は補完に使えないため除き、
    /// 参照名の重複は先勝ちで 1 件にまとめ、参照名順に並べる。
    /// </summary>
    public async Task<IReadOnlyList<WorkItemField>> ListAsync(
        AdoConnectionSettings settings,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        if (!settings.IsComplete)
            throw new InvalidOperationException("接続設定が未入力です。");

        var key = $"{settings.OrganizationBaseUrl}\n{settings.Project}";
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (!forceRefresh
                && cached is not null
                && string.Equals(cacheKey, key, StringComparison.OrdinalIgnoreCase)
                && UtcNow() - cachedAt < CacheLifetime)
            {
                return cached;
            }

            var authorization = await authenticator.GetAuthorizationAsync(settings, cancellationToken);
            var url = $"{settings.OrganizationBaseUrl}/{Uri.EscapeDataString(settings.Project)}"
                      + $"/_apis/wit/fields?api-version={ApiVersion}";

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = authorization;
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await httpClient.SendAsync(request, cancellationToken);
            await AdoResponse.EnsureJsonAsync(response, settings.AuthMethod, cancellationToken);

            var dto = await response.Content.ReadFromJsonAsync<FieldListResponse>(
                          new JsonSerializerOptions(JsonSerializerDefaults.Web), cancellationToken)
                      ?? throw new AdoApiException(response.StatusCode, "Empty response", null);

            var fields = (dto.Value ?? [])
                .Where(f => !string.IsNullOrWhiteSpace(f.ReferenceName))
                .GroupBy(f => f.ReferenceName!, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .Select(f => new WorkItemField(
                    f.ReferenceName!,
                    string.IsNullOrWhiteSpace(f.Name) ? f.ReferenceName! : f.Name,
                    f.Type ?? "",
                    f.IsQueryable,
                    f.ReadOnly))
                .OrderBy(f => f.ReferenceName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            cacheKey = key;
            cached = fields;
            cachedAt = UtcNow();
            return fields;
        }
        finally
        {
            gate.Release();
        }
    }

    // ---- REST DTOs ----
    private sealed record FieldListResponse(List<FieldDto>? Value);

    private sealed record FieldDto(
        string? ReferenceName,
        string? Name,
        string? Type,
        bool IsQueryable,
        bool ReadOnly);
}
