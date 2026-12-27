using D365KnowledgeBase.ERCore;
using D365KnowledgeBase.ERParser;

namespace D365ERVersionManager.Tests;

/// <summary>The rules of D365KnowledgeBase.ERCore, which has no tests of its own.</summary>
public sealed class ImportPlanTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private static ErImportCandidate Candidate(ErConfigurationVersion version, params ErPrerequisite[] prerequisites)
    {
        var group = new ErPrerequisiteGroup();
        group.Components.AddRange(prerequisites);
        return new ErImportCandidate(version) { Source = "Contoso Dev", BasedOn = "Invoice 1", Prerequisites = group };
    }

    private static ErPrerequisite Asks(Guid configuration, string version) =>
        new() { Type = ErPrerequisiteType.Configuration, Id = configuration.ToString("B"), Version = version };

    private static string[] Titles(IEnumerable<ErPlannedImport> plan) => [.. plan.Select(p => p.Candidate.Version.Title)];

    private static ErPlannedImport PlanOf(ErImportCandidate candidate, params ErConfigurationVersion[] installed) =>
        Assert.Single(ErImportPlan.Build([candidate], installed));

    [Fact]
    public void ModelsThenMappingsThenFormatsAndParentsFirst()
    {
        // Both names sort before the one they are based on
        ErConfigurationVersion model = Versions.Of(Versions.Mapping, 1).With(v =>
        {
            v.ConfigurationGuid = new("00000004-0000-0000-0000-000000000000");
            (v.Name, v.HasModel, v.HasModelMapping) = ("A derived model", true, false);
        });
        ErConfigurationVersion format = Versions.Of(Versions.Format, 1).With(v =>
        {
            v.ConfigurationGuid = new("00000005-0000-0000-0000-000000000000");
            (v.Name, v.ParentGuid, v.ParentVersionNumber) = ("A derived format", Versions.Format, 2);
        });
        IReadOnlyList<ErPlannedImport> plan = ErImportPlan.Build(
        [
            Candidate(format), Candidate(Versions.Of(Versions.Format, 2)), Candidate(Versions.Of(Versions.Format, 1)),
            Candidate(Versions.Of(Versions.Mapping, 1)), Candidate(model), Candidate(Versions.Of(Versions.Model, 1)),
        ], []);

        Assert.Equal(["Invoice 1", "A derived model 1.1", "Invoice mapping 1.1", "A format 1.1", "A format 1.2", "A derived format 1.1"], Titles(plan));
        Assert.All(plan, p => Assert.Equal(ErImportCheck.Ready, p.Check));
        Assert.Equal("New in the environment.", plan[0].Note);
    }

    [Fact]
    public void WhatAVersionAsksForGoesFirstWhateverItsKind()
    {
        IReadOnlyList<ErPlannedImport> plan = ErImportPlan.Build(
            [Candidate(Versions.Of(Versions.Model, 1), Asks(Versions.Format, "1")), Candidate(Versions.Of(Versions.Format, 1).With(v => v.ParentGuid = Guid.Empty))], []);
        Assert.Equal(["A format 1.1", "Invoice 1"], Titles(plan));
        Assert.All(plan, p => Assert.Equal(ErImportCheck.Ready, p.Check));
    }

    [Fact]
    public void AMissingParentBlocksWhatIsBasedOnIt()
    {
        ErPlannedImport planned = PlanOf(Candidate(Versions.Of(Versions.Format, 1)), Versions.Of(Versions.Model, 2));
        Assert.Equal((ErImportCheck.Blocked, "Based on Invoice 1, which is not there. Import it too, or first."), (planned.Check, planned.Note));
        Assert.Equal(ErImportCheck.Blocked, PlanOf(Candidate(Versions.Of(Versions.Format, 1)), Versions.Of(Versions.Model, 1, ErVersionStatus.Draft)).Check);
        Assert.Equal(ErImportCheck.Ready, PlanOf(Candidate(Versions.Of(Versions.Format, 1)), Versions.Of(Versions.Model, 1, ErVersionStatus.Discontinued)).Check);
    }

    [Fact]
    public void WhatIsBlockedBlocksWhatNeedsIt()
    {
        ErConfigurationVersion model = Versions.Of(Versions.Model, 1).With(v => (v.ParentGuid, v.ParentVersionNumber) = (Guid.NewGuid(), 7));
        Assert.All(ErImportPlan.Build([Candidate(model), Candidate(Versions.Of(Versions.Mapping, 1))], []), p => Assert.Equal(ErImportCheck.Blocked, p.Check));
    }

    [Theory]
    [InlineData("2", 2, ErVersionStatus.Completed, ErImportCheck.Ready)]
    [InlineData("2", 3, ErVersionStatus.Shared, ErImportCheck.Ready)]             // at least, not exactly
    [InlineData("2", 1, ErVersionStatus.Completed, ErImportCheck.Blocked)]
    [InlineData("2", 2, ErVersionStatus.Discontinued, ErImportCheck.Blocked)]     // D365 looks at the completed and shared ones only
    [InlineData("2", 2, ErVersionStatus.Draft, ErImportCheck.Blocked)]
    [InlineData("[5,7)", 1, ErVersionStatus.Completed, ErImportCheck.Ready)]      // a range is left to D365
    public void APrerequisiteIsAMinimum(string asked, int latest, ErVersionStatus status, ErImportCheck expected)
    {
        ErImportCandidate mapping = Candidate(Versions.Of(Versions.Mapping, 1).With(v => v.ParentGuid = Guid.Empty), Asks(Versions.Model, asked));
        Assert.Equal(expected, PlanOf(mapping, Versions.Of(Versions.Model, latest, status)).Check);
    }

    [Fact]
    public void OneOfAGroupIsEnough()
    {
        ErImportCandidate candidate = Candidate(Versions.Of(Versions.Model, 1), Asks(Versions.Format, "1"), Asks(Versions.Mapping, "1"));
        Assert.Equal(ErImportCheck.Blocked, PlanOf(candidate, Versions.Of(Versions.Mapping, 1)).Check);

        candidate.Prerequisites.IsOneOf = true;
        Assert.Equal(ErImportCheck.Ready, PlanOf(candidate, Versions.Of(Versions.Mapping, 1)).Check);
        Assert.Equal(ErImportCheck.Blocked, PlanOf(candidate).Check);

        // A build of D365 cannot be checked here: D365 has the last word
        candidate.Prerequisites.Components.Add(new ErPrerequisite { Id = "App", Version = "10.0.197" });
        Assert.Equal(ErImportCheck.Ready, PlanOf(candidate).Check);
    }

    [Fact]
    public void AVersionAlreadyThereIsLeftOut()
    {
        ErImportCandidate candidate = Candidate(Versions.Of(Versions.Model, 1));
        Assert.Equal(ErImportCheck.AlreadyThere, PlanOf(candidate, Versions.Of(Versions.Model, 1)).Check);

        ErPlannedImport other = PlanOf(candidate, Versions.Of(Versions.Model, 1).With(v => v.VersionDateTime = v.VersionDateTime.AddDays(1)));
        Assert.Equal(ErImportCheck.Blocked, other.Check);
        Assert.Contains("another version with this number", other.Note);
    }

    [Fact]
    public void TheDraftDeletedIsSaidOnce()
    {
        ErConfigurationVersion draft = Versions.Of(Versions.Model, 2, ErVersionStatus.Draft).With(v => v.ModifiedBy = "Admin");
        IReadOnlyList<ErPlannedImport> plan = ErImportPlan.Build([Candidate(Versions.Of(Versions.Model, 2)), Candidate(Versions.Of(Versions.Model, 3))],
                                                                 [Versions.Of(Versions.Model, 1), draft]);
        Assert.All(plan, p => Assert.Equal(ErImportCheck.Ready, p.Check));     // the number of a draft is free
        Assert.Equal([draft, null], plan.Select(p => p.LostDraft));
        Assert.StartsWith("Deletes the draft 2, last modified ", plan[0].Note);
        Assert.EndsWith(" by Admin.", plan[0].Note);
    }

    [Fact]
    public void TheSameVersionOfTwoEnvironmentsIsNotChosenForTheUser()
    {
        ErImportCandidate one = Candidate(Versions.Of(Versions.Model, 1)), other = Candidate(Versions.Of(Versions.Model, 1));
        other.Source = "Contoso Test";
        Assert.All(ErImportPlan.Build([one, other], []),
                   p => Assert.Equal((ErImportCheck.Blocked, "Chosen in Contoso Dev and in Contoso Test: keep one of them."), (p.Check, p.Note)));
    }

    [Fact]
    public void TheExportTellsWhatItIsAndNeeds()
    {
        string path = Path.Combine(_folder.Path, "a.xml");
        File.WriteAllText(path, """
            <?xml version="1.0" encoding="utf-8"?>
            <ERSolutionVersion DateTime="2025-09-28T14:56:21" Number="2" PublicVersionNumber="5.2" VersionStatus="1">
              <Prerequisites><ERPrerequisites><Contents.>
                <ERPrerequisiteGroup Name="Implementations"><Contents.>
                  <ERPrerequisiteComponent Id="{00000001-0000-0000-0000-000000000000}" IsImplementation="1" Type="4" Version="5" />
                  <ERPrerequisiteGroup Name="Nested" Type="1"><Contents.><ERPrerequisiteComponent Id="7998561" Type="2" Version="1" /></Contents.></ERPrerequisiteGroup>
                </Contents.></ERPrerequisiteGroup>
                <ERPrerequisiteGroup Name="Empty" Type="1" />
                <ERPrerequisiteGroup Name="Last"><Contents.><ERPrerequisiteComponent Id="App" Version="10.0.197" /></Contents.></ERPrerequisiteGroup>
              </Contents.></ERPrerequisites></Prerequisites>
              <Solution><ERSolution ID.="{00000002-0000-0000-0000-000000000000}" Name="Invoice mapping"><Vendor /></ERSolution></Solution>
              <Contents.><ERModelMappingVersion Number="9"><Mapping /></ERModelMappingVersion></Contents.>
            </ERSolutionVersion>
            """);
        ErEnvelope export = ErEnvelopeReader.Read(path);
        Assert.Equal((Versions.Mapping.ToString("B"), 2), (export.SolutionId, export.VersionNumber));
        Assert.Empty(export.Prerequisites.Components);
        Assert.Equal(["Implementations", "Empty", "Last"], export.Prerequisites.Groups.Select(g => g.Name));
        Assert.Equal([false, true, false], export.Prerequisites.Groups.Select(g => g.IsOneOf));

        ErPrerequisiteGroup first = export.Prerequisites.Groups[0];
        ErPrerequisite model = Assert.Single(first.Components);
        Assert.Equal((ErPrerequisiteType.Configuration, "5", true), (model.Type, model.Version, model.IsImplementation));
        Assert.Equal(ErPrerequisiteType.ApplicationUpdate, Assert.Single(Assert.Single(first.Groups).Components).Type);
        Assert.Equal(ErPrerequisiteType.Application, Assert.Single(export.Prerequisites.Groups[2].Components).Type);
    }
}
