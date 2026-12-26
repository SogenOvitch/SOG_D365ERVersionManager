using System.Diagnostics.CodeAnalysis;

namespace D365ERVersionManager.Core.Clients;

/// <summary>The address of an environment, from whatever was copied out of the browser.</summary>
public static class EnvironmentUrl
{
    /// <summary>Keeps scheme and host: <c>https://contoso.operations.dynamics.com/?cmp=USMF&amp;mi=...</c> loses the rest.</summary>
    /// <returns>false when it is not an https address: a token is never sent in clear.</returns>
    public static bool TryNormalize(string? text, [NotNullWhen(true)] out string? url)
    {
        url = null;
        string address = text?.Trim() ?? string.Empty;
        if (address.Length == 0) return false;
        if (!address.Contains("://", StringComparison.Ordinal)) address = "https://" + address;

        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps
            || uri.Host.Length == 0 || uri.UserInfo.Length > 0)
            return false;

        url = uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant();
        return true;
    }
}
