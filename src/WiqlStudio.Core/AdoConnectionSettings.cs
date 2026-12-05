namespace WiqlStudio.Core;

/// <summary>
/// 接続先の設定。組織固有の値なので、リポジトリには含めず各ユーザーの端末に保存する。
/// </summary>
public sealed record AdoConnectionSettings
{
    /// <summary>例: https://dev.azure.com/contoso</summary>
    public string OrganizationUrl { get; init; } = "";

    /// <summary>プロジェクト名（@project の解決に使用）</summary>
    public string Project { get; init; } = "";

    /// <summary>チーム名（任意。@CurrentIteration を使う場合は必須）</summary>
    public string? Team { get; init; }

    /// <summary>Microsoft Entra のテナント ID（GUID またはドメイン名）</summary>
    public string TenantId { get; init; } = "";

    /// <summary>Entra に登録したパブリッククライアントアプリのクライアント ID</summary>
    public string ClientId { get; init; } = "";

    public bool IsComplete =>
        Uri.TryCreate(OrganizationUrl, UriKind.Absolute, out _)
        && !string.IsNullOrWhiteSpace(Project)
        && !string.IsNullOrWhiteSpace(TenantId)
        && !string.IsNullOrWhiteSpace(ClientId);
}
