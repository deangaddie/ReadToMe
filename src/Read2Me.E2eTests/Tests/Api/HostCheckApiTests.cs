using System.Net;
using Read2Me.E2eTests.Infrastructure;

namespace Read2Me.E2eTests.Tests.Api;

/// <summary>
/// A request for another host name is refused on every route: a site that points its own domain at
/// 127.0.0.1 gets nothing. Which names are allowed is HostCheckTests'.
/// </summary>
public class HostCheckApiTests(E2eAppFixture app) : IClassFixture<E2eAppFixture>
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });

    private static async Task<HttpResponseMessage> GetAsync(string baseUrl, string path, string host)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, baseUrl + path);
        request.Headers.Host = host;
        return await Http.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/app/")]
    [InlineData("/api/projects")]
    [InlineData("/openapi/v1.json")]
    [InlineData("/workspace/no-such-file.wav")]
    [InlineData("/no-such-page")]
    public async Task A_foreign_host_is_refused_on_every_route(string path)
    {
        var response = await GetAsync(app.BaseUrl, path, "evil.test");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.Contains("X-Frame-Options"));
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1:5000")]
    [InlineData("[::1]:5000")]
    public async Task A_loopback_name_is_allowed(string host) =>
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(app.BaseUrl, "/api/projects", host)).StatusCode);

    [Fact]
    public async Task An_additional_origins_host_is_allowed_for_that_run_only()
    {
        await using var demo = new E2eAppFixture { Args = ["--RequestIsolation:AdditionalOrigins=http://100.64.0.5:5000"] };
        await demo.InitializeAsync();

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(demo.BaseUrl, "/api/projects", "100.64.0.5:5000")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(app.BaseUrl, "/api/projects", "100.64.0.5:5000")).StatusCode);
    }
}
