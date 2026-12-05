namespace WiqlStudio.Core;

/// <summary>Azure DevOps への認証方式</summary>
public enum AuthMethod
{
    /// <summary>Microsoft Entra でサインイン（OIDC / OAuth 2.0、認可コード + PKCE）</summary>
    Entra,

    /// <summary>個人用アクセス トークン（組織スコープ）</summary>
    Pat,
}

/// <summary>
/// 接続先の設定。組織固有の値なので、リポジトリには含めず各ユーザーの端末に保存する。
/// PAT は秘密情報なので、ここには含めずアプリ側で OS の安全な保存領域に保存する。
/// </summary>
public sealed record AdoConnectionSettings
{
    /// <summary>例: https://dev.azure.com/contoso</summary>
    public string OrganizationUrl { get; init; } = "";

    /// <summary>プロジェクト名（@project の解決に使用）</summary>
    public string Project { get; init; } = "";

    /// <summary>チーム名（任意。@CurrentIteration を使う場合は必須）</summary>
    public string? Team { get; init; }

    public AuthMethod AuthMethod { get; init; } = AuthMethod.Entra;

    /// <summary>Microsoft Entra のテナント ID（任意。空欄なら組織 URL から自動で判定する）</summary>
    public string TenantId { get; init; } = "";

    /// <summary>Entra に登録したパブリッククライアントアプリのクライアント ID（任意。空欄ならアプリ既定の値を使う）</summary>
    public string ClientId { get; init; } = "";

    public bool IsComplete => Validate().Count == 0;

    /// <summary>入力内容の問題点を、画面にそのまま出せる文言で返す。</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (ValidateOrganizationUrl() is { } orgError)
            errors.Add(orgError);
        if (string.IsNullOrWhiteSpace(Project))
            errors.Add("プロジェクトが未入力です。");
        if (AuthMethod == AuthMethod.Entra
            && !string.IsNullOrWhiteSpace(ClientId)
            && !Guid.TryParse(ClientId.Trim(), out _))
            errors.Add("クライアント ID の形式が正しくありません（GUID を入力してください）。");

        return errors;
    }

    /// <summary>組織 URL だけを確認する。問題がなければ null。</summary>
    public string? ValidateOrganizationUrl()
    {
        if (string.IsNullOrWhiteSpace(OrganizationUrl))
            return "組織 URL が未入力です。";
        if (!Uri.TryCreate(OrganizationUrl.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return "組織 URL の形式が正しくありません（例: https://dev.azure.com/your-org）。";
        return null;
    }

    /// <summary>末尾のスラッシュを除いた組織 URL</summary>
    public string OrganizationBaseUrl => OrganizationUrl.Trim().TrimEnd('/');
}
