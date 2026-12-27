using D365ERVersionManager.Core.Configurations;
using D365ERVersionManager.Core.Service;
using D365KnowledgeBase.ERCore;

namespace D365ERVersionManager.Tests;

public sealed class EnvironmentFilesTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private EnvironmentFiles Files(string host = "contoso.operations.dynamics.com") => new(_folder.Path, $"https://{host}");

    [Fact]
    public void AListComesBackAsItWasSaved()
    {
        ErConfigurationVersion version = Versions.Of(Versions.Mapping, 2);
        var list = new VersionList(new DateTime(2026, 2, 1, 8, 0, 0, DateTimeKind.Utc), [new ErVersionFilter("Name", "Inv*")], [version]);
        Files().SaveList(list);

        VersionList read = Files().LoadList()!;
        Assert.Equal((list.SyncedAt, DateTimeKind.Utc), (read.SyncedAt, read.SyncedAt.Kind));
        Assert.Equal(list.Filters, read.Filters);
        Assert.Equivalent(list.Versions, read.Versions, strict: true);
        // By name, as the environment sends it
        Assert.Contains("\"Status\": \"Completed\"", File.ReadAllText(Directory.GetFiles(_folder.Path, "versions.json", SearchOption.AllDirectories).Single()));
        Assert.Null(Files("other.dynamics.com").LoadList());
    }

    [Fact]
    public void AnUnreadableListIsNoList()
    {
        Files().SaveList(new VersionList(DateTime.UtcNow, [], []));
        File.WriteAllText(Directory.GetFiles(_folder.Path, "versions.json", SearchOption.AllDirectories).Single(), "{");
        Assert.Null(Files().LoadList());
    }

    [Fact]
    public void ADownloadIsOutdatedOnceTheVersionChanged()
    {
        ErConfigurationVersion version = Versions.Of(Versions.Model, 1);
        Assert.Equal(DownloadState.None, Files().StateOf(version));
        Files().SaveXml(version, [1, 2, 3]);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Files().XmlPath(version)));
        Assert.Equal(DownloadState.Current, Files().StateOf(version));
        Assert.Equal(DownloadState.Outdated, Files().StateOf(version.With(v => v.ModifiedDateTime = v.ModifiedDateTime.AddDays(1))));
        Assert.Equal(DownloadState.None, Files().StateOf(Versions.Of(Versions.Model, 2)));
    }

    [Theory]
    [InlineData(@"..\..\Invoice: a/b?")]
    [InlineData("A name much longer than Windows takes 0123456789 0123456789 0123456789 0123456789 0123456789 0123456789 0123456789 0123456789")]
    public void AnyNameMakesAFileInTheFolder(string name)
    {
        ErConfigurationVersion version = Versions.Of(Versions.Model, 1).With(v => v.Name = name);
        Files().SaveXml(version, [1]);
        Assert.Single(Directory.GetFiles(Files().XmlFolder));
    }

    [Fact]
    public void TwoConfigurationsOfOneNameHaveTheirOwnFiles() =>
        Assert.NotEqual(Files().XmlPath(Versions.Of(Versions.Model, 1)),
                        Files().XmlPath(Versions.Of(Versions.Model, 1).With(v => v.ConfigurationGuid = Versions.Format)));

    [Fact]
    public void AVersionWithoutADateIsKept()
    {
        ErConfigurationVersion version = Versions.Of(Versions.Model, 1).With(v => v.ModifiedDateTime = default);
        Files().SaveXml(version, [1]);
        Assert.Equal(DownloadState.Current, Files().StateOf(version));
    }
}
