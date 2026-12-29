using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace BatchMuxer.App;

internal static partial class AppAccent
{
    private static void ApplyGoldResources(ResourceDictionary d)
    {
        var gold = new SolidColorBrush(Parse("#E6B422"));
        foreach (var key in new[]
        {
            "StatusProgressFillBrush", "ProgressBarForeground", "ProgressBarForegroundThemeBrush",
            "ProgressBarIndeterminateForegroundThemeBrush",
            "TabActiveIndicatorBrush",
            "ListViewItemSelectionIndicatorBrush", "ListViewItemSelectionIndicatorPointerOverBrush",
            "ListViewItemSelectionIndicatorPressedBrush",
        })
        {
            d[key] = gold;
        }
        d["ProgressTextBrush"] = new SolidColorBrush(Microsoft.UI.Colors.Black);
    }

    public static Brush ProgressTextBrush() => new SolidColorBrush(Microsoft.UI.Colors.Black);

    public static void ApplyToMuxButton(Button button)
    {
        foreach (var name in new[] { "Light", "Dark", "Default" })
        {
            var d = new ResourceDictionary();
            foreach (var (suffix, color) in new[]
            {
                ("", "#E6B422"),
                ("PointerOver", "#F2CC55"),
                ("Pressed", "#C99B16"),
            })
            {
                var brush = new SolidColorBrush(Parse(color));
                d["AccentButtonBackground" + suffix] = brush;
                d["AccentButtonBorderBrush" + suffix] = brush;
                d["AccentButtonForeground" + suffix] = new SolidColorBrush(Microsoft.UI.Colors.Black);
            }
            button.Resources.ThemeDictionaries[name] = d;
        }
    }

    private sealed class ProgressOverlay
    {
        public required Grid ClipGrid { get; init; }
        public required TextBlock Text { get; init; }
        public required Border FillBorder { get; init; }
    }

    private sealed class PendingText
    {
        public double Percent;
        public bool Dark;
    }

    private static readonly ConditionalWeakTable<TextBlock, ProgressOverlay> ProgressOverlays = new();
    private static readonly ConditionalWeakTable<TextBlock, PendingText> PendingTexts = new();

    public static void SetProgressText(TextBlock label, double percent, bool dark)
    {
        if (!ProgressOverlays.TryGetValue(label, out var overlay))
        {
            if (PendingTexts.TryGetValue(label, out var pending))
            {
                pending.Percent = percent;
                pending.Dark = dark;
            }
            else
            {
                pending = new PendingText { Percent = percent, Dark = dark };
                PendingTexts.Add(label, pending);
                var currentPending = pending;
                void Create()
                {
                    if (ProgressOverlays.TryGetValue(label, out _)) return;
                    if (label.Parent is not Grid parent || parent.Children.OfType<Border>().FirstOrDefault() is not Border fill) return;
                    var copy = new TextBlock
                    {
                        HorizontalAlignment = label.HorizontalAlignment,
                        VerticalAlignment = label.VerticalAlignment,
                        FontSize = label.FontSize,
                        FontWeight = label.FontWeight,
                        Text = FormatPercent(currentPending.Percent),
                    };
                    AutomationProperties.SetAccessibilityView(copy, AccessibilityView.Raw);
                    var clip = new Grid { IsHitTestVisible = false };
                    clip.Children.Add(copy);
                    parent.Children.Add(clip);
                    var created = new ProgressOverlay { ClipGrid = clip, Text = copy, FillBorder = fill };
                    ProgressOverlays.Add(label, created);
                    fill.SizeChanged += (_, _) => UpdateProgressClip(created);
                    parent.SizeChanged += (_, _) => UpdateProgressClip(created);
                    SetProgressText(label, currentPending.Percent, currentPending.Dark);
                }
                if (label.IsLoaded)
                {
                    label.DispatcherQueue.TryEnqueue(() => Create());
                }
                else
                {
                    RoutedEventHandler? loaded = null;
                    loaded = (_, _) =>
                    {
                        label.Loaded -= loaded;
                        label.DispatcherQueue.TryEnqueue(() => Create());
                    };
                    label.Loaded += loaded;
                }
            }
            label.Foreground = Math.Clamp(percent, 0, 100) >= 50
                ? ProgressTextBrush()
                : new SolidColorBrush(Microsoft.UI.Colors.White);
            return;
        }
        if (PendingTexts.TryGetValue(label, out var saved))
        {
            saved.Percent = percent;
            saved.Dark = dark;
        }

        // The unfilled track keeps white text; the filled part uses the text chosen for its color.
        label.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
        overlay.Text.Foreground = ProgressTextBrush();
        overlay.Text.Text = FormatPercent(percent);
        UpdateProgressClip(overlay);
    }

    private static string FormatPercent(double percent) =>
        $"{Math.Round(Math.Clamp(double.IsNaN(percent) ? 0 : percent, 0, 100)):0}%";

    private static void UpdateProgressClip(ProgressOverlay overlay)
    {
        var width = double.IsNaN(overlay.FillBorder.Width) ? 0 : overlay.FillBorder.Width;
        overlay.ClipGrid.Clip = new RectangleGeometry
        {
            Rect = new Rect(0, 0, Math.Max(0, width), 1000),
        };
    }
}
