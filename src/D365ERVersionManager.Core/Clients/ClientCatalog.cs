using System.Text.Json.Serialization;
using D365ERVersionManager.Core.Service;
using D365KnowledgeBase.SignIn;

namespace D365ERVersionManager.Core.Clients;

/// <summary>The clients and their environments, as kept in <c>clients.json</c>. Nothing secret in it.</summary>
public sealed class ClientCatalog
{
    public List<ClientProfile> Clients { get; set; } = [];
}

/// <summary>A client: one Microsoft Entra directory, one account to sign in with, its environments.</summary>
public sealed class ClientProfile
{
    public string Name { get; set; } = string.Empty;

    /// <summary>The directory (domain or id); empty: the one of the account that signs in.</summary>
    public string TenantId { get; set; } = string.Empty;

    /// <summary>The Entra application to sign in with; empty: see <see cref="SignInTarget.ApplicationIdFor"/>.</summary>
    public string ApplicationId { get; set; } = string.Empty;

    public SignInMethod SignInMethod { get; set; } = SignInMethod.Windows;

    /// <summary>The account signed in, as MSAL names it; its tokens are in the encrypted cache, not here.</summary>
    public string? AccountId { get; set; }

    public string? UserName { get; set; }

    public List<EnvironmentProfile> Environments { get; set; } = [];
}

public sealed class EnvironmentProfile
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Scheme and host only, see <see cref="EnvironmentUrl"/>.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>What the token is asked for; empty: the URL. A devbox can need the id of its own Entra application.</summary>
    public string TokenResource { get; set; } = string.Empty;

    public bool IsProduction { get; set; }

    /// <summary>Lets versions be imported into a production environment; the others need no such leave.</summary>
    public bool AllowImport { get; set; }

    /// <summary>What the list of configurations is limited to; empty: all of them.</summary>
    public List<ErVersionFilter> Filters { get; set; } = [];
}

[JsonConverter(typeof(JsonStringEnumConverter<SignInMethod>))]   // by name in the file
public enum SignInMethod
{
    /// <summary>The account window of Windows, which offers the accounts it knows.</summary>
    Windows,

    /// <summary>The Microsoft page, in the default browser.</summary>
    Browser,
}
