using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using D365ERVersionManager.Core.Authentication;
using D365ERVersionManager.Core.Clients;
using D365ERVersionManager.Core.Configurations;
using D365ERVersionManager.Core.Service;
using D365ERVersionManager.Core.ViewModels;
using D365KnowledgeBase.SignIn;

namespace D365ERVersionManager.Tests;

/// <summary>Analyze and Compare, with two environments whose lists are already there.</summary>
public sealed class OpenInToolTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly FakeTokens _tokens = new();
    private readonly List<ProcessStartInfo> _started = [];
    private FakeEnvironment _http = new();

    public void Dispose() => _folder.Dispose();

    private MainViewModel Create(bool withTools = true, params Func<HttpResponseMessage>[] answers)
    {
        string tools = Directory.CreateDirectory(Path.Combine(_folder.Path, "tools")).FullName;
        if (withTools)
            foreach (string name in (string[])["D365ERAnalyzer.exe", "D365ERDiffTool.exe"]) File.WriteAllText(Path.Combine(tools, name), "");

        var client = new ClientProfile
        {
            Name = "Contoso",
            TenantId = "contoso.com",
            Environments = [new() { Name = "Dev", Url = "https://dev.dynamics.com" }, new() { Name = "Test", Url = "https://test.dynamics.com" }],
        };
        _http = new FakeEnvironment(answers);
        var http = new HttpClient(_http);
        var main = new MainViewModel(new FakeStore { Catalog = new ClientCatalog { Clients = [client] } }, _tokens,
                                     new ErServiceClient(http, _tokens), new EnvironmentProbe(http), _folder.Path)
        {
            ToolFolders = [tools],
            StartTool = _started.Add,
        };
        foreach (EnvironmentViewModel environment in main.Clients[0].Environments)
            environment.Configurations.Take(new VersionList(DateTime.UtcNow, [],
                [Versions.Of(Versions.Model, 1), Versions.Of(Versions.Mapping, 1), Versions.Of(Versions.Format, 1), Versions.Of(Versions.Format, 2)]));
        main.SelectedItem = main.Clients[0].Environments[0];
        return main;
    }

    private static VersionViewModel Version(MainViewModel main, int environment, Guid configuration, int number)
    {
        ConfigurationViewModel model = main.Clients[0].Environments[environment].Configurations.Roots[0];
        return model.Children.Prepend(model).Single(c => c.Guid == configuration).Versions.Single(v => v.Version.VersionNumber == number);
    }

    /// <summary>Ticks a version, and puts its file on disk unless told otherwise.</summary>
    private static string Tick(MainViewModel main, int environment, Guid configuration, int number, bool onDisk = true)
    {
        VersionViewModel version = Version(main, environment, configuration, number);
        EnvironmentFiles files = main.Clients[0].Environments[environment].Configurations.Files!;
        if (onDisk) files.SaveXml(version.Version, [1]);
        version.IsTicked = true;
        return files.XmlPath(version.Version);
    }

    private static string Quoted(params string[] files) => string.Join(' ', files.Select(f => $"\"{f}\""));

    private static HttpResponseMessage Exported()
    {
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionMode.Compress)) gzip.Write("<a/>"u8);
        return FakeEnvironment.Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { Content = Convert.ToBase64String(packed.ToArray()), Length = 4 }));
    }

    private static HttpResponseMessage Info() => FakeEnvironment.Json(HttpStatusCode.OK, ErServiceClientTests.Info);

    [Fact]
    public async Task TwoVersionsTickedHereAreComparedTheOlderFirst()
    {
        MainViewModel main = Create();
        string newer = Tick(main, 0, Versions.Format, 2), older = Tick(main, 0, Versions.Format, 1);
        Tick(main, 1, Versions.Model, 1);        // elsewhere: two here are enough
        await main.CompareCommand.ExecuteAsync(null);

        Assert.False(main.IsError, main.Message);
        ProcessStartInfo start = Assert.Single(_started);
        Assert.EndsWith("D365ERDiffTool.exe", start.FileName);
        Assert.Equal(Quoted(older, newer), start.Arguments);
        Assert.Empty(_http.Requests);            // on disk: no need to connect
    }

    [Fact]
    public async Task OneHereAndOneInAnotherEnvironmentAreComparedAndDownloadedFirst()
    {
        MainViewModel main = Create(answers: [Info, Exported]);
        string here = Tick(main, 0, Versions.Format, 2), there = Tick(main, 1, Versions.Format, 2, onDisk: false);
        await main.CompareCommand.ExecuteAsync(null);

        Assert.False(main.IsError, main.Message);
        Assert.Equal(Quoted(here, there), Assert.Single(_started).Arguments);
        Assert.All(_http.Requests, r => Assert.StartsWith("https://test.dynamics.com/", r.Url));
        Assert.Equal("<a/>", File.ReadAllText(there));
        Assert.All(main.Clients[0].Environments, e => Assert.False(e.IsBusy));
    }

    [Fact]
    public async Task CompareSaysWhatIsTickedWhenItIsNotTwo()
    {
        MainViewModel main = Create();
        Tick(main, 0, Versions.Format, 2);
        Tick(main, 1, Versions.Format, 1);
        Tick(main, 1, Versions.Format, 2);
        await main.CompareCommand.ExecuteAsync(null);
        Assert.True(main.IsError);
        Assert.EndsWith("Ticked: 1 in Contoso Dev, 2 in Contoso Test.", main.Message);
        Assert.Empty(_started);
    }

    [Fact]
    public async Task AnOutdatedFileIsDownloadedAgain()
    {
        MainViewModel main = Create(answers: [Info, Exported]);
        string file = Tick(main, 0, Versions.Model, 1);
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
        await main.AnalyzeCommand.ExecuteAsync(null);
        Assert.Equal("<a/>", File.ReadAllText(file));
        Assert.Single(_started);
    }

    [Fact]
    public async Task AnalyzeOpensOneOfEachKind()
    {
        MainViewModel main = Create();
        string format = Tick(main, 0, Versions.Format, 2), model = Tick(main, 0, Versions.Model, 1), mapping = Tick(main, 0, Versions.Mapping, 1);
        await main.AnalyzeCommand.ExecuteAsync(null);
        ProcessStartInfo start = Assert.Single(_started);
        Assert.EndsWith("D365ERAnalyzer.exe", start.FileName);
        Assert.Equal(Quoted(model, mapping, format), start.Arguments);

        Tick(main, 0, Versions.Format, 1);
        await main.AnalyzeCommand.ExecuteAsync(null);
        Assert.True(main.IsError);
        Assert.Single(_started);
    }

    [Fact]
    public async Task AMissingToolIsSaidBeforeAnyDownload()
    {
        MainViewModel main = Create(withTools: false);
        Tick(main, 0, Versions.Model, 1, onDisk: false);
        await main.AnalyzeCommand.ExecuteAsync(null);
        Assert.True(main.IsError);
        Assert.StartsWith("D365ERAnalyzer.exe, or a shortcut to it, is not in ", main.Message);
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task ABusyEnvironmentIsNotAskedTwice()
    {
        MainViewModel main = Create();
        Tick(main, 0, Versions.Model, 1);
        Tick(main, 1, Versions.Model, 1);
        _tokens.Wait = true;
        main.SelectedItem = main.Clients[0].Environments[1];
        Task sync = main.SyncCommand.ExecuteAsync(null);

        main.SelectedItem = main.Clients[0].Environments[0];
        await main.CompareCommand.ExecuteAsync(null);
        Assert.Equal((true, "Test is busy: wait for it, or cancel what it does."), (main.IsError, main.Message));

        main.SelectedItem = main.Clients[0].Environments[1];
        main.CancelCommand.Execute(null);
        await sync;
    }

    [Fact]
    public async Task AUserWithoutTheRightIsTold()
    {
        MainViewModel main = Create(answers: [() => FakeEnvironment.Json(HttpStatusCode.OK, ErServiceClientTests.Info.Replace("\"CanExport\":true", "\"CanExport\":false"))]);
        Tick(main, 0, Versions.Model, 1, onDisk: false);
        await main.DownloadCommand.ExecuteAsync(null);
        Assert.Equal((true, "Admin may not export configurations from Dev."), (main.IsError, main.Message));
        Assert.True(Version(main, 0, Versions.Model, 1).IsTicked);
    }
}
