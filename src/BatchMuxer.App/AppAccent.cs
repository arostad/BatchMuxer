using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace BatchMuxer.App;

/// <summary>Fixed BatchMuxer colors, independent of the Windows accent color.</summary>
internal static partial class AppAccent
{
    private const string Fill = "#4F4F4F";

    public static void Apply(ResourceDictionary resources)
    {
        var accent = Parse(Fill);
        ApplyTheme((ResourceDictionary)resources.ThemeDictionaries["Light"], accent, dark: false);
        ApplyTheme((ResourceDictionary)resources.ThemeDictionaries["Dark"], accent, dark: true);

        // Root values let controls that resolve system accent colors outside a theme dictionary use the same palette.
        foreach (var key in new[]
        {
            "SystemAccentColor", "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3",
            "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3",
            "SystemColorHighlightColor", "SystemColorHotlightColor",
        })
        {
            resources[key] = accent;
        }
    }

    public static void Attach(FrameworkElement element)
    {
        foreach (var themeName in new[] { "Light", "Dark" })
        {
            var target = new ResourceDictionary();
            ApplyTheme(target, Parse(Fill), themeName == "Dark");
            element.Resources.ThemeDictionaries[themeName] = target;
        }
    }

    private static string LinkColor(bool dark) => dark ? "#EFB100" : "#8E6700";
    private static string HoverLinkColor(bool dark) => dark ? "#FACA34" : "#745300";
    private static string ActiveLinkColor(bool dark) => dark ? "#FDD877" : "#5D4200";

    public static Brush LinkBrush(bool dark) => new SolidColorBrush(Parse(LinkColor(dark)));

    public static Windows.Foundation.IAsyncOperation<Microsoft.UI.Xaml.Controls.ContentDialogResult> ShowDialogAsync(Microsoft.UI.Xaml.Controls.ContentDialog dialog)
    {
        Attach(dialog);
        if (dialog.Content is FrameworkElement content && content.Resources.ThemeDictionaries.Count == 0)
        {
            Attach(content);
        }
        DialogButtonStandard.Attach(dialog);
        return dialog.ShowAsync();
    }

    private static void ApplyTheme(ResourceDictionary d, Color accent, bool dark)
    {
        var text = Parse("#FFFFFF");
        var hover = dark ? Mix(accent, Parse("#FFFFFF"), 0.12) : Mix(accent, Parse("#000000"), 0.12);
        var pressed = dark ? Mix(accent, Parse("#000000"), 0.12) : Mix(accent, Parse("#FFFFFF"), 0.12);

        foreach (var key in new[]
        {
            "SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3",
            "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3",
        })
        {
            d[key] = accent;
        }

        foreach (var key in new[]
        {
            "AccentFillColorDefaultBrush", "AccentAAFillColorDefaultBrush",
            "AccentTextFillColorPrimaryBrush", "AccentTextFillColorTertiaryBrush",
            "HyperlinkForegroundThemeBrush", "HyperlinkButtonForeground", "SystemControlHyperlinkTextBrush",
            "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundFillIndeterminate",
            "CheckBoxCheckBackgroundStrokeChecked", "CheckBoxCheckBackgroundStrokeIndeterminate",
            "AccentButtonBackground", "AccentButtonBorderBrush",
            "ProgressBarForeground", "ProgressRingForegroundThemeBrush",
            "SystemControlForegroundAccentBrush", "SystemControlBackgroundAccentBrush",
            "SystemControlHighlightAccentBrush", "SystemFillColorAttentionBrush",
            "StatusProgressFillBrush", "TabActiveIndicatorBrush",
        })
        {
            d[key] = new SolidColorBrush(accent);
        }

        foreach (var key in new[]
        {
            "AccentFillColorSecondaryBrush", "AccentAAFillColorSecondaryBrush",
            "AccentTextFillColorSecondaryBrush", "HyperlinkPointerOverForegroundThemeBrush",
            "HyperlinkButtonForegroundPointerOver",
            "CheckBoxCheckBackgroundFillCheckedPointerOver", "CheckBoxCheckBackgroundFillIndeterminatePointerOver",
            "CheckBoxCheckBackgroundStrokeCheckedPointerOver", "CheckBoxCheckBackgroundStrokeIndeterminatePointerOver",
            "AccentButtonBackgroundPointerOver", "AccentButtonBorderBrushPointerOver",
        })
        {
            d[key] = new SolidColorBrush(hover);
        }

        foreach (var key in new[]
        {
            "AccentFillColorTertiaryBrush", "AccentAAFillColorTertiaryBrush",
            "HyperlinkPressedForegroundThemeBrush", "HyperlinkButtonForegroundPressed",
            "CheckBoxCheckBackgroundFillCheckedPressed", "CheckBoxCheckBackgroundFillIndeterminatePressed",
            "CheckBoxCheckBackgroundStrokeCheckedPressed", "CheckBoxCheckBackgroundStrokeIndeterminatePressed",
            "AccentButtonBackgroundPressed", "AccentButtonBorderBrushPressed",
        })
        {
            d[key] = new SolidColorBrush(pressed);
        }

        foreach (var key in new[]
        {
            "TextOnAccentFillColorPrimaryBrush", "TextOnAccentFillColorSecondaryBrush",
            "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed",
            "CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckGlyphForegroundCheckedPointerOver",
            "CheckBoxCheckGlyphForegroundCheckedPressed", "CheckBoxCheckGlyphForegroundIndeterminate",
            "CheckBoxCheckGlyphForegroundIndeterminatePointerOver", "CheckBoxCheckGlyphForegroundIndeterminatePressed",
            "AppAccentOnAccentBrush",
        })
        {
            d[key] = new SolidColorBrush(text);
        }

        ApplyRemainingAccentResources(d, accent, hover, pressed, dark);

        var link = new SolidColorBrush(Parse(LinkColor(dark)));
        var active = new SolidColorBrush(Parse(ActiveLinkColor(dark)));
        foreach (var key in new[]
        {
            "HyperlinkForegroundThemeBrush", "HyperlinkButtonForeground", "SystemControlHyperlinkTextBrush",
            "HyperlinkForeground", "InfoBarHyperlinkButtonForeground",
        })
        {
            d[key] = link;
        }
        var linkHover = new SolidColorBrush(Parse(HoverLinkColor(dark)));
        foreach (var key in new[]
        {
            "HyperlinkPointerOverForegroundThemeBrush", "HyperlinkButtonForegroundPointerOver", "HyperlinkForegroundPointerOver",
        })
        {
            d[key] = linkHover;
        }
        foreach (var key in new[]
        {
            "HyperlinkPressedForegroundThemeBrush", "HyperlinkButtonForegroundPressed", "HyperlinkForegroundPressed",
        })
        {
            d[key] = active;
        }

        ApplyGoldResources(d);
    }

    private static Color Parse(string hex)
    {
        var value = Convert.ToUInt32(hex.TrimStart('#'), 16);
        return Color.FromArgb(255, (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    private static Color Mix(Color a, Color b, double amount)
    {
        byte C(byte x, byte y) => (byte)Math.Round(x + ((y - x) * amount));
        return Color.FromArgb(255, C(a.R, b.R), C(a.G, b.G), C(a.B, b.B));
    }
}
