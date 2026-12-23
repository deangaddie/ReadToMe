using Read2Me.E2eTests.Infrastructure;
using Read2Me.E2eTests.Infrastructure.FakeAi;

namespace Read2Me.E2eTests.Tests.Web;

/// <summary>
/// The app's page still plays Workspace audio and shows Workspace images under the policy
/// <c>/workspace</c> sends (<c>sandbox; default-src 'none'</c>). Only a browser applies one.
/// </summary>
public class WorkspacePlaybackTests(E2eAppFixture app, PlaywrightFixture pw) : E2eTestBase(app, pw)
{
    // 1x1 PNG.
    private const string Pixel = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

    [Fact]
    public async Task Audio_plays_and_seeks_and_an_image_shows()
    {
        var ct = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(Path.Combine(App.WorkspaceDir, "take.wav"), FakeAiResponses.SilentWav(24000, 3000), ct);
        await File.WriteAllBytesAsync(Path.Combine(App.WorkspaceDir, "cover.png"), Convert.FromBase64String(Pixel), ct);
        await GotoAppAsync("projects");

        var result = await Page.EvaluateAsync<string>("""
            async () => {
              const audio = new Audio('/workspace/take.wav');
              audio.muted = true;
              await audio.play();
              audio.currentTime = 2;
              await new Promise((resolve) => audio.addEventListener('seeked', resolve, { once: true }));
              const seeked = audio.currentTime >= 2;
              audio.pause();
              const image = new Image();
              image.src = '/workspace/cover.png';
              await image.decode();
              return `${Math.round(audio.duration)} s, seeked ${seeked}, image ${image.naturalWidth}`;
            }
            """);

        Assert.Equal("3 s, seeked true, image 1", result);
    }
}
