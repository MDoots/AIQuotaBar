namespace AIQuotaBar.App.Views;

using System.Windows;
using System.Windows.Threading;
using AIQuotaBar.App.ViewModels;
using AIQuotaBar.App.Platform;

public partial class WorkspaceWindow : Window
{
    private readonly WorkspaceViewModel _vm;
    private readonly Action<Uri>? _openBrowser;

    internal WorkspaceWindow(WorkspaceViewModel vm, Action<Uri>? openBrowser = null)
    {
        _vm = vm;
        _openBrowser = openBrowser;
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        MaxWidth = SystemParameters.WorkArea.Width;
        DataContext = vm;
        var clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        clock.Tick += (_, _) => vm.RefreshSessionAndTimeline();
        clock.Start();
        Closed += (_, _) => clock.Stop();
    }

    internal void Navigate(string? providerId)
    {
        if (providerId is null) return;
        Dispatcher.InvokeAsync(() =>
        {
            var section = _vm.OverviewWidget.VisibleProviders.FirstOrDefault(p => p.ProviderId == providerId);
            if (section is not null && ProviderCards.ItemContainerGenerator.ContainerFromItem(section) is FrameworkElement card)
                card.BringIntoView();
        }, DispatcherPriority.Loaded);
    }

    private void Session_Click(object sender, RoutedEventArgs e) => _vm.StartOrResetSession();
    private void EndSession_Click(object sender, RoutedEventArgs e) => _vm.EndSession();

    private void Support_Click(object sender, RoutedEventArgs e)
    {
        SupportStatus.Text = SupportLink.Open(_openBrowser) ? "" :
            "Couldn't open your browser. Use buymeacoffee.com/mdoots if you'd still like to leave a tip.";
    }
}
