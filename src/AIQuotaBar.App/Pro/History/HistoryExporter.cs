using System.Globalization;
using System.Text.Json;

namespace AIQuotaBar.App.Pro;

internal static class HistoryExporter
{
    internal static string Export(IEnumerable<HistorySeries> series, bool json)
    {
        var rows = series.SelectMany(s => s.Samples.Select(p =>
        {
            var utc = new DateTimeOffset(p.UtcTicks, TimeSpan.Zero);
            return new { Window = s.WindowLabel, Session = p.Launch, Utc = utc.ToString("O"),
                Local = utc.ToLocalTime().ToString("O"), Remaining = p.Remaining };
        })).OrderBy(row => row.Utc).ToArray();
        if (json) return JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true });
        return string.Join("\r\n", rows.Select(r => FormattableString.Invariant(
            $"{r.Window},{r.Session},{r.Utc},{r.Local},{r.Remaining:R}"))
            .Prepend("Window,Session,UTC,Local,RemainingPercent")) + "\r\n";
    }
}
