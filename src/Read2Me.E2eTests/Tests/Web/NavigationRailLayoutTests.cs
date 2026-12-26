using Microsoft.Playwright;
using Read2Me.E2eTests.Infrastructure;

namespace Read2Me.E2eTests.Tests.Web;

/// <summary>
/// The navigation rail holds every link it shows (issue #659): all of them at 1280×720, and in a
/// window too short for them the rail scrolls to the last one. Layout only: what the links are, and
/// the narrow drawer's opening, closing and focus, are spec-tested.
/// </summary>
public class NavigationRailLayoutTests(E2eAppFixture app, PlaywrightFixture pw) : E2eTestBase(app, pw)
{
    private ILocator Rail => Page.Locator(".shell__rail");
    private ILocator Links => Rail.GetByRole(AriaRole.Link);

    /// <summary>The links whose box is not wholly inside the rail's box, with both boxes' edges.</summary>
    private Task<string[]> ClippedLinksAsync() => Page.EvaluateAsync<string[]>("""
        () => {
          const rail = document.querySelector('.shell__rail').getBoundingClientRect();
          return [...document.querySelectorAll('.shell__rail a')]
            .map((a) => [a.getAttribute('href'), a.getBoundingClientRect()])
            .filter(([, r]) => r.top < rail.top || r.bottom > rail.bottom || r.left < rail.left || r.right > rail.right)
            .map(([href, r]) => `${href} ${r.top}-${r.bottom} in ${rail.top}-${rail.bottom}`);
        }
        """);

    private async Task AssertNoSidewaysScrollAsync()
    {
        var overflowing = await Page.EvaluateAsync<string[]>("""
            () => ['.shell__rail', '.shell__nav']
              .map((s) => [s, document.querySelector(s)])
              .filter(([, el]) => el.scrollWidth > el.clientWidth)
              .map(([s, el]) => `${s} ${el.scrollWidth} > ${el.clientWidth}`)
            """);
        Assert.True(overflowing.Length == 0, string.Join(", ", overflowing));
    }

    // Needs a real browser: link boxes, overflow and wheel scrolling are real layout.
    [Theory]
    [InlineData("expanded", 1280)]
    [InlineData("collapsed", 1280)]
    [InlineData("drawer", 800)]
    public async Task Every_link_fits_at_720_px_and_a_short_window_scrolls_to_Settings(string state, int width)
    {
        var folder = $"rail-{state}";
        await App.SeedProjectAsync(folder, "Rail Book", "A. Author");
        await Page.AddInitScriptAsync($"localStorage.setItem('r2m.rail.expanded', '{(state == "expanded" ? 1 : 0)}');");
        await Page.SetViewportSizeAsync(width, 720);
        await GotoAppAsync($"projects/{folder}");
        if (state == "drawer") await Page.GetByRole(AriaRole.Button, new() { Name = "Toggle navigation" }).ClickAsync();
        var settings = Rail.Locator("a[href='settings']");
        await Expect(settings).ToBeVisibleAsync();
        await Expect(Rail.Locator($"a[href='projects/{folder}/book']")).ToBeVisibleAsync();

        Assert.Empty(await ClippedLinksAsync());
        await AssertNoSidewaysScrollAsync();

        // The wheel, not a scroll into view: script can scroll clipped overflow that a user cannot.
        await Page.SetViewportSizeAsync(width, 300);
        await Expect(settings).Not.ToBeInViewportAsync(new() { Ratio = 1 });
        await Links.First.HoverAsync();
        // Firefox scrolls at most one page per wheel event, so turn it more than once.
        for (var turn = 0; turn < 6; turn++) await Page.Mouse.WheelAsync(0, 400);
        await Expect(settings).ToBeInViewportAsync(new() { Ratio = 1 });
        Assert.DoesNotContain(await ClippedLinksAsync(), link => link.StartsWith("settings ", StringComparison.Ordinal));
        Assert.All(await Links.EvaluateAllAsync<double[]>("els => els.map((el) => el.getBoundingClientRect().height)"),
            height => Assert.True(height >= 40, $"a link is {height} px tall"));
        await AssertNoSidewaysScrollAsync();
    }
}
