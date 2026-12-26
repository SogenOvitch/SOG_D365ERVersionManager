using D365ERVersionManager.Core.Clients;

namespace D365ERVersionManager.Core.Authentication;

/// <summary>How an environment signs its users in.</summary>
/// <param name="Tenant">Its directory; null when it names none.</param>
/// <param name="TokenResource">What a token has to be asked for; empty: its URL.</param>
public sealed record EnvironmentSignIn(string? Tenant, string TokenResource);

/// <summary>
/// Reads the directory of an environment from where it sends a browser that is not signed in:
/// <c>https://login.windows.net/[directory]/wsfed?wtrealm=spn:[application]...</c>
/// </summary>
/// <param name="http">Must not follow redirects.</param>
public sealed class EnvironmentProbe(HttpClient http)
{
    private static readonly string[] SignInHosts = ["login.microsoftonline.com", "login.windows.net"];

    /// <returns>null when the environment does not send to a Microsoft sign-in page.</returns>
    public async Task<EnvironmentSignIn?> DetectAsync(EnvironmentProfile environment, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await http.GetAsync(environment.Url + "/", HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        return response.Headers.Location is { IsAbsoluteUri: true } location ? Read(location) : null;
    }

    public static EnvironmentSignIn? Read(Uri signInPage)
    {
        if (!SignInHosts.Contains(signInPage.Host, StringComparer.OrdinalIgnoreCase)) return null;

        string tenant = signInPage.Segments.Length > 1 ? signInPage.Segments[1].TrimEnd('/') : string.Empty;
        bool named = tenant.Length > 0 && tenant is not ("common" or "organizations");

        string resource = string.Empty;
        foreach (string parameter in signInPage.Query.TrimStart('?').Split('&'))
        {
            string[] parts = parameter.Split('=', 2);
            if (parts.Length < 2 || parts[0] != "wtrealm") continue;
            string realm = Uri.UnescapeDataString(parts[1]);
            string application = realm[(realm.LastIndexOf(':') + 1)..];
            if (Guid.TryParse(application, out _) && application != SignInDefaults.DynamicsApplicationId) resource = application;
        }
        return new EnvironmentSignIn(named ? tenant : null, resource);
    }
}
