using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace BatchMuxer.App;

/// <summary>
/// ScrollViewer template for Settings tabs. This is the native WinUI ScrollViewer template, so the vertical
/// ScrollBar keeps its thin indicator and expands to the native look on hover. The only changes:
/// transitions that would hide the indicator (to NoIndicator) keep the thin contracted MouseIndicator instead,
/// and the content sits in its own column so it never runs under the scrollbar.
/// ScrollViewer still removes the bar automatically when the content fits.
/// </summary>
internal static class AlwaysVisibleScrollViewer
{
    /// <summary>
    /// The native viewer starts in NoIndicator, which collapses the scrollbar and draws nothing.
    /// Show the contracted mouse indicator (thin thumb, no arrows, no track) once loaded, after scrolling,
    /// and shortly after the pointer leaves, which is when the native fade-out would otherwise hide it.
    /// </summary>
    public static void KeepThinIndicator(ScrollViewer viewer)
    {
        viewer.Loaded += (_, _) =>
        {
            ShowThin(viewer);
            foreach (var ms in new[] { 300, 1200, 3000 })
            {
                var timer = viewer.DispatcherQueue.CreateTimer();
                timer.Interval = TimeSpan.FromMilliseconds(ms);
                timer.IsRepeating = false;
                timer.Tick += (_, _) => ShowThin(viewer);
                timer.Start();
            }
        };
        viewer.ViewChanged += (_, _) => ShowThin(viewer);
        viewer.PointerExited += (_, _) =>
        {
            var timer = viewer.DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(2600);
            timer.IsRepeating = false;
            timer.Tick += (_, _) => ShowThin(viewer);
            timer.Start();
        };
    }

    private static void ShowThin(ScrollViewer viewer)
    {
        if (FindTemplateBar(viewer) is not Microsoft.UI.Xaml.Controls.Primitives.ScrollBar bar)
        {
            return;
        }

        bar.IndicatorMode = Microsoft.UI.Xaml.Controls.Primitives.ScrollingIndicatorMode.MouseIndicator;
        if (FindNamed(bar, "VerticalRoot") is UIElement root)
        {
            root.Visibility = Visibility.Visible;
        }

        if (FindNamed(bar, "VerticalThumb") is UIElement thumb)
        {
            thumb.Opacity = 1;
        }
    }

    private static FrameworkElement? FindTemplateBar(DependencyObject parent)
    {
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is ScrollContentPresenter)
            {
                continue;
            }

            if (child is Microsoft.UI.Xaml.Controls.Primitives.ScrollBar bar && bar.Name == "VerticalScrollBar")
            {
                return bar;
            }

            if (FindTemplateBar(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static FrameworkElement? FindNamed(DependencyObject parent, string name)
    {
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement element && element.Name == name)
            {
                return element;
            }

            if (FindNamed(child, name) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static ControlTemplate? _template;

    public static ControlTemplate Template =>
        _template ??= (ControlTemplate)((ResourceDictionary)XamlReader.Load(TemplateXaml))["Template"];


    private const string TemplateXaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
                <ControlTemplate x:Key=""Template"" TargetType=""ScrollViewer"">
                    <Border x:Name=""Root"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" CornerRadius=""{TemplateBinding CornerRadius}"">

                        <VisualStateManager.VisualStateGroups>
                            <VisualStateGroup x:Name=""ScrollingIndicatorStates"">

                                <VisualStateGroup.Transitions>
                                    <VisualTransition From=""MouseIndicator"" To=""NoIndicator"">

                                        <Storyboard>
                                            <ObjectAnimationUsingKeyFrames Storyboard.TargetName=""VerticalScrollBar"" Storyboard.TargetProperty=""IndicatorMode"">
                                                <DiscreteObjectKeyFrame KeyTime=""{ThemeResource ScrollViewerSeparatorContractDelay}"">
                                                    <DiscreteObjectKeyFrame.Value>
                                                        <ScrollingIndicatorMode>MouseIndicator</ScrollingIndicatorMode>
                                                    </DiscreteObjectKeyFrame.Value>
                                                </DiscreteObjectKeyFrame>
                                            </ObjectAnimationUsingKeyFrames>
                                            <ObjectAnimationUsingKeyFrames Storyboard.TargetName=""HorizontalScrollBar"" Storyboard.TargetProperty=""IndicatorMode"">
                                                <DiscreteObjectKeyFrame KeyTime=""{ThemeResource ScrollViewerSeparatorContractDelay}"">
                                                    <DiscreteObjectKeyFrame.Value>
                                                        <ScrollingIndicatorMode>MouseIndicator</ScrollingIndicatorMode>
                                                    </DiscreteObjectKeyFrame.Value>
                                                </DiscreteObjectKeyFrame>
                                            </ObjectAnimationUsingKeyFrames>
                                        </Storyboard>
                                    </VisualTransition>
                                    <VisualTransition From=""MouseIndicatorFull"" To=""NoIndicator"">

                                        <Storyboard>
                                            <ObjectAnimationUsingKeyFrames Storyboard.TargetName=""VerticalScrollBar"" Storyboard.TargetProperty=""IndicatorMode"">
                                                <DiscreteObjectKeyFrame KeyTime=""{ThemeResource ScrollViewerSeparatorContractDelay}"">
                                                    <DiscreteObjectKeyFrame.Value>
                                                        <ScrollingIndicatorMode>MouseIndicator</ScrollingIndicatorMode>
                                                    </DiscreteObjectKeyFrame.Value>
                                                </DiscreteObjectKeyFrame>
                                            </ObjectAnimationUsingKeyFrames>
                                            <ObjectAnimationUsingKeyFrames Storyboard.TargetName=""HorizontalScrollBar"" Storyboard.TargetProperty=""IndicatorMode"">
                                                <DiscreteObjectKeyFrame KeyTime=""{ThemeResource ScrollViewerSeparatorContractDelay}"">
                                                    <DiscreteObjectKeyFrame.Value>
                                                        <ScrollingIndicatorMode>MouseIndicator</ScrollingIndicatorMode>
                                                    </DiscreteObjectKeyFrame.Value>
                                                </DiscreteObjectKeyFrame>
                                            </ObjectAnimationUsingKeyFrames>
                                        </Storyboard>
                                    </VisualTransition>
                                    <VisualTransition From=""MouseIndicatorFull"" To=""MouseIndicator"">

                                        <Storyboard>
                                            <ObjectAnimationUsingKeyFrames Storyboard.TargetName=""VerticalScrollBar"" Storyboard.TargetProperty=""IndicatorMode"">
                                                <DiscreteObjectKeyFrame KeyTime=""{ThemeResource ScrollViewerSeparatorContractDelay}"">
                                                    <DiscreteObjectKeyFrame.Value>
                                                        <ScrollingIndicatorMode>MouseIndicator</ScrollingIndicatorMode>
                                                    </DiscreteObjectKeyFrame.Value>
                                                </DiscreteObjectKeyFrame>
                                            </ObjectAnimationUsingKeyFrames>
                                            <ObjectAnimationUsingKeyFrames Storyboard.TargetName=""HorizontalScrollBar"" Storyboard.TargetProperty=""IndicatorMode"">
                                                <DiscreteObjectKeyFrame KeyTime=""{ThemeResource ScrollViewerSeparatorContractDelay}"">
                                                    <DiscreteObjectKeyFrame.Value>
                                                        <ScrollingIndicatorMode>MouseIndicator</ScrollingIndicatorMode>
                                                    </DiscreteObjectKeyFrame.Value>
                                                </DiscreteObjectKeyFrame>
                                            </ObjectAnimationUsingKeyFrames>
                                        </Storyboard>
                                    </VisualTransition>
                                    <VisualTransition From=""TouchIndicator"" To=""NoIndicator"">

                                        <Storyboard>
                                            <ObjectAnimationUsingKeyFrames Storyboard.TargetName=""VerticalScrollBar"" Storyboard.TargetProperty=""IndicatorMode"">
                                                <DiscreteObjectKeyFrame KeyTime=""0:0:0.5"">
                                                    <DiscreteObjectKeyFrame.Value>
                                                        <ScrollingIndicatorMode>MouseIndicator</ScrollingIndicatorMode>
                                                    </DiscreteObjectKeyFrame.Value>
                                                </DiscreteObjectKeyFrame>
                                            </ObjectAnimationUsingKeyFrames>
                                            <ObjectAnimationUsingKeyFrames Storyboard.TargetName=""HorizontalScrollBar"" Storyboard.TargetProperty=""IndicatorMode"">
                                                <DiscreteObjectKeyFrame KeyTime=""0:0:0.5"">
                                                    <DiscreteObjectKeyFrame.Value>
                                                        <ScrollingIndicatorMode>MouseIndicator</ScrollingIndicatorMode>
                                                    </DiscreteObjectKeyFrame.Value>
                                                </DiscreteObjectKeyFrame>
                                            </ObjectAnimationUsingKeyFrames>
                                        </Storyboard>
                                    </VisualTransition>
                                </VisualStateGroup.Transitions>
                                <VisualState x:Name=""NoIndicator"" />
                                <VisualState x:Name=""TouchIndicator"">

                                    <Storyboard>
                                        <ObjectAnimationUsingKeyFrames Storyboard.TargetName=""VerticalScrollBar"" Storyboard.TargetProperty=""IndicatorMode"">
                                            <DiscreteObjectKeyFrame KeyTime=""0"">
                                                <DiscreteObjectKeyFrame.Value>
                                                    <ScrollingIndicatorMode>MouseIndicator</ScrollingIndicatorMode>
                                                </DiscreteObjectKeyFrame.Value>
                                            </DiscreteObjectKeyFrame>
                                        </ObjectAnimationUsingKeyFrames>
                                        <ObjectAnimationUsingKeyFrames Storyboard.TargetName=""HorizontalScrollBar"" Storyboard.TargetProperty=""IndicatorMode"">
                                            <DiscreteObjectKeyFrame KeyTime=""0"">
                                                <DiscreteObjectKeyFrame.Value>
                                                    <ScrollingIndicatorMode>MouseIndicator</ScrollingIndicatorMode>
                                                </DiscreteObjectKeyFrame.Value>
                                            </DiscreteObjectKeyFrame>
                                        </ObjectAnimationUsingKeyFrames>
                                    </Storyboard>
                                </VisualState>
                                <VisualState x:Name=""MouseIndicator"">

                                    <Storyboard>
                                        <ObjectAnimationUsingKeyFrames Storyboard.TargetName=""VerticalScrollBar"" Storyboard.TargetProperty=""IndicatorMode"">
                                            <DiscreteObjectKeyFrame KeyTime=""0"">
                                                <DiscreteObjectKeyFrame.Value>
                                                    <ScrollingIndicatorMode>MouseIndicator</ScrollingIndicatorMode>
                                                </DiscreteObjectKeyFrame.Value>
                                            </DiscreteObjectKeyFrame>
                                        </ObjectAnimationUsingKeyFrames>
                                        <ObjectAnimationUsingKeyFrames Storyboard.TargetName=""HorizontalScrollBar"" Storyboard.TargetProperty=""IndicatorMode"">
                                            <DiscreteObjectKeyFrame KeyTime=""0"">
                                                <DiscreteObjectKeyFrame.Value>
                                                    <ScrollingIndicatorMode>MouseIndicator</ScrollingIndicatorMode>
                                                </DiscreteObjectKeyFrame.Value>
                                            </DiscreteObjectKeyFrame>
                                        </ObjectAnimationUsingKeyFrames>
                                    </Storyboard>
                                </VisualState>
                                <VisualState x:Name=""MouseIndicatorFull"">

                                    <Storyboard>
                                        <ObjectAnimationUsingKeyFrames Storyboard.TargetName=""VerticalScrollBar"" Storyboard.TargetProperty=""IndicatorMode"">
                                            <DiscreteObjectKeyFrame KeyTime=""0"">
                                                <DiscreteObjectKeyFrame.Value>
                                                    <ScrollingIndicatorMode>MouseIndicator</ScrollingIndicatorMode>
                                                </DiscreteObjectKeyFrame.Value>
                                            </DiscreteObjectKeyFrame>
                                        </ObjectAnimationUsingKeyFrames>
                                        <ObjectAnimationUsingKeyFrames Storyboard.TargetName=""HorizontalScrollBar"" Storyboard.TargetProperty=""IndicatorMode"">
                                            <DiscreteObjectKeyFrame KeyTime=""0"">
                                                <DiscreteObjectKeyFrame.Value>
                                                    <ScrollingIndicatorMode>MouseIndicator</ScrollingIndicatorMode>
                                                </DiscreteObjectKeyFrame.Value>
                                            </DiscreteObjectKeyFrame>
                                        </ObjectAnimationUsingKeyFrames>
                                    </Storyboard>
                                </VisualState>

                            </VisualStateGroup>
                            <VisualStateGroup x:Name=""ScrollBarSeparatorStates"">

                                <VisualStateGroup.Transitions>
                                    <VisualTransition From=""ScrollBarSeparatorExpanded"" To=""ScrollBarSeparatorCollapsed"">

                                        <Storyboard>
                                            <DoubleAnimation Duration=""{ThemeResource ScrollViewerSeparatorContractDuration}""
                          BeginTime=""{ThemeResource ScrollViewerSeparatorContractBeginTime}""
                          Storyboard.TargetName=""ScrollBarSeparator""
                          Storyboard.TargetProperty=""Opacity""
                          To=""0"" />
                                        </Storyboard>
                                    </VisualTransition>
                                </VisualStateGroup.Transitions>
                                <VisualState x:Name=""ScrollBarSeparatorCollapsed"" />
                                <VisualState x:Name=""ScrollBarSeparatorExpanded"">

                                    <Storyboard>
                                        <DoubleAnimation Duration=""{ThemeResource ScrollViewerSeparatorExpandDuration}""
                      BeginTime=""{ThemeResource ScrollViewerSeparatorExpandBeginTime}""
                      Storyboard.TargetName=""ScrollBarSeparator""
                      Storyboard.TargetProperty=""Opacity""
                      To=""1"" />
                                    </Storyboard>
                                </VisualState>
                                <VisualState x:Name=""ScrollBarSeparatorExpandedWithoutAnimation"">

                                    <Storyboard>
                                        <DoubleAnimation Duration=""0""
                        BeginTime=""{ThemeResource ScrollViewerSeparatorExpandBeginTime}""
                        Storyboard.TargetName=""ScrollBarSeparator""
                        Storyboard.TargetProperty=""Opacity""
                        To=""1"" />
                                    </Storyboard>
                                </VisualState>
                                <VisualState x:Name=""ScrollBarSeparatorCollapsedWithoutAnimation"">

                                    <Storyboard>
                                        <DoubleAnimation Duration=""0""
                        BeginTime=""{ThemeResource ScrollViewerSeparatorContractBeginTime}""
                        Storyboard.TargetName=""ScrollBarSeparator""
                        Storyboard.TargetProperty=""Opacity""
                        To=""0"" />
                                    </Storyboard>
                                </VisualState>

                            </VisualStateGroup>

                        </VisualStateManager.VisualStateGroups>
                        <Grid Background=""{TemplateBinding Background}"">

                            <Grid.ColumnDefinitions>
                                <ColumnDefinition Width=""*"" />
                                <ColumnDefinition Width=""Auto"" />
                            </Grid.ColumnDefinitions>

                            <Grid.RowDefinitions>
                                <RowDefinition Height=""*"" />
                                <RowDefinition Height=""Auto"" />
                            </Grid.RowDefinitions>
                            <ScrollContentPresenter x:Name=""ScrollContentPresenter""
                                      Grid.RowSpan=""2""
                                      ContentTemplate=""{TemplateBinding ContentTemplate}""
                                      Margin=""{TemplateBinding Padding}"" />
                            <Grid Grid.RowSpan=""2""
                    Grid.ColumnSpan=""2"" />
                            <Grid Grid.Column=""1"" Visibility=""{TemplateBinding ComputedVerticalScrollBarVisibility}"" Padding=""{ThemeResource ScrollViewerScrollBarMargin}"">
                                <ScrollBar x:Name=""VerticalScrollBar"" IsTabStop=""False"" Maximum=""{TemplateBinding ScrollableHeight}"" Orientation=""Vertical"" Value=""{TemplateBinding VerticalOffset}"" ViewportSize=""{TemplateBinding ViewportHeight}"" HorizontalAlignment=""Right"" />
                            </Grid>
                            <Grid Grid.Row=""1"" Visibility=""{TemplateBinding ComputedHorizontalScrollBarVisibility}"" Padding=""{ThemeResource ScrollViewerScrollBarMargin}"">
                                <ScrollBar x:Name=""HorizontalScrollBar"" IsTabStop=""False"" Maximum=""{TemplateBinding ScrollableWidth}"" Orientation=""Horizontal"" Value=""{TemplateBinding HorizontalOffset}"" ViewportSize=""{TemplateBinding ViewportWidth}"" />
                            </Grid>
                            <Border x:Name=""ScrollBarSeparator""
                      Grid.Row=""1""
                      Grid.Column=""1""
                      Opacity=""0""
                      Background=""{ThemeResource ScrollViewerScrollBarSeparatorBackground}"" />

                        </Grid>
                    </Border>

                </ControlTemplate>
</ResourceDictionary>
";
}
