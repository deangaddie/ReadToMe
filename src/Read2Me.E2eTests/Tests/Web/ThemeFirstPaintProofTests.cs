using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Playwright;
using Read2Me.E2eTests.Infrastructure;

namespace Read2Me.E2eTests.Tests.Web;

/// <summary>
/// Throwaway proof for #516: a pinned dark theme on a light OS paints from the first frame once the
/// cache holds it. The page is reloaded with <c>/api/settings/themes</c> held, and <c>data-theme</c>
/// and the custom surface are asserted before the host answers. A stale cache corrects itself once
/// the held response is released. With no cache, a dark OS gets a dark canvas from the
/// <c>color-scheme</c> meta and global.css. With storage blocked the app still loads.
/// </summary>
public class ThemeFirstPaintProofTests(E2eAppFixture app, PlaywrightFixture pw) : E2eTestBase(app, pw)
{
    private readonly PlaywrightFixture _pw = pw;
    private static readonly System.Text.RegularExpressions.Regex ThemesApi = new(@"/api/settings/themes(/selection)?$");
    private const string Surface = "#1a2b3c"; // rgb(26, 43, 60)

    [Fact]
    public async Task A_pinned_dark_theme_paints_before_the_host_answers()
    {
        await GotoAppAsync("projects"); // stages the bundle
        using var http = new HttpClient { BaseAddress = new Uri(App.BaseUrl) };
        var original = await http.GetFromJsonAsync<JsonElement>("/api/settings/themes/selection");
        var created = await http.PostAsJsonAsync("/api/settings/themes", new
        {
            name = "Proof dark", isDark = true, primary = "#ff9900", secondary = "#00aaff",
            background = Surface, surface = (string?)null, appbarBackground = (string?)null,
            drawerBackground = (string?)null, textPrimary = (string?)null, textSecondary = (string?)null,
        });
        created.EnsureSuccessStatusCode();
        var themeId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var lightId = (await http.GetFromJsonAsync<JsonElement>("/api/settings/themes")).EnumerateArray()
            .First(t => t.GetProperty("isBuiltIn").GetBoolean() && t.GetProperty("name").GetString() == "Light").GetProperty("id").GetInt32();
        (await http.PutAsJsonAsync("/api/settings/themes/selection", new { selectedThemeId = themeId, followSystemPreference = false })).EnsureSuccessStatusCode();

        await using var light = await NewContextAsync(ColorScheme.Light);
        try
        {
            var page = await light.NewPageAsync();
            var hold = new Hold();
            await page.RouteAsync(ThemesApi, hold.HandleAsync);

            // 1. No cache yet: the light OS scheme shows until the host answers.
            hold.Arm();
            await page.GotoAsync(AppPath("projects"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await hold.WaitHeldAsync();
            var before = await ProbeAsync(page);
            Log($"{_pw.BrowserName} light OS, no cache, held: {before}");
            Assert.Equal("", before.GetProperty("theme").GetString());
            Assert.Equal("rgb(249, 249, 255)", before.GetProperty("bodyBg").GetString()); // the OS scheme, as today
            hold.Release();
            await Expect(page.Locator("app-root[data-live-state='connected']")).ToBeAttachedAsync(new() { Timeout = 15_000 });
            await Expect(page.Locator("html[data-theme='dark']")).ToBeAttachedAsync();
            var cached = await page.EvaluateAsync<string>("() => localStorage.getItem('r2m-theme-cache')");
            Log($"{_pw.BrowserName} cache after one load: {cached![..80]}…");
            Assert.Contains("\"isDark\":true", cached);

            // 2. Reload with the host held: the pinned scheme and the custom surface are already painted.
            hold.Arm();
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await hold.WaitHeldAsync();
            var held = await ProbeAsync(page);
            Log($"{_pw.BrowserName} light OS, cached, held: {held}");
            Assert.Equal("dark", held.GetProperty("theme").GetString());
            Assert.Equal("dark", held.GetProperty("colorScheme").GetString());
            Assert.Equal("rgb(26, 43, 60)", held.GetProperty("bodyBg").GetString());
            Assert.Equal(1, held.GetProperty("sheets").GetInt32());
            Assert.False(held.GetProperty("shell").GetBoolean(), "the shell waits for the host's answer");
            hold.Release();
            await Expect(page.Locator("app-root[data-live-state='connected']")).ToBeAttachedAsync(new() { Timeout = 15_000 });
            var after = await ProbeAsync(page);
            Log($"{_pw.BrowserName} after the host answered: {after}");
            Assert.Equal(1, after.GetProperty("sheets").GetInt32());
            Assert.Equal("rgb(26, 43, 60)", after.GetProperty("bodyBg").GetString());

            // 3. Another client picks Light: the reload paints the stale dark cache, then the host's Light.
            (await http.PutAsJsonAsync("/api/settings/themes/selection", new { selectedThemeId = lightId, followSystemPreference = false })).EnsureSuccessStatusCode();
            hold.Arm();
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await hold.WaitHeldAsync();
            var stale = await ProbeAsync(page);
            Log($"{_pw.BrowserName} changed elsewhere, held: {stale}");
            Assert.Equal("dark", stale.GetProperty("theme").GetString());
            hold.Release();
            await Expect(page.Locator("html[data-theme='light']")).ToBeAttachedAsync(new() { Timeout = 15_000 });
            var corrected = await ProbeAsync(page);
            Log($"{_pw.BrowserName} corrected: {corrected}");
            Assert.Equal(1, corrected.GetProperty("sheets").GetInt32());
            Assert.Equal("rgb(249, 249, 255)", corrected.GetProperty("bodyBg").GetString());
            Assert.Contains("\"isDark\":false", await page.EvaluateAsync<string>("() => localStorage.getItem('r2m-theme-cache')"));
            await page.ScreenshotAsync(new() { Path = Path.Combine(Path.GetTempPath(), $"516-{_pw.BrowserName}-corrected.png") });
        }
        finally
        {
            (await http.PutAsJsonAsync("/api/settings/themes/selection", new
            {
                selectedThemeId = original.GetProperty("selectedThemeId").ValueKind == JsonValueKind.Null ? (int?)null : original.GetProperty("selectedThemeId").GetInt32(),
                followSystemPreference = original.GetProperty("followSystemPreference").GetBoolean(),
            })).EnsureSuccessStatusCode();
            (await http.DeleteAsync($"/api/settings/themes/{themeId}")).EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task A_dark_OS_with_no_cache_paints_dark_before_the_host_answers()
    {
        await GotoAppAsync("projects");
        await using var dark = await NewContextAsync(ColorScheme.Dark);
        var page = await dark.NewPageAsync();
        // The host's COOP same-origin swaps Firefox's browsing context group on the first load from
        // about:blank, which drops Playwright's colour-scheme emulation there. Load once, re-emulate,
        // empty the cache, and prove on a same-origin reload.
        await page.GotoAsync(AppPath("projects"));
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await page.EvaluateAsync("() => localStorage.clear()");
        var hold = new Hold();
        await page.RouteAsync(ThemesApi, hold.HandleAsync);
        hold.Arm();
        var response = await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        Assert.Contains("<meta name=\"color-scheme\" content=\"light dark\" />", await response!.TextAsync());
        await hold.WaitHeldAsync();
        var held = await ProbeAsync(page);
        Log($"{_pw.BrowserName} dark OS, no cache, held: {held}");
        Assert.Equal("", held.GetProperty("theme").GetString());
        Assert.Equal("dark", await page.EvaluateAsync<string>("() => matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light'"));
        Assert.Equal("rgb(17, 19, 24)", held.GetProperty("bodyBg").GetString());
        Assert.True(held.GetProperty("bodyLuminance").GetDouble() < 0.2, $"body background {held.GetProperty("bodyBg")} should be dark");
        hold.Release();
        await Expect(page.Locator("app-root[data-live-state='connected']")).ToBeAttachedAsync(new() { Timeout = 15_000 });
    }

    [Fact]
    public async Task With_storage_blocked_the_app_still_loads()
    {
        await GotoAppAsync("projects");
        await using var blocked = await NewContextAsync(ColorScheme.Light);
        await blocked.AddInitScriptAsync("""
            Object.defineProperty(window, 'localStorage', { configurable: true, get() { throw new DOMException('blocked', 'SecurityError'); } });
            """);
        var page = await blocked.NewPageAsync();
        await page.GotoAsync(AppPath("projects"));
        await Expect(page.Locator("app-root[data-live-state='connected']")).ToBeAttachedAsync(new() { Timeout = 15_000 });
        await Expect(page.Locator("html[data-theme]")).ToBeAttachedAsync();
        Log($"{_pw.BrowserName} storage blocked: {await ProbeAsync(page)}");
    }

    private async Task<OwnedContext> NewContextAsync(ColorScheme scheme)
    {
        var context = await _pw.Browser.NewContextAsync(new() { ColorScheme = scheme, BaseURL = App.BaseUrl, ViewportSize = new() { Width = 1280, Height = 800 } });
        var violations = new List<string>();
        await context.ExposeFunctionAsync("__r2mCspViolation", (string v) => { lock (violations) violations.Add(v); });
        await context.AddInitScriptAsync("""
            document.addEventListener('securitypolicyviolation', (e) =>
              window.__r2mCspViolation(`${e.effectiveDirective} blocked ${e.blockedURI || '(inline)'} ${e.sample}`));
            """);
        return new OwnedContext(context, violations);
    }

    private static Task<JsonElement> ProbeAsync(IPage page) => page.EvaluateAsync<JsonElement>("""
        () => {
          const bg = getComputedStyle(document.body).backgroundColor;
          const [r, g, b] = (bg.match(/\d+(\.\d+)?/g) ?? ['255', '255', '255']).map(Number);
          return {
            theme: document.documentElement.dataset.theme ?? '',
            colorScheme: getComputedStyle(document.documentElement).colorScheme,
            bodyBg: bg,
            bodyLuminance: (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255,
            sheets: document.querySelectorAll('#r2m-theme').length,
            shell: !!document.querySelector('app-root *'),
          };
        }
        """);

    private static void Log(string line) => TestContext.Current.TestOutputHelper?.WriteLine(line);

    /// <summary>Holds the theme requests between <see cref="Arm"/> and <see cref="Release"/>.</summary>
    private sealed class Hold
    {
        private TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Arm()
        {
            _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public async Task HandleAsync(IRoute route)
        {
            _held.TrySetResult();
            await _release.Task;
            await route.ContinueAsync();
        }

        public Task WaitHeldAsync() => _held.Task.WaitAsync(TimeSpan.FromSeconds(15));

        public void Release() => _release.TrySetResult();
    }

    private sealed class OwnedContext(IBrowserContext context, List<string> violations) : IAsyncDisposable
    {
        public Task<IPage> NewPageAsync() => context.NewPageAsync();
        public Task AddInitScriptAsync(string script) => context.AddInitScriptAsync(script);

        public async ValueTask DisposeAsync()
        {
            await context.CloseAsync();
            lock (violations)
                Assert.True(violations.Count == 0, "CSP violations:\n" + string.Join('\n', violations));
        }
    }
}
