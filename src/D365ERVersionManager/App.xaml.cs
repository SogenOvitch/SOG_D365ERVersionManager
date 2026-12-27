using System.Net.Http;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using D365ERVersionManager.Core.Authentication;
using D365ERVersionManager.Core.Service;
using D365ERVersionManager.Core.ViewModels;
using D365KnowledgeBase.SignIn;
using WpfKit.Settings;

namespace D365ERVersionManager;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var settings = new JsonSettingsStore<AppSettings>(AppFiles.Settings);
        // No redirects: an environment that sends a call to its sign-in page refused it, and the probe reads that page's address
        var handler = new HttpClientHandler { AllowAutoRedirect = false };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(2) };
        // The service sets the limit of each call: an import takes longer than the rest
        var serviceHttp = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var tokens = new MsalTokenProvider(AppFiles.SignIns, () => MainWindow is { } owner ? new WindowInteropHelper(owner).Handle : IntPtr.Zero);
        var main = new MainViewModel(new ClientCatalogStore(AppFiles.Clients), tokens, new ErServiceClient(serviceHttp, tokens), new EnvironmentProbe(http),
                                     AppFiles.Environments);

        MainWindow = new MainWindow(main, settings);
        MainWindow.Show();
    }
}
