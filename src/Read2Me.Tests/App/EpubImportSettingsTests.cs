using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Read2Me.App.Configuration;
using Read2Me.Services.Books;
using Xunit;

namespace Read2Me.Tests.App;

/// <summary>The <c>EpubImport</c> section, as the host binds and checks it (#657).</summary>
public class EpubImportSettingsTests
{
    private static IHost HostWith(Action<IConfigurationBuilder> configure) =>
        new HostBuilder()
            .ConfigureAppConfiguration(configure)
            .ConfigureServices((context, services) => services.AddProjectServices(context.Configuration))
            .Build();

    private static IHost HostWith(params (string Key, string Value)[] settings) =>
        HostWith(c => c.AddInMemoryCollection(settings.ToDictionary(s => s.Key, s => (string?)s.Value)));

    private static (int Megabytes, int Entries, int Characters) LimitsOf(IHost host)
    {
        var limits = host.Services.GetRequiredService<IOptions<EpubImportOptions>>().Value;
        return (limits.MaxUnzippedMegabytes, limits.MaxEntries, limits.MaxChapterCharacters);
    }

    [Fact]
    public void WithoutTheSection_TheDefaultsApply()
    {
        using var host = HostWith();

        Assert.Equal((250, 10_000, 10_000_000), LimitsOf(host));
    }

    [Fact]
    public void TheCheckedInSettings_WriteOutTheDefaults()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        using var host = HostWith(c => c.AddJsonFile(path));

        var written = host.Services.GetRequiredService<IConfiguration>().GetSection("EpubImport").GetChildren();
        Assert.Equal(["MaxChapterCharacters", "MaxEntries", "MaxUnzippedMegabytes"], written.Select(s => s.Key).Order());
        Assert.Equal((250, 10_000, 10_000_000), LimitsOf(host));
    }

    [Fact]
    public void ConfiguredValues_Override_AndAMissingKeyKeepsItsDefault()
    {
        using var host = HostWith(("EpubImport:MaxUnzippedMegabytes", "500"), ("EpubImport:MaxChapterCharacters", "20000000"));

        Assert.Equal((500, 10_000, 20_000_000), LimitsOf(host));
    }

    [Theory]
    [InlineData("EpubImport:MaxUnzippedMegabytes", "0")]
    [InlineData("EpubImport:MaxUnzippedMegabytes", "-1")]
    [InlineData("EpubImport:MaxEntries", "0")]
    [InlineData("EpubImport:MaxEntries", "-1")]
    [InlineData("EpubImport:MaxChapterCharacters", "0")]
    [InlineData("EpubImport:MaxChapterCharacters", "-1")]
    public async Task AZeroOrNegativeLimit_StopsTheHostAtStartup(string setting, string value)
    {
        using var host = HostWith((setting, value));

        var refused = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());

        Assert.Contains(setting, refused.Message);
    }
}
