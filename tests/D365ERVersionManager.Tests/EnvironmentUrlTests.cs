using D365ERVersionManager.Core.Clients;

namespace D365ERVersionManager.Tests;

public class EnvironmentUrlTests
{
    [Theory]
    [InlineData("https://contoso.operations.dynamics.com", "https://contoso.operations.dynamics.com")]
    [InlineData("https://Contoso.operations.dynamics.com/?cmp=USMF&mi=DefaultDashboard", "https://contoso.operations.dynamics.com")]
    [InlineData("  contoso.sandbox.operations.dynamics.com/ ", "https://contoso.sandbox.operations.dynamics.com")]
    [InlineData("https://devbox:8443/namespaces/AXSF/", "https://devbox:8443")]
    public void KeepsSchemeAndHost(string text, string expected)
    {
        Assert.True(EnvironmentUrl.TryNormalize(text, out string? url));
        Assert.Equal(expected, url);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not an address")]
    [InlineData("http://contoso.operations.dynamics.com")]          // the token would travel in clear
    [InlineData("https://contoso.com@evil.example/")]               // looks like contoso, goes elsewhere
    [InlineData("ftp://contoso.operations.dynamics.com")]
    public void RefusesTheRest(string? text) => Assert.False(EnvironmentUrl.TryNormalize(text, out _));
}
