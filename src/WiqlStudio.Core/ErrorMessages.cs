namespace WiqlStudio.Core;

/// <summary>例外を、画面にそのまま出せる文言にする。</summary>
public static class ErrorMessages
{
    public const string Timeout = "時間内に応答がありませんでした。ネットワークを確認するか、条件を絞ってもう一度お試しください。";

    /// <param name="exception">発生した例外</param>
    /// <param name="cancelledByUser">利用者が中止を押したか。押していないキャンセルはタイムアウトとして扱う</param>
    /// <param name="cancelledMessage">利用者が中止したときの文言</param>
    public static string Describe(Exception exception, bool cancelledByUser, string cancelledMessage) => exception switch
    {
        OperationCanceledException when cancelledByUser => cancelledMessage,
        // HttpClient のタイムアウトは TaskCanceledException（OperationCanceledException）になる
        OperationCanceledException => Timeout,
        AdoApiException api => $"{(int)api.StatusCode}: {api.Message}",
        HttpRequestException http => $"Azure DevOps に接続できませんでした。ネットワークと組織 URL を確認してください。（{http.Message}）",
        _ => exception.Message,
    };
}
