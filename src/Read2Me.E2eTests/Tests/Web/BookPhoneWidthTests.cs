using Microsoft.Playwright;
using Read2Me.E2eTests.Infrastructure;

namespace Read2Me.E2eTests.Tests.Web;

/// <summary>
/// The Book page under 700 px of page width (issue #652): the structure tree is an overlay drawer,
/// the reader has the full width, and the toolbar and selection bar fit a 390 px window. The
/// desktop's saved tree width and Show/Hide setting stay as they were.
/// </summary>
public class BookPhoneWidthTests(E2eAppFixture app, PlaywrightFixture pw) : E2eTestBase(app, pw)
{
    private const string InTree = "() => !!document.activeElement?.closest('.book__tree [role=treeitem]')";
    private const string InReader = "() => !!document.activeElement?.closest('.book__reader')";
    private const string OnToggle = "() => document.activeElement?.getAttribute('aria-label') === 'Show structure'";

    protected override bool HasTouch => true;

    private ILocator Drawer => Page.Locator(".book__tree");
    private ILocator Reader => Page.Locator(".book__reader");
    private ILocator ShowStructure => Page.GetByRole(AriaRole.Button, new() { Name = "Show structure" });
    private ILocator HideStructure => Page.GetByRole(AriaRole.Button, new() { Name = "Hide structure" });

    private ILocator Node(Guid id) => Page.Locator($".tree__node[data-node-id='{id}']");

    private async Task OpenBookAsync(string folder, string query = "")
    {
        await Page.SetViewportSizeAsync(390, 844);
        await GotoAppAsync($"projects/{folder}/book{query}");
        await Expect(Page.Locator(".r2m-paragraph").First).ToBeVisibleAsync();
    }

    /// <summary>Nothing scrolls sideways: not the document, the page area or the reader's list.</summary>
    private async Task AssertNoSidewaysScrollAsync(string when)
    {
        var overflowing = await Page.EvaluateAsync<string[]>("""
            () => ['html', '.shell__main', 'r2m-book-page', 'r2m-measured-list']
              .map((s) => [s, document.querySelector(s)])
              .filter(([, el]) => el.scrollWidth > el.clientWidth)
              .map(([s, el]) => `${s} ${el.scrollWidth} > ${el.clientWidth}`)
            """);
        Assert.True(overflowing.Length == 0, $"{when}: {string.Join(", ", overflowing)}");
    }

    /// <summary>Every visible toolbar control lies inside the page area.</summary>
    private async Task AssertToolbarFitsAsync(string when)
    {
        var outside = await Page.EvaluateAsync<string[]>("""
            () => {
              const page = document.querySelector('r2m-book-page').getBoundingClientRect();
              return [...document.querySelectorAll('.book__toolbar button, .book__toolbar label')]
                .filter((el) => el.checkVisibility() && !el.closest('[popover]'))
                .filter((el) => {
                  const r = el.getBoundingClientRect();
                  return r.left < page.left - 1 || r.right > page.right + 1;
                })
                .map((el) => el.getAttribute('aria-label') ?? el.textContent.trim());
            }
            """);
        Assert.True(outside.Length == 0, $"{when}, outside the page: {string.Join(", ", outside)}");
    }

    // Needs a real browser: widths and overflow are real layout.
    [Theory]
    [InlineData("read")]
    [InlineData("speakers")]
    [InlineData("audio")]
    public async Task The_reader_has_the_full_width_and_the_toolbar_fits(string mode)
    {
        var folder = $"phone-fit-{mode}";
        await App.SeedProjectAsync(folder, "Phone Book", "A. Author");
        await OpenBookAsync(folder, $"?mode={mode}");

        await Expect(Drawer).ToHaveCountAsync(0);
        await Expect(Page.Locator("r2m-splitter")).ToHaveCountAsync(0);
        await Expect(ShowStructure).ToHaveAttributeAsync("aria-expanded", "false");
        var page = (await Page.Locator("r2m-book-page").BoundingBoxAsync())!;
        var reader = (await Reader.BoundingBoxAsync())!;
        Assert.InRange(reader.Width, page.Width - 1, page.Width + 1);
        await AssertToolbarFitsAsync("no selection");
        var actions = (await Page.GetByTestId("book-actions").BoundingBoxAsync())!;
        Assert.InRange(actions.Y - (await ShowStructure.BoundingBoxAsync())!.Y, -1, 1);
        await AssertNoSidewaysScrollAsync("no selection");

        // Read mode selects paragraphs from the tree as the other modes do; the bar is the same.
        await ShowStructure.TapAsync();
        await Page.Locator(".tree__select").First.CheckAsync();
        await HideStructure.TapAsync();
        await Expect(Drawer).ToHaveCountAsync(0);
        var bar = Page.GetByTestId("selection-bar");
        await Expect(bar).ToBeVisibleAsync();
        var toggle = (await ShowStructure.BoundingBoxAsync())!;
        Assert.True((await bar.BoundingBoxAsync())!.Y >= toggle.Y + toggle.Height - 1, "the selection bar shares the toolbar's row");
        await AssertToolbarFitsAsync("with a selection");
        await AssertNoSidewaysScrollAsync("with a selection");

        await Page.GetByTestId("book-actions").TapAsync();
        var menu = Page.GetByRole(AriaRole.Menu, new() { Name = "Book actions" });
        await Expect(menu).ToBeVisibleAsync();
        await Expect(menu.GetByRole(AriaRole.Menuitem, new() { Name = "Add titles" })).ToBeInViewportAsync(new() { Ratio = 1 });
        await Page.Keyboard.PressAsync("Escape");

        var pronunciations = Page.GetByRole(AriaRole.Button, new() { Name = "Pronunciations", Exact = true });
        await Expect(pronunciations).ToHaveAttributeAsync("data-tooltip", "Pronunciations");
        await pronunciations.TapAsync();
        var panel = Page.Locator("r2m-pronunciation-panel");
        await Expect(panel).ToBeVisibleAsync();
        await AssertNoSidewaysScrollAsync("with the panel open");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Close Pronunciations" }).TapAsync();
        await Expect(panel).ToBeHiddenAsync();
    }

    // Needs a real browser: taps are hit-tested through the scrim, the inert page and the top layer.
    [Fact]
    public async Task By_touch_the_drawer_opens_works_and_closes_on_a_chapter_or_the_scrim()
    {
        var book = await App.SeedNestedBookAsync("phone-touch", "Phone Touch", "A. Author");
        await OpenBookAsync("phone-touch", "?mode=audio");
        var before = (await Reader.BoundingBoxAsync())!;

        await ShowStructure.TapAsync();
        await Expect(Drawer).ToBeVisibleAsync();
        await Expect(HideStructure).ToHaveAttributeAsync("aria-expanded", "true");
        // An overlay: the reader keeps its place under it, and is out of reach.
        var under = (await Reader.BoundingBoxAsync())!;
        Assert.InRange(under.Width, before.Width - 1, before.Width + 1);
        await Expect(Reader).ToHaveAttributeAsync("inert", "");

        // Expanding, ticking and a node menu are work inside the drawer: it stays open.
        await Node(book.VolumeId("vol1")).Locator(".tree__toggle").TapAsync();
        await Node(book.PartId("vol1-part2")).Locator(".tree__toggle").TapAsync();
        var chapter = Node(book.ChapterId("vol1-part2-ch1"));
        await Expect(chapter).ToBeVisibleAsync();
        await Page.Locator(".tree__select").First.TapAsync();
        await Expect(Page.GetByTestId("selection-count")).ToBeVisibleAsync();
        await Page.Locator(".book__tree .r2m-node-menu__trigger").First.TapAsync();
        var menu = Page.Locator("r2m-node-menu [role=menu]").First;
        await Expect(menu).ToBeVisibleAsync();
        await menu.Locator("[data-entry=select-needs-audio]").TapAsync();
        await Expect(menu).ToBeHiddenAsync();
        await Expect(Drawer).ToBeVisibleAsync();

        var id = book.ChapterId("vol1-part2-ch1").ToString();
        await chapter.Locator(".tree__title").TapAsync();
        await Expect(Drawer).ToHaveCountAsync(0);
        await Expect(Page.Locator("r2m-book-page")).ToHaveAttributeAsync("data-current-chapter", id);
        await Expect(Page.Locator($".book__heading[data-chapter-id='{id}']")).ToBeInViewportAsync();
        await Page.WaitForFunctionAsync(InReader);

        await ShowStructure.TapAsync();
        await Expect(Drawer).ToBeVisibleAsync();
        var body = (await Page.Locator(".book__body").BoundingBoxAsync())!;
        await Page.Touchscreen.TapAsync(body.X + body.Width - 8, body.Y + body.Height / 2);
        await Expect(Drawer).ToHaveCountAsync(0);
        await Page.WaitForFunctionAsync(OnToggle);
        await Expect(Reader).Not.ToHaveAttributeAsync("inert", "");
    }

    // Needs a real browser: focus, Tab past inert content, and Escape through a real popover and dialog.
    [Fact]
    public async Task By_keyboard_the_drawer_takes_focus_and_escape_gives_it_back()
    {
        var book = await App.SeedLongBookAsync("phone-keys", "Phone Keys", "A. Author", chapters: 3, paragraphs: 12);
        await OpenBookAsync("phone-keys");

        await ShowStructure.FocusAsync();
        await Page.Keyboard.PressAsync("Enter");
        await Page.WaitForFunctionAsync(InTree);
        // Shift+Tab passes the inert toolbar controls and lands on the toggle.
        await Page.Keyboard.PressAsync("Shift+Tab");
        await Expect(HideStructure).ToBeFocusedAsync();
        await Page.Keyboard.PressAsync("Tab");
        await Page.WaitForFunctionAsync(InTree);

        // Escape closes a node menu, then a dialog, and only then the drawer.
        await Page.Keyboard.PressAsync("Shift+F10");
        var menu = Page.Locator("r2m-node-menu [role=menu]").First;
        await Expect(menu).ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Expect(menu).ToBeHiddenAsync();
        await Expect(Drawer).ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Shift+F10");
        await Expect(menu).ToBeVisibleAsync();
        await menu.Locator("[data-entry=delete]").PressAsync("Enter");
        var dialog = Page.GetByRole(AriaRole.Dialog);
        await Expect(dialog).ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Expect(dialog).ToBeHiddenAsync();
        await Expect(Drawer).ToBeVisibleAsync();
        await Page.WaitForFunctionAsync(InTree);
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Drawer).ToHaveCountAsync(0);
        await Page.WaitForFunctionAsync(OnToggle);

        // The toggle closes it too, and Enter on a chapter goes to the reader.
        await Page.Keyboard.PressAsync("Enter");
        await Page.WaitForFunctionAsync(InTree);
        await HideStructure.PressAsync("Enter");
        await Expect(Drawer).ToHaveCountAsync(0);
        await Page.WaitForFunctionAsync(OnToggle);
        await Page.Keyboard.PressAsync("Enter");
        await Page.WaitForFunctionAsync(InTree);
        await Page.Keyboard.PressAsync("ArrowDown");
        await Page.Keyboard.PressAsync("Enter");
        await Expect(Drawer).ToHaveCountAsync(0);
        await Expect(Page.Locator("r2m-book-page")).ToHaveAttributeAsync("data-current-chapter", book.ChapterId("Chapter 2").ToString());
        await Page.WaitForFunctionAsync(InReader);
    }

    // Needs a real browser: the breakpoint is a measured width under the app's real font sizes.
    [Fact]
    public async Task The_tree_is_a_column_at_700_px_of_page_width_and_a_drawer_just_below()
    {
        await App.SeedProjectAsync("phone-edge", "Phone Edge", "A. Author");
        await OpenBookAsync("phone-edge");
        const int window = 760;
        await Page.SetViewportSizeAsync(window, 844);
        var page = await Page.Locator("r2m-book-page").EvaluateAsync<double>("el => el.getBoundingClientRect().width");
        var at700 = window + (int)Math.Round(700 - page);

        await Page.SetViewportSizeAsync(at700, 844);
        await Expect(Page.Locator("r2m-splitter")).ToHaveCountAsync(1);
        await Page.SetViewportSizeAsync(at700 - 1, 844);
        await Expect(Page.Locator("r2m-splitter")).ToHaveCountAsync(0);
        await Expect(ShowStructure).ToBeVisibleAsync();
    }

    // Needs a real browser: the breakpoint is the measured page area, under real docked columns.
    [Theory]
    [InlineData("1")]
    [InlineData("0")]
    public async Task The_drawer_leaves_the_saved_tree_settings_alone_and_widening_restores_them(string open)
    {
        var folder = $"phone-saved-{open}";
        await App.SeedProjectAsync(folder, "Phone Saved", "A. Author");
        await Page.AddInitScriptAsync($"localStorage.setItem('r2m.tree.width', '340'); localStorage.setItem('r2m.tree.open', '{open}');");
        await OpenBookAsync(folder);

        await ShowStructure.TapAsync();
        await Expect(Drawer).ToBeVisibleAsync();
        await HideStructure.TapAsync();
        await Expect(Drawer).ToHaveCountAsync(0);
        await ShowStructure.TapAsync();
        await Expect(Drawer).ToBeVisibleAsync();
        Assert.Equal(["340", open], await Page.EvaluateAsync<string[]>(
            "() => [localStorage.getItem('r2m.tree.width'), localStorage.getItem('r2m.tree.open')]"));

        // Widened with the drawer open: the saved desktop layout, and nothing left inert.
        await Page.SetViewportSizeAsync(1440, 900);
        await Expect(Page.Locator(".book__scrim")).ToHaveCountAsync(0);
        await Expect(Page.Locator("r2m-book-page [inert]")).ToHaveCountAsync(0);
        await Expect(Page.Locator("r2m-splitter")).ToHaveCountAsync(open == "1" ? 1 : 0);
        if (open == "1") Assert.InRange((await Drawer.BoundingBoxAsync())!.Width, 339, 341);
        else await Expect(Drawer).ToHaveCountAsync(0);

        // Narrowed again: closed, whatever the desktop shows.
        await Page.SetViewportSizeAsync(390, 844);
        await Expect(Drawer).ToHaveCountAsync(0);
        await Expect(ShowStructure).ToBeVisibleAsync();
        Assert.Equal(["340", open], await Page.EvaluateAsync<string[]>(
            "() => [localStorage.getItem('r2m.tree.width'), localStorage.getItem('r2m.tree.open')]"));

        // A docked sheet takes page width: a window wider than the breakpoint is still narrow beside it.
        await Page.SetViewportSizeAsync(1100, 844);
        await Expect(Drawer).ToHaveCountAsync(open == "1" ? 1 : 0);
        await Page.GetByRole(AriaRole.Button, new() { Name = "History", Exact = true }).ClickAsync();
        await Expect(Page.Locator(".shell__history")).ToBeVisibleAsync();
        await Expect(Drawer).ToHaveCountAsync(0);
        await Expect(Page.Locator(".book__toolbar--narrow")).ToHaveCountAsync(1);
    }
}
