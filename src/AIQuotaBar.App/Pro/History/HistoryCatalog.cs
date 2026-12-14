using AIQuotaBar.Core.Models;
using AIQuotaBar.Core.Utils;

namespace AIQuotaBar.App.Pro;

internal enum HistoryProvider
{
    Codex,
    Antigravity,
    Grok,
    Copilot,
    Claude
}

// Numeric values are the on-disk keys. Only these fixed slots can be recorded.
internal enum HistoryWindow
{
    CodexPrimary = 1,
    CodexSecondary = 2,
    CodexSparkPrimary = 3,
    CodexSparkSecondary = 4,
    GeminiFiveHour = 5,
    GeminiWeekly = 6,
    ClaudeGptFiveHour = 7,
    ClaudeGptWeekly = 8,
    GrokSharedWeekly = 9,
    GrokSharedMonthly = 10,
    GrokBuildWeekly = 11,
    GrokBuildMonthly = 12,
    CopilotPremium = 13,
    CopilotChat = 14,
    CopilotCompletions = 15,
    OtherCodex = 16,
    OtherAntigravity = 17,
    OtherGrok = 18,
    OtherCopilot = 19,
    OtherClaude = 20,
    ClaudeSession = 21,
    ClaudeWeekly = 22
}

internal enum HistoryCadence
{
    Unspecified = 0,
    FiveHour = 1,
    Weekly = 2,
    Monthly = 3
}

internal readonly record struct HistoryWindowKey(HistoryWindow Window, HistoryCadence Cadence, long? OtherDurationMinutes, int LocalSlot = 0);

internal static class HistoryCatalog
{
    internal static HistoryWindowKey? GetWindowKey(string providerId, QuotaWindow quota)
    {
        if (GetProvider(providerId) is not { } provider || GetWindow(provider, quota.Id) is not { } window)
            return null;

        if (provider != HistoryProvider.Codex || quota.Duration is not { Ticks: >= TimeSpan.TicksPerMinute } duration)
            return new(window, HistoryCadence.Unspecified, null);

        long minutes = duration.Ticks / TimeSpan.TicksPerMinute;
        return minutes switch
        {
            300 => new(window, HistoryCadence.FiveHour, null),
            10080 => new(window, HistoryCadence.Weekly, null),
            43200 => new(window, HistoryCadence.Monthly, null),
            _ => new(window, HistoryCadence.Unspecified, minutes)
        };
    }

    internal static HistoryProvider? GetProvider(string? id) => id?.ToLowerInvariant() switch
    {
        "codex" => HistoryProvider.Codex,
        "antigravity" => HistoryProvider.Antigravity,
        "grok-build" => HistoryProvider.Grok,
        "github-copilot" => HistoryProvider.Copilot,
        "claude-code" => HistoryProvider.Claude,
        _ => null
    };

    internal static HistoryWindow? GetWindow(HistoryProvider provider, string? id) => (provider, id?.ToLowerInvariant()) switch
    {
        (HistoryProvider.Codex, "primary" or "codex_primary") => HistoryWindow.CodexPrimary,
        (HistoryProvider.Codex, "secondary" or "codex_secondary") => HistoryWindow.CodexSecondary,
        (HistoryProvider.Codex, "codex_bengalfox_primary") => HistoryWindow.CodexSparkPrimary,
        (HistoryProvider.Codex, "codex_bengalfox_secondary") => HistoryWindow.CodexSparkSecondary,
        (HistoryProvider.Antigravity, "gemini_gemini-5h") => HistoryWindow.GeminiFiveHour,
        (HistoryProvider.Antigravity, "gemini_gemini-weekly") => HistoryWindow.GeminiWeekly,
        (HistoryProvider.Antigravity, "claude_and_gpt_3p-5h") => HistoryWindow.ClaudeGptFiveHour,
        (HistoryProvider.Antigravity, "claude_and_gpt_3p-weekly") => HistoryWindow.ClaudeGptWeekly,
        (HistoryProvider.Claude, "session-5h") => HistoryWindow.ClaudeSession,
        (HistoryProvider.Claude, "weekly-all") => HistoryWindow.ClaudeWeekly,
        (HistoryProvider.Grok, "shared-weekly") => HistoryWindow.GrokSharedWeekly,
        (HistoryProvider.Grok, "shared-monthly") => HistoryWindow.GrokSharedMonthly,
        (HistoryProvider.Grok, "build-weekly") => HistoryWindow.GrokBuildWeekly,
        (HistoryProvider.Grok, "build-monthly") => HistoryWindow.GrokBuildMonthly,
        (HistoryProvider.Copilot, "premium") => HistoryWindow.CopilotPremium,
        (HistoryProvider.Copilot, "chat") => HistoryWindow.CopilotChat,
        (HistoryProvider.Copilot, "completions") => HistoryWindow.CopilotCompletions,
        _ => null
    };

    internal static HistoryWindow OtherWindow(HistoryProvider provider) => provider switch
    {
        HistoryProvider.Codex => HistoryWindow.OtherCodex,
        HistoryProvider.Antigravity => HistoryWindow.OtherAntigravity,
        HistoryProvider.Grok => HistoryWindow.OtherGrok,
        HistoryProvider.Copilot => HistoryWindow.OtherCopilot,
        _ => HistoryWindow.OtherClaude
    };

    internal static HistoryProvider GetProvider(HistoryWindow window) => window switch
    {
        <= HistoryWindow.CodexSparkSecondary => HistoryProvider.Codex,
        <= HistoryWindow.ClaudeGptWeekly => HistoryProvider.Antigravity,
        <= HistoryWindow.GrokBuildMonthly => HistoryProvider.Grok,
        HistoryWindow.OtherCodex => HistoryProvider.Codex,
        HistoryWindow.OtherAntigravity => HistoryProvider.Antigravity,
        HistoryWindow.OtherGrok => HistoryProvider.Grok,
        HistoryWindow.OtherClaude or HistoryWindow.ClaudeSession or HistoryWindow.ClaudeWeekly => HistoryProvider.Claude,
        _ => HistoryProvider.Copilot
    };

    internal static string Label(HistoryWindow window, HistoryCadence cadence, long? otherDurationMinutes, int localSlot)
    {
        var name = window switch
        {
            HistoryWindow.CodexPrimary => "Codex · Main primary",
            HistoryWindow.CodexSecondary => "Codex · Main secondary",
            HistoryWindow.CodexSparkPrimary => "Codex · Spark primary",
            HistoryWindow.CodexSparkSecondary => "Codex · Spark secondary",
            HistoryWindow.GeminiFiveHour => "Antigravity · Gemini 5-hour",
            HistoryWindow.GeminiWeekly => "Antigravity · Gemini weekly",
            HistoryWindow.ClaudeGptFiveHour => "Antigravity · Claude 5-hour",
            HistoryWindow.ClaudeGptWeekly => "Antigravity · Claude weekly",
            HistoryWindow.GrokSharedWeekly => "SuperGrok · Shared weekly",
            HistoryWindow.GrokSharedMonthly => "SuperGrok · Shared monthly",
            HistoryWindow.GrokBuildWeekly => "Grok · Build weekly",
            HistoryWindow.GrokBuildMonthly => "Grok · Build monthly",
            HistoryWindow.ClaudeSession => "Claude Code · 5-hour",
            HistoryWindow.ClaudeWeekly => "Claude Code · Weekly",
            HistoryWindow.CopilotPremium => "Copilot · Premium interactions",
            HistoryWindow.CopilotChat => "Copilot · Chat",
            HistoryWindow.CopilotCompletions => "Copilot · Completions",
            >= HistoryWindow.OtherCodex and <= HistoryWindow.OtherClaude => $"{GetProvider(window)} · Additional window {localSlot}",
            _ => throw new ArgumentOutOfRangeException(nameof(window))
        };

        return cadence switch
        {
            HistoryCadence.FiveHour => name + " · 5-hour",
            HistoryCadence.Weekly => name + " · Weekly",
            HistoryCadence.Monthly => name + " · Monthly",
            _ when otherDurationMinutes is not null => name + " · " + DurationFormatter.FormatWindowName(otherDurationMinutes),
            _ => name
        };
    }
}
