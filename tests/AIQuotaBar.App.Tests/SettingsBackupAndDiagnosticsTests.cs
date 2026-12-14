using System.IO;
using System.Text;
using System.Text.Json;
using AIQuotaBar.App.Settings;
using AIQuotaBar.App.ViewModels;
using Xunit;

namespace AIQuotaBar.App.Tests;

public class SettingsBackupAndDiagnosticsTests
{
    [Fact]
    public void BackupRoundTripRestoresPreferencesAndPreservesLocalState()
    {
        var source = new AppSettings { WidgetTextScale = WidgetTextScale.Large, TrayIconStyle = TrayIconStyle.LowestPercent };
        source.ProviderExecutableOverrides["codex"] = @"C:\Users\private-user\private-tool.exe";
        source.SetProviderVisible("codex", false);
        source.SetMute(AlertMute.OneHour, DateTimeOffset.UtcNow);
        source.WarnedResetExpiries[new string('a', 64)] = DateTimeOffset.UtcNow.AddDays(1);
        var bytes = SettingsBackupService.Export(source);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("\"settingsSchema\": 1", text);
        foreach (var forbidden in new[] { "AlertsMuted", "WarnedResetExpiries", "private-user", "ProviderExecutableOverrides" })
            Assert.DoesNotContain(forbidden, text);
        var live = new AppSettings();
        live.SetMute(AlertMute.UntilRestart, DateTimeOffset.UtcNow);
        live.ProviderExecutableOverrides["codex"] = @"C:\chosen\provider.exe";
        using var stream = new MemoryStream(bytes);
        var imported = SettingsBackupService.Read(stream, live);
        SettingsBackupService.Apply(imported, live);
        Assert.False(live.IsProviderVisible("CODEX"));
        Assert.Equal(WidgetTextScale.Large, live.WidgetTextScale);
        Assert.Equal(TrayIconStyle.LowestPercent, live.TrayIconStyle);
        Assert.True(live.AlertsMutedUntilRestart);
        Assert.Equal(@"C:\chosen\provider.exe", live.ProviderExecutableOverrides["codex"]);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("{\"settingsSchema\":2,\"settings\":{}}")]
    [InlineData("{\"settingsSchema\":1,\"settings\":{\"LowQuotaThresholdPercent\":\"bad\"}}")]
    [InlineData("{\"settingsSchema\":1,\"settings\":{\"Theme\":0,\"Theme\":1}}")]
    [InlineData("{\"settingsSchema\":1,\"settings\":{\"ProviderVisibility\":{\"codex\":true,\"CODEX\":false}}}")]
    [InlineData("oversized")]
    public void InvalidImportPreservesLiveAndSavedSettings(string input)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var manager = new SettingsManager(Path.Combine(folder.FullName, "settings.json"));
            var live = new AppSettings { WidgetTextScale = WidgetTextScale.Large };
            manager.SaveChecked(live);
            var original = File.ReadAllBytes(manager.SettingsFilePath);
            using var vm = new SettingsViewModel(live, manager);
            using var stream = new MemoryStream(input == "oversized"
                ? new byte[SettingsBackupService.MaxBytes + 1] : Encoding.UTF8.GetBytes(input));
            var error = Record.Exception(() => vm.ImportSettings(stream));
            Assert.True(error is InvalidDataException or JsonException);
            Assert.Equal(WidgetTextScale.Large, live.WidgetTextScale);
            Assert.Equal(original, File.ReadAllBytes(manager.SettingsFilePath));
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public void DiagnosticsOnlyContainFixedFieldsAndCatalogueIdentifiers()
    {
        var settings = new AppSettings();
        settings.ProviderExecutableOverrides["codex"] = @"C:\Users\private-user\.codex\auth.json";
        settings.ProviderOrder.Add("private@example.invalid");
        settings.PinnedTrayProviderId = "token-private-fixture";
        using var vm = new SettingsViewModel(settings, new SettingsManager("unused.json"));
        var output = vm.Diagnostics(packaged: true);
        foreach (var forbidden in new[] { @"C:\", "private", "auth.json", "@", "token", "\u2014" })
            Assert.DoesNotContain(forbidden, output, StringComparison.OrdinalIgnoreCase);
        var appVersion = typeof(SettingsViewModel).Assembly.GetName().Version!;
        Assert.Contains($"AIQuotaBar {appVersion.ToString(3)}", output);
        Assert.Contains("codex | Unknown | Unknown | - | -", output);
        Assert.DoesNotContain("\u2014", vm.RescanStatusText + vm.RescanButtonText);
    }
}
