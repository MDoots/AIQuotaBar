namespace AIQuotaBar.App.Views;

internal static class ClipboardSummary
{
    internal static bool Copy(string summary)
    {
        try { System.Windows.Clipboard.SetText(summary); return true; }
        catch (System.Runtime.InteropServices.ExternalException) { return false; }
    }
}
