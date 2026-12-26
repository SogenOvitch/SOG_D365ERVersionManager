using D365ERVersionManager.Core.Authentication;
using D365ERVersionManager.Core.Clients;

namespace D365ERVersionManager.Tests;

public class SignInTests
{
    [Fact]
    public void AnEnvironmentInTheCloudNeedsItsDirectoryOnly()
    {
        EnvironmentSignIn? signIn = EnvironmentProbe.Read(new Uri(
            "https://login.microsoftonline.com/contoso.com/wsfed?wa=wsignin1.0&wtrealm=spn%3a00000015-0000-0000-c000-000000000000&wctx=x"));
        Assert.Equal(new EnvironmentSignIn("contoso.com", string.Empty), signIn);
    }

    [Fact]
    public void ADevboxHasItsOwnApplication()
    {
        EnvironmentSignIn? signIn = EnvironmentProbe.Read(new Uri(
            "https://login.windows.net/contoso.com/wsfed?wa=wsignin1.0&wtrealm=spn%3a11111111-2222-3333-4444-555555555555"));
        Assert.Equal(new EnvironmentSignIn("contoso.com", "11111111-2222-3333-4444-555555555555"), signIn);
    }

    [Fact]
    public void ASharedSignInPageNamesNoDirectory() =>
        Assert.Null(EnvironmentProbe.Read(new Uri("https://login.microsoftonline.com/common/wsfed?wa=wsignin1.0"))!.Tenant);

    [Fact]
    public void AnotherSiteIsNoSignInPage() =>
        Assert.Null(EnvironmentProbe.Read(new Uri("https://login.example.com/contoso.com/wsfed")));

    [Theory]
    [InlineData("https://contoso.operations.dynamics.com", "", "https://contoso.operations.dynamics.com/.default")]
    [InlineData("https://devbox", "11111111-2222-3333-4444-555555555555", "11111111-2222-3333-4444-555555555555/.default")]
    [InlineData("https://devbox", "api://devbox/", "api://devbox/.default")]
    public void TheTokenIsAskedForTheResource(string url, string resource, string scope) =>
        Assert.Equal(scope, MsalTokenProvider.ScopeOf(new EnvironmentProfile { Url = url, TokenResource = resource }));

    [Theory]
    [InlineData("", "", SignInDefaults.ClientId)]                                             // the cloud: the one of Microsoft
    [InlineData("", "11111111-2222-3333-4444-555555555555", "11111111-2222-3333-4444-555555555555")]   // a devbox: its own
    [InlineData("mine", "11111111-2222-3333-4444-555555555555", "mine")]
    [InlineData("mine", "", "mine")]
    public void TheApplicationFollowsTheEnvironment(string ofClient, string resource, string expected) =>
        Assert.Equal(expected, MsalTokenProvider.ApplicationIdOf(
            new ClientProfile { ApplicationId = ofClient }, new EnvironmentProfile { Url = "https://x", TokenResource = resource }));

    [Fact]
    public void ErrorsOfTheSetupSayWhatToDo()
    {
        string message = SignInErrors.Explain("invalid_resource", "AADSTS500011: The resource principal named https://x was not found.");
        Assert.StartsWith("The client's directory does not know this environment", message);
        Assert.EndsWith("(AADSTS500011)", message);
    }

    [Theory]
    [InlineData("no_network", "x")]
    [InlineData("wam_failed", "WAM Error \n Error Code: 12007 \n Error Message: NoNetwork \n Possible cause: no Internet connection")]   // as Windows says it
    public void ANetworkFailureIsSaidInOneLine(string code, string message) =>
        Assert.StartsWith("The Microsoft sign-in cannot be reached", SignInErrors.Explain(code, message));

    [Fact]
    public void ACodeIsNotTakenForAShorterOne() =>
        Assert.Equal("AADSTS500113: No reply address.", SignInErrors.Explain("x", "AADSTS500113: No reply address."));

    [Fact]
    public void ATokenDoesNotShowInALog() =>
        Assert.DoesNotContain("secret", new SignInResult("secret", "id", "user").ToString());
}
