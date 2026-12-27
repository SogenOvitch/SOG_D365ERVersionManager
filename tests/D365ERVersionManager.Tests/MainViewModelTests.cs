using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using D365ERVersionManager.Core.Authentication;
using D365ERVersionManager.Core.Clients;
using D365ERVersionManager.Core.Configurations;
using D365ERVersionManager.Core.Service;
using D365KnowledgeBase.SignIn;
using D365ERVersionManager.Core.ViewModels;
using D365KnowledgeBase.ERCore;

namespace D365ERVersionManager.Tests;

public sealed class MainViewModelTests : IDisposable
{
    private readonly TemporaryFolder _files = new();

    private const string SignInPage = "https://login.windows.net/contoso.com/wsfed?wtrealm=spn%3a11111111-2222-3333-4444-555555555555";

    private readonly FakeTokens _tokens = new();

    private MainViewModel Create(FakeStore store, params Func<HttpResponseMessage>[] answers) => Create(store, new FakeEnvironment(answers));

    private MainViewModel Create(FakeStore store, FakeEnvironment environment)
    {
        var http = new HttpClient(environment);
        return new MainViewModel(store, _tokens, new ErServiceClient(http, _tokens), new EnvironmentProbe(http), _files.Path) { Confirm = _ => true };
    }

    public void Dispose() => _files.Dispose();

    private static FakeStore StoreWith(params ClientProfile[] clients) => new() { Catalog = new ClientCatalog { Clients = [.. clients] } };

    private static ClientProfile Contoso(string tenant = "") => new()
    {
        Name = "Contoso",
        TenantId = tenant,
        Environments = [new EnvironmentProfile { Name = "Test", Url = "https://contoso.operations.dynamics.com" }],
    };

    [Fact]
    public void ReadingTheListWritesNothing()
    {
        FakeStore store = StoreWith(Contoso());
        MainViewModel main = Create(store);
        Assert.Equal("Test", main.Clients[0].Environments[0].Name);
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public void WhatIsAddedAndTypedIsKept()
    {
        var store = new FakeStore();
        MainViewModel main = Create(store);
        main.AddClientCommand.Execute(null);
        main.SelectedClient!.Name = "Contoso";
        main.AddEnvironmentCommand.Execute(null);
        main.SelectedEnvironment!.Name = "Production";
        main.SelectedEnvironment.Url = "https://Contoso.operations.dynamics.com/?cmp=USMF";
        main.SelectedEnvironment.IsProduction = true;

        ClientProfile client = Assert.Single(store.Catalog.Clients);
        EnvironmentProfile environment = Assert.Single(client.Environments);
        Assert.Equal(("Contoso", "Production", "https://contoso.operations.dynamics.com", true),
                     (client.Name, environment.Name, environment.Url, environment.IsProduction));
        Assert.Equal(environment.Url, main.SelectedEnvironment.Url);
    }

    [Fact]
    public void ABadAddressIsSaidAndNotKept()
    {
        FakeStore store = StoreWith(Contoso());
        EnvironmentViewModel environment = Create(store).Clients[0].Environments[0];
        environment.Url = "http://contoso.operations.dynamics.com";
        Assert.NotNull(environment.UrlError);
        Assert.Equal("https://contoso.operations.dynamics.com", store.Catalog.Clients[0].Environments[0].Url);
    }

    [Fact]
    public void NothingIsRemovedWithoutAYes()
    {
        FakeStore store = StoreWith(Contoso());
        MainViewModel main = Create(store);
        main.SelectedItem = main.Clients[0];
        main.Confirm = _ => false;
        main.RemoveCommand.Execute(null);
        Assert.Single(store.Catalog.Clients);

        main.Confirm = _ => true;
        main.RemoveCommand.Execute(null);
        Assert.Empty(store.Catalog.Clients);
        Assert.Empty(main.Clients);
    }

    [Fact]
    public async Task ConnectingFindsTheDirectoryAndKeepsTheAccount()
    {
        FakeStore store = StoreWith(Contoso());
        MainViewModel main = Create(store, () => FakeEnvironment.Redirect(SignInPage),
                                    () => FakeEnvironment.Json(HttpStatusCode.OK, ErServiceClientTests.Info));
        main.SelectedItem = main.Clients[0].Environments[0];
        await main.ConnectCommand.ExecuteAsync(null);

        Assert.False(main.IsError, main.Message);
        Assert.True(main.SelectedEnvironment!.IsConnected);
        ClientProfile client = store.Catalog.Clients[0];
        Assert.Equal(("contoso.com", "account", "user@contoso.com"), (client.TenantId, client.AccountId, client.UserName));
        Assert.Equal("11111111-2222-3333-4444-555555555555", client.Environments[0].TokenResource);
    }

    [Fact]
    public async Task AFailedSignInIsShown()
    {
        MainViewModel main = Create(StoreWith(Contoso("contoso.com")));
        _tokens.Failure = new SignInException("The sign-in was cancelled.");
        main.SelectedItem = main.Clients[0].Environments[0];
        await main.ConnectCommand.ExecuteAsync(null);
        Assert.Equal((true, "The sign-in was cancelled."), (main.IsError, main.Message));
        Assert.False(main.SelectedEnvironment!.IsConnected);
    }

    [Fact]
    public async Task SigningOutKeepsAnAccountAnotherClientUses()
    {
        ClientProfile first = Contoso("contoso.com"), second = Contoso("fabrikam.com");
        first.AccountId = second.AccountId = "account";
        first.UserName = second.UserName = "user@contoso.com";
        MainViewModel main = Create(StoreWith(first, second));

        main.SelectedItem = main.Clients[0];
        await main.SignOutCommand.ExecuteAsync(null);
        Assert.Null(first.AccountId);
        Assert.False(main.SignOutCommand.CanExecute(null));
        Assert.Empty(_tokens.SignedOut);

        main.SelectedItem = main.Clients[1];
        await main.SignOutCommand.ExecuteAsync(null);
        Assert.Single(_tokens.SignedOut);
    }

    [Fact]
    public void AListThatCannotBeSavedIsSaid()
    {
        var store = new FakeStore { SaveError = "disk full" };
        MainViewModel main = Create(store);
        main.AddClientCommand.Execute(null);
        Assert.True(main.IsError);
        Assert.Contains("disk full", main.Message);
    }

    private static HttpResponseMessage Listed(params ErConfigurationVersion[] versions) =>
        FakeEnvironment.Json(HttpStatusCode.OK, JsonSerializer.Serialize(versions));

    private static HttpResponseMessage Exported(string xml, int? length = null)
    {
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionMode.Compress)) gzip.Write(Encoding.UTF8.GetBytes(xml));
        return FakeEnvironment.Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { Content = Convert.ToBase64String(packed.ToArray()), Length = length ?? xml.Length }));
    }

    private static HttpResponseMessage Info() => FakeEnvironment.Json(HttpStatusCode.OK, ErServiceClientTests.Info);

    [Fact]
    public async Task SyncListsWithinTheFilters()
    {
        ClientProfile client = Contoso("contoso.com");
        client.Environments[0].Filters = [new ErVersionFilter("Status", "completed")];
        var environment = new FakeEnvironment(Info, () => Listed(Versions.Of(Versions.Model, 1)));
        MainViewModel main = Create(StoreWith(client), environment);
        main.SelectedItem = main.Clients[0].Environments[0];
        await main.SyncCommand.ExecuteAsync(null);

        Assert.False(main.IsError, main.Message);
        Assert.Equal("""{"_filters":[{"Field":"Status","Range":"Completed"}]}""", environment.Requests[1].Body);
        Assert.Equal("Invoice", Assert.Single(main.SelectedEnvironment!.Configurations.Roots).Name);
        Assert.False(main.SelectedEnvironment.IsBusy);
    }

    [Fact]
    public async Task AnUnreadableFilterCallsNothing()
    {
        ClientProfile client = Contoso("contoso.com");
        client.Environments[0].Filters = [new ErVersionFilter("VersionNumber", "ten")];
        var environment = new FakeEnvironment();
        MainViewModel main = Create(StoreWith(client), environment);
        main.SelectedItem = main.Clients[0].Environments[0];
        await main.SyncCommand.ExecuteAsync(null);
        Assert.True(main.IsError);
        Assert.Empty(environment.Requests);
    }

    [Fact]
    public async Task ADownloadThatFailsStaysTickedAndTheOthersGoOn()
    {
        MainViewModel main = Create(StoreWith(Contoso("contoso.com")), Info,
            () => Listed(Versions.Of(Versions.Model, 1), Versions.Of(Versions.Mapping, 1), Versions.Of(Versions.Format, 1)),
            () => FakeEnvironment.Json(HttpStatusCode.InternalServerError, "{}"), () => Exported("<a/>"), () => Exported("<a/>", length: 99));
        main.SelectedItem = main.Clients[0].Environments[0];
        await main.SyncCommand.ExecuteAsync(null);
        Assert.False(main.DownloadCommand.CanExecute(null));

        ConfigurationsViewModel configurations = main.SelectedEnvironment!.Configurations;
        ConfigurationViewModel model = configurations.Roots[0];
        model.IsTicked = model.Children[0].IsTicked = model.Children[1].IsTicked = true;
        Assert.True(main.DownloadCommand.CanExecute(null));
        await main.DownloadCommand.ExecuteAsync(null);

        Assert.True(main.IsError);
        Assert.StartsWith("2 of 3", main.Message);
        Assert.Equal([model, model.Children[1]], configurations.Ticked.Select(v => v.Configuration));
        Assert.Equal(DownloadState.Current, model.Children[0].Versions[0].Download);
        Assert.Equal("<a/>", File.ReadAllText(Assert.Single(Directory.GetFiles(configurations.Files!.XmlFolder))));
    }

    [Fact]
    public async Task ACallCanBeCancelledAndBlocksTheOthersMeanwhile()
    {
        MainViewModel main = Create(StoreWith(Contoso("contoso.com")));
        _tokens.Wait = true;
        main.SelectedItem = main.Clients[0].Environments[0];
        Assert.False(main.CancelCommand.CanExecute(null));
        Task sync = main.SyncCommand.ExecuteAsync(null);
        Assert.False(main.ConnectCommand.CanExecute(null));
        main.CancelCommand.Execute(null);
        await sync;
        Assert.Equal((false, "Cancelled."), (main.IsError, main.Message));
        Assert.True(main.ConnectCommand.CanExecute(null));
    }
}
