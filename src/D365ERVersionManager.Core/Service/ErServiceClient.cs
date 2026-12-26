using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using D365ERVersionManager.Core.Authentication;
using D365ERVersionManager.Core.Clients;

namespace D365ERVersionManager.Core.Service;

/// <summary>Calls the service of the SOG_ER model in an environment, as the client's signed-in user.</summary>
/// <param name="http">Must not follow redirects.</param>
/// <param name="tokens">The sign-in.</param>
public sealed class ErServiceClient(HttpClient http, ITokenProvider tokens)
{
    private const string ServicePath = "/api/services/SOG_ERServices/SOG_ERConfigurationService/";

    /// <summary>Which environment answers, and what the user may do there.</summary>
    public Task<ServiceAnswer<ErEnvironmentInfo>> GetInfoAsync(ClientProfile client, EnvironmentProfile environment,
                                                               CancellationToken cancellationToken = default) =>
        CallAsync<ErEnvironmentInfo>(client, environment, "getInfo", new { }, cancellationToken);

    /// <summary>The versions that meet every filter; all of them without a filter.</summary>
    public async Task<IReadOnlyList<ErConfigurationVersion>> GetVersionsAsync(ClientProfile client, EnvironmentProfile environment,
                                                                              IEnumerable<ErVersionFilter> filters,
                                                                              CancellationToken cancellationToken = default)
    {
        ServiceAnswer<List<ErConfigurationVersion>> answer = await CallAsync<List<ErConfigurationVersion>>(
            client, environment, "getVersions", new { _filters = filters.ToArray() }, cancellationToken);
        return [.. answer.Result.Select(v => v with { VersionDateTime = Utc(v.VersionDateTime), ModifiedDateTime = Utc(v.ModifiedDateTime) })];
    }

    /// <summary>The XML of a version, as the "Export as XML file" button of D365 writes it.</summary>
    public async Task<byte[]> ExportVersionAsync(ClientProfile client, EnvironmentProfile environment, Guid configurationGuid,
                                                 int versionNumber, CancellationToken cancellationToken = default)
    {
        ServiceAnswer<ExportedVersion> answer = await CallAsync<ExportedVersion>(
            client, environment, "exportVersion", new { _configurationGuid = configurationGuid, _versionNumber = versionNumber }, cancellationToken);
        try
        {
            using var xml = new MemoryStream();
            using (var packed = new GZipStream(new MemoryStream(Convert.FromBase64String(answer.Result.Content)), CompressionMode.Decompress))
                await packed.CopyToAsync(xml, cancellationToken);
            if (xml.Length == answer.Result.Length) return xml.ToArray();
        }
        catch (Exception exception) when (exception is FormatException or InvalidDataException)
        {
            // Said below
        }
        throw new ErServiceException("The XML arrived damaged: download it again.", HttpStatusCode.OK);
    }

    /// <summary>The dates of D365 are UTC, whether the answer says so or not.</summary>
    private static DateTime Utc(DateTime date) =>
        date.Kind == DateTimeKind.Local ? date.ToUniversalTime() : DateTime.SpecifyKind(date, DateTimeKind.Utc);

    private async Task<ServiceAnswer<T>> CallAsync<T>(ClientProfile client, EnvironmentProfile environment, string operation,
                                                      object parameters, CancellationToken cancellationToken)
    {
        string body = JsonSerializer.Serialize(parameters);
        SignInResult signIn = await tokens.GetTokenAsync(client, environment, cancellationToken: cancellationToken);
        HttpResponseMessage response = await SendAsync(environment, operation, body, signIn, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            // A token from the cache can have been revoked since: once more, with a new one
            response.Dispose();
            signIn = await tokens.GetTokenAsync(client, environment, ignoreCached: true, cancellationToken);
            response = await SendAsync(environment, operation, body, signIn, cancellationToken);
        }

        using (response)
        {
            string content = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode) throw new ErServiceException(Explain(response.StatusCode, content, signIn), response.StatusCode);
            try
            {
                T result = JsonSerializer.Deserialize<T>(content)
                           ?? throw new ErServiceException("The environment answered nothing.", response.StatusCode);
                return new ServiceAnswer<T>(result, signIn);
            }
            catch (JsonException exception)
            {
                throw new ErServiceException("The environment did not answer as SOG_ER does.", response.StatusCode, exception);
            }
        }
    }

    private async Task<HttpResponseMessage> SendAsync(EnvironmentProfile environment, string operation, string body, SignInResult signIn,
                                                      CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, environment.Url + ServicePath + operation);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", signIn.AccessToken);
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return await http.SendAsync(request, cancellationToken);
    }

    private static string Explain(HttpStatusCode status, string content, SignInResult signIn)
    {
        string detail = MessageOf(content);
        string reason = status switch
        {
            HttpStatusCode.Unauthorized => $"The environment refused the sign-in of {signIn.UserName}: is this account a user there, and enabled?",
            HttpStatusCode.Forbidden => $"{signIn.UserName} has no right to call SOG_ER there: it needs the duties of the SOG_ER model.",
            HttpStatusCode.NotFound => "The environment has no SOG_ER service: is the model installed?",
            _ => $"The environment answered with an error ({(int)status}).",
        };
        return detail.Length == 0 ? reason : $"{reason} {detail}";
    }

    /// <summary>The message in the error of a service, which is JSON; a page of HTML is left out.</summary>
    private static string MessageOf(string content)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(content);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return string.Empty;
            foreach (string name in (string[])["ExceptionMessage", "Message"])
            {
                if (document.RootElement.TryGetProperty(name, out JsonElement message) && message.ValueKind == JsonValueKind.String)
                    return message.GetString()!;
            }
        }
        catch (JsonException)
        {
            // Not JSON
        }
        return string.Empty;
    }
}

/// <param name="Content">The XML, gzip then base64.</param>
/// <param name="Length">The length of the XML, in bytes.</param>
internal sealed record ExportedVersion(string Content, long Length);

/// <param name="Result">What the operation returned.</param>
/// <param name="SignIn">The account it ran as.</param>
public sealed record ServiceAnswer<T>(T Result, SignInResult SignIn);

/// <summary>A call the environment refused or failed, with a message for the user.</summary>
public sealed class ErServiceException(string message, HttpStatusCode status, Exception? innerException = null) : Exception(message, innerException)
{
    public HttpStatusCode Status { get; } = status;
}
