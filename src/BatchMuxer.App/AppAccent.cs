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

    private static string LinkColor(bool dark) => dark ? "#EFB100" : "#E4000000";

    public static Brush LinkBrush(bool dark) => new SolidColorBrush(Parse(LinkColor(dark)));

    public static Color TitleBarColor(bool dark) => dark ? Parse("#202020") : Parse("#E3E3E3");
    public static Color BodyColor(bool dark) => dark ? Parse("#2B2B2B") : Parse("#EEEEEE");
    public static Color PaneColor(bool dark) => dark ? Parse("#2C2C2C") : Parse("#F7F7F7");
    public static Color BorderColor(bool dark) => dark ? Parse("#383838") : Parse("#CDCDCD");
    public static Color FooterColor(bool dark) => dark ? Parse("#202020") : Parse("#E3E3E3");
    public static Color FooterBorderColor(bool dark) => dark ? Parse("#1A1A1A") : Parse("#CDCDCD");

    public static SolidColorBrush TitleBarBrush(bool dark) => new(TitleBarColor(dark));
    public static SolidColorBrush BodyBrush(bool dark) => new(BodyColor(dark));
    public static SolidColorBrush PaneBrush(bool dark) => new(PaneColor(dark));
    public static SolidColorBrush BorderBrush(bool dark) => new(BorderColor(dark));
    public static SolidColorBrush FooterBrush(bool dark) => new(FooterColor(dark));
    public static SolidColorBrush FooterBorderBrush(bool dark) => new(FooterBorderColor(dark));

    private static readonly List<WeakReference<FrameworkElement>> LiveThemeTargets = [];
    private static ElementTheme? LiveTheme;
    public static event Action? LiveThemeChanged;

    /// <summary>Open Settings, About, and ContentDialogs follow MainWindow theme overrides, including System.</summary>
    public static void FollowLiveTheme(FrameworkElement element)
    {
        PruneLiveThemeTargets();
        for (var i = LiveThemeTargets.Count - 1; i >= 0; i--)
        {
            if (LiveThemeTargets[i].TryGetTarget(out var existing) && ReferenceEquals(existing, element))
            {
                LiveThemeTargets.RemoveAt(i);
            }
        }

        LiveThemeTargets.Add(new WeakReference<FrameworkElement>(element));
        if (LiveTheme is { } theme)
        {
            element.RequestedTheme = theme;
        }
    }

    public static void ApplyLiveTheme(ElementTheme theme)
    {
        LiveTheme = theme;
        PruneLiveThemeTargets();
        foreach (var reference in LiveThemeTargets)
        {
            if (!reference.TryGetTarget(out var element))
            {
                continue;
            }

            element.RequestedTheme = theme;
            if (element.XamlRoot is { } root)
            {
                foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root))
                {
                    if (popup.Child is FrameworkElement child)
                    {
                        child.RequestedTheme = theme;
                    }
                }
            }

            if (element is Microsoft.UI.Xaml.Controls.ContentDialog dialog)
            {
                DialogButtonStandard.Recolor(dialog, theme);
            }
        }

        LiveThemeChanged?.Invoke();
    }

    private static void PruneLiveThemeTargets()
    {
        for (var i = LiveThemeTargets.Count - 1; i >= 0; i--)
        {
            if (!LiveThemeTargets[i].TryGetTarget(out _))
            {
                LiveThemeTargets.RemoveAt(i);
            }
        }
    }

    public static Windows.Foundation.IAsyncOperation<Microsoft.UI.Xaml.Controls.ContentDialogResult> ShowDialogAsync(Microsoft.UI.Xaml.Controls.ContentDialog dialog)
    {
        Attach(dialog);
        if (dialog.Content is FrameworkElement content && content.Resources.ThemeDictionaries.Count == 0)
        {
            Attach(content);
        }
        DialogButtonStandard.Attach(dialog);
        FollowLiveTheme(dialog);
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
        foreach (var key in new[]
        {
            "HyperlinkForegroundThemeBrush", "HyperlinkButtonForeground", "SystemControlHyperlinkTextBrush",
            "HyperlinkForeground", "InfoBarHyperlinkButtonForeground",
        })
        {
            d[key] = link;
        }
        foreach (var key in new[]
        {
            "HyperlinkPointerOverForegroundThemeBrush", "HyperlinkButtonForegroundPointerOver", "HyperlinkForegroundPointerOver",
        })
        {
            d[key] = link;
        }
        foreach (var key in new[]
        {
            "HyperlinkPressedForegroundThemeBrush", "HyperlinkButtonForegroundPressed", "HyperlinkForegroundPressed",
        })
        {
            d[key] = link;
        }

        foreach (var key in new[] { "HyperlinkButtonBackgroundPointerOver", "HyperlinkButtonBackgroundPressed" })
        {
            d[key] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        }

        ApplyGoldResources(d);

        if (!dark)
        {
            ApplyLightPalette(d);
        }

        ApplyDialogChrome(d, dark);
    }

    /// <summary>
    /// Light A control fills. Assigned as new brushes on our Light dictionary so WinUI defaults are
    /// overridden without mutating brushes shared with Dark.
    /// </summary>
    private static void ApplyLightPalette(ResourceDictionary d)
    {
        void Set(string key, string hex) => d[key] = new SolidColorBrush(Parse(hex));

        Set("ApplicationPageBackgroundThemeBrush", "#EEEEEE");
        Set("SolidBackgroundFillColorBaseBrush", "#EEEEEE");
        Set("TextControlBackground", "#F7F7F7");
        Set("TextControlBackgroundFocused", "#F7F7F7");
        Set("ControlFillColorDefaultBrush", "#F7F7F7");
        Set("ControlFillColorInputActiveBrush", "#F7F7F7");
        Set("ButtonBackground", "#F7F7F7");
        Set("ComboBoxBackground", "#F7F7F7");
        Set("CardBackgroundFillColorDefaultBrush", "#F7F7F7");
        Set("CardBackgroundFillColorSecondaryBrush", "#F7F7F7");
        Set("LayerFillColorDefaultBrush", "#F7F7F7");
        Set("LayerFillColorAltBrush", "#F7F7F7");
        Set("CheckBoxCheckBackgroundFillUnchecked", "#F7F7F7");
        Set("TextControlBackgroundPointerOver", "#EDEDED");
        Set("ControlFillColorSecondaryBrush", "#EDEDED");
        Set("ButtonBackgroundPointerOver", "#EDEDED");
        Set("ComboBoxBackgroundPointerOver", "#EDEDED");
        Set("ControlFillColorTertiaryBrush", "#E3E3E3");
        Set("ButtonBackgroundPressed", "#E3E3E3");
        Set("ComboBoxBackgroundPressed", "#E3E3E3");
        Set("TextControlBackgroundDisabled", "#EEEEEE");
        Set("ButtonBackgroundDisabled", "#EEEEEE");
        Set("ControlFillColorDisabledBrush", "#EEEEEE");
        Set("DividerStrokeColorDefaultBrush", "#CDCDCD");
        Set("CardStrokeColorDefaultBrush", "#CDCDCD");
        Set("ListViewItemBackgroundPointerOver", "#10000000");
        Set("ListViewItemBackgroundPressed", "#20000000");
        Set("ListViewItemBackgroundSelected", "#40EFB100");
        Set("ListViewItemBackgroundSelectedPointerOver", "#55EFB100");
        Set("ListViewItemBackgroundSelectedPressed", "#55EFB100");
        Set("TextFillColorSecondaryBrush", "#404040");
        Set("TextControlPlaceholderForeground", "#404040");
        Set("TextFillColorTertiaryBrush", "#454545");
    }

    /// <summary>ContentDialog chrome: body and border follow the window palette. Smoke overlay is left alone.</summary>
    private static void ApplyDialogChrome(ResourceDictionary d, bool dark)
    {
        var body = BodyBrush(dark);
        var border = BorderBrush(dark);
        d["ContentDialogBackground"] = body;
        d["ContentDialogBorderBrush"] = border;
        d["ContentDialogBorderThemeBrush"] = border;
        // The template paints title+content with ContentDialogTopOverlay (LayerFillColorAlt = #FFFFFF in Light).
        d["ContentDialogTopOverlay"] = body;
        d["ContentDialogSeparatorBorderBrush"] = border;
    }

    private static Color Parse(string hex)
    {
        hex = hex.TrimStart('#');
        var value = Convert.ToUInt32(hex, 16);
        return hex.Length == 6
            ? Color.FromArgb(255, (byte)(value >> 16), (byte)(value >> 8), (byte)value)
            : Color.FromArgb((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    private static Color Mix(Color a, Color b, double amount)
    {
        byte C(byte x, byte y) => (byte)Math.Round(x + ((y - x) * amount));
        return Color.FromArgb(255, C(a.R, b.R), C(a.G, b.G), C(a.B, b.B));
    }
}
