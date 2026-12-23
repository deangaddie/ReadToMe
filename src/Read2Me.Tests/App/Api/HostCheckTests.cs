using Read2Me.App.Api;
using Xunit;

namespace Read2Me.Tests.App.Api;

/// <summary>The host names a request may carry. Where the host applies it is HostCheckApiTests'.</summary>
public sealed class HostCheckTests
{
    private static readonly string[] Loopback = ["127.0.0.1", "[::1]", "localhost"];

    private static IEnumerable<string> Allowed(string[] addresses, params string[] additional) =>
        HostCheck.AllowedHosts(addresses, additional).Order(StringComparer.Ordinal);

    [Theory]
    [InlineData("http://localhost:5000")]
    [InlineData("http://0.0.0.0:5000")]
    [InlineData("http://+:5000")]
    [InlineData("http://[::]:5000")]
    public void A_loopback_or_any_address_binding_allows_only_the_loopback_names(string address) =>
        Assert.Equal(Loopback, Allowed([address]));

    [Fact]
    public void An_explicitly_bound_host_is_allowed_beside_them() =>
        Assert.Equal([.. Loopback, "reader.lan"], Allowed(["http://Reader.lan:5000"]));

    [Fact]
    public void An_additional_origins_host_is_allowed_beside_them() =>
        Assert.Equal(["100.64.0.5", "127.0.0.1", "[::1]", "[fd7a:115c::1]", "localhost"],
            Allowed(["http://localhost:5000"], "http://100.64.0.5:5000", "http://[fd7a:115c::1]:5000"));

    [Fact]
    public void Names_match_whatever_their_case() =>
        Assert.Contains("LocalHost", HostCheck.AllowedHosts([], []));
}
