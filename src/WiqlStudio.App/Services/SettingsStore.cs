using WiqlStudio.Core;

namespace WiqlStudio.App.Services;

/// <summary>
/// 接続設定を端末ローカル（MAUI Preferences）に保存する。
/// 秘密情報は含まない（テナント ID・クライアント ID は公開されても問題ない値）。PAT は <see cref="PatStore"/> に保存する。
/// </summary>
public sealed class SettingsStore
{
    private const string Prefix = "wiqlstudio.";

    public AdoConnectionSettings Load() => new()
    {
        OrganizationUrl = Get(nameof(AdoConnectionSettings.OrganizationUrl)),
        Project = Get(nameof(AdoConnectionSettings.Project)),
        Team = NullIfEmpty(Get(nameof(AdoConnectionSettings.Team))),
        AuthMethod = Enum.TryParse<AuthMethod>(Get(nameof(AdoConnectionSettings.AuthMethod)), out var method) ? method : AuthMethod.Entra,
        TenantId = Get(nameof(AdoConnectionSettings.TenantId)),
        ClientId = Get(nameof(AdoConnectionSettings.ClientId)),
    };

    public void Save(AdoConnectionSettings settings)
    {
        Set(nameof(AdoConnectionSettings.OrganizationUrl), settings.OrganizationUrl.Trim());
        Set(nameof(AdoConnectionSettings.Project), settings.Project.Trim());
        Set(nameof(AdoConnectionSettings.Team), settings.Team?.Trim() ?? "");
        Set(nameof(AdoConnectionSettings.AuthMethod), settings.AuthMethod.ToString());
        Set(nameof(AdoConnectionSettings.TenantId), settings.TenantId.Trim());
        Set(nameof(AdoConnectionSettings.ClientId), settings.ClientId.Trim());
    }

    public string LastQuery
    {
        get => Get(nameof(LastQuery));
        set => Set(nameof(LastQuery), value);
    }

    private static string Get(string key) => Preferences.Default.Get(Prefix + key, "");

    private static void Set(string key, string value) => Preferences.Default.Set(Prefix + key, value);

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
