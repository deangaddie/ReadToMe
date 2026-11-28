using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Playwright;
using Read2Me.E2eTests.Infrastructure;

namespace Read2Me.E2eTests.Tests.Web;

/// <summary>
/// Throwaway proof for #513: the checked segment of the Projects page's Books/Series control draws
/// a leading check icon and the other segment doesn't, in light and dark. Selecting the other
/// segment by click or by keyboard moves the icon, and each radio keeps its accessible name.
/// </summary>
public class SegmentedCheckProofTests(E2eAppFixture app, PlaywrightFixture pw) : E2eTestBase(app, pw)
{
    private static readonly HttpClient Http = new();
    private readonly string _browserName = pw.BrowserName;

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public async Task The_checked_segment_shows_a_check_icon(string scheme)
    {
        await App.SeedProjectAsync($"emma-{scheme}", "Emma", "Jane Austen");
        // Pick the built-in theme for the scheme, as the Themes page does (Firefox ignores an
        // emulated OS scheme here, so following the system can't drive it).
        var themes = await Http.GetFromJsonAsync<JsonElement>($"{App.BaseUrl}/api/settings/themes");
        var theme = themes.EnumerateArray().First(t => t.GetProperty("isBuiltIn").GetBoolean()
            && t.GetProperty("isDark").GetBoolean() == (scheme == "dark"));
        (await Http.PutAsJsonAsync($"{App.BaseUrl}/api/settings/themes/selection",
            new { followSystemPreference = false, selectedThemeId = theme.GetProperty("id").GetInt32() })).EnsureSuccessStatusCode();
        await GotoAppAsync("projects");
        var group = Page.GetByRole(AriaRole.Radiogroup, new() { Name = "Show" });
        var books = group.GetByRole(AriaRole.Radio, new() { Name = "Books", Exact = true });
        var series = group.GetByRole(AriaRole.Radio, new() { Name = "Series", Exact = true });
        await Expect(books).ToBeCheckedAsync();
        // The app marks the scheme it applied on <html>.
        await Expect(Page.Locator($"html[data-theme='{scheme}']")).ToBeAttachedAsync();
        // The fonts must be in before widths are compared.
        await Page.EvaluateAsync("() => document.fonts.ready");

        var before = await MeasureAsync();
        Log($"{_browserName} {scheme} before: {before}");
        AssertIconOn(before, "Books", "Series");
        await ShotAsync(group, scheme, "books");

        // Click moves it.
        await group.Locator("label", new() { HasText = "Series" }).ClickAsync();
        await Expect(series).ToBeCheckedAsync();
        var afterClick = await MeasureAsync();
        Log($"{_browserName} {scheme} after click: {afterClick}");
        AssertIconOn(afterClick, "Series", "Books");
        await ShotAsync(group, scheme, "series");

        // The icon draws as a glyph, not the ligature's word: the label grows by about the icon.
        var grew = W(afterClick, "Series") - W(before, "Series");
        Log($"Series label grew by {grew}px");
        Assert.InRange(grew, 14, 24);

        // Keyboard moves it back, and the names are still just the text.
        await series.FocusAsync();
        await Page.Keyboard.PressAsync("ArrowLeft");
        await Expect(books).ToBeCheckedAsync();
        AssertIconOn(await MeasureAsync(), "Books", "Series");
        await Expect(books).ToHaveAccessibleNameAsync("Books");
        await Expect(series).ToHaveAccessibleNameAsync("Series");
    }

    private static void AssertIconOn(JsonElement r, string on, string off)
    {
        var onSeg = r.GetProperty(on);
        Assert.Contains("check", onSeg.GetProperty("content").GetString());
        Assert.Contains("Material Symbols Rounded", onSeg.GetProperty("font").GetString());
        Assert.Equal("none", r.GetProperty(off).GetProperty("content").GetString());
    }

    private static double W(JsonElement r, string seg) => r.GetProperty(seg).GetProperty("width").GetDouble();

    private Task<JsonElement> MeasureAsync() => Page.EvaluateAsync<JsonElement>("""
        () => Object.fromEntries([...document.querySelectorAll('.projects__view label')].map((l) => {
          const s = getComputedStyle(l, '::before');
          return [l.textContent.trim(), { content: s.content, font: s.fontFamily, width: l.getBoundingClientRect().width }];
        }))
        """);

    private async Task ShotAsync(ILocator group, string scheme, string selected)
    {
        if (Environment.GetEnvironmentVariable("R2M_PROOF_SHOTS") is { Length: > 0 } dir)
            await group.ScreenshotAsync(new() { Path = Path.Combine(dir, $"r2m-513-{_browserName}-{scheme}-{selected}.png") });
    }

    private static void Log(string line) => TestContext.Current.TestOutputHelper?.WriteLine(line);
}
