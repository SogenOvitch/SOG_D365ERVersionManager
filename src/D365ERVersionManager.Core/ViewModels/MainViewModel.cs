using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using D365ERVersionManager.Core.Authentication;
using D365ERVersionManager.Core.Clients;
using D365ERVersionManager.Core.Configurations;
using D365KnowledgeBase.SignIn;
using D365ERVersionManager.Core.Service;
using D365KnowledgeBase.ERCore;
using WpfKit.Companions;
using WpfKit.Status;

namespace D365ERVersionManager.Core.ViewModels;

/// <summary>The clients, their environments, and what is done with them. The import is in a file of its own.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private const string AnalyzerName = "D365ERAnalyzer";
    private const string DiffToolName = "D365ERDiffTool";

    private readonly IClientCatalogStore _store;
    private readonly ITokenProvider _tokens;
    private readonly ErServiceClient _service;
    private readonly EnvironmentProbe _probe;
    private readonly string _filesRoot;

    /// <param name="store">The clients.</param>
    /// <param name="tokens">The sign-in.</param>
    /// <param name="service">The calls to SOG_ER.</param>
    /// <param name="probe">Finds how an environment signs in.</param>
    /// <param name="filesRoot">The folder of the lists and of the XML downloaded.</param>
    public MainViewModel(IClientCatalogStore store, ITokenProvider tokens, ErServiceClient service, EnvironmentProbe probe,
                         string filesRoot)
    {
        _store = store;
        _tokens = tokens;
        _service = service;
        _probe = probe;
        _filesRoot = filesRoot;
        Clients = [.. store.Catalog.Clients.Select(c => new ClientViewModel(c, filesRoot, Save))];
        if (store.LoadError is { } error) ShowError(error);
    }

    public ObservableCollection<ClientViewModel> Clients { get; }

    public ActivityTracker Activities { get; } = new();

    /// <summary>Asks the user before something is removed or imported; the window sets it. Without it, nothing is.</summary>
    public Func<string, bool> Confirm { get; set; } = _ => false;

    /// <summary>Shows a folder, or a file, to the user; the window sets it.</summary>
    public Action<string> ShowFolder { get; set; } = _ => { };

    /// <summary>Where D365ERAnalyzer and D365ERDiffTool, or shortcuts to them, are looked for.</summary>
    public IReadOnlyList<string> ToolFolders { get; init; } = CompanionTool.SearchFolders();

    /// <summary>Starts another tool.</summary>
    public Action<ProcessStartInfo> StartTool { get; init; } = start => Process.Start(start)?.Dispose();

    /// <summary>The client or the environment selected in the tree.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedClient), nameof(SelectedEnvironment))]
    [NotifyCanExecuteChangedFor(nameof(AddEnvironmentCommand), nameof(RemoveCommand), nameof(ConnectCommand), nameof(DetectCommand),
                                nameof(SyncCommand), nameof(DownloadCommand), nameof(AnalyzeCommand), nameof(CompareCommand),
                                nameof(CancelCommand), nameof(OpenFolderCommand), nameof(SignOutCommand), nameof(CheckImportCommand),
                                nameof(ImportCommand), nameof(OpenImportLogCommand))]
    public partial object? SelectedItem { get; set; }

    public EnvironmentViewModel? SelectedEnvironment => SelectedItem as EnvironmentViewModel;

    /// <summary>The client selected, or the one of the environment selected.</summary>
    public ClientViewModel? SelectedClient => SelectedItem as ClientViewModel ?? SelectedEnvironment?.Client;

    /// <summary>What the last action did, or why it failed.</summary>
    [ObservableProperty]
    public partial string Message { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsError { get; private set; }

    private bool HasClient => SelectedClient is not null;

    private bool HasIdleEnvironment => SelectedEnvironment is { IsBusy: false };

    private bool HasBusyEnvironment => SelectedEnvironment is { IsBusy: true };

    private bool HasFolder => SelectedEnvironment?.Configurations.Files is not null;

    private bool CanDownload => HasIdleEnvironment && SelectedEnvironment!.Configurations.TickedCount > 0;

    private bool HasAccount => SelectedClient?.UserName is not null;

    [RelayCommand]
    private void AddClient()
    {
        var profile = new ClientProfile { Name = "New client" };
        var client = new ClientViewModel(profile, _filesRoot, Save);
        _store.Catalog.Clients.Add(profile);
        Clients.Add(client);
        Save();
        SelectedItem = client;
    }

    [RelayCommand(CanExecute = nameof(HasClient))]
    private void AddEnvironment() =>
        SelectedItem = SelectedClient!.AddEnvironment(new EnvironmentProfile { Name = "New environment" });

    [RelayCommand(CanExecute = nameof(HasClient))]
    private void Remove()
    {
        if (SelectedEnvironment is { } environment)
        {
            if (!Confirm($"Remove the environment '{environment.Name}' of {environment.Client.Name} from the list?")) return;
            environment.Client.RemoveEnvironment(environment);
            SelectedItem = environment.Client;
        }
        else if (SelectedClient is { } client)
        {
            if (!Confirm($"Remove the client '{client.Name}' and its {client.Environments.Count} environment(s) from the list?")) return;
            _store.Catalog.Clients.Remove(client.Profile);
            Clients.Remove(client);
            Save();
            SelectedItem = null;
        }
    }

    /// <summary>Signs in when needed, and asks the environment who it is.</summary>
    [RelayCommand(CanExecute = nameof(HasIdleEnvironment), AllowConcurrentExecutions = true)]
    private Task ConnectAsync() => RunAsync(async (environment, cancellationToken) =>
    {
        using ActivityTracker.Activity activity = Activities.Begin($"Connecting to {environment.Name}...");
        ErEnvironmentInfo info = await ReadInfoAsync(environment, cancellationToken);
        Show($"Connected to {environment.Name} as {info.UserId}.");
    });

    /// <summary>Lists the configurations of the environment, within its filters.</summary>
    [RelayCommand(CanExecute = nameof(HasIdleEnvironment), AllowConcurrentExecutions = true)]
    private Task SyncAsync() => RunAsync(async (environment, cancellationToken) =>
    {
        // First: a filter that cannot be read is not worth a sign-in
        _ = environment.Configurations.FiltersToSend();
        using ActivityTracker.Activity activity = Activities.Begin($"Connecting to {environment.Name}...");
        if (!environment.IsConnected) await ReadInfoAsync(environment, cancellationToken);

        int count = await ListAsync(environment, activity, cancellationToken);
        Show($"{environment.Name}: {count} versions listed.");
    });

    private async Task<int> ListAsync(EnvironmentViewModel environment, ActivityTracker.Activity activity, CancellationToken cancellationToken)
    {
        IReadOnlyList<ErVersionFilter> filters = environment.Configurations.FiltersToSend();
        activity.Text = $"Listing the configurations of {environment.Name}...";
        IReadOnlyList<ErConfigurationVersion> versions =
            await _service.GetVersionsAsync(environment.Client.Profile, environment.Profile, filters, cancellationToken);
        environment.Configurations.Take(new VersionList(DateTime.UtcNow, filters, versions));
        return versions.Count;
    }

    /// <summary>Downloads the XML of the versions ticked. One that fails stays ticked and does not stop the others.</summary>
    [RelayCommand(CanExecute = nameof(CanDownload), AllowConcurrentExecutions = true)]
    private Task DownloadAsync() => RunAsync(async (environment, cancellationToken) =>
    {
        using ActivityTracker.Activity activity = Activities.Begin($"Connecting to {environment.Name}...");
        VersionViewModel[] versions = [.. environment.Configurations.Ticked];
        List<string> failures = [];
        for (int i = 0; i < versions.Length; i++)
        {
            try
            {
                await DownloadVersionAsync(environment, versions[i], activity, $"{i + 1} of {versions.Length} ", cancellationToken);
                versions[i].IsTicked = false;
            }
            catch (ErServiceException exception) when (exception.Status is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound))
            {
                failures.Add($"{versions[i].Title}: {exception.Message}");
            }
        }

        if (failures.Count > 0)
            ShowError($"{failures.Count} of {versions.Length} not downloaded, still ticked. {string.Join(' ', failures)}");
        else
            Show($"{environment.Name}: {versions.Length} downloaded to {environment.Configurations.Files!.XmlFolder}");
    });

    /// <summary>Opens the versions ticked in D365ERAnalyzer, which shows a model, a model mapping and a format side by side.</summary>
    [RelayCommand(CanExecute = nameof(CanDownload), AllowConcurrentExecutions = true)]
    private async Task AnalyzeAsync()
    {
        EnvironmentViewModel environment = SelectedEnvironment!;
        VersionViewModel[] versions = [.. environment.Configurations.Ticked.OrderBy(v => v.Configuration.MainKind)];
        if (versions.GroupBy(v => v.Configuration.MainKind).Any(kind => kind.Count() > 1))
        {
            ShowError($"{AnalyzerName} shows one model, one model mapping and one format: tick at most one of each.");
            return;
        }
        await OpenInAsync(AnalyzerName, [.. versions.Select(v => (environment, v))]);
    }

    /// <summary>Compares two versions in D365ERDiffTool: both ticked here, or one here and one in another environment.</summary>
    [RelayCommand(CanExecute = nameof(CanDownload), AllowConcurrentExecutions = true)]
    private async Task CompareAsync()
    {
        (EnvironmentViewModel Environment, VersionViewModel Version)[] ticked =
            [.. Clients.SelectMany(c => c.Environments).SelectMany(e => e.Configurations.Ticked.Select(v => (e, v)))];
        (EnvironmentViewModel Environment, VersionViewModel Version)[] here = [.. ticked.Where(t => t.Environment == SelectedEnvironment)];
        if (here.Length == 2) ticked = here;
        if (ticked.Length != 2)
        {
            string counts = string.Join(", ", ticked.GroupBy(t => t.Environment).Select(g => $"{g.Count()} in {g.Key.Client.Name} {g.Key.Name}"));
            ShowError($"Compare takes two versions, both here or one here and one in another environment. Ticked: {counts}.");
            return;
        }

        // The older one on the left; between environments, their order in the list decides
        if (ticked[0].Version.Configuration.Guid == ticked[1].Version.Configuration.Guid)
            ticked = [.. ticked.OrderBy(t => t.Version.Version.VersionNumber)];
        await OpenInAsync(DiffToolName, ticked);
    }

    /// <summary>Opens versions in another tool; those not on disk, or outdated there, are downloaded first.</summary>
    private Task OpenInAsync(string tool, IReadOnlyList<(EnvironmentViewModel Environment, VersionViewModel Version)> versions) =>
        RunAsync([.. versions.Select(v => v.Environment).Distinct()], async cancellationToken =>
        {
            // First: a missing tool is not worth a download
            string path = CompanionTool.Find(tool, ToolFolders) ?? throw new FileNotFoundException(
                $"{tool}.exe, or a shortcut to it, is not in {string.Join(" nor in ", ToolFolders)}. Put one there, then try again.");

            using ActivityTracker.Activity activity = Activities.Begin($"Opening {tool}...");
            List<string> files = [];
            foreach ((EnvironmentViewModel environment, VersionViewModel version) in versions)
            {
                if (environment.Configurations.StateOf(version.Version) != DownloadState.Current)
                    await DownloadVersionAsync(environment, version, activity, string.Empty, cancellationToken);
                files.Add(environment.Configurations.Files!.XmlPath(version.Version));
            }

            StartTool(CompanionTool.StartInfo(path, files));
            Show($"Opened in {tool}: {string.Join(", ", versions.Select(v => $"{v.Version.Title} ({v.Environment.Name})"))}.");
        });

    /// <param name="progress">Which one it is of how many; empty for one alone.</param>
    private async Task DownloadVersionAsync(EnvironmentViewModel environment, VersionViewModel version, ActivityTracker.Activity activity,
                                            string progress, CancellationToken cancellationToken)
    {
        ErEnvironmentInfo info = environment.Info ?? await ReadInfoAsync(environment, cancellationToken);
        if (!info.CanExport)
            throw new ErServiceException($"{info.UserId} may not export configurations from {environment.Name}.", HttpStatusCode.Forbidden);

        activity.Text = $"Downloading {progress}from {environment.Name}: {version.Title}";
        byte[] xml = await _service.ExportVersionAsync(environment.Client.Profile, environment.Profile, version.Configuration.Guid,
                                                       version.Version.VersionNumber, cancellationToken);
        environment.Configurations.Files!.SaveXml(version.Version, xml);
        version.Download = DownloadState.Current;
    }

    /// <summary>Stops what runs on the environment selected.</summary>
    [RelayCommand(CanExecute = nameof(HasBusyEnvironment))]
    private void Cancel() => SelectedEnvironment!.Running?.Cancel();

    [RelayCommand(CanExecute = nameof(HasFolder))]
    private void OpenFolder()
    {
        string folder = SelectedEnvironment!.Configurations.Files!.XmlFolder;
        try
        {
            Directory.CreateDirectory(folder);
            ShowFolder(folder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ShowError(exception.Message);
        }
    }

    /// <summary>Reads the directory and the token resource from the environment's own sign-in page.</summary>
    [RelayCommand(CanExecute = nameof(HasIdleEnvironment), AllowConcurrentExecutions = true)]
    private Task DetectAsync() => RunAsync(async (environment, cancellationToken) =>
    {
        using ActivityTracker.Activity activity = Activities.Begin($"Asking {environment.Name} how it signs in...");
        EnvironmentSignIn? signIn = await FillSignInAsync(environment, cancellationToken);
        if (signIn is null)
            ShowError($"{environment.Name} does not send to a Microsoft sign-in page: enter the directory yourself.");
        else
            Show($"{environment.Name} signs in with the directory {signIn.Tenant ?? "of the account"}.");
    });

    [RelayCommand(CanExecute = nameof(HasAccount))]
    private async Task SignOutAsync()
    {
        ClientViewModel client = SelectedClient!;
        // The account can serve another client of the list: its tokens stay then
        bool shared = Clients.Any(c => c != client && c.Profile.AccountId == client.Profile.AccountId && c.ApplicationId == client.ApplicationId);
        try
        {
            if (!shared && client.Profile.AccountId is not null) await _tokens.SignOutAsync(client.Profile);
            client.SetAccount(null, null);
            SignOutCommand.NotifyCanExecuteChanged();
            foreach (EnvironmentViewModel environment in client.Environments) environment.Info = null;
            Show($"{client.Name}: signed out.");
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
    }

    /// <summary>Fills what is empty; what was typed stays.</summary>
    private async Task<EnvironmentSignIn?> FillSignInAsync(EnvironmentViewModel environment, CancellationToken cancellationToken)
    {
        EnvironmentSignIn? signIn = await _probe.DetectAsync(environment.Profile.Url, cancellationToken);
        if (signIn is null) return null;
        if (environment.Client.TenantId.Length == 0 && signIn.Tenant is { } tenant) environment.Client.TenantId = tenant;
        if (environment.TokenResource.Length == 0) environment.TokenResource = signIn.TokenResource;
        return signIn;
    }

    private async Task<ErEnvironmentInfo> ReadInfoAsync(EnvironmentViewModel environment, CancellationToken cancellationToken)
    {
        environment.Info = null;
        if (environment.Client.TenantId.Length == 0) await FillSignInAsync(environment, cancellationToken);

        ServiceAnswer<ErEnvironmentInfo> answer = await _service.GetInfoAsync(environment.Client.Profile, environment.Profile, cancellationToken);
        environment.Client.SetAccount(answer.SignIn.AccountId, answer.SignIn.UserName);
        SignOutCommand.NotifyCanExecuteChanged();
        environment.Info = answer.Result;
        return answer.Result;
    }

    partial void OnSelectedItemChanged(object? oldValue, object? newValue)
    {
        if (oldValue is EnvironmentViewModel before) before.Configurations.PropertyChanged -= OnConfigurationsChanged;
        if (newValue is EnvironmentViewModel now) now.Configurations.PropertyChanged += OnConfigurationsChanged;
    }

    private void OnConfigurationsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ConfigurationsViewModel.TickedCount)) return;
        DownloadCommand.NotifyCanExecuteChanged();
        AnalyzeCommand.NotifyCanExecuteChanged();
        CompareCommand.NotifyCanExecuteChanged();
        OpenFolderCommand.NotifyCanExecuteChanged();     // raised for a new address too
        ImportCommand.NotifyCanExecuteChanged();
        OpenImportLogCommand.NotifyCanExecuteChanged();
    }

    /// <summary>One thing at a time on an environment; another one can be busy meanwhile.</summary>
    private void SetRunning(EnvironmentViewModel environment, CancellationTokenSource? running)
    {
        environment.Running = running;
        foreach (IRelayCommand command in (IRelayCommand[])[ConnectCommand, DetectCommand, SyncCommand, DownloadCommand, AnalyzeCommand,
                                                                   CompareCommand, CancelCommand, CheckImportCommand, ImportCommand])
            command.NotifyCanExecuteChanged();
    }

    private Task RunAsync(Func<EnvironmentViewModel, CancellationToken, Task> action)
    {
        EnvironmentViewModel environment = SelectedEnvironment!;
        return RunAsync([environment], cancellationToken => action(environment, cancellationToken));
    }

    private async Task RunAsync(IReadOnlyList<EnvironmentViewModel> environments, Func<CancellationToken, Task> action)
    {
        foreach (EnvironmentViewModel environment in environments)
        {
            if (environment.UrlError is not null || environment.Profile.Url.Length == 0)
            {
                ShowError($"{environment.Name} has no valid address yet.");
                return;
            }
            if (environment.IsBusy)
            {
                ShowError($"{environment.Name} is busy: wait for it, or cancel what it does.");
                return;
            }
        }

        string names = string.Join(" or ", environments.Select(e => e.Name));
        Show(string.Empty);
        using var running = new CancellationTokenSource();
        foreach (EnvironmentViewModel environment in environments) SetRunning(environment, running);
        try
        {
            await action(running.Token);
        }
        catch (OperationCanceledException exception) when (exception.InnerException is not TimeoutException)
        {
            Show("Cancelled.");
        }
        catch (OperationCanceledException)
        {
            ShowError($"{names} did not answer in time.");
        }
        catch (HttpRequestException exception)
        {
            ShowError($"{names} cannot be reached: {exception.Message}");
        }
        // After the filters: the files, and a tool that does not start
        catch (Exception exception) when (exception is SignInException or ErServiceException or FormatException or InvalidDataException
                                              or IOException or UnauthorizedAccessException or Win32Exception)
        {
            ShowError(exception.Message);
        }
        finally
        {
            foreach (EnvironmentViewModel environment in environments) SetRunning(environment, null);
        }
    }

    private void Save()
    {
        if (_store.Save() is { } error) ShowError($"The clients could not be saved: {error}");
    }

    private void Show(string message)
    {
        Message = message;
        IsError = false;
    }

    private void ShowError(string message)
    {
        Message = message;
        IsError = true;
    }
}
