namespace AIQuotaBar.ProviderCommon;

using System.Diagnostics;
using System.IO;

internal sealed record LocalExecutableLaunchPlan(string FileName, IReadOnlyList<string> Arguments);

internal static class LocalExecutableLauncher
{
    private const string CmdUnsafeCharacters = "%!&|<>^()\"\r\n";

    internal static bool IsScript(string path) => Path.GetExtension(path) is { } extension &&
        (extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase) ||
         extension.Equals(".bat", StringComparison.OrdinalIgnoreCase) ||
         extension.Equals(".ps1", StringComparison.OrdinalIgnoreCase));

    internal static void Validate(string path, bool allowScript)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var extension = Path.GetExtension(path);
        if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)) return;
        if (!allowScript || !IsScript(path))
            throw new NotSupportedException("A native provider executable is required.");
        if ((extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase) || extension.Equals(".bat", StringComparison.OrdinalIgnoreCase)) &&
            path.IndexOfAny(CmdUnsafeCharacters.ToCharArray()) >= 0)
            throw new NotSupportedException("A provider script path contains unsupported characters.");
    }

    internal static LocalExecutableLaunchPlan Create(string path, IEnumerable<string> arguments, bool allowScript)
    {
        Validate(path, allowScript);
        var args = arguments.ToArray();
        var extension = Path.GetExtension(path);
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        if (extension.Equals(".ps1", StringComparison.OrdinalIgnoreCase))
        {
            return new LocalExecutableLaunchPlan(
                Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe"),
                new[] { "-NoProfile", "-NonInteractive", "-File", path }.Concat(args).ToArray());
        }

        if (extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase) || extension.Equals(".bat", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Any(argument => argument.IndexOfAny(CmdUnsafeCharacters.ToCharArray()) >= 0))
                throw new NotSupportedException("A provider command contains unsupported characters.");
            return new LocalExecutableLaunchPlan(
                Path.Combine(system, "cmd.exe"),
                new[] { "/d", "/v:off", "/c", "call", path }.Concat(args).ToArray());
        }

        return new LocalExecutableLaunchPlan(path, args);
    }

    internal static void Configure(ProcessStartInfo startInfo, string path, IEnumerable<string> arguments, bool allowScript)
    {
        var plan = Create(path, arguments, allowScript);
        startInfo.FileName = plan.FileName;
        foreach (var argument in plan.Arguments) startInfo.ArgumentList.Add(argument);
    }
}
