using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace WiqlStudio.Core;

/// <summary>
/// 組織そのものに関する情報を取得する。
///   - 組織が Microsoft Entra に接続されているか（テナント ID の自動判定）
///   - 認証済みユーザー（接続テスト）
/// </summary>
public sealed class AdoOrganizationClient(HttpClient httpClient)
{
    /// <summary>認証なしで組織にアクセスしたときに、組織が属するテナント ID が入るヘッダー</summary>
    public const string ResourceTenantHeader = "X-VSS-ResourceTenant";

    /// <summary>
    /// 組織が接続している Entra テナントを調べる（認証不要）。
    /// Entra に接続していない組織（Microsoft アカウントで運用）ではテナント ID がすべて 0 になる。
    /// </summary>
    public async Task<OrganizationDirectory> GetDirectoryAsync(string organizationUrl, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{organizationUrl.Trim().TrimEnd('/')}/_apis/connectionData");
        using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        if (response.Headers.TryGetValues(ResourceTenantHeader, out var values))
        {
            foreach (var value in values.SelectMany(v => v.Split(',')))
            {
                if (Guid.TryParse(value.Trim(), out var tenantId))
                    return new OrganizationDirectory(tenantId);
            }
        }

        return new OrganizationDirectory(null);
    }

    /// <summary>設定どおりに認証して組織に接続し、Azure DevOps 上の表示名を返す。</summary>
    public async Task<string> GetAuthenticatedUserAsync(
        AdoConnectionSettings settings,
        IAdoAuthenticator authenticator,
        CancellationToken cancellationToken = default)
    {
        var authorization = await authenticator.GetAuthorizationAsync(settings, cancellationToken);

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{settings.OrganizationBaseUrl}/_apis/connectionData");
        request.Headers.Authorization = authorization;
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await httpClient.SendAsync(request, cancellationToken);
        await AdoResponse.EnsureJsonAsync(response, settings.AuthMethod, cancellationToken);

        var data = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        if (data.ValueKind == JsonValueKind.Object
            && data.TryGetProperty("authenticatedUser", out var user)
            && user.ValueKind == JsonValueKind.Object)
        {
            foreach (var name in new[] { "customDisplayName", "providerDisplayName" })
            {
                if (user.TryGetProperty(name, out var value) && value.GetString() is { Length: > 0 } text)
                    return text;
            }
        }

        throw new AdoApiException(response.StatusCode, AdoResponse.AuthFailureMessage(settings.AuthMethod), null);
    }
}

/// <summary>組織が接続している Entra テナント</summary>
/// <param name="TenantId">判定できなかった場合は null。Entra に接続していない組織では <see cref="Guid.Empty"/>。</param>
public sealed record OrganizationDirectory(Guid? TenantId)
{
    public bool IsKnown => TenantId is not null;

    public bool IsConnectedToEntra => TenantId is { } id && id != Guid.Empty;
}
