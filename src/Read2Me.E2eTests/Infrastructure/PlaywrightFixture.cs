using Microsoft.Playwright;

[assembly: AssemblyFixture(typeof(Read2Me.E2eTests.Infrastructure.PlaywrightFixture))]

namespace Read2Me.E2eTests.Infrastructure;

/// <summary>
/// One Playwright + browser instance for the whole test assembly. <c>R2M_E2E_BROWSER</c> picks
/// <c>chromium</c> (the default) or <c>firefox</c>; a PR gate invokes <c>dotnet test</c> once per browser:
/// the whole suite in Chromium, then only the browser tests (<c>Tests/Web</c>) in Firefox.
/// </summary>
public sealed class PlaywrightFixture : IAsyncLifetime
{
    public const string BrowserVariable = "R2M_E2E_BROWSER";

    public IBrowser Browser { get; private set; } = null!;

    /// <summary>The Playwright browser name this run launches: <c>chromium</c> or <c>firefox</c>.</summary>
    public string BrowserName { get; } = ResolveBrowserName();

    public bool IsFirefox => BrowserName == "firefox";

    /// <summary>
    /// Where this run's failing tests save their traces and screenshots, created by the first one.
    /// Named by browser and process, so runs from the same bin folder at the same time (Chromium
    /// beside Firefox) never touch each other's files.
    /// </summary>
    public string ArtifactsDir { get; }

    private static readonly string[] Browsers = ["chromium", "firefox"];
    private static readonly string ArtifactsRoot = Path.Combine(AppContext.BaseDirectory, "artifacts");
    private static readonly TimeSpan ArtifactsKept = TimeSpan.FromDays(7);

    public PlaywrightFixture() => ArtifactsDir = Path.Combine(ArtifactsRoot, $"{BrowserName}-{Environment.ProcessId}");

    private IPlaywright? _playwright;

    public async ValueTask InitializeAsync()
    {
        DeleteOldArtifacts();

        // No-op if already installed; downloads the browser on first run.
        var exit = Microsoft.Playwright.Program.Main(["install", BrowserName]);
        if (exit != 0)
            throw new InvalidOperationException($"playwright install {BrowserName} failed with exit code {exit}");

        _playwright = await Playwright.CreateAsync();
        var slowMo = float.TryParse(Environment.GetEnvironmentVariable("E2E_SLOWMO"), out var ms) ? ms : 0;
        var browserType = IsFirefox ? _playwright.Firefox : _playwright.Chromium;
        Browser = await browserType.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = Environment.GetEnvironmentVariable("E2E_HEADED") != "1",
            SlowMo = slowMo,
            // Headless Firefox reports `pointer: none`, so a menu that focuses its search only for
            // `(pointer: fine)` never does there. Declare the desktop pointer a real Firefox has
            // (bit 2 = fine, bit 4 = hover), so the app behaves as on the user's machine.
            FirefoxUserPrefs = IsFirefox
                ? new Dictionary<string, object> { ["ui.primaryPointerCapabilities"] = 6, ["ui.allPointerCapabilities"] = 6 }
                : null,
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (Browser != null) await Browser.DisposeAsync();
        _playwright?.Dispose();
    }

    /// <summary>
    /// Deletes the folders of runs from over a week ago, since a later run gets its own folder and
    /// would leave them there for good. The age keeps it off a run that is still going.
    /// </summary>
    private static void DeleteOldArtifacts()
    {
        if (!Directory.Exists(ArtifactsRoot)) return;
        foreach (var run in Browsers.SelectMany(browser => Directory.GetDirectories(ArtifactsRoot, $"{browser}-*")))
        {
            try
            {
                if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(run) > ArtifactsKept)
                    Directory.Delete(run, recursive: true);
            }
            catch (IOException) { /* another run is deleting it, or a trace viewer has it open */ }
            catch (UnauthorizedAccessException) { /* the same */ }
        }
    }

    private static string ResolveBrowserName()
    {
        var value = Environment.GetEnvironmentVariable(BrowserVariable)?.Trim().ToLowerInvariant();
        return value switch
        {
            null or "" => "chromium",
            _ when Browsers.Contains(value) => value,
            _ => throw new InvalidOperationException(
                $"{BrowserVariable}='{value}' is not supported; use 'chromium' (default) or 'firefox'."),
        };
    }
}
