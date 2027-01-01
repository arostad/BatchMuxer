using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace BatchMuxer.App;

/// <summary>
/// App-wide dialog button standard, matching the About window footer: buttons sized to their label with a
/// minimum width of 120 DIP, in the footer band, right-aligned, with the primary (gold) button rightmost.
/// Applied centrally from <see cref="AppAccent.ShowDialogAsync"/> so every ContentDialog follows it.
/// </summary>
internal static class DialogButtonStandard
{
    public const double MinButtonWidth = 120;

    public static void Attach(ContentDialog dialog)
    {
        dialog.LayoutUpdated -= OnLayoutUpdated;
        dialog.LayoutUpdated += OnLayoutUpdated;
        dialog.Opened -= OnOpened;
        dialog.Opened += OnOpened;
        dialog.ActualThemeChanged -= OnThemeChanged;
        dialog.ActualThemeChanged += OnThemeChanged;
    }

    private static void OnLayoutUpdated(object? sender, object args)
    {
        if (sender is ContentDialog d)
        {
            ApplyChrome(d);
            if (FindCommandSpace(d) is Grid command
                && command.ColumnDefinitions.Count == 5
                && command.ColumnDefinitions[0].Width.IsStar)
            {
                Apply(d);
            }
        }
    }

    private static void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        Apply(sender);
        foreach (var delay in new[] { 50, 200, 600 })
        {
            var timer = sender.DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(delay);
            timer.IsRepeating = false;
            timer.Tick += (s, _) =>
            {
                s.Stop();
                if (FindCommandSpace(sender) is Grid command && command.ColumnDefinitions.Count == 5)
                {
                    Apply(sender);
                }
            };
            timer.Start();
        }
    }

    public static void Recolor(ContentDialog dialog, ElementTheme? theme = null)
    {
        var resolved = theme ?? (dialog.RequestedTheme == ElementTheme.Default ? dialog.ActualTheme : dialog.RequestedTheme);
        foreach (var name in new[] { "Container", "LayoutRoot", "BackgroundElement", "ContentScrollViewer" })
        {
            if (FindNamedInDialog(dialog, name) is FrameworkElement part)
            {
                part.RequestedTheme = resolved;
            }
        }

        ApplyChrome(dialog);
        if (FindCommandSpace(dialog) is Grid command)
        {
            ApplyFooterBrush(command, dialog);
        }
    }

    public static void Apply(ContentDialog dialog)
    {
        ApplyChrome(dialog);

        if (FindCommandSpace(dialog) is not Grid command)
        {
            return;
        }

        var primary = FindNamed(command, "PrimaryButton") as Button;
        var secondary = FindNamed(command, "SecondaryButton") as Button;
        var close = FindNamed(command, "CloseButton") as Button;
        var visible = new[] { primary, secondary, close }
            .Where(b => b is not null && b.Visibility == Visibility.Visible && !string.IsNullOrEmpty(b.Content as string))
            .Select(b => b!)
            .ToList();
        if (visible.Count == 0)
        {
            return;
        }

        // Rightmost: the primary button when there is one, otherwise the default button, otherwise the only button.
        Button rightmost;
        if (primary is not null && visible.Contains(primary))
        {
            rightmost = primary;
        }
        else if (dialog.DefaultButton == ContentDialogButton.Secondary && secondary is not null && visible.Contains(secondary))
        {
            rightmost = secondary;
        }
        else
        {
            rightmost = close is not null && visible.Contains(close) ? close : visible[^1];
        }

        // Others keep their template order, but Close (Cancel) sits directly left of the rightmost button.
        var others = visible.Where(b => b != rightmost).ToList();
        if (close is not null && others.Contains(close))
        {
            others.Remove(close);
            others.Add(close);
        }

        command.HorizontalAlignment = HorizontalAlignment.Stretch;
        command.ColumnDefinitions.Clear();
        command.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var ordered = others.Append(rightmost).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            command.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var button = ordered[i];
            Grid.SetColumn(button, i + 1);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.MinWidth = MinButtonWidth;
            button.Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0);
        }

        if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var accent) && accent is Style accentStyle)
        {
            rightmost.Style = accentStyle;
        }

        AppAccent.ApplyToMuxButton(rightmost);
        var gold = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 239, 177, 0));
        foreach (var key in new[] { "AccentButtonBackground", "AccentButtonBackgroundPointerOver", "AccentButtonBackgroundPressed", "AccentButtonBorderBrush", "AccentButtonBorderBrushPointerOver", "AccentButtonBorderBrushPressed" })
        {
            rightmost.Resources[key] = gold;
        }

        foreach (var key in new[] { "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed" })
        {
            rightmost.Resources[key] = new SolidColorBrush(Microsoft.UI.Colors.Black);
        }
        if (Application.Current.Resources.TryGetValue("DefaultButtonStyle", out var normal) && normal is Style normalStyle)
        {
            foreach (var other in others)
            {
                other.Style = normalStyle;
            }
        }

        rightmost.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 239, 177, 0));
        rightmost.Foreground = new SolidColorBrush(Microsoft.UI.Colors.Black);
        command.Padding = new Thickness(24, 16, 24, 16);
        ApplyFooterBrush(command, dialog);
    }

    private static void OnThemeChanged(FrameworkElement sender, object args)
    {
        if (sender is ContentDialog dialog)
        {
            ApplyChrome(dialog);
            if (FindCommandSpace(dialog) is Grid command)
            {
                ApplyFooterBrush(command, dialog);
            }
        }
    }

    private static bool IsDark(ContentDialog dialog) =>
        (dialog.RequestedTheme == ElementTheme.Default ? dialog.ActualTheme : dialog.RequestedTheme) != ElementTheme.Light;

    private static void ApplyChrome(ContentDialog dialog)
    {
        var dark = IsDark(dialog);
        var body = AppAccent.BodyBrush(dark);
        var border = AppAccent.BorderBrush(dark);

        dialog.Background = body;
        dialog.BorderBrush = border;
        dialog.Resources["ContentDialogBackground"] = body;
        dialog.Resources["ContentDialogBorderBrush"] = border;
        dialog.Resources["ContentDialogBorderThemeBrush"] = border;

        if (FindBackgroundElement(dialog) is Border background)
        {
            background.Background = body;
            background.BorderBrush = border;
        }

        if (FindNamedInDialog(dialog, "ContentScrollViewer") is ScrollViewer scroller)
        {
            scroller.Background = body;
            if (scroller.Content is Grid overlay)
            {
                overlay.Background = body;
                overlay.BorderBrush = border;
            }
            else if (scroller.Content is Border overlayBorder)
            {
                overlayBorder.Background = body;
                overlayBorder.BorderBrush = border;
            }
        }

        PaintPanes(dialog.Content as DependencyObject, border);
    }

    /// <summary>
    /// Inner lists, detail panes, and their frames keep their own fills and use the window border, whether or not
    /// the dialog's root content is a ScrollViewer.
    /// </summary>
    private static void PaintPanes(DependencyObject? node, Brush border)
    {
        if (node is null or Button)
        {
            return;
        }

        if (node is ScrollViewer viewer)
        {
            if (viewer.Parent is Border frame)
            {
                frame.BorderBrush = border;
            }
        }
        else if (node is ListViewBase list)
        {
            if (list.Parent is Border frame)
            {
                frame.BorderBrush = border;
            }
        }

        if (node is Panel panel)
        {
            foreach (var child in panel.Children)
            {
                if (child is DependencyObject item)
                {
                    PaintPanes(item, border);
                }
            }

            return;
        }

        if (node is Border wrapper)
        {
            PaintPanes(wrapper.Child, border);
            return;
        }

        if (node is ContentControl host && host.Content is DependencyObject hosted)
        {
            PaintPanes(hosted, border);
        }
    }

    private static Border? FindBackgroundElement(ContentDialog dialog)
    {
        if (dialog.Content is DependencyObject content)
        {
            for (var parent = VisualTreeHelper.GetParent(content); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            {
                if (parent is Border background && background.Name == "BackgroundElement")
                {
                    return background;
                }
            }
        }

        return FindNamedInDialog(dialog, "BackgroundElement") as Border;
    }

    private static void ApplyFooterBrush(Grid command, ContentDialog dialog)
    {
        var dark = IsDark(dialog);
        command.Background = AppAccent.FooterBrush(dark);
        command.BorderBrush = AppAccent.FooterBorderBrush(dark);
        command.BorderThickness = new Thickness(0, 1, 0, 0);
    }

    private static DependencyObject? FindNamedInDialog(ContentDialog dialog, string name)
    {
        if (FindNamed(dialog, name) is { } direct)
        {
            return direct;
        }

        if (dialog.XamlRoot is { } root)
        {
            foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root))
            {
                if (popup.Child is { } child && FindNamed(child, name) is { } found && PopupBelongsTo(dialog, child))
                {
                    return found;
                }
            }
        }

        return null;
    }

    private static Grid? FindCommandSpace(ContentDialog dialog)
    {
        if (FindNamed(dialog, "CommandSpace") is Grid direct)
        {
            return direct;
        }

        if (dialog.XamlRoot is { } root)
        {
            foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root))
            {
                if (popup.Child is { } child && FindNamed(child, "CommandSpace") is Grid found && PopupBelongsTo(dialog, child))
                {
                    return found;
                }
            }
        }

        return null;
    }

    private static bool PopupBelongsTo(ContentDialog dialog, DependencyObject popupChild)
    {
        if (dialog.Content is DependencyObject content && Contains(popupChild, content))
        {
            return true;
        }

        for (var node = popupChild; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (ReferenceEquals(node, dialog))
            {
                return true;
            }
        }

        return dialog.Title is string title && FindText(popupChild, title);
    }

    private static bool Contains(DependencyObject root, DependencyObject target)
    {
        if (ReferenceEquals(root, target))
        {
            return true;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (Contains(VisualTreeHelper.GetChild(root, i), target))
            {
                return true;
            }
        }

        if (root is Panel panel)
        {
            foreach (var child in panel.Children)
            {
                if (child is DependencyObject item && Contains(item, target))
                {
                    return true;
                }
            }
        }
        else if (root is ContentControl host && host.Content is DependencyObject hosted)
        {
            return Contains(hosted, target);
        }
        else if (root is Border border && border.Child is DependencyObject inner)
        {
            return Contains(inner, target);
        }

        return false;
    }

    private static bool FindText(DependencyObject root, string text)
    {
        if (root is TextBlock tb && tb.Text == text)
        {
            return true;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (FindText(VisualTreeHelper.GetChild(root, i), text))
            {
                return true;
            }
        }

        return false;
    }

    public static DependencyObject? FindNamed(DependencyObject root, string name)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement fe && fe.Name == name)
            {
                return fe;
            }

            if (FindNamed(child, name) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
