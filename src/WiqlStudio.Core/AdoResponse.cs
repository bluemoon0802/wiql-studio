using System.Net;
using System.Text.Json;

namespace WiqlStudio.Core;

/// <summary>Azure DevOps の応答を確認し、失敗を画面に出せる文言の例外にする。</summary>
internal static class AdoResponse
{
    public static async Task EnsureJsonAsync(HttpResponseMessage response, AuthMethod authMethod, CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            var serverMessage = ExtractMessage(text);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                var message = AuthFailureMessage(authMethod);
                throw new AdoApiException(response.StatusCode, serverMessage is null ? message : $"{message}\n{serverMessage}", text);
            }

            throw new AdoApiException(response.StatusCode, serverMessage ?? response.ReasonPhrase ?? "Request failed", text);
        }

        // 認証が通らないと、ADO はエラーではなく 203 などでサインイン画面の HTML を返すことがある
        if (response.StatusCode == HttpStatusCode.NonAuthoritativeInformation
            || response.Content.Headers.ContentType?.MediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) != true)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new AdoApiException(response.StatusCode, AuthFailureMessage(authMethod), text);
        }
    }

    public static string AuthFailureMessage(AuthMethod authMethod) => authMethod switch
    {
        AuthMethod.Pat => "PAT で認証できませんでした。期限切れ・失効していないか、"
                          + "対象の組織（All accessible organizations ではなくこの組織）とスコープ（Work Items: Read）で作成したかを確認し、"
                          + "必要なら作り直して設定画面で入力し直してください。",
        _ => "認証に失敗しました。サインインし直してください。",
    };

    private static string? ExtractMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty("message", out var m)
                ? m.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
