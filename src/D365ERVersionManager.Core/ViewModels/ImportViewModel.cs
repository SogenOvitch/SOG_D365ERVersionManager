using CommunityToolkit.Mvvm.ComponentModel;
using D365KnowledgeBase.ERCore;

namespace D365ERVersionManager.Core.ViewModels;

/// <summary>What was last checked for an import into an environment, and what became of it.</summary>
public sealed partial class ImportViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReadyCount))]
    public partial IReadOnlyList<ImportStepViewModel> Steps { get; private set; } = [];

    public int ReadyCount => Steps.Count(s => s.State == ImportState.Ready);

    internal void Show(IReadOnlyList<ImportStepViewModel> steps) => Steps = steps;

    internal void OnStatesChanged() => OnPropertyChanged(nameof(ReadyCount));
}

public enum ImportState
{
    Ready,
    AlreadyThere,
    Blocked,
    Running,
    Imported,
    Failed,

    /// <summary>Not tried: something before it failed, or the import was stopped.</summary>
    Skipped,

    /// <summary>D365 did not say, and could not be asked.</summary>
    Unknown,
}

/// <summary>A version in the list of an import.</summary>
public sealed partial class ImportStepViewModel(int number, ErPlannedImport planned, VersionViewModel version, string file) : ObservableObject
{
    /// <summary>Its place in the order, from 1.</summary>
    public int Number { get; } = number;

    public ErPlannedImport Planned { get; } = planned;

    public ErImportCandidate Candidate => Planned.Candidate;

    public string Kind => Candidate.Version.Contents;

    /// <summary>The version ticked in the environment it comes from.</summary>
    internal VersionViewModel Version { get; } = version;

    internal string File { get; } = file;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    public partial ImportState State { get; private set; } = planned.Check switch
    {
        ErImportCheck.Ready => ImportState.Ready,
        ErImportCheck.AlreadyThere => ImportState.AlreadyThere,
        _ => ImportState.Blocked,
    };

    public string StateText => State == ImportState.AlreadyThere ? "Already there" : State.ToString();

    [ObservableProperty]
    public partial string Note { get; private set; } = planned.Note;

    internal void Set(ImportState state, string note)
    {
        State = state;
        Note = note;
    }
}
