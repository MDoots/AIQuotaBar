namespace AIQuotaBar.App.Tests;

using System.IO;
using AIQuotaBar.App.Providers;
using AIQuotaBar.App.Settings;
using Xunit;

public sealed class ProviderExecutableOverrideTests
{
    [Theory]
    [InlineData(".exe")]
    [InlineData(".cmd")]
    [InlineData(".bat")]
    [InlineData(".ps1")]
    public void LocalExecutablePath_WithSpaces_IsAccepted(string extension)
    {
        var directory = Path.Combine(Path.GetTempPath(), "AIQuotaBar CLI path " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "provider tool" + extension);
        try
        {
            File.WriteAllText(path, "test fixture");
            Assert.True(ProviderExecutablePathResolver.TryNormalizeLocalPath(path, out var normalized));
            Assert.Equal(Path.GetFullPath(path), normalized);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(@"\\server\\share\\tool.exe")]
    [InlineData(@"C:\\tools\\..\\outside.exe")]
    [InlineData(@"C:\\tools\\tool.exe --argument")]
    [InlineData(@"relative\\tool.exe")]
    public void RejectsNonlocalPathsTraversalAndArguments(string path)
    {
        Assert.False(ProviderExecutablePathResolver.TryNormalizeLocalPath(path, out _));
    }

    [Fact]
    public void NormalizationFoldsDuplicateKeysWithoutLosingOtherPreferences()
    {
        var settings = new AppSettings { LowQuotaThresholdPercent = 30, ProviderExecutableOverrides = new()
        {
            [" codex "] = " old.exe ", ["CODEX"] = " new.exe ", ["antigravity"] = "  ", ["unknown"] = "unused.exe"
        }};
        settings.NormalizeProviderExecutableOverrides();
        Assert.Single(settings.ProviderExecutableOverrides);
        Assert.Equal("new.exe", settings.ProviderExecutableOverrides["codex"]);
        Assert.Equal(30, settings.LowQuotaThresholdPercent);
    }

    [Fact]
    public void ConfiguredMissingOverride_DoesNotFallBackToDetectedExecutable()
    {
        var settings = new AppSettings();
        settings.ProviderExecutableOverrides["codex"] = Path.Combine(Path.GetTempPath(), "missing-provider.exe");

        var descriptor = Assert.Single(ProviderCatalog.ForSettings(settings), item => item.Id == "codex");

        Assert.Null(descriptor.LocateExecutable());
        Assert.Equal(ProviderExecutablePathResolver.MissingOverrideMessage, descriptor.GetExecutableOverrideError?.Invoke());
    }

    [Fact]
    public void Diagnostics_ExcludeExecutableConfiguration()
    {
        var privatePath = Path.Combine(Path.GetTempPath(), "private user", "provider.exe");
        var settings = new AppSettings();
        settings.ProviderExecutableOverrides["codex"] = privatePath;
        var manager = new SettingsManager(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json"));
        using var viewModel = new ViewModels.SettingsViewModel(settings, manager);

        var diagnostics = viewModel.Diagnostics(packaged: false);

        Assert.DoesNotContain("CustomPathConfigured", diagnostics, StringComparison.Ordinal);
        Assert.DoesNotContain(privatePath, diagnostics, StringComparison.OrdinalIgnoreCase);
    }
}
