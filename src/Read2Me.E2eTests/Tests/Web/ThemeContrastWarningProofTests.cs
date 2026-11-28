using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Playwright;
using Read2Me.E2eTests.Infrastructure;

namespace Read2Me.E2eTests.Tests.Web;

/// <summary>
/// Throwaway proof for #517: the theme editor shows a contrast warning beside each low-contrast
/// pair, links it to its input with aria-describedby, drops it once the colour passes, and never
/// blocks Create.
/// </summary>
public class ThemeContrastWarningProofTests(E2eAppFixture app, PlaywrightFixture pw) : E2eTestBase(app, pw)
{
    private readonly PlaywrightFixture _pw = pw;
    private static void Log(string line) => TestContext.Current.TestOutputHelper?.WriteLine(line);

    [Fact]
    public async Task Low_contrast_pairs_warn_and_link_to_their_inputs_and_Create_still_saves()
    {
        await GotoAppAsync("settings/themes");
        await Page.Locator("[data-action='new-theme']").ClickAsync();
        var dialog = Page.GetByRole(AriaRole.Dialog, new() { Name = "New theme" });
        await Expect(dialog).ToBeVisibleAsync();
        ILocator Hex(string label) => dialog.Locator($"input[aria-label='{label} hex']");
        ILocator Warnings(string key) => dialog.Locator($"[data-colour='{key}'] .editor__warning > span:last-child");

        await dialog.Locator("input[name='name']").FillAsync("Proof contrast");
        await dialog.Locator("[data-action='toggle-advanced']").ClickAsync();

        // 1. A yellow primary on a white background: link and boundary warnings.
        await Hex("Background").FillAsync("#ffffff");
        await Hex("Primary").FillAsync("#ffff00");
        await Expect(Warnings("primary")).ToHaveTextAsync([
            "Primary as link text on Background is 1:1, below 4.5:1",
            "Primary as a boundary on Background is 1:1, below 3:1",
        ]);
        var primaryIds = "theme-primary-contrast-link theme-primary-contrast-boundary";
        await Expect(Hex("Primary")).ToHaveAttributeAsync("aria-describedby", primaryIds);
        await Expect(dialog.Locator("input[aria-label='Primary colour']")).ToHaveAttributeAsync("aria-describedby", primaryIds);
        await Expect(Hex("Primary")).ToHaveAccessibleDescriptionAsync(
            "Primary as link text on Background is 1:1, below 4.5:1 Primary as a boundary on Background is 1:1, below 3:1");
        Log($"{_pw.BrowserName} yellow on white: {string.Join(" | ", await Warnings("primary").AllTextContentsAsync())}; describedby={await Hex("Primary").GetAttributeAsync("aria-describedby")}");

        // 2. Dark text on a dark background: text warnings; the yellow primary now passes.
        await Hex("Background").FillAsync("#222222");
        await Hex("Text").FillAsync("#333333");
        await Expect(Warnings("primary")).ToHaveCountAsync(0);
        await Expect(Warnings("textPrimary").First).ToHaveTextAsync("Text on Background is 1.2:1, below 4.5:1");
        await Expect(Hex("Text")).ToHaveAttributeAsync("aria-describedby",
            new System.Text.RegularExpressions.Regex("^theme-textPrimary-hint theme-textPrimary-contrast-background"));
        Log($"{_pw.BrowserName} dark on dark: {string.Join(" | ", await dialog.Locator(".editor__warning > span:last-child").AllTextContentsAsync())}");

        // 3. Passing values: every warning is gone, and the hex inputs keep only their hints.
        await Hex("Background").FillAsync("#ffffff");
        await Hex("Surface").FillAsync("#ffffff");
        await Hex("Text").FillAsync("#111111");
        await Hex("Primary").FillAsync("#1a4fa0");
        await Expect(dialog.Locator(".editor__warning")).ToHaveCountAsync(0);
        await Expect(Hex("Primary")).Not.ToHaveAttributeAsync("aria-describedby", new System.Text.RegularExpressions.Regex("."));
        await Expect(Hex("Text")).ToHaveAttributeAsync("aria-describedby", "theme-textPrimary-hint");
        Log($"{_pw.BrowserName} passing values: {await dialog.Locator(".editor__warning").CountAsync()} warnings");

        // 4. Create with a warning showing: it saves.
        await Hex("Primary").FillAsync("#ffff00");
        await Expect(Warnings("primary")).ToHaveCountAsync(2);
        await dialog.Locator("[data-action='save-theme']").ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();

        using var http = new HttpClient { BaseAddress = new Uri(App.BaseUrl) };
        var saved = (await http.GetFromJsonAsync<JsonElement>("/api/settings/themes")).EnumerateArray()
            .First(t => t.GetProperty("name").GetString() == "Proof contrast");
        Log($"{_pw.BrowserName} saved with a warning showing: primary={saved.GetProperty("primary").GetString()}");
        Assert.Equal("#ffff00", saved.GetProperty("primary").GetString());
        (await http.DeleteAsync($"/api/settings/themes/{saved.GetProperty("id").GetInt32()}")).EnsureSuccessStatusCode();
    }
}
