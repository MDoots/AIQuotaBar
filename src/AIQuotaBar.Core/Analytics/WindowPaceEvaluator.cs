using AIQuotaBar.Core.Models;

namespace AIQuotaBar.Core.Analytics;

public enum WindowPaceStatus { Balanced, AheadOfPaceSurplus, RunningHot, Unknown }
public sealed record WindowPaceResult(WindowPaceStatus Status, double ElapsedPercent, double UsedPercent,
    double GapPercent, string ShortLabel, string DetailText);

public static class WindowPaceEvaluator
{
    public static WindowPaceResult Evaluate(QuotaWindow window, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (window.Duration is not { } duration || duration <= TimeSpan.Zero ||
            window.ResetsAt is not { } resetsAt || resetsAt <= now || !QuotaReading.HasKnownQuota(window)) return Unknown;
        var elapsedFraction = Math.Clamp(1.0 - (resetsAt - now) / duration, 0.0, 1.0);
        var elapsedPercent = elapsedFraction * 100.0;
        var usedPercent = Math.Clamp(100.0 - window.RemainingPercent, 0.0, 100.0);
        var gapPercent = elapsedPercent - usedPercent;
        var elapsedRounded = Math.Round(elapsedPercent);
        var usedRounded = Math.Round(usedPercent);
        var gapRounded = Math.Round(gapPercent);
        if (elapsedPercent >= 5.0 && gapPercent >= 15.0)
            return new(WindowPaceStatus.AheadOfPaceSurplus, elapsedPercent, usedPercent, gapPercent,
                $"+{gapRounded}% ahead", $"{elapsedRounded}% of window elapsed, {usedRounded}% used - {gapRounded}% spare headroom");
        if (elapsedPercent >= 5.0 && gapPercent <= -15.0)
            return new(WindowPaceStatus.RunningHot, elapsedPercent, usedPercent, gapPercent,
                $"{Math.Round(Math.Abs(gapPercent))}% fast", $"{elapsedRounded}% of window elapsed, {usedRounded}% used - spending faster than reset schedule");
        return new(WindowPaceStatus.Balanced, elapsedPercent, usedPercent, gapPercent,
            "On pace", $"{elapsedRounded}% of window elapsed, {usedRounded}% used");
    }

    private static readonly WindowPaceResult Unknown = new(WindowPaceStatus.Unknown, 0, 0, 0, "Unknown", "Pace unavailable");
}
