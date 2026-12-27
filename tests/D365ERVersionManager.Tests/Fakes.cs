using System.Net;
using D365ERVersionManager.Core.Authentication;
using D365ERVersionManager.Core.Clients;
using D365KnowledgeBase.ERCore;

namespace D365ERVersionManager.Tests;

internal sealed class FakeStore : IClientCatalogStore
{
    public ClientCatalog Catalog { get; init; } = new();
    public string? LoadError { get; init; }
    public string? SaveError { get; set; }
    public int Saves { get; private set; }

    public string? Save()
    {
        Saves++;
        return SaveError;
    }
}

internal sealed class FakeTokens : ITokenProvider
{
    public List<bool> IgnoreCached { get; } = [];
    public List<string> SignedOut { get; } = [];
    public Exception? Failure { get; set; }

    /// <summary>Never answers: the user does nothing in the sign-in window.</summary>
    public bool Wait { get; set; }

    public async Task<SignInResult> GetTokenAsync(ClientProfile client, EnvironmentProfile environment, bool ignoreCached, CancellationToken cancellationToken)
    {
        IgnoreCached.Add(ignoreCached);
        if (Wait) await Task.Delay(Timeout.Infinite, cancellationToken);
        if (Failure is not null) throw Failure;
        return new SignInResult($"token{IgnoreCached.Count}", "account", "user@contoso.com");
    }

    public Task SignOutAsync(ClientProfile client)
    {
        SignedOut.Add(client.Name);
        return Task.CompletedTask;
    }
}

internal sealed record SentRequest(HttpMethod Method, string Url, string? Authorization, string? Body);

/// <summary>Answers each request with the next answer.</summary>
internal sealed class FakeEnvironment(params Func<HttpResponseMessage>[] answers) : HttpMessageHandler
{
    private readonly Queue<Func<HttpResponseMessage>> _answers = new(answers);

    public List<SentRequest> Requests { get; } = [];

    public static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Redirect(string location)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Found);
        response.Headers.Location = new Uri(location);
        return response;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new SentRequest(request.Method, request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString(), body));
        return _answers.Dequeue()();
    }
}

/// <summary>A folder of its own for a test, deleted after it.</summary>
internal sealed class TemporaryFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("D365ERVersionManager-").FullName;

    public void Dispose() => Directory.Delete(Path, recursive: true);
}

internal static class Versions
{
    public static readonly Guid Model = new("00000001-0000-0000-0000-000000000000");
    public static readonly Guid Mapping = new("00000002-0000-0000-0000-000000000000");
    public static readonly Guid Format = new("00000003-0000-0000-0000-000000000000");

    /// <summary>A version of one of the three, based on version 1 of the model except for the model itself.</summary>
    public static ErConfigurationVersion Of(Guid configuration, int number, ErVersionStatus status = ErVersionStatus.Completed) => new()
    {
        ConfigurationGuid = configuration,
        Name = configuration == Model ? "Invoice" : configuration == Mapping ? "Invoice mapping" : "A format",
        VersionNumber = number,
        PublicVersionNumber = configuration == Model ? $"{number}" : $"1.{number}",
        Status = status,
        VersionDateTime = new DateTime(2026, 1, number, 0, 0, 0, DateTimeKind.Utc),
        ModifiedDateTime = new DateTime(2026, 1, number, 0, 0, 0, DateTimeKind.Utc),
        ParentGuid = configuration == Model ? Guid.Empty : Model,
        ParentName = configuration == Model ? "" : "Invoice",
        ParentVersionNumber = configuration == Model ? 0 : 1,
        HasModel = configuration == Model,
        HasModelMapping = configuration == Mapping,
        HasFormat = configuration == Format,
    };

    /// <summary>The version, changed.</summary>
    public static ErConfigurationVersion With(this ErConfigurationVersion version, Action<ErConfigurationVersion> change)
    {
        change(version);
        return version;
    }
}
