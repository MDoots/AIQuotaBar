using System.Globalization;
using AIQuotaBar.Core.Analytics;
using AIQuotaBar.Core.Models;

namespace AIQuotaBar.Core.Utils;

public static class QuotaSummaryFormatter
{
    public static string Format(IEnumerable<QuotaReading> readings, DateTimeOffset now,
        Func<string, string, TimeSpan?>? depletion = null)
    {
        var lines = new List<string> { $"AIQuotaBar Snapshot ({now.ToLocalTime():HH:mm})" };
        foreach (var reading in readings)
        {
            var snapshot = reading.Snapshot;
            if (reading.IsStale || snapshot.Status != ProviderStatus.Available) continue;
            var provider = snapshot.ProviderId.ToLowerInvariant() switch
            {
                "codex" => "OpenAI Codex", "antigravity" => "Google Antigravity",
                "claude-code" => "Claude Code", "github-copilot" => "GitHub Copilot",
                "grok-build" => "Grok Build", _ => null
            };
            if (provider == null) continue;
            var windows = new List<string>();
            foreach (var row in snapshot.Windows.Where(QuotaReading.HasKnownQuota))
            {
                // Provider-controlled display names and IDs may include private metadata.
                var name = row.Id.ToLowerInvariant() switch
                {
                    "gemini_gemini-5h" => "Gemini 5-hour", "gemini_gemini-weekly" => "Gemini weekly",
                    "claude_and_gpt_3p-5h" => "Claude & GPT 5-hour", "claude_and_gpt_3p-weekly" => "Claude & GPT weekly",
                    "shared-weekly" => "Shared weekly", "shared-monthly" => "Shared monthly",
                    "build-weekly" => "Build weekly", "build-monthly" => "Build monthly",
                    "premium" => "Premium", "chat" => "Chat", "completions" => "Completions",
                    _ when row.Duration == TimeSpan.FromDays(7) => "Weekly",
                    _ when row.Duration == TimeSpan.FromHours(5) => "5-hour",
                    _ when row.Duration is { TotalMinutes: >= 1 } d => DurationFormatter.FormatWindowName((long)d.TotalMinutes),
                    "primary" or "codex_primary" => "Primary", "secondary" or "codex_secondary" => "Secondary",
                    _ => $"Window {windows.Count + 1}"
                };
                var reset = CountdownFormatter.FormatCountdown(row.ResetsAt, now);
                var eta = depletion?.Invoke(snapshot.ProviderId, row.Id);
                var suffix = reset == null ? "" : $" ({reset})";
                if (eta is { } span) suffix += $" · ~{Math.Ceiling(span.TotalMinutes):0}m left";
                var remaining = row.Status == QuotaWindowStatus.Exhausted ? 0 : row.RemainingPercent;
                windows.Add(FormattableString.Invariant($"{name} {remaining:0}%{suffix}"));
            }
            if (windows.Count > 0) lines.Add($"- {provider}: {string.Join(" | ", windows)}");
        }
        if (lines.Count == 1) lines.Add("No fresh quota readings.");
        return string.Join(Environment.NewLine, lines);
    }
}
