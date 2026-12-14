namespace AIQuotaBar.Providers.GrokBuild.Transport;

public interface IGrokUsageJsonCommandRunner
{
    Task<string> RunAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}
