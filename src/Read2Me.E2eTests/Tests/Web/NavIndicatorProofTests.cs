using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Playwright;
using Read2Me.E2eTests.Infrastructure;

namespace Read2Me.E2eTests.Tests.Web;

/// <summary>
/// Throwaway proof for #514: the active nav item draws a 3px leading bar, at least 3:1 against the
/// rail, and no other item does. Navigating moves it. Holds in the wide rail and the narrow drawer,
/// in the light and dark built-in themes.
/// </summary>
public class NavIndicatorProofTests(E2eAppFixture app, PlaywrightFixture pw) : E2eTestBase(app, pw)
{
    private static readonly HttpClient Http = new();
    private readonly string _browserName = pw.BrowserName;

    [Theory]
    [InlineData("light", false)]
    [InlineData("dark", false)]
    [InlineData("light", true)]
    [InlineData("dark", true)]
    public async Task The_active_nav_item_shows_a_leading_bar(string scheme, bool narrow)
    {
        var themes = await Http.GetFromJsonAsync<JsonElement>($"{App.BaseUrl}/api/settings/themes");
        var theme = themes.EnumerateArray().First(t => t.GetProperty("isBuiltIn").GetBoolean()
            && t.GetProperty("name").GetString() == (scheme == "dark" ? "Dark" : "Light"));
        (await Http.PutAsJsonAsync($"{App.BaseUrl}/api/settings/themes/selection",
            new { followSystemPreference = false, selectedThemeId = theme.GetProperty("id").GetInt32() })).EnsureSuccessStatusCode();
        if (narrow) await Page.SetViewportSizeAsync(600, 800);
        else await Page.SetViewportSizeAsync(1280, 800);

        await GotoAppAsync("projects");
        await Expect(Page.Locator($"html[data-theme='{scheme}']")).ToBeAttachedAsync();
        await OpenRailAsync(narrow);
        await AssertBarOnlyOnAsync(scheme, narrow, "Projects");

        await Page.Locator(".shell__rail a.shell__nav-item", new() { HasText = "Settings" }).ClickAsync();
        await Expect(Page.Locator(".shell__nav-item--active", new() { HasText = "Settings" })).ToBeAttachedAsync();
        await OpenRailAsync(narrow);
        await AssertBarOnlyOnAsync(scheme, narrow, "Settings");
    }

    private async Task OpenRailAsync(bool narrow)
    {
        if (!narrow) return;
        var rail = Page.Locator(".shell__rail");
        if (!await rail.IsVisibleAsync())
            await Page.GetByRole(AriaRole.Button, new() { Name = "Toggle navigation" }).ClickAsync();
        await Expect(rail).ToBeVisibleAsync();
    }

    private async Task AssertBarOnlyOnAsync(string scheme, bool narrow, string page)
    {
        var r = await Page.EvaluateAsync<JsonElement>("""
            () => {
              const ctx = document.createElement('canvas').getContext('2d', { willReadFrequently: true });
              const rgb = (c) => { ctx.clearRect(0, 0, 1, 1); ctx.fillStyle = '#000'; ctx.fillStyle = c; ctx.fillRect(0, 0, 1, 1); return [...ctx.getImageData(0, 0, 1, 1).data].slice(0, 3); };
              const lum = ([r, g, b]) => { const f = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; }; return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b); };
              const ratio = (a, b) => { const x = lum(a), y = lum(b); return (Math.max(x, y) + 0.05) / (Math.min(x, y) + 0.05); };
              const rail = getComputedStyle(document.querySelector('.shell__rail')).backgroundColor;
              const items = [...document.querySelectorAll('.shell__rail .shell__nav-item')].map((a) => {
                const s = getComputedStyle(a, '::before');
                return { label: a.querySelector('.shell__nav-label').textContent.trim(), active: a.classList.contains('shell__nav-item--active'),
                  current: a.getAttribute('aria-current'), content: s.content, width: s.width, height: s.height, left: s.left,
                  bar: s.backgroundColor, contrast: s.content === 'none' ? null : ratio(rgb(s.backgroundColor), rgb(rail)) };
              });
              return { rail, items };
            }
            """);
        Log($"{_browserName} {scheme} {(narrow ? "narrow" : "wide")} on {page}: {r}");
        var items = r.GetProperty("items").EnumerateArray().ToList();
        var withBar = items.Where(i => i.GetProperty("content").GetString() != "none").ToList();
        Assert.NotEmpty(withBar);
        // The bar is on the active items only (Settings also lights its own context group's page).
        Assert.All(items, i => Assert.Equal(i.GetProperty("active").GetBoolean(),
            i.GetProperty("content").GetString() != "none"));
        Assert.Contains(withBar, i => i.GetProperty("label").GetString() == page);
        Assert.All(withBar, i =>
        {
            Assert.Equal("3px", i.GetProperty("width").GetString());
            Assert.Equal("0px", i.GetProperty("left").GetString());
            Assert.True(double.Parse(i.GetProperty("height").GetString()!.Replace("px", ""), System.Globalization.CultureInfo.InvariantCulture) > 10);
            Assert.True(i.GetProperty("contrast").GetDouble() >= 3,
                $"{i.GetProperty("label")} bar {i.GetProperty("contrast")}:1");
        });
    }

    private static void Log(string line) => TestContext.Current.TestOutputHelper?.WriteLine(line);
}
