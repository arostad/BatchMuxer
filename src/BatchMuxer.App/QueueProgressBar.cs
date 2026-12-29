using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BatchMuxer.App;

/// <summary>Per-row Job Queue progress bar, drawn like the two progress bars in the bottom status bar.</summary>
public sealed partial class QueueProgressBar : UserControl
{
    public static readonly DependencyProperty PercentProperty = DependencyProperty.Register(
        nameof(Percent),
        typeof(double),
        typeof(QueueProgressBar),
        new PropertyMetadata(0.0, (d, _) => ((QueueProgressBar)d).UpdateFill()));

    public QueueProgressBar()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateFill();
        ActualThemeChanged += (_, _) => UpdateFill();
    }

    public double Percent
    {
        get => (double)GetValue(PercentProperty);
        set => SetValue(PercentProperty, value);
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => UpdateFill();

    private void UpdateFill()
    {
        var pct = Math.Clamp(double.IsNaN(Percent) ? 0 : Percent, 0, 100);
        var maxFillWidth = Math.Max(0, ActualWidth - 2);
        Fill.Width = Math.Round(pct / 100.0 * maxFillWidth);
        AppAccent.SetProgressText(PercentText, pct, (ActualTheme == ElementTheme.Dark || (ActualTheme == ElementTheme.Default && Application.Current.RequestedTheme == ApplicationTheme.Dark)));
        PercentText.Text = string.Create(CultureInfo.InvariantCulture, $"{Math.Round(pct):0}%");
    }
}
