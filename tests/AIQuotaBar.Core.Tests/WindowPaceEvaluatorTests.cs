using AIQuotaBar.Core.Analytics;
using AIQuotaBar.Core.Models;

namespace AIQuotaBar.Core.Tests;

public sealed class WindowPaceEvaluatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
    private static QuotaWindow Window(double remaining, double elapsedPercent, TimeSpan? duration = null, bool valid = true)
    {
        var span = duration ?? TimeSpan.FromHours(10);
        var reset = Now.AddSeconds(span.TotalSeconds * (1 - elapsedPercent / 100));
        return new("w", "Window", valid ? 100 - remaining : double.NaN, span, reset);
    }

    [Fact]
    public void ClassifiesSurplusHotAndBalancedPace()
    {
        Assert.Equal(WindowPaceStatus.AheadOfPaceSurplus, WindowPaceEvaluator.Evaluate(Window(80, 50), Now).Status);
        Assert.Equal("+30% ahead", WindowPaceEvaluator.Evaluate(Window(80, 50), Now).ShortLabel);
        Assert.Equal(WindowPaceStatus.RunningHot, WindowPaceEvaluator.Evaluate(Window(20, 50), Now).Status);
        Assert.Equal("30% fast", WindowPaceEvaluator.Evaluate(Window(20, 50), Now).ShortLabel);
        Assert.Equal(WindowPaceStatus.Balanced, WindowPaceEvaluator.Evaluate(Window(50, 50), Now).Status);
    }

    [Fact]
    public void KeepsNewWindowBalancedAndReturnsUnknownForInvalidOrMissingData()
    {
        Assert.Equal(WindowPaceStatus.Balanced, WindowPaceEvaluator.Evaluate(Window(100, 2), Now).Status);
        Assert.Equal(WindowPaceStatus.Unknown, WindowPaceEvaluator.Evaluate(Window(50, 50, TimeSpan.Zero), Now).Status);
        Assert.Equal(WindowPaceStatus.Unknown, WindowPaceEvaluator.Evaluate(Window(50, 50, valid: false), Now).Status);
        Assert.Equal(WindowPaceStatus.Unknown, WindowPaceEvaluator.Evaluate(new("w", "Window", 50, null, null), Now).Status);
        Assert.Equal(WindowPaceStatus.Unknown, WindowPaceEvaluator.Evaluate(new("w", "Window", 50, TimeSpan.FromHours(1), Now), Now).Status);
    }
}
