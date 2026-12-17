using System.Net;
using System.Net.Http.Headers;
using System.Text;
using WiqlStudio.Core;

namespace WiqlStudio.Core.Tests;

public class SavedQueryClientTests
{
    private static readonly AdoConnectionSettings Settings = new()
    {
        OrganizationUrl = "https://dev.azure.com/contoso/",
        Project = "My Project",
        Team = "Team A",
    };

    [Fact]
    public async Task List_ReturnsMyAndSharedQueries_WithFolderHierarchyWiqlColumnsAndSort()
    {
        var handler = new FakeHandler(_ => Json("""
        {
          "count": 2,
          "value": [
            {
              "id": "my-root", "name": "My Queries", "path": "My Queries",
              "isFolder": true, "hasChildren": true, "isPublic": false,
              "children": [
                {
                  "id": "q1", "name": "Assigned to me", "path": "My Queries/Assigned to me",
                  "isFolder": false, "hasChildren": false, "isPublic": false,
                  "queryType": "flat",
                  "wiql": "SELECT [System.Id], [System.Title] FROM WorkItems WHERE [System.AssignedTo] = @Me ORDER BY [System.ChangedDate] DESC",
                  "columns": [
                    { "referenceName": "System.Id", "name": "ID", "width": 50 },
                    { "referenceName": "System.Title", "name": "Title", "width": 400 }
                  ],
                  "sortColumns": [
                    { "field": { "referenceName": "System.ChangedDate", "name": "Changed Date" }, "descending": true }
                  ]
                }
              ]
            },
            {
              "id": "shared-root", "name": "Shared Queries", "path": "Shared Queries",
              "isFolder": true, "hasChildren": true, "isPublic": true,
              "children": [
                {
                  "id": "folder1", "name": "Sprint", "path": "Shared Queries/Sprint",
                  "isFolder": true, "hasChildren": true, "isPublic": true,
                  "children": [
                    {
                      "id": "q2", "name": "Tree", "path": "Shared Queries/Sprint/Tree",
                      "isFolder": false, "hasChildren": false, "isPublic": true,
                      "queryType": "tree",
                      "wiql": "SELECT [System.Id] FROM WorkItemLinks"
                    }
                  ]
                }
              ]
            }
          ]
        }
        """));

        var client = new SavedQueryClient(new HttpClient(handler), new FakeAuthenticator());
        var roots = await client.ListAsync(Settings);

        Assert.Equal(["My Queries", "Shared Queries"], roots.Select(r => r.Name));
        Assert.False(roots[0].IsPublic);
        Assert.True(roots[1].IsPublic);

        var mine = Assert.Single(roots[0].Children);
        Assert.Equal("My Queries/Assigned to me", mine.Path);
        Assert.Contains("@Me", mine.Wiql);
        Assert.Equal(QueryType.Flat, mine.QueryType);
        Assert.Equal(["ID", "Title"], mine.Columns.Select(c => c.Name));
        var sort = Assert.Single(mine.SortColumns);
        Assert.Equal("System.ChangedDate", sort.Field.ReferenceName);
        Assert.True(sort.Descending);

        var tree = Assert.Single(Assert.Single(roots[1].Children).Children);
        Assert.Equal(QueryType.Tree, tree.QueryType);

        // プロジェクト単位（チームは含めない）・深さ 2・WIQL/列/並び順つき・Bearer 認証
        var request = Assert.Single(handler.Requests);
        Assert.Equal(
            "https://dev.azure.com/contoso/My%20Project/_apis/wit/queries?$depth=2&$expand=all&api-version=7.1",
            request.Url);
        Assert.Equal("Bearer " + "test-token", request.Authorization);
    }

    [Fact]
    public async Task List_FetchesFoldersDeeperThanDepth2()
    {
        // $depth=2 では届かない深いフォルダ（hasChildren なのに children が空）は取り直す
        var handler = new FakeHandler(req =>
        {
            var url = req.RequestUri!.AbsoluteUri;
            if (url.Contains("/queries/deep-folder"))
            {
                return Json("""
                {
                  "id": "deep-folder", "name": "Deep", "path": "Shared Queries/A/B/Deep",
                  "isFolder": true, "hasChildren": true, "isPublic": true,
                  "children": [
                    {
                      "id": "q-deep", "name": "Deep query", "path": "Shared Queries/A/B/Deep/Deep query",
                      "isFolder": false, "hasChildren": false, "isPublic": true,
                      "wiql": "SELECT [System.Id] FROM WorkItems"
                    }
                  ]
                }
                """);
            }
            return Json("""
            {
              "count": 1,
              "value": [
                {
                  "id": "shared-root", "name": "Shared Queries", "path": "Shared Queries",
                  "isFolder": true, "hasChildren": true, "isPublic": true,
                  "children": [
                    {
                      "id": "deep-folder", "name": "Deep", "path": "Shared Queries/A/B/Deep",
                      "isFolder": true, "hasChildren": true, "isPublic": true
                    }
                  ]
                }
              ]
            }
            """);
        });

        var client = new SavedQueryClient(new HttpClient(handler), new FakeAuthenticator());
        var roots = await client.ListAsync(Settings);

        var deep = Assert.Single(Assert.Single(roots).Children);
        var query = Assert.Single(deep.Children);
        Assert.Equal("Deep query", query.Name);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("/_apis/wit/queries/deep-folder?$depth=2&$expand=all", handler.Requests[1].Url);
    }

    [Fact]
    public async Task Get_ReturnsWiql_AndPatIsSentAsBasicAuthorization()
    {
        var handler = new FakeHandler(_ => Json("""
        {
          "id": "q1", "name": "Assigned to me", "path": "My Queries/Assigned to me",
          "isFolder": false, "hasChildren": false, "isPublic": false,
          "queryType": "oneHop",
          "wiql": "SELECT [System.Id] FROM WorkItemLinks WHERE [Source].[System.TeamProject] = @project",
          "columns": [ { "referenceName": "System.Id", "name": "ID" } ],
          "sortColumns": []
        }
        """));

        var client = new SavedQueryClient(
            new HttpClient(handler), new FakeAuthenticator(AdoAuthorization.FromPat("my-pat")));
        var query = await client.GetAsync(Settings with { AuthMethod = AuthMethod.Pat }, "q1");

        Assert.Equal(QueryType.OneHop, query.QueryType);
        Assert.Contains("@project", query.Wiql);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(
            "https://dev.azure.com/contoso/My%20Project/_apis/wit/queries/q1?$expand=all&api-version=7.1",
            request.Url);
        var expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(":my-pat"));
        Assert.Equal(expected, request.Authorization);
    }

    [Fact]
    public async Task List_ApiError_ThrowsWithServerMessage()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent(
                """{ "message": "TF401349: An unexpected error has occurred." }""",
                Encoding.UTF8, "application/json"),
        });

        var client = new SavedQueryClient(new HttpClient(handler), new FakeAuthenticator());
        var ex = await Assert.ThrowsAsync<AdoApiException>(() => client.ListAsync(Settings));

        Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
        Assert.StartsWith("TF401349", ex.Message);
    }

    [Fact]
    public async Task IncompleteSettings_Throws()
    {
        var client = new SavedQueryClient(new HttpClient(new FakeHandler(_ => Json("{}"))), new FakeAuthenticator());
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.ListAsync(Settings with { Project = "" }));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.GetAsync(Settings with { OrganizationUrl = "" }, "q1"));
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

    private sealed record RecordedRequest(string Url, string? Authorization);

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<RecordedRequest> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new RecordedRequest(request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString()));
            return Task.FromResult(respond(request));
        }
    }
}
