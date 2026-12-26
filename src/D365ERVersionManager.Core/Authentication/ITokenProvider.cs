using D365ERVersionManager.Core.Clients;

namespace D365ERVersionManager.Core.Authentication;

/// <summary>Gives the tokens that the calls to an environment carry.</summary>
public interface ITokenProvider
{
    /// <summary>
    /// A token for an environment: from the cache when the client's account has signed in, else through the sign-in window.
    /// </summary>
    /// <param name="client">The client; not changed, the account comes back in the result.</param>
    /// <param name="environment">The environment.</param>
    /// <param name="ignoreCached">true to ask for a new token: the one in the cache was refused.</param>
    /// <param name="cancellationToken">Cancels a sign-in that waits for the user.</param>
    /// <exception cref="SignInException">The sign-in failed.</exception>
    Task<SignInResult> GetTokenAsync(ClientProfile client, EnvironmentProfile environment, bool ignoreCached = false,
                                     CancellationToken cancellationToken = default);

    /// <summary>Forgets the client's account and its tokens.</summary>
    Task SignOutAsync(ClientProfile client);
}

/// <param name="AccessToken">The token.</param>
/// <param name="AccountId">The account, to be kept in <see cref="ClientProfile.AccountId"/>.</param>
/// <param name="UserName">Its name, to be shown.</param>
public sealed record SignInResult(string AccessToken, string AccountId, string UserName)
{
    /// <summary>Without the token, which must not end up in a log.</summary>
    public override string ToString() => $"{UserName} ({AccountId})";
}

/// <summary>A sign-in that failed, with a message for the user.</summary>
public sealed class SignInException(string message, Exception? innerException = null) : Exception(message, innerException);
