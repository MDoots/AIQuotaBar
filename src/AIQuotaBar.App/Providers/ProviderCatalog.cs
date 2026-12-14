namespace AIQuotaBar.App.Providers;

using AIQuotaBar.Providers.Antigravity;
using AIQuotaBar.Providers.Antigravity.Transport;
using AIQuotaBar.Providers.ClaudeCode;
using AIQuotaBar.Providers.ClaudeCode.Transport;
using AIQuotaBar.Providers.Codex;
using AIQuotaBar.Providers.Codex.Transport;
using AIQuotaBar.Providers.GitHubCopilot;
using AIQuotaBar.Providers.GitHubCopilot.Adapter;
using AIQuotaBar.Providers.GrokBuild;
using AIQuotaBar.Providers.GrokBuild.Transport;
using AIQuotaBar.App.Settings;
using AIQuotaBar.App.Platform;

public static class ProviderCatalog
{
    public static readonly ProviderDescriptor Codex = new()
    {
        Id = "codex",
        DisplayName = "OpenAI Codex",
        ShortDisplayName = "Codex",
        RefreshInterval = TimeSpan.FromSeconds(60),
        AccentColor = "#10B981",
        CreateProvider = () => new CodexUsageProvider(),
        LocateExecutable = () => CodexProcessLocator.LocateExecutable(),
        CreateWithExecutable = (locate, allowScript) => new CodexUsageProvider(
            processRunner: new StandardCodexProcessRunner(allowScript), executableLocator: locate),
        SetupUri = new Uri("https://developers.openai.com/codex/cli/"),
        KnownQuotaWindows = new[]
        {
            new KnownQuotaWindowDescriptor("codex_primary", "5-Hour"),
            new KnownQuotaWindowDescriptor("codex_secondary", "Weekly")
        }
    };

    public static readonly ProviderDescriptor Antigravity = new()
    {
        Id = "antigravity",
        DisplayName = "Google Antigravity",
        ShortDisplayName = "Antigravity",
        RefreshInterval = TimeSpan.FromSeconds(180),
        AccentColor = "#38BDF8",
        CreateProvider = () => new AntigravityUsageProvider(),
        LocateExecutable = () => AntigravityProcessLocator.LocateExecutable(),
        CreateWithExecutable = (locate, allowScript) => new AntigravityUsageProvider(
            processRunner: new StandardAntigravityProcessRunner(allowScript), executableLocator: locate),
        SetupUri = new Uri("https://antigravity.google/docs/cli/install/"),
        KnownQuotaWindows = new[]
        {
            new KnownQuotaWindowDescriptor("gemini_gemini-5h", "Gemini · 5-Hour"),
            new KnownQuotaWindowDescriptor("gemini_gemini-weekly", "Gemini · Weekly"),
            new KnownQuotaWindowDescriptor("claude_and_gpt_3p-5h", "Claude · 5-Hour"),
            new KnownQuotaWindowDescriptor("claude_and_gpt_3p-weekly", "Claude · Weekly")
        }
    };

    public static readonly ProviderDescriptor ClaudeCode = new()
    {
        Id = "claude-code",
        DisplayName = "Claude Code",
        ShortDisplayName = "Claude",
        RefreshInterval = TimeSpan.FromSeconds(180),
        AccentColor = "#D97757",
        CreateProvider = () => new ClaudeCodeUsageProvider(),
        LocateExecutable = () => ClaudeCodeProcessLocator.LocateExecutable(),
        CreateWithExecutable = (locate, allowScript) => new ClaudeCodeUsageProvider(
            runner: new StandardClaudeProcessRunner(allowScript), executableLocator: locate),
        SetupUri = new Uri("https://docs.anthropic.com/en/docs/agents-and-tools/claude-code/overview"),
        KnownQuotaWindows = new[]
        {
            new KnownQuotaWindowDescriptor("session-5h", "Session · 5-hour"),
            new KnownQuotaWindowDescriptor("weekly-all", "Weekly · All models"),
            new KnownQuotaWindowDescriptor("weekly-opus", "Weekly · Claude Opus")
        }
    };

    public static readonly ProviderDescriptor GrokBuild = new()
    {
        Id = "grok-build",
        DisplayName = "SuperGrok",
        ShortDisplayName = "Grok",
        RefreshInterval = TimeSpan.FromSeconds(180),
        AccentColor = "#D1D5DB",
        CreateProvider = () => new GrokBuildUsageProvider(usageJsonCommandEnabled: IsGrokUsageJsonEnabled()),
        LocateExecutable = () => GrokBuildProcessLocator.LocateExecutable(),
        CreateWithExecutable = (locate, allowScript) => new GrokBuildUsageProvider(
            processRunner: new StandardGrokProcessRunner(allowScript), executableLocator: locate,
            usageJsonCommandRunner: new StandardGrokUsageJsonCommandRunner(allowScript),
            usageJsonCommandEnabled: IsGrokUsageJsonEnabled()),
        SetupUri = new Uri("https://docs.x.ai/build/overview"),
        KnownQuotaWindows = new[]
        {
            new KnownQuotaWindowDescriptor("shared-weekly", "SuperGrok · Weekly"),
            new KnownQuotaWindowDescriptor("shared-monthly", "SuperGrok · Monthly")
        }
    };

    public static Uri GrokBuildUsageDashboardUri { get; } = new("https://grok.com/dashboard/usage");

    public static readonly ProviderDescriptor GitHubCopilot = new()
    {
        Id = "github-copilot",
        DisplayName = "GitHub Copilot",
        ShortDisplayName = "Copilot",
        RefreshInterval = TimeSpan.FromSeconds(180),
        AccentColor = "#A78BFA",
        CreateProvider = () => new GitHubCopilotUsageProvider(),
        LocateExecutable = () => GitHubCopilotProcessLocator.LocateExecutable(),
        CreateWithExecutable = (locate, allowScript) => new GitHubCopilotUsageProvider(
            adapter: new StandardCopilotClientAdapter(allowScript), executableLocator: locate),
        SetupUri = new Uri("https://docs.github.com/en/copilot/how-tos/copilot-cli/set-up-copilot-cli/install-copilot-cli"),
        KnownQuotaWindows = new[]
        {
            new KnownQuotaWindowDescriptor("premium", "Premium interactions"),
            new KnownQuotaWindowDescriptor("chat", "Chat"),
            new KnownQuotaWindowDescriptor("completions", "Completions")
        }
    };

    public static IReadOnlyList<ProviderDescriptor> All { get; } = new[]
    {
        Codex,
        Antigravity,
        ClaudeCode,
        GrokBuild,
        GitHubCopilot
    };

    public static ProviderDescriptor? GetDescriptor(string providerId)
    {
        return All.FirstOrDefault(d => string.Equals(d.Id, providerId, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsGrokUsageJsonEnabled() =>
        !PackageIdentity.IsPackaged &&
        string.Equals(Environment.GetEnvironmentVariable("AIQUOTABAR_GROK_USAGE_JSON"), "1", StringComparison.Ordinal);

    public static IReadOnlyList<ProviderDescriptor> ForSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return All.Select(Configure).ToArray();

        ProviderDescriptor Configure(ProviderDescriptor descriptor)
        {
            string? Locate() => ProviderExecutablePathResolver.ResolveExecutablePath(settings, descriptor.Id, descriptor.LocateExecutable);
            bool AllowScript() => ProviderExecutablePathResolver.IsConfiguredScriptOverride(settings, descriptor.Id);
            return new ProviderDescriptor
            {
                Id = descriptor.Id,
                DisplayName = descriptor.DisplayName,
                ShortDisplayName = descriptor.ShortDisplayName,
                RefreshInterval = descriptor.RefreshInterval,
                AccentColor = descriptor.AccentColor,
                CreateProvider = () => descriptor.CreateWithExecutable?.Invoke(Locate, AllowScript) ?? descriptor.CreateProvider(),
                LocateExecutable = Locate,
                GetExecutableOverrideError = () => ProviderExecutablePathResolver.GetOverrideError(settings, descriptor.Id),
                SetupUri = descriptor.SetupUri,
                KnownQuotaWindows = descriptor.KnownQuotaWindows
            };
        }
    }
}
