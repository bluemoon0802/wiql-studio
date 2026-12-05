using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using WiqlStudio.Core;

namespace WiqlStudio.Core.Tests;

public class WiqlClientTests
{
    private static readonly AdoConnectionSettings Settings = new()
    {
        OrganizationUrl = "https://dev.azure.com/contoso/",
        Project = "My Project",
        Team = "Team A",
        TenantId = "contoso.onmicrosoft.com",
        ClientId = "00000000-0000-0000-0000-000000000000",
    };

    [Fact]
    public async Task FlatQuery_ReturnsRowsInQueryOrder_WithFormattedValues()
    {
        var handler = new FakeHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("/_apis/wit/wiql"))
            {
                return Json("""
                {
                  "queryType": "flat",
                  "columns": [
                    { "referenceName": "System.Id", "name": "ID" },
                    { "referenceName": "System.Title", "name": "Title" },
                    { "referenceName": "System.AssignedTo", "name": "Assigned To" }
                  ],
                  "workItems": [ { "id": 3 }, { "id": 1 } ]
                }
                """);
            }
            return Json("""
            {
              "value": [
                { "id": 1, "fields": { "System.Title": "First", "System.AssignedTo": { "displayName": "Alice" } } },
                { "id": 3, "fields": { "System.Title": "Third" } }
              ]
            }
            """);
        });

        var client = new WiqlClient(new HttpClient(handler), new FakeAuthenticator());
        var result = await client.RunAsync(Settings, "SELECT [System.Id] FROM WorkItems");

        Assert.Equal(QueryType.Flat, result.QueryType);
        Assert.Equal(["ID", "Title", "Assigned To"], result.Columns.Select(c => c.Name));
        Assert.Equal([3, 1], result.Rows.Select(r => r.Id));
        Assert.Equal("Third", result.Rows[0].Values["System.Title"]);
        Assert.Equal("", result.Rows[0].Values["System.AssignedTo"]);
        Assert.Equal("Alice", result.Rows[1].Values["System.AssignedTo"]);
        Assert.Equal("1", result.Rows[1].Values["System.Id"]);

        // チーム付き URL・Bearer 認証・上限件数
        var wiqlRequest = handler.Requests[0];
        Assert.StartsWith("https://dev.azure.com/contoso/My%20Project/Team%20A/_apis/wit/wiql?$top=20000", wiqlRequest.Url);
        Assert.Equal("Bearer test-token", wiqlRequest.Authorization);
        Assert.Contains("SELECT [System.Id] FROM WorkItems", wiqlRequest.Body);
    }

    [Fact]
    public async Task TreeQuery_KeepsParentAndLinkType()
    {
        var handler = new FakeHandler(req => req.RequestUri!.ToString().Contains("/_apis/wit/wiql")
            ? Json("""
              {
                "queryType": "tree",
                "columns": [ { "referenceName": "System.Title", "name": "Title" } ],
                "workItemRelations": [
                  { "source": null, "target": { "id": 10 }, "rel": null },
                  { "source": { "id": 10 }, "target": { "id": 11 }, "rel": "System.LinkTypes.Hierarchy-Forward" }
                ]
              }
              """)
            : Json("""{ "value": [ { "id": 10, "fields": { "System.Title": "Epic" } }, { "id": 11, "fields": { "System.Title": "Story" } } ] }"""));

        var client = new WiqlClient(new HttpClient(handler), new FakeAuthenticator());
        var result = await client.RunAsync(Settings, "SELECT ... FROM WorkItemLinks");

        Assert.Equal(QueryType.Tree, result.QueryType);
        Assert.Null(result.Rows[0].ParentId);
        Assert.Equal(10, result.Rows[1].ParentId);
        Assert.Equal("System.LinkTypes.Hierarchy-Forward", result.Rows[1].LinkType);
        Assert.Equal("Story", result.Rows[1].Values["System.Title"]);
    }

    [Fact]
    public async Task FetchesFieldsInBatchesOf200()
    {
        var ids = string.Join(",", Enumerable.Range(1, 450).Select(i => $$"""{ "id": {{i}} }"""));
        var handler = new FakeHandler(req => req.RequestUri!.ToString().Contains("/_apis/wit/wiql")
            ? Json($$"""{ "queryType": "flat", "columns": [ { "referenceName": "System.Id", "name": "ID" } ], "workItems": [ {{ids}} ] }""")
            : Json("""{ "value": [] }"""));

        var client = new WiqlClient(new HttpClient(handler), new FakeAuthenticator());
        var result = await client.RunAsync(Settings, "SELECT [System.Id] FROM WorkItems");

        Assert.Equal(450, result.Rows.Count);
        var batchSizes = handler.Requests.Skip(1)
            .Select(r => JsonDocument.Parse(r.Body).RootElement.GetProperty("ids").GetArrayLength());
        Assert.Equal([200, 200, 50], batchSizes);
    }

    [Fact]
    public async Task ApiError_ThrowsWithServerMessage()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{ "message": "TF51005: The query references a field that does not exist." }""", Encoding.UTF8, "application/json"),
        });

        var client = new WiqlClient(new HttpClient(handler), new FakeAuthenticator());
        var ex = await Assert.ThrowsAsync<AdoApiException>(() => client.RunAsync(Settings, "SELECT [Bad.Field] FROM WorkItems"));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.StartsWith("TF51005", ex.Message);
    }

    [Fact]
    public async Task IncompleteSettings_Throws()
    {
        var client = new WiqlClient(new HttpClient(new FakeHandler(_ => Json("{}"))), new FakeAuthenticator());
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.RunAsync(Settings with { Project = "" }, "SELECT [System.Id] FROM WorkItems"));
    }

    [Fact]
    public async Task LinkColumns_AreNotRequestedFromBatch_AndFilledFromRelation()
    {
        var handler = new FakeHandler(req => req.RequestUri!.AbsoluteUri.Contains("/_apis/wit/wiql")
            ? Json("""
              {
                "queryType": "oneHop",
                "columns": [
                  { "referenceName": "System.Title", "name": "Title" },
                  { "referenceName": "System.Links.LinkType", "name": "Link Type" }
                ],
                "workItemRelations": [
                  { "source": null, "target": { "id": 1 }, "rel": null },
                  { "source": { "id": 1 }, "target": { "id": 2 }, "rel": "System.LinkTypes.Related-Forward" }
                ]
              }
              """)
            : Json("""{ "value": [ { "id": 1, "fields": { "System.Title": "A" } }, { "id": 2, "fields": { "System.Title": "B" } } ] }"""));

        var client = new WiqlClient(new HttpClient(handler), new FakeAuthenticator());
        var result = await client.RunAsync(Settings, "SELECT ... FROM WorkItemLinks");

        var requestedFields = JsonDocument.Parse(handler.Requests[1].Body).RootElement.GetProperty("fields")
            .EnumerateArray().Select(f => f.GetString()!);
        Assert.Equal(["System.Title"], requestedFields);
        Assert.Equal("", result.Rows[0].Values["System.Links.LinkType"]);
        Assert.Equal("System.LinkTypes.Related-Forward", result.Rows[1].Values["System.Links.LinkType"]);
    }

    [Fact]
    public async Task NonJsonResponse_IsReportedAsAuthenticationFailure()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NonAuthoritativeInformation)
        {
            Content = new StringContent("<html>Sign in</html>", Encoding.UTF8, "text/html"),
        });

        var client = new WiqlClient(new HttpClient(handler), new FakeAuthenticator());
        var ex = await Assert.ThrowsAsync<AdoApiException>(() => client.RunAsync(Settings, "SELECT [System.Id] FROM WorkItems"));

        Assert.Equal(HttpStatusCode.NonAuthoritativeInformation, ex.StatusCode);
        Assert.StartsWith("認証に失敗しました", ex.Message);
    }

    [Fact]
    public void FormatValue_ConvertsIsoDateTimeToGivenTimeZone_AndLeavesOtherStringsAlone()
    {
        var tokyo = TimeZoneInfo.CreateCustomTimeZone("JST", TimeSpan.FromHours(9), "JST", "JST");
        string Format(string json) => WiqlClient.FormatValue(JsonDocument.Parse(json).RootElement, tokyo);

        Assert.Equal("2026/12/05 10:23", Format("\"2026-12-05T01:23:45.67Z\""));
        Assert.Equal("2026-12-05 release", Format("\"2026-12-05 release\""));
        Assert.Equal("Alice", Format("""{ "displayName": "Alice", "uniqueName": "alice@example.com" }"""));
        Assert.Equal("3.5", Format("3.5"));
        Assert.Equal("", Format("null"));
    }

    [Fact]
    public void Validate_ReportsSpecificProblems()
    {
        Assert.Empty(Settings.Validate());

        var errors = (Settings with { OrganizationUrl = "dev.azure.com/contoso", ClientId = "not-a-guid", Project = "" }).Validate();
        Assert.Contains(errors, e => e.StartsWith("組織 URL の形式が正しくありません"));
        Assert.Contains(errors, e => e.StartsWith("クライアント ID の形式が正しくありません"));
        Assert.Contains(errors, e => e.StartsWith("プロジェクトが未入力"));
    }

    [Fact]
    public void Validate_TenantAndClientIdAreOptional_AndClientIdIsIgnoredForPat()
    {
        Assert.Empty((Settings with { TenantId = "", ClientId = "" }).Validate());
        Assert.Empty((Settings with { AuthMethod = AuthMethod.Pat, ClientId = "not-a-guid" }).Validate());
    }

    [Fact]
    public void FromPat_CreatesBasicHeaderWithEmptyUserName()
    {
        var header = AdoAuthorization.FromPat("  my-pat  ");

        Assert.Equal("Basic", header.Scheme);
        Assert.Equal(":my-pat", Encoding.UTF8.GetString(Convert.FromBase64String(header.Parameter!)));
    }

    [Fact]
    public async Task Pat_IsSentAsBasicAuthorization()
    {
        var handler = new FakeHandler(req => req.RequestUri!.AbsoluteUri.Contains("/_apis/wit/wiql")
            ? Json("""{ "queryType": "flat", "columns": [ { "referenceName": "System.Id", "name": "ID" } ], "workItems": [ { "id": 1 } ] }""")
            : Json("""{ "value": [ { "id": 1, "fields": {} } ] }"""));

        var client = new WiqlClient(new HttpClient(handler), new FakeAuthenticator(AdoAuthorization.FromPat("my-pat")));
        await client.RunAsync(Settings with { AuthMethod = AuthMethod.Pat }, "SELECT [System.Id] FROM WorkItems");

        var expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(":my-pat"));
        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, r => Assert.Equal(expected, r.Authorization));
    }

    [Fact]
    public async Task Unauthorized_WithPat_ExplainsHowToRecreateThePat()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("<html>Access denied</html>", Encoding.UTF8, "text/html"),
        });

        var client = new WiqlClient(new HttpClient(handler), new FakeAuthenticator(AdoAuthorization.FromPat("expired")));
        var ex = await Assert.ThrowsAsync<AdoApiException>(
            () => client.RunAsync(Settings with { AuthMethod = AuthMethod.Pat }, "SELECT [System.Id] FROM WorkItems"));

        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
        Assert.StartsWith("PAT で認証できませんでした", ex.Message);
    }

    [Theory]
    [InlineData("11111111-2222-3333-4444-555555555555", true)]
    [InlineData("00000000-0000-0000-0000-000000000000", false)]
    public async Task GetDirectory_ReadsTenantFromHeader_WithoutAuthorization(string tenant, bool connected)
    {
        var handler = new FakeHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Unauthorized);
            response.Headers.Add(AdoOrganizationClient.ResourceTenantHeader, tenant);
            return response;
        });

        var directory = await new AdoOrganizationClient(new HttpClient(handler)).GetDirectoryAsync("https://dev.azure.com/contoso/");

        Assert.True(directory.IsKnown);
        Assert.Equal(Guid.Parse(tenant), directory.TenantId);
        Assert.Equal(connected, directory.IsConnectedToEntra);
        Assert.Equal("https://dev.azure.com/contoso/_apis/connectionData", handler.Requests[0].Url);
        Assert.Null(handler.Requests[0].Authorization);
    }

    [Fact]
    public async Task GetDirectory_WithoutHeader_IsUnknown()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        var directory = await new AdoOrganizationClient(new HttpClient(handler)).GetDirectoryAsync("https://dev.azure.com/missing");

        Assert.False(directory.IsKnown);
        Assert.False(directory.IsConnectedToEntra);
    }

    [Fact]
    public async Task GetAuthenticatedUser_ReturnsDisplayName()
    {
        var handler = new FakeHandler(_ => Json("""
            { "authenticatedUser": { "id": "x", "providerDisplayName": "Alice" }, "authorizedUser": { "id": "x" } }
            """));

        var user = await new AdoOrganizationClient(new HttpClient(handler))
            .GetAuthenticatedUserAsync(Settings with { AuthMethod = AuthMethod.Pat }, new FakeAuthenticator(AdoAuthorization.FromPat("p")));

        Assert.Equal("Alice", user);
        Assert.StartsWith("Basic ", handler.Requests[0].Authorization);
    }

    [Fact]
    public async Task AsOfQuery_FetchesFieldValuesAtTheSameTime()
    {
        var handler = new FakeHandler(req => req.RequestUri!.AbsoluteUri.Contains("/_apis/wit/wiql")
            ? Json("""{ "queryType": "flat", "asOf": "2026-01-01T00:00:00Z", "columns": [ { "referenceName": "System.State", "name": "State" } ], "workItems": [ { "id": 1 } ] }""")
            : Json("""{ "value": [ { "id": 1, "fields": { "System.State": "Active" } } ] }"""));

        var client = new WiqlClient(new HttpClient(handler), new FakeAuthenticator());
        var result = await client.RunAsync(Settings, "SELECT [System.State] FROM WorkItems ASOF '2026-01-01'");

        var batch = JsonDocument.Parse(handler.Requests[1].Body).RootElement;
        Assert.Equal("2026-01-01T00:00:00Z", batch.GetProperty("asOf").GetString());
        Assert.Equal("Active", result.Rows[0].Values["System.State"]);
    }

    [Fact]
    public async Task WithoutAsOf_BatchRequestOmitsIt()
    {
        var handler = new FakeHandler(req => req.RequestUri!.AbsoluteUri.Contains("/_apis/wit/wiql")
            ? Json("""{ "queryType": "flat", "columns": [ { "referenceName": "System.Id", "name": "ID" } ], "workItems": [ { "id": 1 } ] }""")
            : Json("""{ "value": [] }"""));

        var client = new WiqlClient(new HttpClient(handler), new FakeAuthenticator());
        await client.RunAsync(Settings, "SELECT [System.Id] FROM WorkItems");

        Assert.False(JsonDocument.Parse(handler.Requests[1].Body).RootElement.TryGetProperty("asOf", out _));
    }

    [Fact]
    public void ErrorMessages_DistinguishUserCancelFromTimeout()
    {
        var timeout = new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout", new TimeoutException());

        Assert.Equal("キャンセルしました。", ErrorMessages.Describe(new OperationCanceledException(), cancelledByUser: true, "キャンセルしました。"));
        Assert.Equal(ErrorMessages.Timeout, ErrorMessages.Describe(timeout, cancelledByUser: false, "キャンセルしました。"));
        Assert.Equal("400: bad", ErrorMessages.Describe(new AdoApiException(HttpStatusCode.BadRequest, "bad", null), false, ""));
        Assert.StartsWith("Azure DevOps に接続できませんでした", ErrorMessages.Describe(new HttpRequestException("dns"), false, ""));
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private sealed class FakeAuthenticator(AuthenticationHeaderValue? header = null) : IAdoAuthenticator
    {
        public Task<AuthenticationHeaderValue> GetAuthorizationAsync(AdoConnectionSettings settings, CancellationToken cancellationToken = default)
            => Task.FromResult(header ?? AdoAuthorization.FromAccessToken("test-token"));
    }

    private sealed record RecordedRequest(string Url, string? Authorization, string Body);

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<RecordedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new RecordedRequest(request.RequestUri!.AbsoluteUri,request.Headers.Authorization?.ToString(), body));
            return respond(request);
        }
    }
}
