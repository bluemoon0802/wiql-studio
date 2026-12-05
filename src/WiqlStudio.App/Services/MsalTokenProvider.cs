using Microsoft.Identity.Client;
using WiqlStudio.Core;

namespace WiqlStudio.App.Services;

/// <summary>
/// ユーザー本人として Entra にサインインし、Azure DevOps 用のアクセストークンを取得する。
/// 認可コード + PKCE、システムブラウザ + http://localhost リダイレクト（Windows / Mac 共通）。
/// </summary>
public sealed class MsalTokenProvider(SettingsStore settingsStore) : IAccessTokenProvider
{
    private const string RedirectUri = "http://localhost";

    /// <summary>ブラウザを閉じられた場合などに待ち続けないよう、対話サインインに上限を設ける</summary>
    private static readonly TimeSpan InteractiveTimeout = TimeSpan.FromMinutes(3);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private IPublicClientApplication? _app;
    private string? _appKey;

    public event Action? AccountChanged;

    /// <summary>サインイン中のユーザー名（UPN）。未サインインなら null。</summary>
    public string? CurrentUser { get; private set; }

    public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        var result = await AcquireAsync(forceInteractive: false, cancellationToken);
        return result.AccessToken;
    }

    public async Task<string> SignInAsync(CancellationToken cancellationToken = default)
    {
        var result = await AcquireAsync(forceInteractive: true, cancellationToken);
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
            SetUser(null);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<AuthenticationResult> AcquireAsync(bool forceInteractive, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var app = GetOrCreateApp();
            var scopes = AzureDevOpsResource.DefaultScopes;

            if (!forceInteractive)
            {
                var account = (await app.GetAccountsAsync()).FirstOrDefault();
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

                SetUser(interactive.Account.Username);
                return interactive;
            }
            catch (Exception ex) when ((ex is OperationCanceledException or MsalClientException) && timeout.IsCancellationRequested)
            {
                // 利用者がキャンセルした場合はそのまま、上限時間を過ぎた場合はタイムアウトとして返す
                cancellationToken.ThrowIfCancellationRequested();
                throw new TimeoutException("サインインが完了しなかったため中断しました。もう一度お試しください。", ex);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    private IPublicClientApplication GetOrCreateApp()
    {
        var settings = settingsStore.Load();
        if (string.IsNullOrWhiteSpace(settings.TenantId) || string.IsNullOrWhiteSpace(settings.ClientId))
            throw new InvalidOperationException("設定画面でテナント ID とクライアント ID を入力してください。");

        // 設定が変わったら作り直す（トークンキャッシュもリセットされる）
        var key = $"{settings.TenantId}|{settings.ClientId}";
        if (_app is null || _appKey != key)
        {
            _app = PublicClientApplicationBuilder
                .Create(settings.ClientId)
                .WithAuthority(AzureCloudInstance.AzurePublic, settings.TenantId)
                .WithRedirectUri(RedirectUri)
                .Build();
            _appKey = key;
            SetUser(null);
        }

        return _app;
    }

    private void SetUser(string? user)
    {
        if (CurrentUser == user) return;
        CurrentUser = user;
        AccountChanged?.Invoke();
    }
}
