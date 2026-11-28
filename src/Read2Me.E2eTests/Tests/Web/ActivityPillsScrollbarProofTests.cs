using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Read2Me.E2eTests.Infrastructure;
using Read2Me.Services.Events;
using Read2Me.Services.Health;

namespace Read2Me.E2eTests.Tests.Web;

/// <summary>
/// Throwaway proof for #515: when the activity bar's pills overflow, the row shows its scrollbar
/// (computed <c>scrollbar-width: auto</c>), the scrollbar sits below the pills rather than over
/// them, and dragging it reaches the last pill. With one pill there is no overflow and no scrollbar,
/// and the bar keeps its 40 px (41 with its top border). Runs with the headless engine's overlay
/// scrollbars and again in a browser launched with classic (Windows-style) scrollbars forced on.
/// </summary>
public class ActivityPillsScrollbarProofTests(E2eAppFixture app, PlaywrightFixture pw) : E2eTestBase(app, pw)
{
    private readonly PlaywrightFixture _pw = pw;
    private static readonly string ShotDir = Environment.GetEnvironmentVariable("R2M_PROOF_SHOTS") ?? Path.GetTempPath();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Overflowing_pills_show_a_scrollbar_that_reaches_the_last_pill(bool classic)
    {
        if (_pw.IsFirefox && !classic)
            Assert.Skip("Playwright's headless Firefox forces scrollbar-width: none on every element (a fresh div reads none), so only the headed classic run can prove the change there.");
        var watchdog = App.Services.GetRequiredService<EventBroadcaster<WatchdogEvent>>();
        await GotoAppAsync("projects"); // stages the bundle

        IPlaywright? own = null;
        IBrowser? browser = null;
        var page = Page;
        if (classic)
        {
            own = await Playwright.CreateAsync();
            browser = _pw.IsFirefox
                // Playwright's headless Firefox forces scrollbar-width: none on every element, so run headed.
                ? await own.Firefox.LaunchAsync(new()
                {
                    Headless = false,
                    FirefoxUserPrefs = new Dictionary<string, object> { ["ui.useOverlayScrollbars"] = 0, ["widget.gtk.overlay-scrollbars.enabled"] = false },
                })
                // Playwright's headless Chromium passes --hide-scrollbars; drop it to get classic ones.
                : await own.Chromium.LaunchAsync(new() { IgnoreDefaultArgs = ["--hide-scrollbars"] });
            page = await browser.NewPageAsync(new() { BaseURL = App.BaseUrl });
        }
        var tag = $"{_pw.BrowserName}-{(classic ? "classic" : "overlay")}";
        try
        {
            await page.SetViewportSizeAsync(960, 600);
            await page.GotoAsync(AppPath("projects"));
            await Expect(page.Locator("app-root[data-live-state='connected']")).ToBeAttachedAsync(new() { Timeout = 15_000 });
            var row = page.Locator("r2m-activity-bar .activity-bar__pills");
            var pills = row.Locator(".r2m-job-pill");

            // 1. One pill: no overflow, no scrollbar, the bar as before.
            watchdog.Publish(new RecoveryStarted("svc-01", "proof"));
            await Expect(pills).ToHaveCountAsync(1);
            var one = await MeasureAsync(page);
            Log($"{tag} one pill: {one}");
            Log($"{tag} probe: " + await page.EvaluateAsync<string>("() => { const d = document.createElement('div'); document.body.append(d); const v = getComputedStyle(d).scrollbarWidth + ' html=' + getComputedStyle(document.documentElement).scrollbarWidth; d.remove(); return v; }"));
            Assert.Equal(one.GetProperty("clientWidth").GetDouble(), one.GetProperty("scrollWidth").GetDouble());
            Assert.Equal(0, one.GetProperty("scrollbarHeight").GetDouble());
            Assert.Equal(41, one.GetProperty("barHeight").GetDouble()); // 40 px min-block-size + 1 px top border
            await page.ScreenshotAsync(new() { Path = Path.Combine(ShotDir, $"515-{tag}-one.png") });

            // 2. Many pills: the row overflows and shows its scrollbar below the pills.
            for (var i = 2; i <= 12; i++) watchdog.Publish(new RecoveryStarted($"svc-{i:00}", "proof"));
            await Expect(pills).ToHaveCountAsync(12);
            var many = await MeasureAsync(page);
            Log($"{tag} twelve pills: {many}");
            Assert.True(many.GetProperty("scrollWidth").GetDouble() > many.GetProperty("clientWidth").GetDouble());
            Assert.Equal("auto", many.GetProperty("scrollbarWidth").GetString());
            var scrollbar = many.GetProperty("scrollbarHeight").GetDouble();
            if (classic) Assert.True(scrollbar > 0, "classic scrollbars should take space");
            // Every pill's box ends above the scrollbar, inside the row's client area.
            Assert.True(many.GetProperty("pillsBottom").GetDouble() <= many.GetProperty("clientBottom").GetDouble() + 0.5,
                $"pills end at {many.GetProperty("pillsBottom")}, client area at {many.GetProperty("clientBottom")}");
            await page.ScreenshotAsync(new() { Path = Path.Combine(ShotDir, $"515-{tag}-overflow.png") });

            // 3. Classic: drag the scrollbar's thumb to the end. Overlay: the engine draws the bar
            // only while scrolling, so scroll the row with the wheel instead.
            const string atEnd = "() => { const r = document.querySelector('r2m-activity-bar .activity-bar__pills'); return r.scrollLeft + r.clientWidth >= r.scrollWidth - 1; }";
            var box = (await row.BoundingBoxAsync())!;
            var how = "wheel";
            if (scrollbar > 0)
            {
                var y = box.Y + box.Height - (float)scrollbar / 2;
                await page.Mouse.MoveAsync(box.X + 5, y);
                await page.Mouse.MoveAsync(box.X + 40, y, new() { Steps = 5 });
                await page.Mouse.DownAsync();
                await page.Mouse.MoveAsync(box.X + box.Width + 200, y, new() { Steps = 20 });
                await page.Mouse.UpAsync();
                how = "drag";
                // A headed window can drop the drag; clicking the track's far end pages the row on.
                for (var i = 0; i < 10 && !await page.EvaluateAsync<bool>(atEnd); i++)
                {
                    await page.Mouse.ClickAsync(box.X + box.Width - 25, y);
                    how = $"drag + {i + 1} track click(s)";
                }
            }
            else
            {
                await row.HoverAsync();
                await page.Mouse.WheelAsync(5000, 0);
            }
            await page.WaitForFunctionAsync(atEnd);
            var end = await MeasureAsync(page);
            Log($"{tag} after {how}: {end}");
            Assert.True(end.GetProperty("lastLeft").GetDouble() >= end.GetProperty("rowLeft").GetDouble() - 0.5);
            Assert.True(end.GetProperty("lastRight").GetDouble() <= end.GetProperty("rowLeft").GetDouble() + end.GetProperty("clientWidth").GetDouble() + 0.5,
                $"last pill ends at {end.GetProperty("lastRight")}");
            await page.ScreenshotAsync(new() { Path = Path.Combine(ShotDir, $"515-{tag}-scrolled.png") });
        }
        finally
        {
            for (var i = 1; i <= 12; i++) watchdog.Publish(new ServiceHealthy($"svc-{i:00}"));
            if (browser is not null) await browser.CloseAsync();
            own?.Dispose();
        }
    }

    private static Task<JsonElement> MeasureAsync(IPage page) => page.EvaluateAsync<JsonElement>("""
        () => {
          const row = document.querySelector('r2m-activity-bar .activity-bar__pills');
          const bar = document.querySelector('.shell__activity');
          const r = row.getBoundingClientRect();
          const cs = getComputedStyle(row);
          const pills = [...row.querySelectorAll('.r2m-job-pill')].map((p) => p.getBoundingClientRect());
          const last = pills.at(-1);
          const borderTop = parseFloat(cs.borderTopWidth);
          return {
            scrollbarWidth: cs.scrollbarWidth, overflowX: cs.overflowX,
            scrollWidth: row.scrollWidth, clientWidth: row.clientWidth, scrollLeft: row.scrollLeft,
            rowHeight: r.height, clientHeight: row.clientHeight,
            scrollbarHeight: row.offsetHeight - row.clientHeight - borderTop - parseFloat(cs.borderBottomWidth),
            barHeight: bar.getBoundingClientRect().height,
            rowLeft: r.left + parseFloat(cs.borderLeftWidth),
            clientBottom: r.top + borderTop + row.clientHeight,
            pillsBottom: Math.max(...pills.map((p) => p.bottom)),
            pillHeight: last.height, lastLeft: last.left, lastRight: last.right,
          };
        }
        """);

    private static void Log(string line) => TestContext.Current.TestOutputHelper?.WriteLine(line);
}
