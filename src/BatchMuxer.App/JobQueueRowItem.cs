using System.ComponentModel;
using System.Globalization;
using BatchMuxer.Core;
using Microsoft.UI.Xaml;

namespace BatchMuxer.App;

/// <summary>Bindable row wrapper for <see cref="JobQueueEntry"/> in the Job Queue ListView.</summary>
public sealed class JobQueueRowItem : INotifyPropertyChanged
{
    /// <summary>Mirrors Settings > General > Time format for every row.</summary>
    public static bool Use24HourTime { get; set; }

    public JobQueueRowItem(JobQueueEntry entry)
    {
        Entry = entry;
    }

    public JobQueueEntry Entry { get; }

    /// <summary>Status column text color: green OK, yellow warnings, red failed, muted canceled, otherwise the default text color.</summary>
    public Microsoft.UI.Xaml.Media.Brush? StatusForeground { get; set; }

    public string StatusText => JobQueueLogic.FormatStatus(Entry.Status);

    public Visibility WarningIconVisibility =>
        JobQueueLogic.HasWarning(Entry) && !JobQueueLogic.HasError(Entry)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public Visibility ErrorIconVisibility =>
        JobQueueLogic.HasError(Entry)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public Visibility SuccessIconVisibility =>
        JobQueueLogic.IsCompletedOk(Entry)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public string Description => Entry.Description;

    public string Type => Entry.Type;

    public string ProgressText => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(Math.Clamp(Entry.Progress, 0, 100)):0}%");

    /// <summary>Progress 0-100 for the row progress bar.</summary>
    public double ProgressPercent => Math.Round(Math.Clamp(Entry.Progress, 0, 100));

    public string DateAddedText => Entry.DateAdded == default
        ? string.Empty
        : Entry.DateAdded.ToLocalTime().ToString(Use24HourTime ? JobTimeFormat.TwentyFourHourPattern : JobTimeFormat.TwelveHourPattern, CultureInfo.InvariantCulture);

    public string DateStartedText => Entry.DateStarted is { } dt
        ? dt.ToLocalTime().ToString(Use24HourTime ? JobTimeFormat.TwentyFourHourPattern : JobTimeFormat.TwelveHourPattern, CultureInfo.InvariantCulture)
        : string.Empty;

    /// <summary>Blank while the job is queued or running; set when it finishes (completed, warning, failed, or canceled).</summary>
    public string DateCompletedText => Entry.DateEnded is { } dt && Entry.Status is not (JobStatus.Pending or JobStatus.Running)
        ? dt.ToLocalTime().ToString(Use24HourTime ? JobTimeFormat.TwentyFourHourPattern : JobTimeFormat.TwelveHourPattern, CultureInfo.InvariantCulture)
        : string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void NotifyChanged()
    {
        var handler = PropertyChanged;
        if (handler is null)
        {
            return;
        }

        handler(this, new PropertyChangedEventArgs(nameof(StatusText)));
        handler(this, new PropertyChangedEventArgs(nameof(WarningIconVisibility)));
        handler(this, new PropertyChangedEventArgs(nameof(ErrorIconVisibility)));
        handler(this, new PropertyChangedEventArgs(nameof(SuccessIconVisibility)));
        handler(this, new PropertyChangedEventArgs(nameof(Description)));
        handler(this, new PropertyChangedEventArgs(nameof(Type)));
        handler(this, new PropertyChangedEventArgs(nameof(ProgressText)));
        handler(this, new PropertyChangedEventArgs(nameof(ProgressPercent)));
        handler(this, new PropertyChangedEventArgs(nameof(DateAddedText)));
        handler(this, new PropertyChangedEventArgs(nameof(DateStartedText)));
        handler(this, new PropertyChangedEventArgs(nameof(DateCompletedText)));
        handler(this, new PropertyChangedEventArgs(nameof(StatusForeground)));
    }
}
