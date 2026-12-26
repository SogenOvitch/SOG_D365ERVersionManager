using CommunityToolkit.Mvvm.ComponentModel;
using D365ERVersionManager.Core.Configurations;
using D365ERVersionManager.Core.Service;

namespace D365ERVersionManager.Core.ViewModels;

/// <summary>A version of a configuration, in the grid.</summary>
public sealed partial class VersionViewModel(ConfigurationViewModel configuration, ErConfigurationVersion version, DownloadState download)
    : ObservableObject
{
    public ConfigurationViewModel Configuration { get; } = configuration;

    public ErConfigurationVersion Version { get; } = version;

    public string Title => $"{Version.Name} {Version.PublicVersionNumber}";

    /// <summary>Only what D365 exports can be ticked.</summary>
    public bool CanTick => Version.CanExport;

    /// <summary>null for an empty date.</summary>
    public DateTime? Date => Version.VersionDateTime.Year <= 1900 ? null : Version.VersionDateTime.ToLocalTime();

    /// <summary>The version of the parent it is based on.</summary>
    public string BasedOn { get; internal set; } = string.Empty;

    [ObservableProperty]
    public partial DownloadState Download { get; set; } = download;

    public bool IsTicked
    {
        get;
        set
        {
            if (SetProperty(ref field, value && CanTick)) Configuration.OnTicked();
        }
    }
}
