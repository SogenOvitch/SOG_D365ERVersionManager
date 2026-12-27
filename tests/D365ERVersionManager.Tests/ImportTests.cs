using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using D365ERVersionManager.Core.Authentication;
using D365ERVersionManager.Core.Clients;
using D365ERVersionManager.Core.Configurations;
using D365ERVersionManager.Core.Service;
using D365KnowledgeBase.SignIn;
using D365ERVersionManager.Core.ViewModels;
using D365KnowledgeBase.ERCore;

namespace D365ERVersionManager.Tests;

/// <summary>Imports what is ticked in Dev, on disk already, into Test.</summary>
public sealed class ImportTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly FakeTokens _tokens = new();
    private readonly FakeD365 _test = new();
    private readonly List<string> _questions = [];
    private bool _answer = true;

    public void Dispose() => _folder.Dispose();

    private EnvironmentViewModel Dev(MainViewModel main) => main.Clients[0].Environments[0];

    private MainViewModel Create()
    {
        var client = new ClientProfile
        {
            Name = "Contoso",
            TenantId = "contoso.com",
            Environments = [new() { Name = "Dev", Url = "https://dev.dynamics.com" }, new() { Name = "Test", Url = "https://test.dynamics.com" }],
        };
        var http = new HttpClient(_test);
        var main = new MainViewModel(new FakeStore { Catalog = new ClientCatalog { Clients = [client] } }, _tokens,
                                     new ErServiceClient(http, _tokens), new EnvironmentProbe(http), _folder.Path)
        {
            Confirm = question =>
            {
                _questions.Add(question);
                return _answer;
            },
        };
        Dev(main).Configurations.Take(new VersionList(DateTime.UtcNow, [],
            [Versions.Of(Versions.Model, 1), Versions.Of(Versions.Mapping, 1), Versions.Of(Versions.Format, 1)]));
        main.SelectedItem = main.Clients[0].Environments[1];
        return main;
    }

    private MainViewModel CreateWithTicks(params Guid[] configurations)
    {
        MainViewModel main = Create();
        ConfigurationsViewModel dev = Dev(main).Configurations;
        foreach (VersionViewModel version in dev.Roots[0].Children.Prepend(dev.Roots[0]).Where(c => configurations.Contains(c.Guid)).Select(c => c.Versions[0]))
        {
            dev.Files!.SaveXml(version.Version, Encoding.UTF8.GetBytes(FakeD365.XmlOf(version.Version)));
            version.IsTicked = true;
        }
        return main;
    }

    private static ImportState[] States(MainViewModel main) => [.. main.SelectedEnvironment!.Import.Steps.Select(s => s.State)];

    private string Log() => File.ReadAllText(new EnvironmentFiles(_folder.Path, "https://test.dynamics.com").ImportLogPath);

    [Fact]
    public async Task ImportsInOrderAndLogsIt()
    {
        _test.Versions.AddRange([Versions.Of(Versions.Model, 9, ErVersionStatus.Discontinued), Versions.Of(Versions.Model, 10, ErVersionStatus.Draft)]);
        MainViewModel main = CreateWithTicks(Versions.Format, Versions.Mapping, Versions.Model);
        await main.CheckImportCommand.ExecuteAsync(null);
        Assert.False(main.IsError, main.Message);
        Assert.Equal("Test: 3 ready to import, 0 blocked, 0 already there. Nothing is imported yet.", main.Message);
        Assert.Empty(_test.Imported);
        Assert.True(main.ImportCommand.CanExecute(null));
        Assert.False(main.OpenImportLogCommand.CanExecute(null));

        await main.ImportCommand.ExecuteAsync(null);
        Assert.Equal((false, "Test: 3 of 3 imported."), (main.IsError, main.Message));
        Assert.Equal([Versions.Model, Versions.Mapping, Versions.Format], _test.Imported);
        Assert.Equal("Import 3 version(s) into the environment 'Test' of Contoso?\n\nD365 deletes 1 draft(s) there, with any change not completed yet:\n- Invoice 10",
                     Assert.Single(_questions));
        Assert.All(States(main), s => Assert.Equal(ImportState.Imported, s));
        Assert.Equal(0, Dev(main).Configurations.TickedCount);
        Assert.False(main.ImportCommand.CanExecute(null));
        Assert.True(main.OpenImportLogCommand.CanExecute(null));

        string[] log = Log().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, log.Length);
        Assert.Contains("\tAdmin\tImported\tInvoice 1\t00000001-0000-0000-0000-000000000000,1\tfrom Contoso Dev\tDeletes the draft 10", log[0]);
    }

    [Fact]
    public async Task WithoutAYesNothingIsImported()
    {
        MainViewModel main = CreateWithTicks(Versions.Model);
        await main.CheckImportCommand.ExecuteAsync(null);
        _answer = false;
        await main.ImportCommand.ExecuteAsync(null);
        Assert.Single(_questions);
        Assert.Empty(_test.Imported);
        Assert.Equal([ImportState.Ready], States(main));
    }

    [Fact]
    public async Task AProductionEnvironmentIsClosedUntilAllowed()
    {
        MainViewModel main = CreateWithTicks(Versions.Model);
        EnvironmentViewModel test = main.SelectedEnvironment!;
        test.IsProduction = true;
        await main.CheckImportCommand.ExecuteAsync(null);
        await main.ImportCommand.ExecuteAsync(null);
        Assert.True(main.IsError);
        Assert.Contains("allow imports", main.Message);
        Assert.Empty(_questions);
        Assert.Empty(_test.Imported);

        test.AllowImport = true;
        await main.ImportCommand.ExecuteAsync(null);
        Assert.Contains("the PRODUCTION environment 'Test'", Assert.Single(_questions));
        Assert.Single(_test.Imported);

        test.IsProduction = false;
        test.IsProduction = true;
        Assert.False(test.Profile.AllowImport);
    }

    [Fact]
    public async Task WhatNeedsAFailedOneIsNotTried()
    {
        MainViewModel main = CreateWithTicks(Versions.Model, Versions.Mapping);
        await main.CheckImportCommand.ExecuteAsync(null);
        _test.Refusal = "Prerequisites are not met.";
        await main.ImportCommand.ExecuteAsync(null);
        Assert.Equal([ImportState.Failed, ImportState.Skipped], States(main));
        Assert.Equal((true, "Test: 0 of 2 imported, 1 failed, 1 not tried."), (main.IsError, main.Message));
        Assert.Equal("Prerequisites are not met.", main.SelectedEnvironment!.Import.Steps[0].Note);
        Assert.Equal(2, Dev(main).Configurations.TickedCount);
        Assert.Contains("\tFailed\tInvoice 1\t", Log());
    }

    [Theory]
    [InlineData(true, ImportState.Imported)]
    [InlineData(false, ImportState.Unknown)]
    public async Task WithoutAnAnswerTheListTellsWhatHappened(bool imported, ImportState expected)
    {
        MainViewModel main = CreateWithTicks(Versions.Model, Versions.Mapping);
        await main.CheckImportCommand.ExecuteAsync(null);
        _test.BreaksAfterImport = imported;
        _test.BreaksBeforeImport = !imported;
        await main.ImportCommand.ExecuteAsync(null);
        Assert.Equal([expected, ImportState.Skipped], States(main));
        Assert.True(main.IsError);
    }

    [Fact]
    public async Task CancellingStopsBeforeTheNextOne()
    {
        MainViewModel main = CreateWithTicks(Versions.Model, Versions.Mapping);
        await main.CheckImportCommand.ExecuteAsync(null);
        _test.DuringImport = () => main.CancelCommand.Execute(null);
        await main.ImportCommand.ExecuteAsync(null);
        Assert.Equal([ImportState.Imported, ImportState.Skipped], States(main));
        Assert.Equal("Test: 1 of 2 imported, 1 not tried.", main.Message);
    }

    [Fact]
    public async Task AChangeSinceTheCheckIsShownFirst()
    {
        MainViewModel main = CreateWithTicks(Versions.Model);
        await main.CheckImportCommand.ExecuteAsync(null);
        _test.Versions.Add(Versions.Of(Versions.Model, 1, ErVersionStatus.Draft));
        await main.ImportCommand.ExecuteAsync(null);
        Assert.True(main.IsError);
        Assert.Contains("changed since the check", main.Message);
        Assert.Empty(_questions);
        Assert.StartsWith("Deletes the draft", main.SelectedEnvironment!.Import.Steps[0].Note);

        await main.ImportCommand.ExecuteAsync(null);
        Assert.Single(_test.Imported);
    }

    [Fact]
    public async Task AFilterOfTheTargetHidesNothingFromTheCheckAndStaysOnScreen()
    {
        _test.Versions.Add(Versions.Of(Versions.Model, 1));
        MainViewModel main = CreateWithTicks(Versions.Model);
        main.SelectedEnvironment!.Profile.Filters = [new ErVersionFilter("Name", "Something else")];
        await main.CheckImportCommand.ExecuteAsync(null);
        Assert.Equal([ImportState.AlreadyThere], States(main));
        Assert.Empty(main.SelectedEnvironment.Configurations.Roots);
        Assert.False(main.ImportCommand.CanExecute(null));
    }

    [Fact]
    public async Task NothingTickedElsewhereOrNoRightIsSaid()
    {
        MainViewModel main = Create();
        await main.CheckImportCommand.ExecuteAsync(null);
        Assert.StartsWith("Tick what to import into Test in the other environments", main.Message);

        main = CreateWithTicks(Versions.Model);
        _test.CanImport = false;
        await main.CheckImportCommand.ExecuteAsync(null);
        Assert.Equal((true, "Admin may not import configurations into Test."), (main.IsError, main.Message));
    }

    [Fact]
    public async Task AFileOfAnotherVersionIsRefused()
    {
        MainViewModel main = CreateWithTicks(Versions.Model);
        EnvironmentFiles files = Dev(main).Configurations.Files!;
        files.SaveXml(Versions.Of(Versions.Model, 1), Encoding.UTF8.GetBytes(FakeD365.XmlOf(Versions.Of(Versions.Model, 2))));
        await main.CheckImportCommand.ExecuteAsync(null);
        Assert.True(main.IsError);
        Assert.Contains("holds another version than Invoice 1", main.Message);
    }

    /// <summary>An environment that lists and imports as D365 does.</summary>
    private sealed class FakeD365 : HttpMessageHandler
    {
        private static readonly JsonSerializerOptions _asSent = new() { Converters = { new JsonStringEnumConverter() } };

        public List<ErConfigurationVersion> Versions { get; } = [];
        public List<Guid> Imported { get; } = [];
        public bool CanImport { get; set; } = true;
        public string? Refusal { get; set; }
        public bool BreaksBeforeImport { get; set; }
        public bool BreaksAfterImport { get; set; }
        public Action DuringImport { get; set; } = () => { };

        public static string XmlOf(ErConfigurationVersion version) =>
            $$"""
              <ERSolutionVersion DateTime="{{version.VersionDateTime:s}}" Number="{{version.VersionNumber}}">
                <Solution><ERSolution ID.="{{{version.ConfigurationGuid}}}" Name="{{version.Name}}" /></Solution>
              </ERSolutionVersion>
              """;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("test.dynamics.com", request.RequestUri!.Host);
            JsonElement body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement;
            object answer = request.RequestUri.Segments[^1] switch
            {
                "getInfo" => new { ServiceVersion = 1, ApplicationBuild = "10", UserId = "Admin", CanExport = true, CanImport },
                "getVersions" => Versions,
                "importVersion" => Import(body),
                var other => throw new InvalidOperationException(other),
            };
            return FakeEnvironment.Json(HttpStatusCode.OK, JsonSerializer.Serialize(answer, _asSent));
        }

        private object Import(JsonElement body)
        {
            if (BreaksBeforeImport) throw new HttpRequestException("The connection was closed.");
            Assert.False(body.GetProperty("_skipPrerequisites").GetBoolean());
            DuringImport();
            if (Refusal is not null) return new { Success = false, ConfigurationGuid = Guid.Empty, Name = "", Messages = new[] { Refusal } };

            using var gzip = new GZipStream(new MemoryStream(body.GetProperty("_content").GetBytesFromBase64()), CompressionMode.Decompress);
            XElement xml = XElement.Load(gzip);
            var guid = (Guid)xml.Element("Solution")!.Element("ERSolution")!.Attribute("ID.")!;
            int number = (int)xml.Attribute("Number")!;
            Versions.RemoveAll(v => v.ConfigurationGuid == guid && v.Status == ErVersionStatus.Draft);
            Versions.Add(Tests.Versions.Of(guid, number));
            Versions.Add(Tests.Versions.Of(guid, number + 1, ErVersionStatus.Draft));
            Imported.Add(guid);
            if (BreaksAfterImport) throw new HttpRequestException("The connection was closed.");
            return new { Success = true, ConfigurationGuid = guid, Name = "x", Messages = Array.Empty<string>() };
        }
    }
}
