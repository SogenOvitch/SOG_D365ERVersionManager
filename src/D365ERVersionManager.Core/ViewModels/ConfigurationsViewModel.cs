using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using D365ERVersionManager.Core.Clients;
using D365ERVersionManager.Core.Configurations;
using D365ERVersionManager.Core.Service;
using D365KnowledgeBase.ERCore;
using WpfKit.Search;

namespace D365ERVersionManager.Core.ViewModels;

/// <summary>The configurations of an environment as last listed, what is ticked in them, and the filters of the next list.</summary>
public sealed partial class ConfigurationsViewModel : ObservableObject
{
    private readonly EnvironmentProfile _profile;
    private readonly string _filesRoot;
    private readonly Action _changed;
    private EnvironmentFiles? _files;
    private Dictionary<Guid, ConfigurationViewModel> _byGuid = [];
    private bool _loading;

    public ConfigurationsViewModel(EnvironmentProfile profile, string filesRoot, Action changed)
    {
        _profile = profile;
        _filesRoot = filesRoot;
        _changed = changed;
        Search = new TreeSearch<ConfigurationViewModel>(() => Roots, c => c.Children, c => c.Parent,
                                                        c => [c.Name, c.Kind, c.Vendor, c.Description]);
        Filters = [.. profile.Filters.Select(f => new FilterViewModel(f, SaveFilters))];
        Load();
    }

    public TreeSearch<ConfigurationViewModel> Search { get; }

    public ObservableCollection<FilterViewModel> Filters { get; }

    [ObservableProperty]
    public partial IReadOnlyList<ConfigurationViewModel> Roots { get; private set; } = [];

    [ObservableProperty]
    public partial ConfigurationViewModel? Selected { get; set; }

    /// <summary>When the list was read, and what it holds.</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    /// <summary>The files of the environment; null while it has no address.</summary>
    public EnvironmentFiles? Files => _files;

    public int TickedCount => Ticked.Count();

    /// <summary>In the order of the tree.</summary>
    public IEnumerable<VersionViewModel> Ticked => Roots.SelectMany(WithChildren).SelectMany(c => c.Versions).Where(v => v.IsTicked);

    /// <summary>Reads the last list of the environment, for its address of now.</summary>
    public void Load()
    {
        _files = _profile.Url.Length == 0 ? null : new EnvironmentFiles(_filesRoot, _profile.Url);
        Show(_files?.LoadList());
    }

    /// <summary>Shows a new list and keeps it for the next start. What was ticked, closed or selected stays so.</summary>
    public void Take(VersionList list)
    {
        Show(list);
        _files!.SaveList(list);
    }

    /// <exception cref="FormatException">A filter cannot be read.</exception>
    public IReadOnlyList<ErVersionFilter> FiltersToSend() => [.. _profile.Filters.Select(f => f.ToService())];

    internal DownloadState StateOf(ErConfigurationVersion version) => _files?.StateOf(version) ?? DownloadState.None;

    internal void OnTicked()
    {
        if (!_loading) OnPropertyChanged(nameof(TickedCount));
    }

    [RelayCommand]
    private void AddFilter() => Filters.Add(new FilterViewModel(new ErVersionFilter(ErVersionFilter.Fields[0], string.Empty), SaveFilters));

    [RelayCommand]
    private void RemoveFilter(FilterViewModel filter)
    {
        Filters.Remove(filter);
        SaveFilters();
    }

    [RelayCommand]
    private void UntickAll()
    {
        foreach (VersionViewModel version in Ticked.ToArray()) version.IsTicked = false;
    }

    private void SaveFilters()
    {
        _profile.Filters = [.. Filters.Select(f => f.Filter).Where(f => f.Range.Length > 0)];
        _changed();
    }

    private void Show(VersionList? list)
    {
        Dictionary<Guid, ConfigurationViewModel> before = _byGuid;
        Guid? selected = Selected?.Guid;

        _loading = true;
        _byGuid = (list?.Versions ?? []).GroupBy(v => v.ConfigurationGuid).ToDictionary(g => g.Key, g => new ConfigurationViewModel(this, g));
        foreach (ConfigurationViewModel configuration in _byGuid.Values)
        {
            FindParent(configuration);
            if (!before.TryGetValue(configuration.Guid, out ConfigurationViewModel? old)) continue;
            configuration.IsExpanded = old.IsExpanded;
            HashSet<int> ticked = [.. old.Versions.Where(v => v.IsTicked).Select(v => v.Version.VersionNumber)];
            foreach (VersionViewModel version in configuration.Versions) version.IsTicked = ticked.Contains(version.Version.VersionNumber);
        }
        foreach (IGrouping<ConfigurationViewModel, ConfigurationViewModel> siblings in
                 _byGuid.Values.Where(c => c.Parent is not null).GroupBy(c => c.Parent!)) siblings.Key.Children = Sort(siblings);
        Roots = Sort(_byGuid.Values.Where(c => c.Parent is null));
        _loading = false;

        Selected = selected is { } guid ? _byGuid.GetValueOrDefault(guid) : null;
        if (Selected is not null) Selected.IsSelected = true;
        Summary = list is null
            ? "Not synced yet"
            : $"{_byGuid.Count} configurations, {list.Versions.Count} versions{(list.Filters.Count > 0 ? ", filtered" : "")}, synced {list.SyncedAt.ToLocalTime():g}";
        OnPropertyChanged(nameof(TickedCount));
        Search.TreeChanged();
    }

    /// <summary>The parent is the one of the latest version: an older version can be based on another configuration.</summary>
    private void FindParent(ConfigurationViewModel configuration)
    {
        foreach (VersionViewModel version in configuration.Versions)
        {
            ErConfigurationVersion v = version.Version;
            if (v.ParentGuid == Guid.Empty) continue;
            VersionViewModel? parent = _byGuid.GetValueOrDefault(v.ParentGuid)?.Versions.FirstOrDefault(p => p.Version.VersionNumber == v.ParentVersionNumber);
            version.BasedOn = $"{v.ParentName} {parent?.Version.PublicVersionNumber ?? $"(internal version {v.ParentVersionNumber})"}";
        }

        ErConfigurationVersion latest = configuration.Versions[0].Version;
        if (latest.ParentGuid == Guid.Empty) return;
        ConfigurationViewModel? found = _byGuid.GetValueOrDefault(latest.ParentGuid);
        if (found is null) configuration.MissingParent = latest.ParentName;
        // A loop would hide its configurations: cut it
        for (ConfigurationViewModel? above = found; above is not null; above = above.Parent)
            if (above == configuration) return;
        configuration.Parent = found;
    }

    private static ConfigurationViewModel[] Sort(IEnumerable<ConfigurationViewModel> configurations) =>
        [.. configurations.OrderBy(c => c.MainKind).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)];

    private static IEnumerable<ConfigurationViewModel> WithChildren(ConfigurationViewModel configuration) =>
        configuration.Children.SelectMany(WithChildren).Prepend(configuration);
}
