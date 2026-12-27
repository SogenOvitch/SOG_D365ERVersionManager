using CommunityToolkit.Mvvm.ComponentModel;
using D365ERVersionManager.Core.Clients;
using D365ERVersionManager.Core.Service;
using D365KnowledgeBase.SignIn;

namespace D365ERVersionManager.Core.ViewModels;

/// <summary>An environment in the tree, and its form. Each change goes to the profile, then to the file.</summary>
public sealed partial class EnvironmentViewModel : ObservableObject
{
    private readonly Action _changed;

    public EnvironmentViewModel(ClientViewModel client, EnvironmentProfile profile, string filesRoot, Action changed)
    {
        Client = client;
        Profile = profile;
        Name = profile.Name;
        Url = profile.Url;
        TokenResource = profile.TokenResource;
        IsProduction = profile.IsProduction;
        AllowImport = profile.AllowImport;
        PageIndex = profile.Url.Length == 0 ? 2 : 0;
        Configurations = new ConfigurationsViewModel(profile, filesRoot, changed);
        _changed = changed;
    }

    public ClientViewModel Client { get; }

    public EnvironmentProfile Profile { get; }

    public ConfigurationsViewModel Configurations { get; }

    /// <summary>The import into this environment.</summary>
    public ImportViewModel Import { get; } = new();

    /// <summary>The page shown: 0 the configurations, 1 the import, 2 the connection.</summary>
    [ObservableProperty]
    public partial int PageIndex { get; set; }

    /// <summary>The environment is being asked something: its address must not change meanwhile.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>null when nothing runs.</summary>
    internal CancellationTokenSource? Running
    {
        get;
        set
        {
            field = value;
            IsBusy = value is not null;
        }
    }

    [ObservableProperty]
    public partial string Name { get; set; }

    /// <summary>As typed; the profile keeps the last address that could be read.</summary>
    [ObservableProperty]
    public partial string Url { get; set; }

    [ObservableProperty]
    public partial string? UrlError { get; private set; }

    [ObservableProperty]
    public partial string TokenResource { get; set; }

    [ObservableProperty]
    public partial bool IsProduction { get; set; }

    /// <summary>For a production environment: imports are refused without it.</summary>
    [ObservableProperty]
    public partial bool AllowImport { get; set; }

    /// <summary>The last answer of the environment; null until it answered, or since its address changed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnected))]
    public partial ErEnvironmentInfo? Info { get; set; }

    public bool IsConnected => Info is not null;

    partial void OnNameChanged(string value) => Update(() => Profile.Name = value.Trim());

    partial void OnUrlChanged(string value)
    {
        if (_changed is null) return;
        if (!EnvironmentUrl.TryNormalize(value, out string? url))
        {
            UrlError = "An https address is expected: https://contoso.operations.dynamics.com";
            return;
        }
        UrlError = null;
        if (url == Profile.Url)
        {
            Url = url;
            return;
        }
        Profile.Url = url;
        Info = null;
        Import.Show([]);
        Configurations.Load();
        _changed();
        Url = url;
    }

    partial void OnTokenResourceChanged(string value) => Update(() => Profile.TokenResource = value.Trim());

    partial void OnIsProductionChanged(bool value) => Update(() =>
    {
        Profile.IsProduction = value;
        AllowImport = false;       // given on purpose, each time it becomes one
    });

    partial void OnAllowImportChanged(bool value) => Update(() => Profile.AllowImport = value);

    private void Update(Action write)
    {
        if (_changed is null) return;
        write();
        _changed();
    }
}
