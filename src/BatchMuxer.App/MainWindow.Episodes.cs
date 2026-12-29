using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace BatchMuxer.App;

public partial class MainWindow
{
    private EpisodeItem? _previewEpisode;
    private CheckboxGesture? _checkboxGesture;
    private bool _removingEpisodes;

    private sealed record CheckboxGesture(EpisodeItem Item, List<EpisodeItem> Selection, EpisodeItem? Preview);

    private EpisodeItem? PreviewEpisode =>
        _previewEpisode is not null && _episodes.Contains(_previewEpisode)
            ? _previewEpisode
            : EpisodeList.SelectedItems.OfType<EpisodeItem>().FirstOrDefault();

    private List<EpisodeItem> SelectedEpisodes()
    {
        var selected = EpisodeList.SelectedItems.OfType<EpisodeItem>().ToHashSet();
        return _episodes.Where(selected.Contains).ToList();
    }

    private void InitializeEpisodeMultiSelect()
    {
        RootGrid.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(RootGrid_PointerPressed), true);
        EpisodeList.GotFocus += EpisodeList_GotFocus;
        EpisodeList.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(EpisodeList_PointerPressed), true);
        EpisodeList.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(EpisodeList_KeyDown), true);
        RootGrid.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(RootGrid_EndPointer), true);
        RootGrid.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(RootGrid_EndPointer), true);
    }

    private void SetPreviewEpisode(EpisodeItem? item)
    {
        if (item is null || ReferenceEquals(_previewEpisode, item))
        {
            return;
        }

        _previewEpisode = item;
        ShowSelected();
    }

    private void EpisodeList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_removingEpisodes || _restoringEpisodeSelection)
        {
            return;
        }

        if (_checkboxGesture is { } gesture)
        {
            RestoreCheckboxSelection(gesture);
            return;
        }

        var added = e.AddedItems.OfType<EpisodeItem>().Where(_episodes.Contains).ToList();
        if (added.Count > 0)
        {
            _previewEpisode = added[^1];
        }
        else if (_previewEpisode is null || !EpisodeList.SelectedItems.Contains(_previewEpisode))
        {
            var remaining = SelectedEpisodes();
            if (remaining.Count > 0)
            {
                _previewEpisode = remaining[^1];
            }
        }

        ShowSelected();
    }

    private void EpisodeInclude_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox box && _hookedEpisodeCheckboxes.TryGetValue(box, out _) == false)
        {
            _hookedEpisodeCheckboxes.Add(box, new object());
            box.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(EpisodeInclude_PointerPressed), true);
        }
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CheckBox, object> _hookedEpisodeCheckboxes = new();

    // The checkbox receives the bubbling event before its ListViewItem does.
    private void EpisodeInclude_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _checkboxGesture = null;
        if (sender is CheckBox { DataContext: EpisodeItem item } &&
            !e.GetCurrentPoint(RootGrid).Properties.IsRightButtonPressed)
        {
            _checkboxGesture = new CheckboxGesture(item, SelectedEpisodes(), PreviewEpisode);
        }
    }

    private void RootGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (ContainerFromSource<CheckBox>(e.OriginalSource, EpisodeList) is not { } box ||
            ContainerFromSource<ListViewItem>(box, EpisodeList) is null)
        {
            _checkboxGesture = null;
        }
    }

    private void RestoreCheckboxSelection(CheckboxGesture gesture)
    {
        var current = SelectedEpisodes();
        var desired = gesture.Selection.Where(_episodes.Contains).ToList();
        if (current.Count != desired.Count || current.Any(x => !desired.Contains(x)))
        {
            _restoringEpisodeSelection = true;
            try
            {
                EpisodeList.SelectedItems.Clear();
                foreach (var item in desired)
                {
                    EpisodeList.SelectedItems.Add(item);
                }
            }
            finally
            {
                _restoringEpisodeSelection = false;
            }
        }
    }

    private bool _restoringEpisodeSelection;

    private void EpisodeInclude_Tapped(object sender, TappedRoutedEventArgs e)
    {
        e.Handled = true;
    }

    private void EpisodeInclude_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        e.Handled = true;
    }

    private void EpisodeList_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_checkboxGesture is not null)
        {
            return;
        }

        var container = ContainerFromSource<ListViewItem>(e.OriginalSource, EpisodeList);
        if (container is not null && EpisodeList.ItemFromContainer(container) is EpisodeItem item)
        {
            SetPreviewEpisode(item);
        }
    }

    private void EpisodeList_GotFocus(object sender, RoutedEventArgs e)
    {
        if (_removingEpisodes || _checkboxGesture is not null)
        {
            return;
        }

        var container = ContainerFromSource<ListViewItem>(e.OriginalSource, EpisodeList);
        if (container is not null && EpisodeList.ItemFromContainer(container) is EpisodeItem item)
        {
            SetPreviewEpisode(item);
        }
    }

    private void EpisodeList_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        _checkboxGesture = null;
    }

    private void RootGrid_EndPointer(object sender, PointerRoutedEventArgs e)
    {
        if (_checkboxGesture is { } gesture)
        {
            EndCheckboxGesture(gesture);
        }
    }

    private void EndCheckboxGesture(CheckboxGesture gesture)
    {
        // Keep the captured selection through the remainder of this pointer event.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!ReferenceEquals(_checkboxGesture, gesture))
            {
                return;
            }

            RestoreCheckboxSelection(gesture);
            _checkboxGesture = null;
        });
    }
}
