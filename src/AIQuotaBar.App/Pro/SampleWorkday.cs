using AIQuotaBar.Core.Analytics;
using AIQuotaBar.Core.Models;

namespace AIQuotaBar.App.Pro;

// A deterministic workday passes through the same ingestion path as the local adapters.
// Each advance represents a new observation, including an actual post-reset reading.
internal static class SampleWorkday
{
    internal const int OpeningFrame = 4;
    internal const int LastFrame = 7;
    private static readonly DateTimeOffset Start = new(2026, 11, 18, 8, 0, 0, TimeSpan.Zero);
    private static readonly int[] Minutes = [0, 60, 120, 160, 180, 200, 225, 260];
    private static readonly int[] Short = [78, 62, 38, 24, 7, 3, 98, 83];
    private static readonly int[] Weekly = [35, 29, 21, 12, 0, 0, 0, 0];
    private static readonly int[] Gemini = [59, 51, 36, 25, 9, 95, 89, 82];
    private static readonly int[] Premium = [86, 84, 77, 72, 67, 65, 61, 59];

    internal static DateTimeOffset Time(int frame) => Start.AddMinutes(Minutes[frame]);

    internal static IReadOnlyList<QuotaReading> Read(int frame)
    {
        var time = Time(frame);
        var codexReset = Start.AddMinutes(frame < 6 ? 215 : 515);
        var geminiReset = Start.AddMinutes(frame < 5 ? 195 : 495);

        QuotaReading Capture(string id, string name, params QuotaWindow[] windows) =>
            new(new ProviderSnapshot(id, name, ProviderStatus.Available, timestamp: time, windows: windows)
            {
                BankedResets = id == "codex"
                    ? [new("sample-reset-1", "Full reset", null, "codexRateLimits", "available", Start.AddDays(-5), Start.AddHours(40)),
                       new("sample-reset-2", "Full reset", null, "codexRateLimits", "available", Start.AddDays(-2), Start.AddDays(9))]
                    : []
            });

        static QuotaWindow Window(string id, string name, int remaining, int hours, DateTimeOffset? reset) =>
            new(id, name, 100 - remaining, TimeSpan.FromHours(hours), reset,
                remaining == 0 ? QuotaWindowStatus.Exhausted : QuotaWindowStatus.Active);

        return
        [
            Capture("codex", "OpenAI Codex",
                Window("primary", "5-hour", Short[frame], 5, codexReset),
                Window("secondary", "Weekly", Weekly[frame], 168, Start.AddDays(2))),
            Capture("antigravity", "Google Antigravity",
                Window("gemini_gemini-5h", "Gemini · 5-hour", Gemini[frame], 5, geminiReset)),
            Capture("github-copilot", "GitHub Copilot",
                Window("premium", "Premium interactions", Premium[frame], 720, Start.AddMinutes(280)))
        ];
    }
}
