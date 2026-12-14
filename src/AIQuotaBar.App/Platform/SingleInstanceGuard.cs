using System.Security.Principal;

namespace AIQuotaBar.App.Platform;

internal sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _wake;
    private readonly RegisteredWaitHandle? _listener;
    internal bool IsPrimary { get; }

    internal SingleInstanceGuard(Action activate, string? instance = null)
    {
        var suffix = instance ?? WindowsIdentity.GetCurrent().User!.Value;
        // Open the signal first so a racing secondary can always notify the primary.
        _wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\AIQuotaBar.ActivateExisting." + suffix);
        _mutex = new Mutex(false, @"Local\AIQuotaBar.SingleInstance." + suffix, out var created);
        IsPrimary = created;
        if (IsPrimary)
            _listener = ThreadPool.RegisterWaitForSingleObject(_wake, (_, _) => activate(), null, Timeout.Infinite, false);
        else
            _wake.Set();
    }

    public void Dispose()
    {
        _listener?.Unregister(null);
        _mutex.Dispose();
        _wake.Dispose();
    }
}
