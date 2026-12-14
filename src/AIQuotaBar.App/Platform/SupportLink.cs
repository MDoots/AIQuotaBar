namespace AIQuotaBar.App.Platform;

using System.ComponentModel;
using System.Diagnostics;

/// <summary>Opens the same optional support page from every explicit app entry point.</summary>
internal static class SupportLink
{
    internal const string MenuTitle = "Support AIQuotaBar…";
    internal static readonly Uri Uri = new("https://buymeacoffee.com/mdoots");
    internal static bool Open() => Open(null);

    // Browser override is used by offline automation; normal use invokes the default external browser.
    internal static bool Open(Action<Uri>? openBrowser)
    {
        try
        {
            if (openBrowser is not null) openBrowser(Uri);
            else Process.Start(new ProcessStartInfo(Uri.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}
