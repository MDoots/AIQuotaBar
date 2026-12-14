namespace AIQuotaBar.App.Tests;

using AIQuotaBar.App.Health;
using AIQuotaBar.App.Providers;
using AIQuotaBar.App.Settings;
using AIQuotaBar.App.Tray;
using AIQuotaBar.App.ViewModels;
using AIQuotaBar.Core.Interfaces;
using AIQuotaBar.Core.Models;
using Xunit;

public sealed class TrayIconAndTooltipTests
{
    private sealed class MockUsageProvider(string id, string name) : IUsageProvider
    {
        public string Id { get; } = id;
        public string DisplayName { get; } = name;
        public Task<ProviderSnapshot> GetUsageAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ProviderSnapshot(Id, DisplayName, ProviderStatus.Available));
    }

    [Fact]
    public void AppSettings_DefaultTrayAndScaleOptionsAreBackwardCompatible()
    {
        var settings = new AppSettings();
        settings.NormalizeVisibilityDictionaries();
        Assert.Equal(TrayIconStyle.HealthBars, settings.TrayIconStyle);
        Assert.Null(settings.PinnedTrayProviderId);
        Assert.Equal(WidgetTextScale.Standard, settings.WidgetTextScale);
    }

    [Fact]
    public void NormalizeVisibilityDictionaries_RepairsInvalidTraySettings()
    {
        var settings = new AppSettings
        {
            TrayIconStyle = (TrayIconStyle)999,
            WidgetTextScale = (WidgetTextScale)999,
            PinnedTrayProviderId = "not-a-provider"
        };
        settings.NormalizeVisibilityDictionaries();
        Assert.Equal(TrayIconStyle.HealthBars, settings.TrayIconStyle);
        Assert.Equal(WidgetTextScale.Standard, settings.WidgetTextScale);
        Assert.Null(settings.PinnedTrayProviderId);
    }

    [Theory]
    [InlineData(0, QuotaHealthLevel.Neutral)]
    [InlineData(0, QuotaHealthLevel.Healthy)]
    [InlineData(0, QuotaHealthLevel.Warning)]
    [InlineData(0, QuotaHealthLevel.Critical)]
    [InlineData(5, QuotaHealthLevel.Neutral)]
    [InlineData(5, QuotaHealthLevel.Healthy)]
    [InlineData(5, QuotaHealthLevel.Warning)]
    [InlineData(5, QuotaHealthLevel.Critical)]
    [InlineData(89, QuotaHealthLevel.Neutral)]
    [InlineData(89, QuotaHealthLevel.Healthy)]
    [InlineData(89, QuotaHealthLevel.Warning)]
    [InlineData(89, QuotaHealthLevel.Critical)]
    [InlineData(100, QuotaHealthLevel.Neutral)]
    [InlineData(100, QuotaHealthLevel.Healthy)]
    [InlineData(100, QuotaHealthLevel.Warning)]
    [InlineData(100, QuotaHealthLevel.Critical)]
    public void CreateNumericIcon_HandlesBoundaryPercentagesAndAllHealthLevels(int percent, QuotaHealthLevel healthLevel)
    {
        using var icon = TrayIconFactory.CreateNumericIcon(percent, healthLevel);
        Assert.Equal(32, icon.Width);
        Assert.Equal(32, icon.Height);
        Assert.Equal(percent.ToString(System.Globalization.CultureInfo.InvariantCulture),
            TrayIconFactory.FormatPercentLabel(percent));
    }

    [Fact]
    public void SelectNumericWindow_HealthBarsDoesNotSelectNumericQuota()
    {
        var section = CreateSection("codex", "OpenAI Codex", 89);
        Assert.Null(TrayManager.SelectNumericWindow([section], TrayIconStyle.HealthBars, null));
    }

    [Fact]
    public void SelectNumericWindow_UsesFreshKnownFiniteQuotaOnly()
    {
        var valid = CreateSection("codex", "OpenAI Codex", 89);
        var stale = CreateSection("antigravity", "Google Antigravity", 5);
        stale.ApplySnapshot(new ProviderSnapshot("antigravity", "Google Antigravity", ProviderStatus.Error, "refresh failed"));
        var unavailable = CreateSection("claude-code", "Claude Code", 0, QuotaWindowStatus.Unavailable);
        var nonFinite = CreateSection("grok-build", "Grok Build", double.NaN);

        var selected = TrayManager.SelectNumericWindow([stale, unavailable, nonFinite, valid], TrayIconStyle.LowestPercent, null);

        Assert.NotNull(selected);
        Assert.Equal("codex", selected.Value.Provider.ProviderId);
        Assert.Equal(89, selected.Value.Window.RemainingPercent);
    }

    [Fact]
    public void PinUsesTheProvidersTightestWindowAndFallsBackWhenUnavailable()
    {
        using var first = CreateSection("codex", "Codex", 82);
        using var second = CreateSection("other", "Other", 21);
        Assert.Equal(82, TrayManager.SelectNumericWindow([first, second], TrayIconStyle.PinnedProviderPercent, "codex")?.Window.RemainingPercent);
        first.ApplyDiscoveryStatus(ProviderDiscoveryStatus.NotDetected);
        Assert.Equal(21, TrayManager.SelectNumericWindow([first, second], TrayIconStyle.PinnedProviderPercent, "codex")?.Window.RemainingPercent);
    }

    [Fact]
    public void BuildTooltip_ListsVisibleProviderQuotaAndResetCountdown()
    {
        var section = CreateSection("codex", "OpenAI Codex", 89, reset: DateTimeOffset.Now.AddHours(3));
        var tooltip = TrayManager.BuildTooltip([section]);
        Assert.Contains("AIQuotaBar", tooltip);
        Assert.Contains("Codex: 89%", tooltip);
        Assert.Contains("(", tooltip);
    }

    [Fact]
    public void BuildTooltip_TruncatesMultiProviderTextToNotifyIconLimit()
    {
        var providers = Enumerable.Range(0, 8)
            .Select(index => CreateSection($"provider-{index}", new string((char)('A' + index), 48), 45, reset: DateTimeOffset.Now.AddDays(2)))
            .ToArray();
        var tooltip = TrayManager.BuildTooltip(providers);
        Assert.True(tooltip.Length <= 127);
        Assert.StartsWith("AIQuotaBar", tooltip);
    }

    private static ProviderSectionViewModel CreateSection(string id, string name, double remaining,
        QuotaWindowStatus status = QuotaWindowStatus.Active, DateTimeOffset? reset = null)
    {
        var section = new ProviderSectionViewModel(new MockUsageProvider(id, name), TimeSpan.FromMinutes(1));
        section.ApplySnapshot(new ProviderSnapshot(id, name, ProviderStatus.Available, windows: new[]
        {
            new QuotaWindow("quota", "Quota", 100 - remaining, TimeSpan.FromDays(7), reset, status)
        }));
        return section;
    }
}
