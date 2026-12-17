using System.Collections.Concurrent;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensions.Msal;
using WiqlStudio.Core;

namespace WiqlStudio.App.Services;

/// <summary>
/// ユーザー本人として Entra にサインインし、Azure DevOps 用のアクセストークンを取得する。
/// 認可コード + PKCE、システムブラウザ + http://localhost リダイレクト（Windows / Mac 共通）。
/// テナントは組織 URL から自動で判定し、クライアント ID は既定でアプリ組み込みの値を使う。
/// </summary>
public sealed class MsalTokenProvider(AdoOrganizationClient organizationClient)
{
    private const string RedirectUri = "http://localhost";

    /// <summary>トークンキャッシュのファイル名（アプリのデータフォルダ内。Windows では DPAPI で暗号化される）</summary>
    private const string CacheFileName = "msal-token-cache.bin";

    /// <summary>Mac キーチェーンのサービス名・アカウント名（アプリ ID に合わせる）</summary>
    private const string MacKeyChainService = "io.github.bluemoon0802.wiqlstudio";
    private const string MacKeyChainAccount = "msal-token-cache";

    /// <summary>テナントを判定できなかったときの Authority（職場・学校アカウントならどのテナントでも可）</summary>
    private const string FallbackTenant = "organizations";

    /// <summary>ブラウザを閉じられた場合などに待ち続けないよう、対話サインインに上限を設ける</summary>
    private static readonly TimeSpan InteractiveTimeout = TimeSpan.FromMinutes(3);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly ConcurrentDictionary<string, OrganizationDirectory> _directories = new(StringComparer.OrdinalIgnoreCase);
    private IPublicClientApplication? _app;
    private MsalCacheHelper? _cacheHelper;
    private string? _appKey;

    /// <summary>最後に対話サインインしたアカウント。キャッシュに複数あっても、このアカウントのトークンを使う</summary>
    private string? _accountId;

    public event Action? AccountChanged;

    /// <summary>サインイン中のユーザー名（UPN）。未サインインなら null。</summary>
    public string? CurrentUser { get; private set; }

    /// <summary>
    /// トークンキャッシュを端末に永続化できているか。
    /// false の場合はメモリのみで、アプリを再起動すると再サインインが必要になる。
    /// </summary>
    public bool IsTokenCachePersistent { get; private set; }

    public async Task<string> GetAccessTokenAsync(AdoConnectionSettings settings, CancellationToken cancellationToken = default)
    {
        var result = await AcquireAsync(settings, forceInteractive: false, cancellationToken);
        return result.AccessToken;
    }

    public async Task<string> SignInAsync(AdoConnectionSettings settings, CancellationToken cancellationToken = default)
    {
        var result = await AcquireAsync(settings, forceInteractive: true, cancellationToken);
        return result.Account.Username;
    }

    public async Task SignOutAsync()
    {
        await _lock.WaitAsync();
        try
        {
            if (_app is null) return;
            foreach (var account in await _app.GetAccountsAsync())
                await _app.RemoveAsync(account);
            _accountId = null;
            SetUser(null);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<AuthenticationResult> AcquireAsync(AdoConnectionSettings settings, bool forceInteractive, CancellationToken cancellationToken)
    {
        var (tenant, clientId) = await ResolveAppAsync(settings, cancellationToken);

        await _lock.WaitAsync(cancellationToken);
        try
        {
            var app = await GetOrCreateAppAsync(tenant, clientId);
            var scopes = AzureDevOpsResource.DefaultScopes;

            if (!forceInteractive)
            {
                var accounts = (await app.GetAccountsAsync()).ToList();
                var account = _accountId is null
                    ? accounts.FirstOrDefault()
                    : accounts.FirstOrDefault(a => a.HomeAccountId?.Identifier == _accountId);
                if (account is not null)
                {
                    try
                    {
                        var silent = await app.AcquireTokenSilent(scopes, account).ExecuteAsync(cancellationToken);
                        SetUser(silent.Account.Username);
                        return silent;
                    }
                    catch (MsalUiRequiredException)
                    {
                        // 期限切れ・同意が必要など → 対話サインインへ
                    }
                }
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(InteractiveTimeout);
            try
            {
                var interactive = await MainThread.InvokeOnMainThreadAsync(() =>
                    app.AcquireTokenInteractive(scopes)
                        .WithUseEmbeddedWebView(false)
                        .WithPrompt(Prompt.SelectAccount)
                        .ExecuteAsync(timeout.Token));

                _accountId = interactive.Account.HomeAccountId?.Identifier;
                SetUser(interactive.Account.Username);
                return interactive;
            }
            catch (Exception ex) when ((ex is OperationCanceledException or MsalClientException) && timeout.IsCancellationRequested)
            {
                // 利用者がキャンセルした場合はそのまま、上限時間を過ぎた場合はタイムアウトとして返す
                cancellationToken.ThrowIfCancellationRequested();
                throw new TimeoutException(
                    "サインインが完了しなかったため中断しました。もう一度お試しください。"
                    + "ブラウザに「管理者の承認が必要」と表示された場合は、組織の管理者に次の URL から同意してもらってください。\n"
                    + EntraApp.AdminConsentUrl(tenant, clientId),
                    ex);
            }
            catch (MsalServiceException ex) when (DescribeServiceError(ex, tenant, clientId) is { } message)
            {
                throw new InvalidOperationException(message, ex);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>使うテナントとクライアント ID を決める。設定に入力があればそれを優先する。</summary>
    private async Task<(string Tenant, string ClientId)> ResolveAppAsync(AdoConnectionSettings settings, CancellationToken cancellationToken)
    {
        var clientId = string.IsNullOrWhiteSpace(settings.ClientId) ? EntraApp.DefaultClientId : settings.ClientId.Trim();
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new InvalidOperationException(
                "Entra サインインに使うクライアント ID が設定されていません。"
                + "設定画面の詳細設定でクライアント ID を入力するか、認証方式に PAT を選んでください。");
        }

        if (!string.IsNullOrWhiteSpace(settings.TenantId))
            return (settings.TenantId.Trim(), clientId);

        var directory = await GetDirectoryAsync(settings.OrganizationBaseUrl, cancellationToken);
        if (directory.IsKnown && !directory.IsConnectedToEntra)
        {
            throw new InvalidOperationException(
                "この組織は Microsoft Entra に接続されていないため、Entra サインインは使えません。"
                + "設定画面で認証方式に PAT を選んでください。");
        }

        // ゲストとして他テナントの組織を使う場合もあるため、判定できたテナントを明示する
        return (directory.TenantId?.ToString() ?? FallbackTenant, clientId);
    }

    private async Task<OrganizationDirectory> GetDirectoryAsync(string organizationUrl, CancellationToken cancellationToken)
    {
        if (_directories.TryGetValue(organizationUrl, out var cached))
            return cached;

        OrganizationDirectory directory;
        try
        {
            directory = await organizationClient.GetDirectoryAsync(organizationUrl, cancellationToken);
        }
        catch (HttpRequestException)
        {
            // 判定できなくてもサインイン自体は試せる
            return new OrganizationDirectory(null);
        }

        if (directory.IsKnown)
            _directories[organizationUrl] = directory;
        return directory;
    }

    private async Task<IPublicClientApplication> GetOrCreateAppAsync(string tenant, string clientId)
    {
        // テナントやクライアント ID が変わったら作り直す。
        // 永続化されたトークンキャッシュはクライアント ID ごとに MSAL が振り分けるため共有してよい
        var key = $"{tenant}|{clientId}";
        if (_app is null || _appKey != key)
        {
            _app = PublicClientApplicationBuilder
                .Create(clientId)
                .WithAuthority(AzureCloudInstance.AzurePublic, tenant)
                .WithRedirectUri(RedirectUri)
                .Build();
            _appKey = key;
            _accountId = null;
            SetUser(null);
            await TryRegisterPersistentCacheAsync(_app);
        }

        return _app;
    }

    /// <summary>
    /// トークンキャッシュを端末に永続化する（Windows: DPAPI で暗号化したファイル、Mac: キーチェーン）。
    /// アプリを再起動してもサインイン状態を維持できるようにするためのもので、
    /// 永続化に失敗してもサインイン自体は壊さず、従来どおりメモリのみのキャッシュで続行する。
    /// </summary>
    private async Task TryRegisterPersistentCacheAsync(IPublicClientApplication app)
    {
        try
        {
            Directory.CreateDirectory(FileSystem.AppDataDirectory);
            var storageProperties = new StorageCreationPropertiesBuilder(CacheFileName, FileSystem.AppDataDirectory)
                .WithMacKeyChain(MacKeyChainService, MacKeyChainAccount)
                .Build();
            // テナント変更などでアプリを作り直しても、保存先への監視を増やさないよう使い回す
            _cacheHelper ??= await MsalCacheHelper.CreateAsync(storageProperties);

            // 保存先に実際に書けるか先に確かめる。書けないまま登録すると
            // トークン取得のたびに失敗しうるため、その場合は登録せずメモリのみにする
            _cacheHelper.VerifyPersistence();
            _cacheHelper.RegisterCache(app.UserTokenCache);
            IsTokenCachePersistent = true;
        }
        catch (Exception)
        {
            // キーチェーンへのアクセス拒否・保存先の権限不足など。
            // 永続化できないだけなので、サインインはメモリキャッシュで続行する
            IsTokenCachePersistent = false;
        }
    }

    /// <summary>よくある Entra のエラーを、利用者が次に何をすればよいか分かる文言にする。</summary>
    private static string? DescribeServiceError(MsalServiceException ex, string tenant, string clientId)
    {
        var text = ex.Message;

        // AADSTS65001: 同意されていない / AADSTS90094・90095: 管理者の同意が必要
        if (text.Contains("AADSTS65001", StringComparison.Ordinal)
            || text.Contains("AADSTS90094", StringComparison.Ordinal)
            || text.Contains("AADSTS90095", StringComparison.Ordinal))
        {
            return "このアプリは組織でまだ承認されていません。"
                   + "組織の管理者に、次の URL からアプリに同意してもらってください。\n"
                   + EntraApp.AdminConsentUrl(tenant, clientId);
        }

        // AADSTS700016: クライアント ID のアプリが見つからない
        if (text.Contains("AADSTS700016", StringComparison.Ordinal))
            return "クライアント ID に対応するアプリが見つかりません。設定画面の詳細設定で、クライアント ID とテナント ID を確認してください。";

        // AADSTS50020: サインインしたアカウントが組織のテナントにいない
        if (text.Contains("AADSTS50020", StringComparison.Ordinal))
            return "サインインしたアカウントは、この組織のテナントに登録されていません。Azure DevOps に使っているアカウントでサインインし直してください。";

        return null;
    }

    private void SetUser(string? user)
    {
        if (CurrentUser == user) return;
        CurrentUser = user;
        AccountChanged?.Invoke();
    }
}
