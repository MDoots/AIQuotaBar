namespace AIQuotaBar.Providers.GrokBuild.Transport;

using System.ComponentModel;
using System.Diagnostics;
using System.Text;

public sealed class StandardGrokUsageJsonCommandRunner : IGrokUsageJsonCommandRunner
{
    private readonly Func<bool> _allowScriptExecutable;

    public StandardGrokUsageJsonCommandRunner(Func<bool>? allowScriptExecutable = null) =>
        _allowScriptExecutable = allowScriptExecutable ?? (() => false);

    public async Task<string> RunAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ProcessIo.ValidateExecutable(executablePath, _allowScriptExecutable());
        ArgumentNullException.ThrowIfNull(arguments);
        cancellationToken.ThrowIfCancellationRequested();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            WorkingDirectory = ProcessIo.NeutralDirectory(),
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false)
        };
        ProcessIo.ConfigureCommand(startInfo, executablePath, arguments, _allowScriptExecutable());

        Process? process = null;
        Task<string>? stdoutTask = null;
        Task<string>? stderrTask = null;
        try
        {
            process = Process.Start(startInfo) ?? throw new InvalidOperationException("Unable to start provider command.");
            process.StandardInput.Close();
            stdoutTask = ProcessIo.ReadBoundedAsync(process.StandardOutput, capture: true, cts.Token);
            stderrTask = ProcessIo.ReadBoundedAsync(process.StandardError, capture: false, cts.Token);
            await Task.WhenAll(process.WaitForExitAsync(cts.Token), stdoutTask, stderrTask).ConfigureAwait(false);
            cts.Token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException("Provider command was unavailable.");
            }

            return await stdoutTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && cts.IsCancellationRequested)
        {
            throw new TimeoutException("Provider command did not respond within the time limit.");
        }
        catch (Win32Exception)
        {
            throw new InvalidOperationException("Unable to start provider command.");
        }
        catch (IOException)
        {
            throw new IOException("Provider command communication failed.");
        }
        finally
        {
            await cts.CancelAsync().ConfigureAwait(false);
            await ProcessIo.CleanupAsync(process).ConfigureAwait(false);
            ProcessIo.Observe(stdoutTask);
            ProcessIo.Observe(stderrTask);
        }
    }
}
