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

    public bool IsComplete => Validate().Count == 0;

    /// <summary>入力内容の問題点を、画面にそのまま出せる文言で返す。</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(OrganizationUrl))
            errors.Add("組織 URL が未入力です。");
        else if (!Uri.TryCreate(OrganizationUrl.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            errors.Add("組織 URL の形式が正しくありません（例: https://dev.azure.com/your-org）。");

        if (string.IsNullOrWhiteSpace(Project))
            errors.Add("プロジェクトが未入力です。");
        if (string.IsNullOrWhiteSpace(TenantId))
            errors.Add("テナント ID が未入力です。");
        if (string.IsNullOrWhiteSpace(ClientId))
            errors.Add("クライアント ID が未入力です。");
        else if (!Guid.TryParse(ClientId.Trim(), out _))
            errors.Add("クライアント ID の形式が正しくありません（GUID を入力してください）。");

        return errors;
    }
}
