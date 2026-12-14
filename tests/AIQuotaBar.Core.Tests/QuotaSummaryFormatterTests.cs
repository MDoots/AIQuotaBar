using AIQuotaBar.Core.Analytics;
using AIQuotaBar.Core.Models;
using AIQuotaBar.Core.Utils;

namespace AIQuotaBar.Core.Tests;

public class QuotaSummaryFormatterTests
{
    [Fact]
    public void OnlyKnownLabelsAndFiniteFreshQuotaReachClipboard()
    {
        var now = DateTimeOffset.UtcNow;
        var row = new QuotaWindow("private@example.invalid", @"C:\\private\\fixture", 58, TimeSpan.FromHours(5), now.AddHours(2));
        var snapshot = new ProviderSnapshot("codex", "private user", ProviderStatus.Available,
            windows: [row], timestamp: now) { AccountScope = "private account" };
        var summary = QuotaSummaryFormatter.Format([new(snapshot), new(snapshot with { ProviderId = "private" }),
            new(snapshot with { ProviderId = "grok-build" }, true)], now, (_, _) => TimeSpan.FromMinutes(25));
        Assert.Contains("OpenAI Codex: 5-hour 42% (resets in 2h) · ~25m left", summary);
        Assert.DoesNotContain("private", summary);
        Assert.DoesNotContain("Grok", summary);
        Assert.DoesNotContain("@", summary);
        Assert.DoesNotContain("\\", summary);
        Assert.DoesNotContain("left", QuotaSummaryFormatter.Format([new(snapshot)], now));
    }
}
