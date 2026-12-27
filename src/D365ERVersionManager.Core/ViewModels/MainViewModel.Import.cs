using System.Net;
using System.Xml;
using CommunityToolkit.Mvvm.Input;
using D365ERVersionManager.Core.Authentication;
using D365ERVersionManager.Core.Configurations;
using D365ERVersionManager.Core.Service;
using D365KnowledgeBase.ERCore;
using D365KnowledgeBase.ERParser;
using WpfKit.Status;

namespace D365ERVersionManager.Core.ViewModels;

/// <summary>The import: into the environment selected, what is ticked in the others.</summary>
public sealed partial class MainViewModel
{
    private bool CanImport => HasIdleEnvironment && SelectedEnvironment!.Import.ReadyCount > 0;

    private bool HasImportLog => SelectedEnvironment?.Configurations.Files is { } files && File.Exists(files.ImportLogPath);

    /// <summary>Orders the versions ticked in the other environments and checks them against this one. Imports nothing.</summary>
    [RelayCommand(CanExecute = nameof(HasIdleEnvironment), AllowConcurrentExecutions = true)]
    private async Task CheckImportAsync()
    {
        EnvironmentViewModel target = SelectedEnvironment!;
        target.Import.Show([]);
        // The same address twice in the list is the same environment
        (EnvironmentViewModel Environment, VersionViewModel Version)[] ticked =
            [.. Clients.SelectMany(c => c.Environments).Where(e => e.Profile.Url != target.Profile.Url)
                       .SelectMany(e => e.Configurations.Ticked.Select(v => (e, v)))];
        if (ticked.Length == 0)
        {
            ShowError($"Tick what to import into {target.Name} in the other environments, then check again.");
            return;
        }

        await RunAsync([target, .. ticked.Select(t => t.Environment).Distinct()], async cancellationToken =>
        {
            using ActivityTracker.Activity activity = Activities.Begin($"Connecting to {target.Name}...");
            ErEnvironmentInfo info = target.Info ?? await ReadInfoAsync(target, cancellationToken);
            if (!info.CanImport)
                throw new ErServiceException($"{info.UserId} may not import configurations into {target.Name}.", HttpStatusCode.Forbidden);
            IReadOnlyList<ErConfigurationVersion> there = await ListTargetAsync(target, activity, cancellationToken);

            Dictionary<ErImportCandidate, (VersionViewModel Version, string File)> sources = new(ReferenceEqualityComparer.Instance);
            foreach ((EnvironmentViewModel environment, VersionViewModel version) in ticked)
            {
                if (environment.Configurations.StateOf(version.Version) != DownloadState.Current)
                    await DownloadVersionAsync(environment, version, activity, string.Empty, cancellationToken);
                string file = environment.Configurations.Files!.XmlPath(version.Version);
                ErEnvelope export = await Task.Run(() => ReadExport(file), cancellationToken);
                if (!Guid.TryParse(export.SolutionId, out Guid guid) || guid != version.Version.ConfigurationGuid || export.VersionNumber != version.Version.VersionNumber)
                    throw new InvalidDataException($"{file} holds another version than {version.Title}: delete it, then check again.");
                sources.Add(new ErImportCandidate(version.Version)
                {
                    Source = $"{environment.Client.Name} {environment.Name}",
                    BasedOn = version.BasedOn,
                    Prerequisites = export.Prerequisites,
                }, (version, file));
            }

            target.Import.Show([.. ErImportPlan.Build(sources.Keys, there).Select((planned, index) =>
                new ImportStepViewModel(index + 1, planned, sources[planned.Candidate].Version, sources[planned.Candidate].File))]);
            int ready = target.Import.ReadyCount, blocked = target.Import.Steps.Count(s => s.State == ImportState.Blocked);
            Show($"{target.Name}: {ready} ready to import, {blocked} blocked, {ticked.Length - ready - blocked} already there. Nothing is imported yet.");
        });
    }

    /// <summary>Imports what the check found ready, after a confirmation.</summary>
    [RelayCommand(CanExecute = nameof(CanImport), AllowConcurrentExecutions = true)]
    private Task ImportAsync() => RunAsync(async (target, cancellationToken) =>
    {
        if (target is { IsProduction: true, AllowImport: false })
        {
            ShowError($"{target.Name} is a production environment: allow imports on its Connection page first.");
            return;
        }

        using ActivityTracker.Activity activity = Activities.Begin($"Connecting to {target.Name}...");
        ErEnvironmentInfo info = target.Info ?? await ReadInfoAsync(target, cancellationToken);
        IReadOnlyList<ErConfigurationVersion> there = await ListTargetAsync(target, activity, cancellationToken);
        if (!IsStillAsChecked(target, there)) return;

        ImportStepViewModel[] steps = [.. target.Import.Steps.Where(s => s.State == ImportState.Ready)];
        if (!Confirm(QuestionFor(target, steps))) return;

        await ImportStepsAsync(target, there, steps, activity, cancellationToken);
        string? unread = await ConfirmWithListAsync(target, steps, activity);
        string? unlogged = LogImport(target, info, steps);

        int Count(ImportState state) => steps.Count(s => s.State == state);
        string outcome = $"{target.Name}: {Count(ImportState.Imported)} of {steps.Length} imported"
                         + (Count(ImportState.Failed) is > 0 and var failed ? $", {failed} failed" : "")
                         + (Count(ImportState.Skipped) is > 0 and var skipped ? $", {skipped} not tried" : "")
                         + (Count(ImportState.Unknown) is > 0 and var unknown ? $", {unknown} unknown: look in D365 before importing again" : "") + ".";
        if (Count(ImportState.Imported) == steps.Length && unread is null && unlogged is null) Show(outcome);
        else ShowError(string.Join(' ', new[] { outcome, unread, unlogged }.Where(t => t is not null)));
    });

    [RelayCommand(CanExecute = nameof(HasImportLog))]
    private void OpenImportLog() => ShowFolder(SelectedEnvironment!.Configurations.Files!.ImportLogPath);

    /// <summary>
    /// Time went by since the check, and someone can have worked in the draft an import deletes: what differs now is shown
    /// again instead of imported.
    /// </summary>
    private bool IsStillAsChecked(EnvironmentViewModel target, IReadOnlyList<ErConfigurationVersion> there)
    {
        IReadOnlyList<ImportStepViewModel> before = target.Import.Steps;
        IReadOnlyList<ErPlannedImport> now = ErImportPlan.Build(before.Select(s => s.Candidate), there);
        if (now.Zip(before).All(pair => IsSame(pair.First, pair.Second.Planned))) return true;

        target.Import.Show([.. now.Select((planned, index) =>
        {
            ImportStepViewModel same = before.First(s => ReferenceEquals(s.Candidate, planned.Candidate));
            return new ImportStepViewModel(index + 1, planned, same.Version, same.File);
        })]);
        ShowError($"{target.Name} changed since the check, nothing was imported: look at the list again.");
        return false;
    }

    private static bool IsSame(ErPlannedImport now, ErPlannedImport before) =>
        ReferenceEquals(now.Candidate, before.Candidate) && now.Check == before.Check && now.Note == before.Note
        && now.LostDraft?.ModifiedDateTime == before.LostDraft?.ModifiedDateTime;

    /// <exception cref="InvalidDataException">The file is not XML.</exception>
    private static ErEnvelope ReadExport(string file)
    {
        try
        {
            return ErEnvelopeReader.Read(file);
        }
        catch (XmlException exception)
        {
            throw new InvalidDataException($"{file} cannot be read: {exception.Message}", exception);
        }
    }

    private static string QuestionFor(EnvironmentViewModel target, IReadOnlyCollection<ImportStepViewModel> steps)
    {
        string kind = target.IsProduction ? "the PRODUCTION environment" : "the environment";
        ErConfigurationVersion[] drafts = [.. steps.Select(s => s.Planned.LostDraft).OfType<ErConfigurationVersion>()];
        const int shown = 10;
        string lost = drafts.Length == 0 ? "" :
            $"\n\nD365 deletes {drafts.Length} draft(s) there, with any change not completed yet:\n"
            + string.Join("\n", drafts.Take(shown).Select(d => $"- {d.Name} {d.PublicVersionNumber}"))
            + (drafts.Length > shown ? $"\n- and {drafts.Length - shown} more, see the list" : "");
        return $"Import {steps.Count} version(s) into {kind} '{target.Name}' of {target.Client.Name}?{lost}";
    }

    /// <summary>One after the other. Cancelling stops before the next one: D365 finishes the one it received.</summary>
    private async Task ImportStepsAsync(EnvironmentViewModel target, IReadOnlyList<ErConfigurationVersion> before, IReadOnlyList<ImportStepViewModel> steps,
                                        ActivityTracker.Activity activity, CancellationToken cancellationToken)
    {
        var there = new ErInstalledVersions(before);
        string? stopped = null;
        for (int i = 0; i < steps.Count; i++)
        {
            ImportStepViewModel step = steps[i];
            if (cancellationToken.IsCancellationRequested) stopped ??= "Cancelled before this one.";
            if ((stopped ?? there.FindMissing(step.Candidate)) is { } reason)
            {
                step.Set(ImportState.Skipped, reason);
                continue;
            }

            activity.Text = $"Importing {i + 1} of {steps.Count} into {target.Name}: {step.Candidate.Version.Title}";
            step.Set(ImportState.Running, step.Note);
            try
            {
                byte[] xml = await File.ReadAllBytesAsync(step.File, CancellationToken.None);
                ErImportResult result = await _service.ImportVersionAsync(target.Client.Profile, target.Profile, xml, CancellationToken.None);
                step.Set(result.Success ? ImportState.Imported : ImportState.Failed, string.Join(' ', result.Messages));
                if (result.Success) there.Add(step.Candidate.Version);
            }
            catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or ErServiceException
                                                  or SignInException or IOException or UnauthorizedAccessException)
            {
                // It can have been imported all the same: the list tells, once read again
                step.Set(ImportState.Unknown, exception.Message);
                stopped = $"Stopped after {step.Candidate.Version.Title}.";
            }
        }
    }

    /// <summary>What the environment lists has the last word, over what it answered.</summary>
    /// <returns>Why the list could not be read, or null.</returns>
    private async Task<string?> ConfirmWithListAsync(EnvironmentViewModel target, IReadOnlyList<ImportStepViewModel> steps, ActivityTracker.Activity activity)
    {
        string? error = null;
        try
        {
            var there = new ErInstalledVersions(await ListTargetAsync(target, activity, CancellationToken.None));
            foreach (ImportStepViewModel step in steps.Where(s => s.State is ImportState.Imported or ImportState.Unknown))
            {
                bool listed = there.Find(step.Candidate.Version.ConfigurationGuid, step.Candidate.Version.VersionNumber) is not null;
                if (listed && step.State == ImportState.Unknown) step.Set(ImportState.Imported, $"{step.Note} It is in the environment.");
                if (!listed && step.State == ImportState.Imported) step.Set(ImportState.Failed, $"D365 does not list it after the import. {step.Note}");
                // Not listed and no answer: D365 can still be at it, so it stays unknown
            }

            if (target.Profile.Filters.Count > 0) await ListAsync(target, activity, CancellationToken.None);
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or ErServiceException
                                              or SignInException or FormatException or IOException or UnauthorizedAccessException)
        {
            error = $"The versions could not be listed after it: {exception.Message}";
        }

        foreach (ImportStepViewModel step in steps.Where(s => s.State == ImportState.Imported)) step.Version.IsTicked = false;
        target.Import.OnStatesChanged();
        return error;
    }

    /// <returns>Why the log could not be written, or null.</returns>
    private string? LogImport(EnvironmentViewModel target, ErEnvironmentInfo info, IEnumerable<ImportStepViewModel> steps)
    {
        try
        {
            string time = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss'Z'");
            foreach (ImportStepViewModel step in steps)
            {
                ErImportCandidate candidate = step.Candidate;
                string line = string.Join('\t', time, info.UserId, step.StateText, candidate.Version.Title, $"{candidate.Version.ConfigurationGuid},{candidate.Version.VersionNumber}",
                                          $"from {candidate.Source}", step.Planned.LostDraft is null ? "" : step.Planned.Note, step.Note);
                target.Configurations.Files!.LogImport(line.ReplaceLineEndings(" "));
            }
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"The log could not be written: {exception.Message}";
        }
        finally
        {
            OpenImportLogCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>Every version there: a filter must not hide what an import meets. A filtered list on screen stays as it is.</summary>
    private async Task<IReadOnlyList<ErConfigurationVersion>> ListTargetAsync(EnvironmentViewModel target, ActivityTracker.Activity activity,
                                                                              CancellationToken cancellationToken)
    {
        activity.Text = $"Listing the configurations of {target.Name}...";
        IReadOnlyList<ErConfigurationVersion> versions = await _service.GetVersionsAsync(target.Client.Profile, target.Profile, [], cancellationToken);
        if (target.Profile.Filters.Count == 0) target.Configurations.Take(new VersionList(DateTime.UtcNow, [], versions));
        return versions;
    }
}
