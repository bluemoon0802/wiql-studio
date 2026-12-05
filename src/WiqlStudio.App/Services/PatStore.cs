namespace WiqlStudio.App.Services;

/// <summary>
/// PAT を OS の安全な保存領域（Windows: DPAPI、Mac: キーチェーン）に保存する。
/// 別の組織に PAT を送らないよう、組織 URL ごとに分けて保存する。
/// </summary>
public sealed class PatStore
{
    private const string Prefix = "wiqlstudio.pat.";

    public async Task<string?> GetAsync(string organizationUrl)
    {
        try
        {
            var pat = await SecureStorage.Default.GetAsync(Key(organizationUrl));
            return string.IsNullOrWhiteSpace(pat) ? null : pat;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"保存済みの PAT を読み込めませんでした。設定画面で入力し直してください。（{ex.Message}）", ex);
        }
    }

    public async Task SetAsync(string organizationUrl, string pat)
    {
        try
        {
            await SecureStorage.Default.SetAsync(Key(organizationUrl), pat.Trim());
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"PAT を保存できませんでした。（{ex.Message}）", ex);
        }
    }

    public void Remove(string organizationUrl) => SecureStorage.Default.Remove(Key(organizationUrl));

    private static string Key(string organizationUrl) =>
        Prefix + organizationUrl.Trim().TrimEnd('/').ToLowerInvariant();
}
