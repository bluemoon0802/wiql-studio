using System.Net.Http.Headers;
using System.Text;

namespace WiqlStudio.Core;

/// <summary>
/// Azure DevOps へのリクエストに付ける Authorization ヘッダーを返す。
/// Entra（Bearer）か PAT（Basic）かはアプリ側で決め、Core は認証方式の詳細を知らない。
/// </summary>
public interface IAdoAuthenticator
{
    Task<AuthenticationHeaderValue> GetAuthorizationAsync(AdoConnectionSettings settings, CancellationToken cancellationToken = default);
}

public static class AdoAuthorization
{
    /// <summary>Entra のアクセストークンから Bearer ヘッダーを作る。</summary>
    public static AuthenticationHeaderValue FromAccessToken(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        return new AuthenticationHeaderValue("Bearer", accessToken);
    }

    /// <summary>PAT から Basic ヘッダーを作る（ユーザー名は空、パスワードが PAT）。</summary>
    public static AuthenticationHeaderValue FromPat(string pat)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pat);
        return new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + pat.Trim())));
    }
}

public static class AzureDevOpsResource
{
    /// <summary>Azure DevOps のリソース ID（全テナント共通）</summary>
    public const string ResourceId = "499b84ac-1321-427f-aa17-267ca6975798";

    public static readonly string[] DefaultScopes = [$"{ResourceId}/.default"];
}
