namespace AIQuotaBar.App.Themes;

using Microsoft.Win32;
using System.Windows;

public sealed class ThemeManager : IDisposable
{
    private const string PersonalizeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private readonly Application _application;
    private AppThemeMode _preference = AppThemeMode.System;
    private AppThemeMode? _effectiveTheme;
    private bool _disposed;

    public ThemeManager(Application application)
    {
        _application = application ?? throw new ArgumentNullException(nameof(application));
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        ApplyTheme();
    }

    public AppThemeMode Preference => _preference;

    public AppThemeMode CurrentTheme => _effectiveTheme ?? ResolveTheme(_preference, IsSystemLightTheme());

    public event Action<AppThemeMode>? ThemeChanged;

    public void Apply(AppThemeMode preference)
    {
        if (!Enum.IsDefined(preference))
        {
            throw new ArgumentOutOfRangeException(nameof(preference));
        }

        _preference = preference;
        ApplyTheme();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _disposed = true;
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_preference != AppThemeMode.System || e.Category != UserPreferenceCategory.General || _disposed)
        {
            return;
        }

        _application.Dispatcher.BeginInvoke(ApplyTheme);
    }

    private void ApplyTheme()
    {
        if (_disposed)
        {
            return;
        }

        var effectiveTheme = ResolveTheme(_preference, IsSystemLightTheme());
#pragma warning disable WPF0001 // Application.ThemeMode is needed to match native control chrome to the app palette.
        _application.ThemeMode = effectiveTheme == AppThemeMode.Dark ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001
        if (effectiveTheme == _effectiveTheme)
        {
            return;
        }

        var uri = new Uri(effectiveTheme == AppThemeMode.Dark
            ? "/AIQuotaBar;component/Resources/Themes/DarkTheme.xaml"
            : "/AIQuotaBar;component/Resources/Themes/LightTheme.xaml", UriKind.Relative);
        var dictionary = new ResourceDictionary { Source = uri };
        var dictionaries = _application.Resources.MergedDictionaries;
        var existingIndex = -1;
        for (var i = 0; i < dictionaries.Count; i++)
        {
            var source = dictionaries[i].Source?.OriginalString;
            if (source?.Contains("/Themes/DarkTheme.xaml", StringComparison.OrdinalIgnoreCase) == true
                || source?.Contains("/Themes/LightTheme.xaml", StringComparison.OrdinalIgnoreCase) == true
                || source?.EndsWith("Resources/Themes/DarkTheme.xaml", StringComparison.OrdinalIgnoreCase) == true
                || source?.EndsWith("Resources/Themes/LightTheme.xaml", StringComparison.OrdinalIgnoreCase) == true)
            {
                existingIndex = i;
                break;
            }
        }

        if (existingIndex >= 0)
        {
            dictionaries[existingIndex] = dictionary;
        }
        else
        {
            dictionaries.Insert(0, dictionary);
        }

        _effectiveTheme = effectiveTheme;
        ThemeChanged?.Invoke(effectiveTheme);
    }

    internal static AppThemeMode ResolveTheme(AppThemeMode preference, bool systemLightTheme) => preference switch
    {
        AppThemeMode.Light => AppThemeMode.Light,
        AppThemeMode.Dark => AppThemeMode.Dark,
        _ => systemLightTheme ? AppThemeMode.Light : AppThemeMode.Dark
    };

    private static bool IsSystemLightTheme()
    {
        try
        {
            return Registry.GetValue(PersonalizeKey, "AppsUseLightTheme", null) is int value && value != 0;
        }
        catch
        {
            return false;
        }
    }
}
