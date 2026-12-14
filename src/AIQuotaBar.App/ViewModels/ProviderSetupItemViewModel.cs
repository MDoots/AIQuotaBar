namespace AIQuotaBar.App.ViewModels;

using System.Diagnostics;
using System.Windows.Input;
using AIQuotaBar.App.Providers;
using AIQuotaBar.Core.Models;

public enum SetupStatusTone { Neutral, Information, Success, Warning, Error }

public sealed class ProviderSetupItemViewModel : ViewModelBase
{
    private readonly Action<Uri> _urlLauncher;
    private string _statusLabel = "Checking";
    private SetupStatusTone _statusTone;
    private string _detailText = "Checking local installation...";
    private string _lastPollText = "Not polled yet";
    private bool _hasCustomExecutablePath;

    public string ProviderId { get; }
    public string DisplayName { get; }
    public string ShortDisplayName { get; }
    public Uri SetupUri { get; }
    private readonly Func<Task>? _refreshAction;
    private readonly Action<string>? _clearPathAction;

    public string StatusLabel
    {
        get => _statusLabel;
        private set => SetProperty(ref _statusLabel, value);
    }

    public SetupStatusTone StatusTone
    {
        get => _statusTone;
        private set => SetProperty(ref _statusTone, value);
    }

    public string DetailText
    {
        get => _detailText;
        private set => SetProperty(ref _detailText, value);
    }

    public string LastPollText
    {
        get => _lastPollText;
        private set => SetProperty(ref _lastPollText, value);
    }

    public bool HasCustomExecutablePath
    {
        get => _hasCustomExecutablePath;
        private set
        {
            if (SetProperty(ref _hasCustomExecutablePath, value)) OnPropertyChanged(nameof(ExecutablePathLabel));
        }
    }

    public string ExecutablePathLabel => HasCustomExecutablePath ? "Custom CLI path configured" : "Using detected CLI";

    public ICommand OpenGuideCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand ClearCliPathCommand { get; }

    public void SetCustomExecutablePath(bool configured)
    {
        HasCustomExecutablePath = configured;
        CommandManager.InvalidateRequerySuggested();
    }

    public ProviderSetupItemViewModel(
        ProviderDescriptor descriptor,
      Action<Uri>? urlLauncher = null,
      Func<Task>? refreshAction = null,
      Action<string>? clearPathAction = null,
      bool hasCustomExecutablePath = false)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        ProviderId = descriptor.Id;
        DisplayName = descriptor.DisplayName;
        ShortDisplayName = descriptor.ShortDisplayName;
        SetupUri = descriptor.SetupUri;
        _urlLauncher = urlLauncher ?? DefaultLaunchUrl;
        _refreshAction = refreshAction;
        _clearPathAction = clearPathAction;
        HasCustomExecutablePath = hasCustomExecutablePath;
        OpenGuideCommand = new RelayCommand(SafeLaunchGuide);
        RefreshCommand = new RelayCommand(async () => { if (_refreshAction != null) await _refreshAction(); });
        ClearCliPathCommand = new RelayCommand(() => _clearPathAction?.Invoke(ProviderId), () => HasCustomExecutablePath);
    }

    private void SafeLaunchGuide()
    {
        try
        {
            _urlLauncher(SetupUri);
        }
        catch
        {
            // Do not crash the application if browser launcher fails
        }
    }

    public void UpdateStatus(ProviderDiscoveryStatus discoveryStatus, ProviderSectionViewModel? section, string? safeDiscoveryMessage = null)
    {
        LastPollText = section?.LastPollText ?? "Not polled yet";
        if (discoveryStatus is ProviderDiscoveryStatus.Checking or ProviderDiscoveryStatus.Unknown)
        {
            StatusLabel = "Checking";
            StatusTone = SetupStatusTone.Neutral;
            DetailText = "Checking local installation...";
            return;
        }

        if (discoveryStatus == ProviderDiscoveryStatus.NotDetected)
        {
            StatusLabel = "Not installed";
            StatusTone = SetupStatusTone.Neutral;
            DetailText = ProviderId.ToLowerInvariant() switch
            {
                "codex" => "AIQuotaBar requires the Codex CLI. Install it, then rescan.",
                "antigravity" => "AIQuotaBar requires the Antigravity CLI (agy). Install it, then rescan.",
                "claude-code" => "AIQuotaBar requires the Claude Code CLI. Install it, then rescan.",
                "grok-build" => "AIQuotaBar requires the Grok CLI. Install it, then rescan.",
                "github-copilot" => "AIQuotaBar requires the GitHub Copilot CLI. Install it, then rescan.",
                _ => $"AIQuotaBar requires {DisplayName}. Install it, then rescan."
            };
            return;
        }

        if (discoveryStatus == ProviderDiscoveryStatus.Error)
        {
            StatusLabel = "Needs attention";
            StatusTone = SetupStatusTone.Error;
            DetailText = !string.IsNullOrWhiteSpace(safeDiscoveryMessage)
                ? safeDiscoveryMessage
                : (!string.IsNullOrWhiteSpace(section?.StatusMessage)
                    ? section.StatusMessage
                    : "Unable to check the local provider installation.");
            return;
        }

        // Discovery status is Detected
        if (section == null || (section.LastRefreshedAt == null && (section.IsLoading || (section.Status == ProviderStatus.Available && !section.HasWindows && !section.HasStatusMessage))))
        {
            StatusLabel = "Detected";
            StatusTone = SetupStatusTone.Information;
            DetailText = "Checking quota access...";
            return;
        }

        if (section.Status == ProviderStatus.Unauthenticated)
        {
            StatusLabel = "CLI found · Sign in required";
            StatusTone = SetupStatusTone.Warning;
            DetailText = ProviderId.ToLowerInvariant() switch
            {
                "codex" => "Sign in via the Codex CLI, then rescan.",
                "antigravity" => "Sign in via the Antigravity CLI (agy), then rescan.",
                "claude-code" => "Sign in via the Claude Code CLI, then rescan.",
                "grok-build" => "Sign in via the Grok CLI, then rescan.",
                "github-copilot" => "Sign in via the GitHub Copilot CLI, then rescan.",
                _ => $"Open {ShortDisplayName} and sign in, then rescan."
            };
            return;
        }

        if (section.IsAuthOnly)
        {
            StatusLabel = "Signed in · Auth only";
            StatusTone = SetupStatusTone.Information;
            DetailText = "Connect Claude Code live quota via Status Line in Settings.";
            return;
        }
        if (section.Status == ProviderStatus.Available && section.LastSnapshot is { } snapshot &&
            !snapshot.Windows.Any(AIQuotaBar.Core.Analytics.QuotaReading.HasKnownQuota))
        {
            StatusLabel = "Connected · No finite quota";
            StatusTone = SetupStatusTone.Information;
            DetailText = "The provider reported no finite allowance.";
            return;
        }
        if (section.Status == ProviderStatus.Available && section.HasWindows)
        {
            StatusLabel = "Connected";
            StatusTone = SetupStatusTone.Success;
            DetailText = section.LastRefreshLatencyMilliseconds is { } latency ? $"Live quota in {latency} ms" : "Live quota";
            return;
        }

        if (section.Status is ProviderStatus.Error or ProviderStatus.Timeout or ProviderStatus.Unavailable)
        {
            StatusLabel = "Needs attention";
            StatusTone = SetupStatusTone.Error;
            DetailText = !string.IsNullOrWhiteSpace(section.StatusMessage)
                ? section.StatusMessage
                : "Provider query failed.";
            return;
        }

        StatusLabel = "Detected";
        StatusTone = SetupStatusTone.Information;
        DetailText = "Checking quota access...";
    }

    private static void DefaultLaunchUrl(Uri uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true
            });
        }
        catch
        {
            // Do not crash the application if the default browser fails to launch
        }
    }
}
