namespace AIQuotaBar.App.Settings;

public sealed partial class AppSettings
{
    public Dictionary<string, string> ProviderExecutableOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public void NormalizeProviderExecutableOverrides()
    {
        var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var supported = Providers.ProviderCatalog.All.Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in ProviderExecutableOverrides ?? new Dictionary<string, string>())
        {
            var key = entry.Key?.Trim();
            if (!string.IsNullOrWhiteSpace(key) && supported.Contains(key) && !string.IsNullOrWhiteSpace(entry.Value))
                normalized[key] = entry.Value.Trim();
        }
        ProviderExecutableOverrides = normalized;
    }
}
