using CommunityToolkit.Mvvm.ComponentModel;
using D365ERVersionManager.Core.Service;
using WpfKit.Search;

namespace D365ERVersionManager.Core.ViewModels;

/// <summary>A configuration in the tree, below the one it is based on.</summary>
public sealed partial class ConfigurationViewModel : ObservableObject, ISearchableNode
{
    private readonly ConfigurationsViewModel _owner;

    internal ConfigurationViewModel(ConfigurationsViewModel owner, IEnumerable<ErConfigurationVersion> versions)
    {
        _owner = owner;
        Versions = [.. versions.OrderByDescending(v => v.VersionNumber).Select(v => new VersionViewModel(this, v, owner.StateOf(v)))];
    }

    public Guid Guid => Latest.ConfigurationGuid;

    public string Name => Latest.Name;

    public string Description => Latest.Description;

    public string Vendor => Latest.Vendor;

    /// <summary>What it holds: a model, a model mapping, a format, or several.</summary>
    public string Kind => string.Join(", ", new[]
    {
        Latest.HasModel ? "model" : null, Latest.HasModelMapping ? "model mapping" : null, Latest.HasFormat ? "format" : null,
    }.Where(k => k is not null));

    /// <summary>Models, then model mappings, then formats. A model or a format can carry its own mapping: it stays what it is.</summary>
    internal int Rank => Latest.HasModel ? 0 : Latest.HasFormat || !Latest.HasModelMapping ? 2 : 1;

    /// <summary>The latest first.</summary>
    public IReadOnlyList<VersionViewModel> Versions { get; }

    public ConfigurationViewModel? Parent { get; internal set; }

    public IReadOnlyList<ConfigurationViewModel> Children { get; internal set; } = [];

    /// <summary>The name of a parent that is not in the list: a filter left it out.</summary>
    public string? MissingParent { get; internal set; }

    public bool CanTick => Versions.Any(v => v.CanTick);

    /// <summary>Ticked when one of its versions is. Ticking it ticks the latest that can be exported; clearing it clears all.</summary>
    public bool IsTicked
    {
        get => Versions.Any(v => v.IsTicked);
        set
        {
            if (value == IsTicked) return;
            if (value)
            {
                if (Versions.FirstOrDefault(v => v.CanTick) is { } latest) latest.IsTicked = true;
            }
            else
            {
                foreach (VersionViewModel version in Versions) version.IsTicked = false;
            }
        }
    }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; } = true;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool IsMatch { get; set; }

    [ObservableProperty]
    public partial bool IsShown { get; set; } = true;

    private ErConfigurationVersion Latest => Versions[0].Version;

    partial void OnIsSelectedChanged(bool value)
    {
        if (value) _owner.Selected = this;
    }

    internal void OnTicked()
    {
        OnPropertyChanged(nameof(IsTicked));
        _owner.OnTicked();
    }
}
