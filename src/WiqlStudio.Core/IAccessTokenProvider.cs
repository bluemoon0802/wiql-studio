namespace WiqlStudio.Core;

/// <summary>
/// Azure DevOps 向けの Entra アクセストークンを返す。
/// アプリ側（MSAL）で実装し、Core は認証方式を知らない。
/// </summary>
public interface IAccessTokenProvider
{
    Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default);
}

public static class AzureDevOpsResource
{
    /// <summary>Azure DevOps のリソース ID（全テナント共通）</summary>
    public const string ResourceId = "499b84ac-1321-427f-aa17-267ca6975798";

    public static readonly string[] DefaultScopes = [$"{ResourceId}/.default"];
}
