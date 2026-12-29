using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace BatchMuxer.App;

/// <summary>
/// ScrollViewer template for Settings tabs. The native vertical ScrollBar keeps its scrolling behavior,
/// but this template always shows the full track, thumb, and arrow buttons, independent of hover and system settings.
/// ScrollViewer still removes the bar automatically when the content fits.
/// </summary>
internal static class AlwaysVisibleScrollViewer
{
    private static ControlTemplate? _template;

    public static ControlTemplate Template =>
        _template ??= (ControlTemplate)((ResourceDictionary)XamlReader.Load(TemplateXaml))["Template"];

    private const string TemplateXaml = """
        <ResourceDictionary
            xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
            <ControlTemplate x:Key="Template" TargetType="ScrollViewer">
                <Border x:Name="Root" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="{TemplateBinding CornerRadius}">
                    <Grid Background="{TemplateBinding Background}">
                        <Grid.Resources>
                            <ResourceDictionary>
                                <ResourceDictionary.ThemeDictionaries>
                                    <ResourceDictionary x:Key="Light">
                                        <SolidColorBrush x:Key="SettingsScrollTrackBrush" Color="#FFE8E8E8" />
                                        <SolidColorBrush x:Key="SettingsScrollButtonBrush" Color="#FFD9D9D9" />
                                        <SolidColorBrush x:Key="SettingsScrollButtonHoverBrush" Color="#FFC8C8C8" />
                                        <SolidColorBrush x:Key="SettingsScrollStrokeBrush" Color="#FFC4C4C4" />
                                        <SolidColorBrush x:Key="SettingsScrollThumbBrush" Color="#FF777777" />
                                        <SolidColorBrush x:Key="SettingsScrollThumbHoverBrush" Color="#FF454545" />
                                        <SolidColorBrush x:Key="SettingsScrollArrowBrush" Color="#FF202020" />
                                    </ResourceDictionary>
                                    <ResourceDictionary x:Key="Dark">
                                        <SolidColorBrush x:Key="SettingsScrollTrackBrush" Color="#FF383838" />
                                        <SolidColorBrush x:Key="SettingsScrollButtonBrush" Color="#FF484848" />
                                        <SolidColorBrush x:Key="SettingsScrollButtonHoverBrush" Color="#FF606060" />
                                        <SolidColorBrush x:Key="SettingsScrollStrokeBrush" Color="#FF555555" />
                                        <SolidColorBrush x:Key="SettingsScrollThumbBrush" Color="#FFA6A6A6" />
                                        <SolidColorBrush x:Key="SettingsScrollThumbHoverBrush" Color="#FFDEDEDE" />
                                        <SolidColorBrush x:Key="SettingsScrollArrowBrush" Color="#FFF5F5F5" />
                                    </ResourceDictionary>
                                    <ResourceDictionary x:Key="HighContrast">
                                        <SolidColorBrush x:Key="SettingsScrollTrackBrush" Color="{ThemeResource SystemColorWindowColor}" />
                                        <SolidColorBrush x:Key="SettingsScrollButtonBrush" Color="{ThemeResource SystemColorWindowColor}" />
                                        <SolidColorBrush x:Key="SettingsScrollButtonHoverBrush" Color="{ThemeResource SystemColorWindowColor}" />
                                        <SolidColorBrush x:Key="SettingsScrollStrokeBrush" Color="{ThemeResource SystemColorWindowTextColor}" />
                                        <SolidColorBrush x:Key="SettingsScrollThumbBrush" Color="{ThemeResource SystemColorWindowTextColor}" />
                                        <SolidColorBrush x:Key="SettingsScrollThumbHoverBrush" Color="{ThemeResource SystemColorHighlightColor}" />
                                        <SolidColorBrush x:Key="SettingsScrollArrowBrush" Color="{ThemeResource SystemColorWindowTextColor}" />
                                    </ResourceDictionary>
                                </ResourceDictionary.ThemeDictionaries>
                            </ResourceDictionary>
                        </Grid.Resources>
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*" />
                            <ColumnDefinition Width="Auto" />
                        </Grid.ColumnDefinitions>

                        <!-- The content occupies its own column and never sits underneath the scrollbar. -->
                        <ScrollContentPresenter x:Name="ScrollContentPresenter" ContentTemplate="{TemplateBinding ContentTemplate}" Margin="{TemplateBinding Padding}" />

                        <Grid Grid.Column="1" Visibility="{TemplateBinding ComputedVerticalScrollBarVisibility}" Margin="0,4,0,4">
                            <ScrollBar x:Name="VerticalScrollBar" Width="18" IsTabStop="False"
                                       Maximum="{TemplateBinding ScrollableHeight}" Orientation="Vertical"
                                       Value="{TemplateBinding VerticalOffset}" ViewportSize="{TemplateBinding ViewportHeight}"
                                       VerticalAlignment="Stretch">
                                <ScrollBar.Template>
                                    <ControlTemplate TargetType="ScrollBar">
                                        <Grid x:Name="Root">
                                            <Grid.Resources>
                                                <ControlTemplate x:Key="ArrowTemplate" TargetType="RepeatButton">
                                                    <Border x:Name="ArrowRoot" Background="{ThemeResource SettingsScrollButtonBrush}">
                                                        <VisualStateManager.VisualStateGroups>
                                                            <VisualStateGroup x:Name="CommonStates">
                                                                <VisualState x:Name="Normal" />
                                                                <VisualState x:Name="PointerOver">
                                                                    <VisualState.Setters>
                                                                        <Setter Target="ArrowRoot.Background" Value="{ThemeResource SettingsScrollButtonHoverBrush}" />
                                                                    </VisualState.Setters>
                                                                </VisualState>
                                                                <VisualState x:Name="Pressed">
                                                                    <VisualState.Setters>
                                                                        <Setter Target="ArrowRoot.Opacity" Value="0.7" />
                                                                    </VisualState.Setters>
                                                                </VisualState>
                                                                <VisualState x:Name="Disabled">
                                                                    <VisualState.Setters>
                                                                        <Setter Target="ArrowRoot.Opacity" Value="0.5" />
                                                                    </VisualState.Setters>
                                                                </VisualState>
                                                            </VisualStateGroup>
                                                        </VisualStateManager.VisualStateGroups>
                                                        <ContentPresenter Content="{TemplateBinding Content}" HorizontalAlignment="Center" VerticalAlignment="Center" />
                                                    </Border>
                                                </ControlTemplate>
                                                <ControlTemplate x:Key="TrackTemplate" TargetType="RepeatButton">
                                                    <Grid Background="Transparent" />
                                                </ControlTemplate>
                                                <ControlTemplate x:Key="ThumbTemplate" TargetType="Thumb">
                                                    <Grid Background="Transparent">
                                                        <Border x:Name="ThumbVisual" Margin="3,1" CornerRadius="3" Background="{ThemeResource SettingsScrollThumbBrush}">
                                                            <VisualStateManager.VisualStateGroups>
                                                                <VisualStateGroup x:Name="CommonStates">
                                                                    <VisualState x:Name="Normal" />
                                                                    <VisualState x:Name="PointerOver">
                                                                        <VisualState.Setters>
                                                                            <Setter Target="ThumbVisual.Background" Value="{ThemeResource SettingsScrollThumbHoverBrush}" />
                                                                        </VisualState.Setters>
                                                                    </VisualState>
                                                                    <VisualState x:Name="Pressed">
                                                                        <VisualState.Setters>
                                                                            <Setter Target="ThumbVisual.Background" Value="{ThemeResource SettingsScrollThumbHoverBrush}" />
                                                                        </VisualState.Setters>
                                                                    </VisualState>
                                                                    <VisualState x:Name="Disabled">
                                                                        <VisualState.Setters>
                                                                            <Setter Target="ThumbVisual.Opacity" Value="0.5" />
                                                                        </VisualState.Setters>
                                                                    </VisualState>
                                                                </VisualStateGroup>
                                                            </VisualStateManager.VisualStateGroups>
                                                        </Border>
                                                    </Grid>
                                                </ControlTemplate>
                                            </Grid.Resources>
                                            <Border Background="{ThemeResource SettingsScrollTrackBrush}" BorderBrush="{ThemeResource SettingsScrollStrokeBrush}" BorderThickness="1" CornerRadius="4" />
                                            <Grid x:Name="VerticalRoot" Margin="1">
                                                <Grid.RowDefinitions>
                                                    <RowDefinition Height="Auto" />
                                                    <RowDefinition Height="Auto" />
                                                    <RowDefinition Height="Auto" />
                                                    <RowDefinition Height="*" />
                                                    <RowDefinition Height="Auto" />
                                                </Grid.RowDefinitions>
                                                <RepeatButton x:Name="VerticalSmallDecrease" Grid.Row="0" Height="18" HorizontalAlignment="Stretch" IsTabStop="False" Delay="250" Interval="50" Template="{StaticResource ArrowTemplate}" AutomationProperties.Name="Scroll up">
                                                    <FontIcon FontFamily="{ThemeResource SymbolThemeFontFamily}" Glyph="&#xE70E;" Foreground="{ThemeResource SettingsScrollArrowBrush}" FontSize="10" />
                                                </RepeatButton>
                                                <RepeatButton x:Name="VerticalLargeDecrease" Grid.Row="1" Height="0" HorizontalAlignment="Stretch" VerticalAlignment="Stretch" IsTabStop="False" Interval="50" AllowFocusOnInteraction="False" Template="{StaticResource TrackTemplate}" />
                                                <Thumb x:Name="VerticalThumb" Grid.Row="2" MinHeight="30" HorizontalAlignment="Stretch" AutomationProperties.AccessibilityView="Raw" Template="{StaticResource ThumbTemplate}" />
                                                <RepeatButton x:Name="VerticalLargeIncrease" Grid.Row="3" HorizontalAlignment="Stretch" VerticalAlignment="Stretch" IsTabStop="False" Interval="50" AllowFocusOnInteraction="False" Template="{StaticResource TrackTemplate}" />
                                                <RepeatButton x:Name="VerticalSmallIncrease" Grid.Row="4" Height="18" HorizontalAlignment="Stretch" IsTabStop="False" Delay="250" Interval="50" Template="{StaticResource ArrowTemplate}" AutomationProperties.Name="Scroll down">
                                                    <FontIcon FontFamily="{ThemeResource SymbolThemeFontFamily}" Glyph="&#xE70D;" Foreground="{ThemeResource SettingsScrollArrowBrush}" FontSize="10" />
                                                </RepeatButton>
                                            </Grid>
                                        </Grid>
                                    </ControlTemplate>
                                </ScrollBar.Template>
                            </ScrollBar>
                        </Grid>
                    </Grid>
                </Border>
            </ControlTemplate>
        </ResourceDictionary>
        """;
}
