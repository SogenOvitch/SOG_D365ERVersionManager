using System.Net;
using D365ERVersionManager.Core.Clients;
using D365ERVersionManager.Core.Service;

namespace D365ERVersionManager.Tests;

public class ErServiceClientTests
{
    internal const string Info = """{"$id":"1","ServiceVersion":1,"ApplicationBuild":"10.0.1","UserId":"Admin","CanExport":true,"CanImport":false}""";

    private readonly FakeTokens _tokens = new();
    private readonly EnvironmentProfile _environment = new() { Name = "Test", Url = "https://contoso.operations.dynamics.com" };

    private Task<ServiceAnswer<ErEnvironmentInfo>> CallAsync(FakeEnvironment environment) =>
        new ErServiceClient(new HttpClient(environment), _tokens).GetInfoAsync(new ClientProfile(), _environment);

    [Fact]
    public async Task CallsTheOperationWithTheToken()
    {
        var environment = new FakeEnvironment(() => FakeEnvironment.Json(HttpStatusCode.OK, Info));
        ServiceAnswer<ErEnvironmentInfo> answer = await CallAsync(environment);

        Assert.Equal(new ErEnvironmentInfo(1, "10.0.1", "Admin", CanExport: true, CanImport: false), answer.Result);
        Assert.Equal(new SentRequest(HttpMethod.Post,
            "https://contoso.operations.dynamics.com/api/services/SOG_ERServices/SOG_ERConfigurationService/getInfo",
            "Bearer token1", "{}"), Assert.Single(environment.Requests));
    }

    [Fact]
    public async Task ARefusedTokenIsRenewedOnce()
    {
        var environment = new FakeEnvironment(
            () => FakeEnvironment.Json(HttpStatusCode.Unauthorized, "{}"),
            () => FakeEnvironment.Json(HttpStatusCode.OK, Info));
        await CallAsync(environment);

        Assert.Equal([false, true], _tokens.IgnoreCached);
        Assert.Equal("Bearer token2", environment.Requests[1].Authorization);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "{}", "no right to call SOG_ER")]
    [InlineData(HttpStatusCode.NotFound, "<html>", "is the model installed?")]
    [InlineData(HttpStatusCode.InternalServerError, """{"Message":"An error.","ExceptionMessage":"The details."}""", "(500). The details.")]
    [InlineData(HttpStatusCode.OK, "<html>", "did not answer as SOG_ER does")]
    public async Task ErrorsSayWhatToDo(HttpStatusCode status, string content, string expected)
    {
        var exception = await Assert.ThrowsAsync<ErServiceException>(() => CallAsync(new FakeEnvironment(() => FakeEnvironment.Json(status, content))));
        Assert.Contains(expected, exception.Message);
        Assert.Equal(status, exception.Status);
    }

    [Fact]
    public async Task AUserRefusedTwiceIsNamed()
    {
        var environment = new FakeEnvironment(
            () => FakeEnvironment.Json(HttpStatusCode.Unauthorized, "{}"),
            () => FakeEnvironment.Json(HttpStatusCode.Unauthorized, """{"Message":"Authentication failed."}"""));
        var exception = await Assert.ThrowsAsync<ErServiceException>(() => CallAsync(environment));
        Assert.Contains("user@contoso.com", exception.Message);
        Assert.EndsWith("Authentication failed.", exception.Message);
    }
}
