namespace AIQuotaBar.Core.Utils;

public static class CountdownFormatter
{
    public static string? FormatCountdown(DateTimeOffset? resetsAt, DateTimeOffset? referenceTime = null)
    {
        if (!resetsAt.HasValue)
        {
            return null;
        }

        var now = referenceTime ?? DateTimeOffset.UtcNow;
        var remaining = resetsAt.Value - now;

        return remaining <= TimeSpan.Zero ? "resets soon" : $"resets in {FormatDuration(remaining)}";
    }

    public static string FormatDuration(TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero) return "0m";
        if (remaining.TotalDays >= 2)
        {
            var days = (int)Math.Floor(remaining.TotalDays);
            var hours = remaining.Hours;
            return hours > 0 ? $"{days}d {hours}h" : $"{days}d";
        }

        if (remaining.TotalHours >= 1)
        {
            var hours = (int)Math.Floor(remaining.TotalHours);
            var minutes = remaining.Minutes;
            return minutes > 0 ? $"{hours}h {minutes}m" : $"{hours}h";
        }

        if (remaining.TotalMinutes >= 1)
        {
            var minutes = (int)Math.Ceiling(remaining.TotalMinutes);
            return $"{minutes}m";
        }

        return "<1m";
    }
}
