namespace AIQuotaBar.App.Views;

using System.Windows;
using System.Windows.Input;
using System.Diagnostics;
using Microsoft.Win32;
using AIQuotaBar.App.ViewModels;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Closed += (s, e) => (DataContext as IDisposable)?.Dispose();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is SettingsViewModel oldVm)
        {
            oldVm.RequestClose -= Close;
        }

        if (e.NewValue is SettingsViewModel newVm)
        {
            newVm.RequestClose += Close;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e) => Move(sender, -1);
    private void MoveDown_Click(object sender, RoutedEventArgs e) => Move(sender, 1);
    private void Move(object sender, int offset)
    {
        if (DataContext is SettingsViewModel vm && sender is FrameworkElement { DataContext: ProviderVisibilityItemViewModel item })
            vm.MoveProvider(item, offset);
    }

    private void CopyDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm) return;
        var text = vm.Diagnostics(Platform.PackageIdentity.IsPackaged);
        try { System.Windows.Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException) { MessageBox.Show(this, "Clipboard busy. Please try again."); }
    }

    private void ExportSettings_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm) return;
        var dialog = new SaveFileDialog { FileName = "AIQuotaBar-settings.json", Filter = "JSON files|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            System.IO.File.WriteAllBytes(dialog.FileName, vm.ExportSettings());
            BackupResult.Text = "Settings exported";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException)
        { BackupResult.Text = "The settings file could not be saved."; }
    }

    private void ImportSettings_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm) return;
        var dialog = new OpenFileDialog { Filter = "JSON files|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            using var input = System.IO.File.OpenRead(dialog.FileName);
            vm.ImportSettings(input);
            BackupResult.Text = "Settings imported cleanly";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or
            System.Text.Json.JsonException or System.IO.InvalidDataException)
        { BackupResult.Text = "Import failed. Choose an AIQuotaBar settings backup up to 256 KB and check that settings can be saved."; }
    }

    private void SetCliPath_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm || sender is not FrameworkElement { DataContext: ProviderSetupItemViewModel item }) return;
        var dialog = new OpenFileDialog
        {
            Title = $"Select {item.ShortDisplayName} CLI",
            Filter = "Supported CLI files (*.exe;*.cmd;*.bat;*.ps1)|*.exe;*.cmd;*.bat;*.ps1",
            CheckFileExists = true,
            CheckPathExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) == true && !vm.SetProviderExecutableOverride(item.ProviderId, dialog.FileName))
            MessageBox.Show(this, "Choose an existing local .exe, .cmd, .bat, or .ps1 file.", "Invalid CLI path", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void CopyClaudeStatusLineSetup_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(AIQuotaBar.Providers.ClaudeCode.ClaudeStatusLineSetup.CreateJsonFragment());
            MessageBox.Show(this, "JSON copied. Merge it into Claude Code settings and restart Claude Code.",
                "Claude statusLine setup", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            MessageBox.Show(this, "Clipboard busy. Please try again.", "Claude statusLine setup", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OpenGrokUsageDashboard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ProviderSetupItemViewModel { ProviderId: "grok-build" } }) return;
        try { Process.Start(new ProcessStartInfo(Providers.ProviderCatalog.GrokBuildUsageDashboardUri.AbsoluteUri) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this, "The Grok usage dashboard could not be opened.", "Open dashboard", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
