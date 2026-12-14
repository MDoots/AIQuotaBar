namespace AIQuotaBar.Providers.ClaudeCode.Tests;

using System.Diagnostics;
using System.Text.Json;
using AIQuotaBar.Core.Models;
using AIQuotaBar.Providers.ClaudeCode;
using Xunit;

public sealed class ClaudeStatusLineSetupTests
{
    [Fact]
    public void JsonFragment_IsValidAndContainsOnlyStatusLineConfiguration()
    {
        using var json = JsonDocument.Parse(ClaudeStatusLineSetup.CreateJsonFragment());
        var root = json.RootElement;
        Assert.Equal(new[] { "statusLine" }, root.EnumerateObject().Select(property => property.Name));
        Assert.Equal("command", root.GetProperty("statusLine").GetProperty("type").GetString());
        Assert.StartsWith("node -e \"", root.GetProperty("statusLine").GetProperty("command").GetString());
    }

    [Fact]
    public async Task NodeHook_StoresOnlyApprovedFieldsAtomicallyAndPrintsSummary()
    {
        var baseDirectory = Path.Combine(Path.GetTempPath(), "aiquotabar-statusline-hook-" + Guid.NewGuid().ToString("N"));
        var cacheDirectory = Path.Combine(baseDirectory, "AIQuotaBar");
        var cachePath = Path.Combine(cacheDirectory, ClaudeStatusLineReader.CacheFileName);
        Directory.CreateDirectory(cacheDirectory);
        await File.WriteAllTextAsync(cachePath, "old cache");

        using var fragment = JsonDocument.Parse(ClaudeStatusLineSetup.CreateJsonFragment());
        var command = fragment.RootElement.GetProperty("statusLine").GetProperty("command").GetString()!;
        var script = command["node -e \"".Length..^1];
        var start = new ProcessStartInfo("node")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("-e");
        start.ArgumentList.Add(script);
        start.Environment["LOCALAPPDATA"] = baseDirectory;

        using var process = Process.Start(start)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        var syntheticInput = JsonSerializer.Serialize(new
        {
            rate_limits = new
            {
                five_hour = new { used_percentage = 12.5, resets_at = DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeSeconds(), hidden_detail = "discard" },
                seven_day = new { used_percentage = 90.0, resets_at = DateTimeOffset.UtcNow.AddDays(3).ToString("O") }
            },
            model = new { display_name = "Synthetic Model", hidden_detail = "discard" },
            identity = "must not be cached"
        });
        await process.StandardInput.WriteAsync(syntheticInput);
        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await process.WaitForExitAsync(timeout.Token);

        Assert.Equal(0, process.ExitCode);
        Assert.Equal(string.Empty, await stderrTask);
        Assert.Equal("Synthetic Model · 5h 12.5% · 7d 90%", (await stdoutTask).Trim());
        using var cache = JsonDocument.Parse(await File.ReadAllTextAsync(cachePath));
        Assert.Equal(new[] { "rate_limits", "model", "updated_at" }, cache.RootElement.EnumerateObject().Select(property => property.Name));
        Assert.Equal(new[] { "five_hour", "seven_day" }, cache.RootElement.GetProperty("rate_limits").EnumerateObject().Select(property => property.Name));
        Assert.Equal(new[] { "display_name" }, cache.RootElement.GetProperty("model").EnumerateObject().Select(property => property.Name));
        Assert.Equal(12.5, cache.RootElement.GetProperty("rate_limits").GetProperty("five_hour").GetProperty("used_percentage").GetDouble());
        Assert.DoesNotContain("identity", cache.RootElement.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(cacheDirectory, "*.tmp"));
        Directory.Delete(baseDirectory, recursive: true);
    }

    [Fact]
    public void Reader_UsesOnlyIndividuallyValidWindowsAndRejectsFutureData()
    {
        var path = Path.Combine(Path.GetTempPath(), "claude-statusline-partial-" + Guid.NewGuid().ToString("N") + ".json");
        var now = DateTimeOffset.Parse("2026-12-03T12:00:00Z");
        var cache = JsonSerializer.Serialize(new
        {
            rate_limits = new
            {
                five_hour = new { used_percentage = 101, resets_at = now.AddHours(1).ToUnixTimeSeconds() },
                seven_day = new { used_percentage = 45, resets_at = now.AddDays(2).ToUnixTimeSeconds() }
            },
            model = new { display_name = "Synthetic Model" },
            updated_at = now.AddMinutes(1)
        });
        File.WriteAllText(path, cache);
        try
        {
            var result = ClaudeStatusLineReader.Read(path, now: now);
            Assert.Equal(ProviderStatus.Unavailable, result.Status);
            Assert.Contains("stale", result.StatusMessage);
            Assert.Single(result.Windows);
            Assert.Equal("Weekly", result.Windows[0].DisplayName);
            Assert.Equal(55, result.Windows[0].RemainingPercent);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Reader_RejectsCacheLargerThanLimit()
    {
        var path = Path.Combine(Path.GetTempPath(), "claude-statusline-large-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, new string(' ', ClaudeStatusLineReader.MaximumCacheBytes + 1));
        try
        {
            var result = ClaudeStatusLineReader.Read(path);
            Assert.Equal(ProviderStatus.Unavailable, result.Status);
            Assert.Contains("too large", result.StatusMessage);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Reader_RejectsSymbolicLinkWhenPlatformAllowsCreatingIt()
    {
        var directory = Path.Combine(Path.GetTempPath(), "claude-statusline-link-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, "target.json");
        var link = Path.Combine(directory, ClaudeStatusLineReader.CacheFileName);
        File.WriteAllText(target, File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "statusline_valid.json")));
        try { File.CreateSymbolicLink(link, target); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        { Directory.Delete(directory, recursive: true); return; }
        try { Assert.Equal(ProviderStatus.Unavailable, ClaudeStatusLineReader.Read(link).Status); }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
