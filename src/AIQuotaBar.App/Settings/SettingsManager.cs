namespace AIQuotaBar.App.Settings;

using System.IO;
using System.Text.Json;

public sealed class SettingsManager
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _settingsFilePath;

    public string SettingsFilePath => _settingsFilePath;
    internal string HistoryFilePath => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_settingsFilePath))!, "history.json");
    public bool SettingsFileExists => File.Exists(_settingsFilePath);

    public SettingsManager(string? customPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customPath))
        {
            _settingsFilePath = customPath;
        }
        else
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _settingsFilePath = Path.Combine(localAppData, "AIQuotaBar", "settings.json");
        }
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(_settingsFilePath);
            if (string.IsNullOrWhiteSpace(json))
            {
                return new AppSettings();
            }

            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (settings != null)
            {
                settings.NormalizeVisibilityDictionaries();
                settings.NormalizeProviderExecutableOverrides();
                return settings;
            }
            return new AppSettings();
        }
        catch
        {
            // Return fallback default settings on any deserialization or file error
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        try { SaveChecked(settings); }
        catch { /* Keep the running widget usable when settings cannot be saved. */ }
    }

    internal void SaveChecked(AppSettings settings)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(_settingsFilePath))!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, Path.GetRandomFileName());
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(temporary, _settingsFilePath, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
