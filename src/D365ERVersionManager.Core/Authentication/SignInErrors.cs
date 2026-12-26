namespace D365ERVersionManager.Core.Authentication;

/// <summary>Says what to do about the sign-in errors that come from how a client is set up.</summary>
public static class SignInErrors
{
    private static readonly (string Code, string Advice)[] Known =
    [
        ("AADSTS65001", "The application is not allowed to call this environment in the client's directory: an administrator has to grant it, or use another application ID."),
        ("AADSTS650057", "This application is not allowed to call this environment: give the client's page the ID of one that is."),
        ("AADSTS65002", "Microsoft does not let this application call this environment: use an application registered in the client's directory."),
        ("AADSTS90094", "The client's directory wants an administrator to approve this application."),
        ("AADSTS90099", "The application was never approved in the client's directory: an administrator has to do it, or use another application ID."),
        ("AADSTS700016", "The client's directory does not know this application: check the application ID and the directory."),
        ("AADSTS500011", "The client's directory does not know this environment: check its URL, or set its token resource (Detect does it)."),
        ("AADSTS50011", "The application has no redirect URI for a desktop tool: add http://localhost (browser) or ms-appx-web://microsoft.aad.brokerplugin/<application ID> (Windows) under 'Mobile and desktop applications'."),
        ("AADSTS7000218", "The application does not allow public client flows: turn them on in its registration, under Authentication."),
        ("AADSTS90002", "This directory does not exist: check the client's directory."),
        ("AADSTS50020", "This account does not belong to the client's directory: sign in with another one."),
        ("AADSTS50105", "This account was not given access to the application in the client's directory."),
        ("AADSTS53003", "A Conditional Access policy of the client refuses this sign-in. With the default application ID, try one registered by the client."),
        ("AADSTS53000", "The client only accepts devices it manages."),
    ];

    /// <param name="errorCode">The code of MSAL.</param>
    /// <param name="message">Its message, which holds the code of Microsoft Entra.</param>
    public static string Explain(string? errorCode, string message)
    {
        if (errorCode == "authentication_canceled") return "The sign-in was cancelled.";
        if (errorCode == "no_network" || message.Contains("NoNetwork", StringComparison.Ordinal))
            return "The Microsoft sign-in cannot be reached: check the network, then try again.";

        foreach ((string code, string advice) in Known)
        {
            // With the colon: AADSTS50011 is also the start of AADSTS500113
            if (message.Contains(code + ":", StringComparison.Ordinal)) return $"{advice} ({code})";
        }
        return message;
    }
}
