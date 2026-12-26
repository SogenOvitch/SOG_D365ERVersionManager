using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using D365ERVersionManager.Core.Clients;

namespace D365ERVersionManager.Core.ViewModels;

/// <summary>A client in the tree, and its form. Each change goes to the profile, then to the file.</summary>
public sealed partial class ClientViewModel : ObservableObject
{
    private readonly string _filesRoot;
    private readonly Action _changed;

    public ClientViewModel(ClientProfile profile, string filesRoot, Action changed)
    {
        Profile = profile;
        Name = profile.Name;
        TenantId = profile.TenantId;
        ApplicationId = profile.ApplicationId;
        SignInMethod = profile.SignInMethod;
        UserName = profile.UserName;
        Environments = [.. profile.Environments.Select(e => new EnvironmentViewModel(this, e, filesRoot, changed))];
        _filesRoot = filesRoot;
        _changed = changed;
    }

    public static IReadOnlyList<SignInMethod> SignInMethods { get; } = Enum.GetValues<SignInMethod>();

    public ClientProfile Profile { get; }

    public ObservableCollection<EnvironmentViewModel> Environments { get; }

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial string TenantId { get; set; }

    [ObservableProperty]
    public partial string ApplicationId { get; set; }

    [ObservableProperty]
    public partial SignInMethod SignInMethod { get; set; }

    /// <summary>The account signed in; null: none yet.</summary>
    [ObservableProperty]
    public partial string? UserName { get; private set; }

    public EnvironmentViewModel AddEnvironment(EnvironmentProfile profile)
    {
        var environment = new EnvironmentViewModel(this, profile, _filesRoot, _changed);
        Profile.Environments.Add(profile);
        Environments.Add(environment);
        _changed();
        return environment;
    }

    public void RemoveEnvironment(EnvironmentViewModel environment)
    {
        Profile.Environments.Remove(environment.Profile);
        Environments.Remove(environment);
        _changed();
    }

    public void SetAccount(string? accountId, string? userName)
    {
        if (Profile.AccountId == accountId && Profile.UserName == userName) return;
        Profile.AccountId = accountId;
        Profile.UserName = UserName = userName;
        _changed();
    }

    // The constructor assigns the properties before _changed: nothing is written back while a profile is read.
    partial void OnNameChanged(string value) => Update(() => Profile.Name = value.Trim());

    partial void OnTenantIdChanged(string value) => Update(() => Profile.TenantId = value.Trim());

    partial void OnApplicationIdChanged(string value) => Update(() => Profile.ApplicationId = value.Trim());

    partial void OnSignInMethodChanged(SignInMethod value) => Update(() => Profile.SignInMethod = value);

    private void Update(Action write)
    {
        if (_changed is null) return;
        write();
        _changed();
    }
}
