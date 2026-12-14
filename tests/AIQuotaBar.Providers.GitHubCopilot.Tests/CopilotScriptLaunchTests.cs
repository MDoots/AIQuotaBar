namespace AIQuotaBar.Providers.GitHubCopilot.Tests;

using AIQuotaBar.Providers.GitHubCopilot.Adapter;
using Xunit;

public sealed class CopilotScriptLaunchTests
{
    [Fact]
    public async Task StandardAdapter_CustomCmdPathWithSpaces_UsesSdkStdioLaunch()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AIQuotaBar Copilot fixture " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var scriptPath = Path.Combine(directory, "copilot wrapper.cmd");
        var resultPath = Path.Combine(directory, "known-flag-presence.txt");
        try
        {
            File.WriteAllText(scriptPath,
                "@echo off\r\n" +
                "set \"HAS_STDIO=0\"\r\n" +
                "for %%A in (%*) do if /I \"%%~A\"==\"--stdio\" set \"HAS_STDIO=1\"\r\n" +
                "> \"%~dp0known-flag-presence.txt\" echo stdio=%HAS_STDIO%\r\n" +
                "exit /b 0\r\n");

            var adapter = new StandardCopilotClientAdapter(() => true);
            try
            {
                await adapter.FetchQuotasAsync(scriptPath, TimeSpan.FromSeconds(3));
            }
            catch (Exception)
            {
                // The fixture intentionally exits before implementing the Copilot RPC protocol.
            }

            Assert.True(File.Exists(resultPath), "Copilot SDK did not start the configured local fixture.");
            Assert.Equal("stdio=1", File.ReadAllText(resultPath).Trim());
        }
        finally
        {
            if (File.Exists(resultPath)) File.Delete(resultPath);
            if (File.Exists(scriptPath)) File.Delete(scriptPath);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }
}
