using System.Net;

namespace WiqlStudio.Core;

public sealed class AdoApiException(HttpStatusCode statusCode, string message, string? responseBody)
    : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
    public string? ResponseBody { get; } = responseBody;
}
