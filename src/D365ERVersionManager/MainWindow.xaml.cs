using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using D365ERVersionManager.Core.ViewModels;
using WpfKit.Settings;
using WpfKit.Windows;

namespace D365ERVersionManager;

public partial class MainWindow : Window
{
    private readonly MainViewModel _main;

    public MainWindow(MainViewModel main, JsonSettingsStore<AppSettings> settings)
    {
        InitializeComponent();
        DataContext = _main = main;
        main.Confirm = question =>
            MessageBox.Show(this, question, Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        main.ShowFolder = folder => Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
        main.PropertyChanged += OnMainChanged;

        ListColumn.Width = new GridLength(settings.Settings.ListWidth);
        // Before RememberPlacement: its own handler saves the file
        Closing += (_, _) => settings.Settings.ListWidth = ListColumn.ActualWidth;
        this.RememberPlacement(settings, s => s.Window, (s, p) => s.Window = p);
    }

    // The selection of a TreeView cannot be bound: these two keep it and the view model's together.
    private void OnSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e) => _main.SelectedItem = e.NewValue;

    private void OnMainChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.SelectedItem) || _main.SelectedItem is null || _main.SelectedItem == ClientTree.SelectedItem) return;
        object item = _main.SelectedItem;
        // An item just added has its container once the tree is laid out
        Dispatcher.InvokeAsync(() =>
        {
            ItemsControl parent = item is EnvironmentViewModel environment
                ? (ItemsControl?)ClientTree.ItemContainerGenerator.ContainerFromItem(environment.Client) ?? ClientTree
                : ClientTree;
            if (parent.ItemContainerGenerator.ContainerFromItem(item) is TreeViewItem container) container.IsSelected = true;
        }, DispatcherPriority.Loaded);
    }
}
