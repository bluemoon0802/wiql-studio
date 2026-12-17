using System.Net;
using System.Net.Http.Headers;
using System.Text;
using WiqlStudio.Core;

namespace WiqlStudio.Core.Tests;

public class WorkItemFieldClientTests
{
    private static readonly AdoConnectionSettings Settings = new()
    {
        OrganizationUrl = "https://dev.azure.com/contoso/",
        Project = "My Project",
    };

    private const string FieldsJson = """
    {
      "count": 4,
      "value": [
        { "name": "Title", "referenceName": "System.Title", "type": "string",
          "isQueryable": true, "readOnly": false },
        { "name": "ID", "referenceName": "System.Id", "type": "integer",
          "isQueryable": true, "readOnly": true },
        { "name": "Title (duplicate)", "referenceName": "system.title", "type": "string",
          "isQueryable": true, "readOnly": false },
        { "name": "No reference name", "type": "string" }
      ]
    }
    """;

    [Fact]
    public async Task List_ReturnsFieldsSortedAndDeduplicated()
    {
        var handler = new FakeHandler(_ => Json(FieldsJson));
        var client = new WorkItemFieldClient(new HttpClient(handler), new FakeAuthenticator());

        var fields = await client.ListAsync(Settings);

        Assert.Equal(["System.Id", "System.Title"], fields.Select(f => f.ReferenceName));
        Assert.Equal("Title", fields[1].Name);
        Assert.Equal("string", fields[1].Type);
        Assert.True(fields[1].IsQueryable);
        Assert.True(fields[0].ReadOnly);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(
            "https://dev.azure.com/contoso/My%20Project/_apis/wit/fields?api-version=7.1",
            request.Url);
        Assert.Equal("Bearer " + "test-token", request.Authorization);
    }

    [Fact]
    public async Task List_CachesWithinLifetime_AndForceRefreshRefetches()
    {
        var now = DateTimeOffset.Parse("2026-12-17T00:00:00Z");
        var handler = new FakeHandler(_ => Json(FieldsJson));
        var client = new WorkItemFieldClient(new HttpClient(handler), new FakeAuthenticator())
        {
            CacheLifetime = TimeSpan.FromMinutes(30),
            UtcNow = () => now,
        };

        await client.ListAsync(Settings);
        await client.ListAsync(Settings);
        Assert.Single(handler.Requests);

        // 有効期間を過ぎたら取り直す
        now += TimeSpan.FromMinutes(31);
        await client.ListAsync(Settings);
        Assert.Equal(2, handler.Requests.Count);

        // 期間内でも forceRefresh なら取り直す
        await client.ListAsync(Settings, forceRefresh: true);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task List_DifferentProject_DoesNotReuseCache()
    {
        var handler = new FakeHandler(_ => Json(FieldsJson));
        var client = new WorkItemFieldClient(new HttpClient(handler), new FakeAuthenticator());

        await client.ListAsync(Settings);
        await client.ListAsync(Settings with { Project = "Other Project" });

        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("/Other%20Project/_apis/wit/fields", handler.Requests[1].Url);
    }

    [Fact]
    public async Task List_PatIsSentAsBasicAuthorization()
    {
        var handler = new FakeHandler(_ => Json(FieldsJson));
        var client = new WorkItemFieldClient(
            new HttpClient(handler), new FakeAuthenticator(AdoAuthorization.FromPat("my-pat")));

        await client.ListAsync(Settings with { AuthMethod = AuthMethod.Pat });

        var expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(":my-pat"));
        Assert.Equal(expected, Assert.Single(handler.Requests).Authorization);
    }

    [Fact]
    public async Task List_ApiError_ThrowsAndIsNotCached()
    {
        var calls = 0;
        var handler = new FakeHandler(_ => ++calls == 1
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent(
                    """{ "message": "TF401349: An unexpected error has occurred." }""",
                    Encoding.UTF8, "application/json"),
            }
            : Json(FieldsJson));
        var client = new WorkItemFieldClient(new HttpClient(handler), new FakeAuthenticator());

        var ex = await Assert.ThrowsAsync<AdoApiException>(() => client.ListAsync(Settings));
        Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);

        // 失敗はキャッシュされないので、次回は取得し直して成功する
        var fields = await client.ListAsync(Settings);
        Assert.Equal(2, fields.Count);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task IncompleteSettings_Throws()
    {
        var client = new WorkItemFieldClient(
            new HttpClient(new FakeHandler(_ => Json("{}"))), new FakeAuthenticator());
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.ListAsync(Settings with { Project = "" }));
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private sealed class FakeAuthenticator(AuthenticationHeaderValue? header = null) : IAdoAuthenticator
    {
        public Task<AuthenticationHeaderValue> GetAuthorizationAsync(
            AdoConnectionSettings settings, CancellationToken cancellationToken = default)
            => Task.FromResult(header ?? AdoAuthorization.FromAccessToken("test-token"));
    }

    private sealed record RecordedRequest(string Url, string? Authorization);

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<RecordedRequest> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new RecordedRequest(
                request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString()));
            return Task.FromResult(respond(request));
        }
    }
}
