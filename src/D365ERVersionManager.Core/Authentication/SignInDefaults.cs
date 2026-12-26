namespace D365ERVersionManager.Core.Authentication;

public static class SignInDefaults
{
    /// <summary>
    /// Microsoft Azure PowerShell, a public application of Microsoft that every directory knows: signs in to a client that
    /// registered no application for this tool. Not a documented use, and a client's policies can refuse it.
    /// </summary>
    public const string ClientId = "1950a258-227b-4e31-a9cf-717495945fc2";

    /// <summary>Any work or school directory: the one of the account.</summary>
    public const string Tenant = "organizations";

    /// <summary>The application of Dynamics 365 in every directory: an environment in the cloud signs in with it.</summary>
    public const string DynamicsApplicationId = "00000015-0000-0000-c000-000000000000";
}
