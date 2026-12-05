namespace WiqlStudio.App.Services;

/// <summary>
/// アプリに組み込む Entra アプリの登録情報。
/// マルチテナント（任意の組織ディレクトリ）のパブリッククライアントとして開発者が 1 回だけ登録し、
/// そのクライアント ID をここに書く。利用者側の組織ではアプリの登録は不要で、初回サインイン時の同意だけで使える。
/// クライアント ID は秘密情報ではない（シークレットは使わない）。
/// 空のままのビルドでは、利用者が設定画面の詳細設定でクライアント ID を入力する必要がある。
/// </summary>
public static class EntraApp
{
    public const string DefaultClientId = "";

    public static bool HasDefaultClientId => !string.IsNullOrWhiteSpace(DefaultClientId);

    /// <summary>管理者が組織としてアプリに同意するための URL</summary>
    public static string AdminConsentUrl(string tenant, string clientId) =>
        $"https://login.microsoftonline.com/{Uri.EscapeDataString(tenant)}/adminconsent?client_id={Uri.EscapeDataString(clientId)}";
}
