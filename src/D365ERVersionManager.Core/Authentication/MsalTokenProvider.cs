using System.Collections.Concurrent;
using D365ERVersionManager.Core.Clients;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Broker;
using Microsoft.Identity.Client.Extensions.Msal;

namespace D365ERVersionManager.Core.Authentication;

/// <summary>
/// Signs in with MSAL. One sign-in serves every environment of a client: the refresh token kept in the cache gives a token
/// for each. The cache is a file encrypted for the Windows user (DPAPI).
/// </summary>
/// <param name="cacheFile">The cache.</param>
/// <param name="ownerWindow">The window the account window of Windows opens over.</param>
public sealed class MsalTokenProvider(string cacheFile, Func<IntPtr> ownerWindow) : ITokenProvider
{
    private readonly ConcurrentDictionary<(string Application, string Tenant, SignInMethod Method), IPublicClientApplication> _applications = new();
    private readonly SemaphoreSlim _cacheLock = new(1, 1);
    private MsalCacheHelper? _cache;

    public async Task<SignInResult> GetTokenAsync(ClientProfile client, EnvironmentProfile environment, bool ignoreCached = false,
                                                  CancellationToken cancellationToken = default)
    {
        string[] scopes = [ScopeOf(environment)];
        try
        {
            IPublicClientApplication application = await BuildAsync(client, ApplicationIdOf(client, environment));
            IAccount? account = await AccountOfAsync(application, client);
            if (account is not null)
            {
                try
                {
                    return ToResult(await application.AcquireTokenSilent(scopes, account).WithForceRefresh(ignoreCached)
                                                     .ExecuteAsync(cancellationToken));
                }
                catch (MsalUiRequiredException)
                {
                    // Expired, revoked, or a consent is missing: the window below asks
                }
            }

            AcquireTokenInteractiveParameterBuilder interactive = application.AcquireTokenInteractive(scopes)
                .WithParentActivityOrWindow(ownerWindow());
            // The account in use elsewhere on this machine is rarely the client's: let the user choose, the first time
            interactive = account is null ? interactive.WithPrompt(Prompt.SelectAccount) : interactive.WithAccount(account);
            return ToResult(await interactive.ExecuteAsync(cancellationToken));
        }
        catch (MsalException exception)
        {
            throw new SignInException(SignInErrors.Explain(exception.ErrorCode, exception.Message), exception);
        }
    }

    public async Task SignOutAsync(ClientProfile client)
    {
        // The account is in the cache once per application it signed in with
        IEnumerable<string> applicationIds = client.Environments.Select(e => ApplicationIdOf(client, e)).Append(ApplicationIdOf(client, new EnvironmentProfile()));
        foreach (string applicationId in applicationIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            IPublicClientApplication application = await BuildAsync(client, applicationId);
            if (await AccountOfAsync(application, client) is { } account) await application.RemoveAsync(account);
        }
    }

    /// <summary>
    /// The application to sign in with: the client's own; without one, that of the environment when it has its own (a devbox),
    /// else Microsoft's. Microsoft's only calls what Microsoft lets it call: a devbox's application is refused (AADSTS650057).
    /// </summary>
    public static string ApplicationIdOf(ClientProfile client, EnvironmentProfile environment) =>
        client.ApplicationId.Length > 0 ? client.ApplicationId
        : Guid.TryParse(environment.TokenResource, out _) ? environment.TokenResource
        : SignInDefaults.ClientId;

    /// <summary>The permissions asked for: those the application was given on the environment.</summary>
    public static string ScopeOf(EnvironmentProfile environment)
    {
        string resource = environment.TokenResource.Length > 0 ? environment.TokenResource : environment.Url;
        return resource.TrimEnd('/') + "/.default";
    }

    private static async Task<IAccount?> AccountOfAsync(IPublicClientApplication application, ClientProfile client) =>
        client.AccountId is { Length: > 0 } id ? await application.GetAccountAsync(id) : null;

    private static SignInResult ToResult(AuthenticationResult result) =>
        new(result.AccessToken, result.Account.HomeAccountId.Identifier, result.Account.Username);

    private async Task<IPublicClientApplication> BuildAsync(ClientProfile client, string applicationId)
    {
        string tenant = client.TenantId.Length > 0 ? client.TenantId : SignInDefaults.Tenant;

        IPublicClientApplication application = _applications.GetOrAdd((applicationId, tenant, client.SignInMethod), key =>
        {
            PublicClientApplicationBuilder builder = PublicClientApplicationBuilder.Create(key.Application)
                .WithAuthority(AzureCloudInstance.AzurePublic, key.Tenant)
                .WithDefaultRedirectUri();
            if (key.Method == SignInMethod.Windows)
                builder = builder.WithBroker(new BrokerOptions(BrokerOptions.OperatingSystems.Windows) { Title = "D365 ER Version Manager" });
            return builder.Build();
        });

        await _cacheLock.WaitAsync();
        try
        {
            _cache ??= await MsalCacheHelper.CreateAsync(
                new StorageCreationPropertiesBuilder(Path.GetFileName(cacheFile), Path.GetDirectoryName(cacheFile)).Build());
            _cache.RegisterCache(application.UserTokenCache);   // does nothing the second time
        }
        finally
        {
            _cacheLock.Release();
        }
        return application;
    }
}
