namespace AIQuotaBar.Providers.ClaudeCode.Tests;

using AIQuotaBar.Core.Models;
using AIQuotaBar.Providers.ClaudeCode.Normalization;
using Xunit;

public class ClaudeUsageNormalizerTests
{
    [Fact]
    public void StatusLineReader_ParsesTwoWindowsAndModel()
    {
        var now = DateTimeOffset.Parse("2026-12-03T12:00:00Z");
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "statusline_valid.json");
        var snapshot = AIQuotaBar.Providers.ClaudeCode.ClaudeStatusLineReader.Read(path, now: now);
        Assert.Equal(ProviderStatus.Available, snapshot.Status);
        Assert.Equal("Synthetic Claude Model", snapshot.AccountPlan);
        Assert.Equal(2, snapshot.Windows.Count);
        Assert.Equal(75.5, snapshot.Windows[0].RemainingPercent);
        Assert.Equal("5-Hour", snapshot.Windows[0].DisplayName);
        Assert.Equal("Weekly", snapshot.Windows[1].DisplayName);
    }

    [Fact]
    public void StatusLineReader_RejectsStaleCacheButRetainsQuotaValues()
    {
        var now = DateTimeOffset.Parse("2026-12-03T12:00:00Z");
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "statusline_valid.json");
        var snapshot = AIQuotaBar.Providers.ClaudeCode.ClaudeStatusLineReader.Read(path, now: now.AddHours(3));
        Assert.Equal(ProviderStatus.Unavailable, snapshot.Status);
        Assert.Contains("stale", snapshot.StatusMessage);
        Assert.Equal(2, snapshot.Windows.Count);
        Assert.Equal(75.5, snapshot.Windows[0].RemainingPercent);
    }

    [Fact]
    public void StatusLineReader_MissingFileReturnsSetupGuidance()
    {
        var path = Path.Combine(Path.GetTempPath(), "missing-claude-statusline-" + Guid.NewGuid().ToString("N"));
        var snapshot = AIQuotaBar.Providers.ClaudeCode.ClaudeStatusLineReader.Read(path);
        Assert.Equal(ProviderStatus.Unavailable, snapshot.Status);
        Assert.Contains("Connect Claude Code live quota via Status Line in Settings", snapshot.StatusMessage);
        Assert.Empty(snapshot.Windows);
    }

    [Fact]
    public void Normalize_WithNullOrEmpty_ReturnsUnavailable()
    {
        var snapshot = ClaudeUsageNormalizer.Normalize(null);

        Assert.Equal("claude-code", snapshot.ProviderId);
        Assert.Equal("Claude Code", snapshot.ProviderDisplayName);
        Assert.Equal(ProviderStatus.Unavailable, snapshot.Status);
        Assert.Equal("No usage data returned by Claude Code", snapshot.StatusMessage);
    }

    [Fact]
    public void Normalize_WithUnauthenticatedMessage_ReturnsUnauthenticated()
    {
        var raw = "Error: Authentication required. Please run `claude login` to authenticate.";
        var snapshot = ClaudeUsageNormalizer.Normalize(raw);

        Assert.Equal(ProviderStatus.Unauthenticated, snapshot.Status);
        Assert.Equal("Claude Code requires sign-in", snapshot.StatusMessage);
    }

    [Fact]
    public void Normalize_WithAnsiAndMultipleWindows_NormalizesCorrectly()
    {
        var baseTime = new DateTimeOffset(2026, 8, 29, 12, 0, 0, TimeSpan.Zero);
        var raw = "\u001b[1mUsage Limits:\u001b[0m\r\n" +
                  "\u001b[32mCurrent session allowance: 15% used (resets in 3h 45m)\u001b[0m\r\n" +
                  "\u001b[34mWeekly limit: 42% used\u001b[0m\r\n" +
                  "\u001b[35mOpus weekly limit: 80% used\u001b[0m\r\n";

        var snapshot = ClaudeUsageNormalizer.Normalize(raw, "Claude Pro", baseTime);

        Assert.Equal(ProviderStatus.Available, snapshot.Status);
        Assert.Equal("Claude Pro", snapshot.AccountPlan);
        Assert.Equal(3, snapshot.Windows.Count);

        var sessionWindow = snapshot.Windows[0];
        Assert.Equal("session-5h", sessionWindow.Id);
        Assert.Equal("Session · 5-hour", sessionWindow.DisplayName);
        Assert.Equal(15.0, sessionWindow.RawUsedPercent);
        Assert.Equal(85.0, sessionWindow.RemainingPercent);
        Assert.Equal(TimeSpan.FromHours(5), sessionWindow.Duration);
        Assert.Equal(baseTime.AddHours(3).AddMinutes(45), sessionWindow.ResetsAt);

        var weeklyWindow = snapshot.Windows[1];
        Assert.Equal("weekly-all", weeklyWindow.Id);
        Assert.Equal("Weekly · All models", weeklyWindow.DisplayName);
        Assert.Equal(42.0, weeklyWindow.RawUsedPercent);
        Assert.Equal(58.0, weeklyWindow.RemainingPercent);
        Assert.Equal(TimeSpan.FromDays(7), weeklyWindow.Duration);

        var opusWindow = snapshot.Windows[2];
        Assert.Equal("weekly-opus", opusWindow.Id);
        Assert.Equal("Weekly · Claude Opus", opusWindow.DisplayName);
        Assert.Equal(80.0, opusWindow.RawUsedPercent);
        Assert.Equal(20.0, opusWindow.RemainingPercent);
    }

    [Fact]
    public void Normalize_WithExplicitRemainingPercentage_ConvertsToUsedPercent()
    {
        var raw = "Current session allowance: 58% remaining";
        var snapshot = ClaudeUsageNormalizer.Normalize(raw);

        Assert.Equal(ProviderStatus.Available, snapshot.Status);
        Assert.Single(snapshot.Windows);
        Assert.Equal(42.0, snapshot.Windows[0].RawUsedPercent);
        Assert.Equal(58.0, snapshot.Windows[0].RemainingPercent);
    }

    [Fact]
    public void Normalize_WithBareAmbiguousPercent_IsIgnoredSafely()
    {
        // Bare "42%" without used/consumed/remaining/left must be ignored
        var raw = "Some miscellaneous telemetry: 42% accuracy";
        var snapshot = ClaudeUsageNormalizer.Normalize(raw);

        Assert.Equal(ProviderStatus.Unavailable, snapshot.Status);
        Assert.Empty(snapshot.Windows);
    }

    [Fact]
    public void Normalize_WithUnknownSection_IgnoresUnknownAndDoesNotInventWeeklySonnet()
    {
        var raw = "Sonnet weekly limit: 50% used\r\n" +
                  "Current session: 20% used";
        var snapshot = ClaudeUsageNormalizer.Normalize(raw);

        Assert.Equal(ProviderStatus.Available, snapshot.Status);
        Assert.Single(snapshot.Windows); // Only session-5h is understood, sonnet is NOT fabricated
        Assert.Equal("session-5h", snapshot.Windows[0].Id);
    }

    [Fact]
    public void Normalize_WithTimeOnlyReset_ResolvesToNextFutureOccurrence()
    {
        var baseTime = new DateTimeOffset(2026, 8, 29, 20, 0, 0, TimeSpan.Zero);
        // "resets at 01:00" is earlier in the day than 20:00 -> should advance to tomorrow 01:00
        var raw = "Current session allowance: 10% used (resets at 01:00)";
        var snapshot = ClaudeUsageNormalizer.Normalize(raw, now: baseTime);

        Assert.Equal(ProviderStatus.Available, snapshot.Status);
        Assert.Single(snapshot.Windows);
        Assert.NotNull(snapshot.Windows[0].ResetsAt);
        Assert.Equal(new DateTimeOffset(2026, 8, 30, 1, 0, 0, TimeSpan.Zero), snapshot.Windows[0].ResetsAt);
    }

    [Fact]
    public void Normalize_WithExhaustedAllowance_SetsExhaustedStatus()
    {
        var raw = "Current session limit: 100% used";
        var snapshot = ClaudeUsageNormalizer.Normalize(raw);

        Assert.Equal(ProviderStatus.Available, snapshot.Status);
        Assert.Single(snapshot.Windows);
        Assert.Equal(100.0, snapshot.Windows[0].RawUsedPercent);
        Assert.Equal(0.0, snapshot.Windows[0].RemainingPercent);
        Assert.Equal(QuotaWindowStatus.Exhausted, snapshot.Windows[0].Status);
    }

    [Fact]
    public void Normalize_WithApiKeyOrUsageBasedAuth_ReturnsTruthfulNoFixedQuota()
    {
        var raw = "Authenticated via API Key (pay-as-you-go). No subscription quota limits exist.";
        var snapshot = ClaudeUsageNormalizer.Normalize(raw);

        Assert.Equal(ProviderStatus.Available, snapshot.Status);
        Assert.Equal("Usage-based billing - no fixed Claude Code quota", snapshot.StatusMessage);
        Assert.Empty(snapshot.Windows);
    }

    [Fact]
    public void Normalize_WithMultiUnitAndFollowingResetLine_ParsesAllUnits()
    {
        var now = new DateTimeOffset(2026, 8, 29, 12, 0, 0, TimeSpan.Zero);
        var raw = "Current session allowance: 15% used\nResets in 1d 2h 30m 10s";

        var snapshot = ClaudeUsageNormalizer.Normalize(raw, now: now);

        Assert.Equal(now.AddDays(1).AddHours(2).AddMinutes(30).AddSeconds(10), snapshot.Windows.Single().ResetsAt);
    }

    [Fact]
    public void Normalize_WithAmbiguousDaylightTimeReset_LeavesResetUnknown()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("GMT Standard Time");
        var now = new DateTimeOffset(2026, 10, 24, 12, 0, 0, TimeSpan.Zero);
        var raw = "Current session allowance: 15% used (resets at 01:30)";

        var snapshot = ClaudeUsageNormalizer.Normalize(raw, now: now, timeZone: zone);

        Assert.Null(snapshot.Windows.Single().ResetsAt);
    }

    [Fact]
    public void Normalize_WithFullWordUnits_DoesNotTruncateHours()
    {
        var now = new DateTimeOffset(2026, 8, 29, 12, 0, 0, TimeSpan.Zero);
        var snapshot = ClaudeUsageNormalizer.Normalize(
            "Current session allowance: 15% used (resets in 1 day 2 hours 5 minutes)", now: now);

        Assert.Equal(now.AddDays(1).AddHours(2).AddMinutes(5), snapshot.Windows.Single().ResetsAt);
    }

    [Fact]
    public void Normalize_WithResetBetweenRows_AssociatesOnlyFollowingQuota()
    {
        var raw = "Current session allowance: 15% used\nResets in 1h\nWeekly limit: 20% used";
        var snapshot = ClaudeUsageNormalizer.Normalize(raw, now: new DateTimeOffset(2026, 8, 29, 12, 0, 0, TimeSpan.Zero));

        Assert.NotNull(snapshot.Windows.Single(w => w.Id == "session-5h").ResetsAt);
        Assert.Null(snapshot.Windows.Single(w => w.Id == "weekly-all").ResetsAt);
    }

    [Fact]
    public void Normalize_WithExplicitUtcSuffix_UsesOutputTimezone()
    {
        var bst = TimeZoneInfo.CreateCustomTimeZone("BST", TimeSpan.FromHours(1), "BST", "BST");
        var now = new DateTimeOffset(2026, 8, 29, 23, 30, 0, TimeSpan.FromHours(1));
        var snapshot = ClaudeUsageNormalizer.Normalize(
            "Current session allowance: 15% used (resets at 00:15 UTC)", now: now, timeZone: bst);

        Assert.Equal(new DateTimeOffset(2026, 8, 30, 0, 15, 0, TimeSpan.Zero), snapshot.Windows.Single().ResetsAt);
    }

    [Fact]
    public void Normalize_WithUnknownTimezoneSuffix_LeavesResetUnknown()
    {
        var snapshot = ClaudeUsageNormalizer.Normalize(
            "Current session allowance: 15% used (resets at 01:15 Mars/Colony)",
            now: new DateTimeOffset(2026, 8, 29, 12, 0, 0, TimeSpan.Zero));

        Assert.Null(snapshot.Windows.Single().ResetsAt);
    }
}
