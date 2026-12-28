using System.Net;
using System.Text.Json;
using Read2Me.E2eTests.Infrastructure;

namespace Read2Me.E2eTests.Tests.Api;

/// <summary>
/// <c>/workspace</c> serves the audio and images the app uses and nothing else, sandboxed. That audio
/// still plays under the policy is WorkspacePlaybackTests'.
/// </summary>
public class WorkspaceFilesApiTests(E2eAppFixture app) : IClassFixture<E2eAppFixture>
{
    private static readonly HttpClient Http = new();

    [Theory]
    [InlineData("take.wav", "audio/wav")]
    [InlineData("cover.jpg", "image/jpeg")]
    [InlineData("cover.jpeg", "image/jpeg")]
    [InlineData("cover.PNG", "image/png")]
    [InlineData("cover.webp", "image/webp")]
    public async Task A_type_the_app_uses_is_served_sandboxed(string name, string contentType)
    {
        await File.WriteAllTextAsync(Path.Combine(app.WorkspaceDir, name), "x", TestContext.Current.CancellationToken);

        var response = await Http.GetAsync($"{app.BaseUrl}/workspace/{name}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(contentType, response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("sandbox; default-src 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
    }

    [Theory]
    [InlineData("page.html")]
    [InlineData("drawing.svg")]
    [InlineData("script.js")]
    [InlineData("source.txt")]
    [InlineData("source.epub")]
    [InlineData("source.fountain")]
    [InlineData("step.files.json")]
    [InlineData("project.db")]
    public async Task Any_other_type_is_404(string name)
    {
        await File.WriteAllTextAsync(Path.Combine(app.WorkspaceDir, name), "x", TestContext.Current.CancellationToken);

        var response = await Http.GetAsync($"{app.BaseUrl}/workspace/{name}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task At_a_step_the_same_types_are_served_and_the_source_book_is_404()
    {
        var folder = $"workspace-files-{Guid.NewGuid():N}";
        await app.SeedProjectAsync(folder, "Moby Dick", "Herman Melville");
        // The seeded project names book.txt as its source, and its cover is set here: both are state files.
        await File.WriteAllTextAsync(Path.Combine(app.WorkspaceDir, folder, "book.txt"), "Call me Ishmael.", TestContext.Current.CancellationToken);
        var form = new MultipartFormDataContent { { new ByteArrayContent([1, 2, 3]), "file", "cover.png" } };
        (await Http.PutAsync($"{app.BaseUrl}/api/projects/{folder}/cover", form, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        var history = JsonElement.Parse(await Http.GetStringAsync($"{app.BaseUrl}/api/projects/{folder}/history", TestContext.Current.CancellationToken));
        var step = history.GetProperty("headStepId").GetGuid();

        var cover = await Http.GetAsync($"{app.BaseUrl}/workspace/{folder}/cover.png?at={step}", TestContext.Current.CancellationToken);
        var source = await Http.GetAsync($"{app.BaseUrl}/workspace/{folder}/book.txt?at={step}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, cover.StatusCode);
        Assert.Equal("sandbox; default-src 'none'", Assert.Single(cover.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal(HttpStatusCode.NotFound, source.StatusCode);
    }
}
