using D365ERVersionManager.Core.Clients;
using D365ERVersionManager.Core.Configurations;
using D365ERVersionManager.Core.Service;
using D365ERVersionManager.Core.ViewModels;
using D365KnowledgeBase.ERCore;

namespace D365ERVersionManager.Tests;

public sealed class ConfigurationsViewModelTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly EnvironmentProfile _profile = new() { Url = "https://contoso.operations.dynamics.com" };
    private int _changes;

    public void Dispose() => _folder.Dispose();

    private ConfigurationsViewModel Create(params ErConfigurationVersion[] versions)
    {
        var configurations = new ConfigurationsViewModel(_profile, _folder.Path, () => _changes++);
        if (versions.Length > 0) configurations.Take(new VersionList(DateTime.UtcNow, [], versions));
        return configurations;
    }

    [Fact]
    public void TheTreeFollowsTheParents()
    {
        ConfigurationsViewModel configurations = Create(Versions.Of(Versions.Format, 1), Versions.Of(Versions.Model, 1),
                                                        Versions.Of(Versions.Mapping, 1), Versions.Of(Versions.Mapping, 2, ErVersionStatus.Draft));
        ConfigurationViewModel model = Assert.Single(configurations.Roots);
        // Mappings before formats, whatever their names
        Assert.Equal(["Invoice mapping", "A format"], model.Children.Select(c => c.Name));
        Assert.Equal(["1.2", "1.1"], model.Children[0].Versions.Select(v => v.Version.PublicVersionNumber));
        Assert.Equal("Invoice 1", model.Children[0].Versions[0].BasedOn);
    }

    [Fact]
    public void AParentLeftOutByAFilterIsNamed()
    {
        ConfigurationViewModel format = Assert.Single(Create(Versions.Of(Versions.Format, 1)).Roots);
        Assert.Equal("Invoice", format.MissingParent);
    }

    [Fact]
    public void ALoopHidesNothing()
    {
        ConfigurationsViewModel configurations = Create(
            Versions.Of(Versions.Model, 1).With(v => v.ParentGuid = Versions.Format), Versions.Of(Versions.Format, 1),
            Versions.Of(Versions.Mapping, 1).With(v => v.ParentGuid = Versions.Mapping));
        Assert.Equal(2, configurations.Roots.Count);
        Assert.Single(configurations.Roots, r => r.Children.Count == 1);
    }

    [Fact]
    public void TickingAConfigurationTicksItsLatestExportableVersion()
    {
        ConfigurationsViewModel configurations = Create(Versions.Of(Versions.Model, 1), Versions.Of(Versions.Model, 2), Versions.Of(Versions.Model, 3, ErVersionStatus.Draft));
        ConfigurationViewModel model = configurations.Roots[0];
        model.Versions[0].IsTicked = true;
        Assert.False(model.IsTicked);

        model.IsTicked = true;
        Assert.Equal(2, Assert.Single(configurations.Ticked).Version.VersionNumber);
        model.Versions[2].IsTicked = true;
        Assert.Equal(2, configurations.TickedCount);
        model.IsTicked = false;
        Assert.Equal(0, configurations.TickedCount);
    }

    [Fact]
    public void ANewListKeepsWhatTheUserDid()
    {
        ErConfigurationVersion[] versions = [Versions.Of(Versions.Model, 1), Versions.Of(Versions.Mapping, 1)];
        ConfigurationsViewModel configurations = Create(versions);
        configurations.Roots[0].IsExpanded = false;
        configurations.Roots[0].Children[0].IsTicked = true;
        configurations.Roots[0].IsSelected = true;

        configurations.Take(new VersionList(DateTime.UtcNow, [], [.. versions, Versions.Of(Versions.Mapping, 2)]));
        Assert.False(configurations.Roots[0].IsExpanded);
        Assert.Equal(1, Assert.Single(configurations.Ticked).Version.VersionNumber);
        Assert.Same(configurations.Roots[0], configurations.Selected);
    }

    [Fact]
    public void TheLastListIsThereAtTheNextStart()
    {
        Create(Versions.Of(Versions.Model, 1));
        Assert.Equal("Invoice", Assert.Single(Create().Roots).Name);

        _profile.Url = "https://other.dynamics.com";
        Assert.Empty(Create().Roots);
    }

    [Fact]
    public void FiltersAreKeptOnceTheyHaveARange()
    {
        ConfigurationsViewModel configurations = Create();
        configurations.AddFilterCommand.Execute(null);
        Assert.Empty(_profile.Filters);
        configurations.Filters[0].Field = "Status";
        configurations.Filters[0].Range = "Shared";
        Assert.Equal([new ErVersionFilter("Status", "Shared")], _profile.Filters);
        Assert.True(_changes > 0);
        Assert.Single(Create().Filters);

        configurations.RemoveFilterCommand.Execute(configurations.Filters[0]);
        Assert.Empty(_profile.Filters);
    }

    [Fact]
    public void AFormatWithItsOwnMappingIsAFormat()
    {
        ConfigurationsViewModel configurations = Create(Versions.Of(Versions.Model, 1), Versions.Of(Versions.Mapping, 1),
                                                        Versions.Of(Versions.Format, 1).With(v => v.HasModelMapping = true));
        Assert.Equal(["Invoice mapping", "A format"], configurations.Roots[0].Children.Select(c => c.Name));
    }

    [Fact]
    public void EveryTickCanBeClearedAtOnce()
    {
        ConfigurationsViewModel configurations = Create(Versions.Of(Versions.Model, 1), Versions.Of(Versions.Mapping, 1));
        configurations.Roots[0].IsTicked = configurations.Roots[0].Children[0].IsTicked = true;
        configurations.UntickAllCommand.Execute(null);
        Assert.Equal(0, configurations.TickedCount);
    }
}
