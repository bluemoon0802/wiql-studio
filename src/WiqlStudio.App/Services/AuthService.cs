using System.Net.Http.Headers;
using WiqlStudio.Core;

namespace WiqlStudio.App.Services;

/// <summary>
/// 設定の認証方式（Entra / PAT）に応じて Authorization ヘッダーを返す。
/// 画面上部に出す接続状態もここでまとめる。
/// </summary>
public sealed class AuthService : IAdoAuthenticator
{
    private readonly MsalTokenProvider _entra;
    private readonly PatStore _pats;
    private readonly SettingsStore _settings;
    private string? _patUser;

    public AuthService(MsalTokenProvider entra, PatStore pats, SettingsStore settings)
    {
        _entra = entra;
        _pats = pats;
        _settings = settings;
        _entra.AccountChanged += NotifyChanged;
    }

    public event Action? Changed;

    public async Task<AuthenticationHeaderValue> GetAuthorizationAsync(AdoConnectionSettings settings, CancellationToken cancellationToken = default)
    {
        if (settings.AuthMethod == AuthMethod.Pat)
        {
            var pat = await _pats.GetAsync(settings.OrganizationBaseUrl)
                      ?? throw new InvalidOperationException("PAT が保存されていません。設定画面で入力してください。");
            return AdoAuthorization.FromPat(pat);
        }

        return AdoAuthorization.FromAccessToken(await _entra.GetAccessTokenAsync(settings, cancellationToken));
    }

    /// <summary>PAT で接続できたユーザーの表示名（接続テストで確認したもの）</summary>
    public string? PatUser
    {
        get => _patUser;
        set
        {
            if (_patUser == value) return;
            _patUser = value;
            NotifyChanged();
        }
    }

    /// <summary>画面上部に出す接続状態</summary>
    public string StatusText => _settings.Load().AuthMethod switch
    {
        AuthMethod.Pat => PatUser is { } user ? $"{user}（PAT）" : "PAT",
        _ => _entra.CurrentUser ?? "未サインイン",
    };

    /// <summary>設定を保存したときなど、接続状態の表示を更新する。</summary>
    public void NotifyChanged() => Changed?.Invoke();
}
