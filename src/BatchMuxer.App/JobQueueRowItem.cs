using System.ComponentModel;
using System.Globalization;
using BatchMuxer.Core;
using Microsoft.UI.Xaml;

namespace BatchMuxer.App;

/// <summary>Bindable row wrapper for <see cref="JobQueueEntry"/> in the Job Queue ListView.</summary>
public sealed class JobQueueRowItem : INotifyPropertyChanged
{
    public JobQueueRowItem(JobQueueEntry entry)
    {
        Entry = entry;
    }

    public JobQueueEntry Entry { get; }

    public string StatusText => JobQueueLogic.FormatStatus(Entry.Status);

    public Visibility WarningIconVisibility =>
        JobQueueLogic.HasWarning(Entry) && !JobQueueLogic.HasError(Entry)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public Visibility ErrorIconVisibility =>
        JobQueueLogic.HasError(Entry)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public string Description => Entry.Description;

    public string Type => Entry.Type;

    public string ProgressText => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(Math.Clamp(Entry.Progress, 0, 100)):0}%");

    public string DateAddedText => Entry.DateAdded == default
        ? string.Empty
        : Entry.DateAdded.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture);

    public string DateStartedText => Entry.DateStarted is { } dt
        ? dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture)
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
        handler(this, new PropertyChangedEventArgs(nameof(Description)));
        handler(this, new PropertyChangedEventArgs(nameof(Type)));
        handler(this, new PropertyChangedEventArgs(nameof(ProgressText)));
        handler(this, new PropertyChangedEventArgs(nameof(DateAddedText)));
        handler(this, new PropertyChangedEventArgs(nameof(DateStartedText)));
    }
}
