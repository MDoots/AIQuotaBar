namespace AIQuotaBar.App.Tests;

using System.Globalization;
using System.IO;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

public sealed class ThemePaletteTests
{
    private static readonly XNamespace XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Theory]
    [InlineData(true, AIQuotaBar.App.Themes.AppThemeMode.Light)]
    [InlineData(false, AIQuotaBar.App.Themes.AppThemeMode.Dark)]
    public void SystemModeFollowsWindowsPreference(bool light, AIQuotaBar.App.Themes.AppThemeMode expected)
    {
        Assert.Equal(expected, AIQuotaBar.App.Themes.ThemeManager.ResolveTheme(AIQuotaBar.App.Themes.AppThemeMode.System, light));
    }

    [Fact]
    public void ThemeDictionariesExposeMatchingBrushKeys()
    {
        var themeDirectory = FindThemeDirectory();
        var dark = ReadBrushes(Path.Combine(themeDirectory, "DarkTheme.xaml"));
        var light = ReadBrushes(Path.Combine(themeDirectory, "LightTheme.xaml"));

        Assert.Equal(dark.Keys.Order(StringComparer.Ordinal), light.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void DarkPaletteDefinesTheWidgetAndSettingsColours()
    {
        var dark = ReadBrushes(Path.Combine(FindThemeDirectory(), "DarkTheme.xaml"));
        var expected = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["SurfaceWindowBrush"] = "#18181B",
            ["SurfaceCardBrush"] = "#1C1C20",
            ["SurfaceSubCardBrush"] = "#242429",
            ["SurfaceHoverBrush"] = "#27272A",
            ["SurfaceHoverStrongBrush"] = "#303037",
            ["SurfaceHoverPressedBrush"] = "#333339",
            ["ProgressTrackBrush"] = "#333338",
            ["BorderSubtleBrush"] = "#27272A",
            ["BorderStrongBrush"] = "#3F3F46",
            ["BorderFocusBrush"] = "#38BDF8",
            ["TextPrimaryBrush"] = "#E4E4E7",
            ["TextSecondaryBrush"] = "#A1A1AA",
            ["TextMutedBrush"] = "#A1A1AA",
            ["TextDisabledBrush"] = "#A1A1AA",
            ["TextStrongBrush"] = "#FAFAFA",
            ["TextBrightBrush"] = "#F4F4F5",
            ["TextSubtleBrush"] = "#D4D4D8",
            ["AccentBrush"] = "#38BDF8",
            ["StatusSuccessBrush"] = "#10B981",
            ["WarningBrush"] = "#F59E0B"
        };

        foreach (var (key, expectedColor) in expected)
        {
            Assert.Equal(expectedColor, dark[key]);
        }
    }

    [Fact]
    public void WidgetAndSettingsUseDynamicPaletteResources()
    {
        var appDirectory = FindAppDirectory();
        foreach (var view in new[] { "WidgetWindow.xaml", "SettingsWindow.xaml", "WorkspaceWindow.xaml" })
        {
            var document = XDocument.Load(Path.Combine(appDirectory, "Views", view));
            var hardcodedColors = document.Descendants()
                .SelectMany(element => element.Attributes())
                .Where(attribute => attribute.Value.StartsWith('#') && attribute.Name.LocalName != "Color")
                .Select(attribute => attribute.Value)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            Assert.Empty(hardcodedColors);
        }
    }

    [Fact]
    public void NormalAndHealthTextMeetAaContrastInBothThemes()
    {
        var themeDirectory = FindThemeDirectory();
        foreach (var themeName in new[] { "DarkTheme.xaml", "LightTheme.xaml" })
        {
            var brushes = ReadBrushes(Path.Combine(themeDirectory, themeName));
            foreach (var backgroundKey in new[] { "SurfaceWindowBrush", "SurfaceCardBrush", "SurfaceSubCardBrush", "SurfaceHoverBrush",
                "SurfaceInsetBrush", "SurfaceHoverStrongBrush", "SurfaceHoverPressedBrush" })
            {
                foreach (var foregroundKey in new[]
                {
                    "TextPrimaryBrush", "TextSecondaryBrush", "TextMutedBrush", "TextStrongBrush",
                    "TextBrightBrush", "TextSubtleBrush", "HealthNeutralTextBrush", "HealthHealthyTextBrush",
                    "HealthWarningTextBrush", "HealthCriticalTextBrush", "AccentBrush", "WarningBrush", "StatusSuccessBrush",
                    "StatusWarningBrush", "TextDisabledBrush", "ProviderCodexBrush", "ProviderAntigravityBrush",
                    "ProviderClaudeCodeBrush", "ProviderGrokBuildBrush", "ProviderGitHubCopilotBrush"
                })
                {
                    Assert.True(
                        ContrastRatio(brushes[foregroundKey], brushes[backgroundKey]) >= 4.5,
                        $"{themeName}: {foregroundKey} on {backgroundKey} must meet 4.5:1 contrast.");
                }
            }
        }
    }

    [Theory]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void CoffeeAccentTextMeetsContrastInNormalAndHoverStates(string file)
    {
        var brushes = ReadBrushes(Path.Combine(FindThemeDirectory(), file));
        Assert.Equal("#00D1E2", brushes["SupportTextBrush"]);
        Assert.Equal("#F2C14E", brushes["SupportBorderBrush"]);
        foreach (var fill in new[] { "SupportFillBrush", "SupportHoverBrush" })
            Assert.True(ContrastRatio(brushes["SupportTextBrush"], brushes[fill]) >= 4.5);
    }

    [Fact]
    public void StaControlCanSwitchThemeDictionariesWithoutApplicationSingleton()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var control = new Border();
                control.Resources.MergedDictionaries.Add(LoadThemeDictionary("DarkTheme.xaml"));
                control.SetResourceReference(Border.BackgroundProperty, "HealthHealthyFillBrush");
                Assert.Equal(Color.FromRgb(16, 185, 129), ((SolidColorBrush)control.Background).Color);

                control.Resources.MergedDictionaries[0] = LoadThemeDictionary("LightTheme.xaml");
                Assert.Equal(Color.FromRgb(5, 150, 105), ((SolidColorBrush)control.Background).Color);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "STA theme resource switch did not finish promptly.");

        if (failure is not null)
        {
            throw new Xunit.Sdk.XunitException($"STA theme toggle failed: {failure}");
        }
    }

    [Fact]
    public void DesktopPickerShowsChangedSelectionWhenClosed()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var root = new Grid();
                root.Resources.MergedDictionaries.Add(LoadThemeDictionary("DarkTheme.xaml"));
                root.Resources.MergedDictionaries.Add(LoadThemeDictionary("DesktopControls.xaml"));
                var options = new[]
                {
                    new PickerOption("System"),
                    new PickerOption("Light"),
                    new PickerOption("Dark")
                };

                var picker = new ComboBox
                {
                    ItemsSource = options,
                    DisplayMemberPath = nameof(PickerOption.Label),
                    SelectedItem = options[0],
                    Style = (Style)root.FindResource("DesktopPicker"),
                    Width = 180
                };
                root.Children.Add(picker);

                root.Measure(new Size(220, 60));
                root.Arrange(new Rect(0, 0, 220, 60));
                root.UpdateLayout();
                Assert.False(picker.IsDropDownOpen);
                Assert.Contains("System", VisibleText(picker));
                var hitArea = Assert.Single(Descendants(picker).OfType<System.Windows.Controls.Primitives.ToggleButton>());
                Assert.InRange(hitArea.ActualWidth, picker.ActualWidth - 2, picker.ActualWidth + 2);

                picker.SelectedItem = options[1];
                root.UpdateLayout();
                var updatedLabel = VisibleText(picker);
                Assert.False(picker.IsDropDownOpen);
                Assert.Contains("Light", updatedLabel);
                Assert.DoesNotContain("System", updatedLabel);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "DesktopPicker visual-tree layout did not finish promptly.");

        if (failure is not null)
        {
            throw new Xunit.Sdk.XunitException($"DesktopPicker selected-label update failed: {failure}");
        }
    }

    [Fact]
    public void OverviewCardsAndMenusUseThemedPresentationWithoutPaidSurfaces()
    {
        var app = FindAppDirectory();
        var workspace = XDocument.Load(Path.Combine(app, "Views", "WorkspaceWindow.xaml"));
        var styles = workspace.Descendants().Where(e => e.Name.LocalName == "Style");
        foreach (var target in new[] { "ItemsControl", "TextBlock" })
            Assert.Contains(styles, s => (string?)s.Attribute("TargetType") == target &&
                s.Elements().Any(e => (string?)e.Attribute("Property") == "Foreground" &&
                    (string?)e.Attribute("Value") == "{DynamicResource TextPrimaryBrush}"));
        Assert.DoesNotContain(workspace.Descendants(), e => e.Name.LocalName == "TabControl");
        foreach (var file in new[] { "Views/WidgetWindow.xaml", "Views/SettingsWindow.xaml", "Views/WorkspaceWindow.xaml", "Tray/TrayManager.cs" })
        {
            var contents = File.ReadAllText(Path.Combine(app, file));
            Assert.DoesNotContain("Unlock Pro", contents);
            Assert.DoesNotContain("Restore purchase", contents);
            Assert.DoesNotContain("Sample Preview", contents);
        }
        Assert.DoesNotContain("ProEntitlements.ForCurrentProcess", File.ReadAllText(Path.Combine(app, "App.xaml.cs")));
    }

    [Fact]
    public void SupportAppearsOnceInBothToolsAndTrayAndUsesTheSharedOptionalLink()
    {
        var app = FindAppDirectory();
        var tools = XDocument.Load(Path.Combine(app, "Views", "WidgetWindow.xaml"));
        var entry = Assert.Single(tools.Descendants(), e => e.Name.LocalName == "MenuItem" &&
            (string?)e.Attribute("Header") == Platform.SupportLink.MenuTitle);
        Assert.Equal("Support_Click", (string?)entry.Attribute("Click"));
        Assert.Contains("SupportLink.Open()", File.ReadAllText(Path.Combine(app, "Views", "WidgetWindow.xaml.cs")));
        Assert.Contains("Items.Add(AIQuotaBar.App.Platform.SupportLink.MenuTitle", File.ReadAllText(Path.Combine(app, "Tray", "TrayManager.cs")));
    }

    private static ResourceDictionary LoadThemeDictionary(string fileName) => new()
    {
        Source = new Uri($"/AIQuotaBar;component/Resources/Themes/{fileName}", UriKind.Relative)
    };

    private static string[] VisibleText(DependencyObject root) => Descendants(root)
        .OfType<TextBlock>()
        .Where(text => text.Visibility == Visibility.Visible && text.ActualWidth > 0 && text.ActualHeight > 0)
        .Select(text => text.Text)
        .ToArray();

    private sealed record PickerOption(string Label);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var childCount = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < childCount; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    private static double ContrastRatio(string foreground, string background)
    {
        var foregroundLuminance = RelativeLuminance(ParseColor(foreground));
        var backgroundLuminance = RelativeLuminance(ParseColor(background));
        var lighter = Math.Max(foregroundLuminance, backgroundLuminance);
        var darker = Math.Min(foregroundLuminance, backgroundLuminance);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static Color ParseColor(string value) => Color.FromRgb(
        byte.Parse(value.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        byte.Parse(value.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        byte.Parse(value.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));

    private static double RelativeLuminance(Color color)
    {
        static double Linearize(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linearize(color.R) + 0.7152 * Linearize(color.G) + 0.0722 * Linearize(color.B);
    }

    private static Dictionary<string, string> ReadBrushes(string path)
    {
        var document = XDocument.Load(path);
        return document.Root!
            .Elements()
            .Where(element => element.Name.LocalName == "SolidColorBrush")
            .ToDictionary(
                element => element.Attribute(XamlNamespace + "Key")!.Value,
                element => element.Attribute("Color")!.Value,
                StringComparer.Ordinal);
    }

    private static string FindThemeDirectory() => Path.Combine(FindAppDirectory(), "Resources", "Themes");

    private static string FindAppDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var appDirectory = Path.Combine(directory.FullName, "src", "AIQuotaBar.App");
            if (Directory.Exists(appDirectory))
            {
                return appDirectory;
            }
        }

        throw new DirectoryNotFoundException("Could not locate the AIQuotaBar.App project sources.");
    }
}
