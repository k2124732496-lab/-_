// 控件样式和模板。
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Xiaosiyou {
    static partial class Theme {
        const string ResourceXaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">

    <Style x:Key=""RoundedFocusVisual"">
        <Setter Property=""Control.Template"">
            <Setter.Value>
                <ControlTemplate>
                    <Rectangle Margin=""-2"" StrokeThickness=""2"" Stroke=""{DynamicResource AccentBrush}"" RadiusX=""8"" RadiusY=""8"" Opacity=""0.7""/>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""PrimaryButtonStyle"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""{DynamicResource AccentBrush}""/>
        <Setter Property=""Foreground"" Value=""#FFFFFF""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Padding"" Value=""14,7""/>
        <Setter Property=""FontSize"" Value=""13""/>
        <Setter Property=""FontWeight"" Value=""SemiBold""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource RoundedFocusVisual}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" CornerRadius=""8"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"" RenderTransformOrigin=""0.5,0.5"">
                        <Border.RenderTransform>
                            <ScaleTransform x:Name=""sc"" ScaleX=""1"" ScaleY=""1""/>
                        </Border.RenderTransform>
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentHoverBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentPressedBrush}""/>
                            <Trigger.EnterActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleX"" To=""0.97"" Duration=""0:0:0.08""/>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleY"" To=""0.97"" Duration=""0:0:0.08""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.EnterActions>
                            <Trigger.ExitActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleX"" To=""1"" Duration=""0:0:0.14""/>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleY"" To=""1"" Duration=""0:0:0.14""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.ExitActions>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.48""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""SecondaryButtonStyle"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""12,7""/>
        <Setter Property=""FontSize"" Value=""13""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource RoundedFocusVisual}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" CornerRadius=""8"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"" RenderTransformOrigin=""0.5,0.5"">
                        <Border.RenderTransform>
                            <ScaleTransform x:Name=""sc"" ScaleX=""1"" ScaleY=""1""/>
                        </Border.RenderTransform>
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource HoverBrush}""/>
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource BorderStrongBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource BorderBrush}""/>
                            <Trigger.EnterActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleX"" To=""0.97"" Duration=""0:0:0.08""/>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleY"" To=""0.97"" Duration=""0:0:0.08""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.EnterActions>
                            <Trigger.ExitActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleX"" To=""1"" Duration=""0:0:0.14""/>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleY"" To=""1"" Duration=""0:0:0.14""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.ExitActions>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.45""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""Button"" BasedOn=""{StaticResource SecondaryButtonStyle}""/>

    <Style x:Key=""GhostButtonStyle"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource MutedBrush}""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Padding"" Value=""8,5""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource RoundedFocusVisual}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" CornerRadius=""7"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource HoverBrush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource BorderBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.42""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""IconButtonStyle"" TargetType=""Button"" BasedOn=""{StaticResource GhostButtonStyle}"">
        <Setter Property=""Padding"" Value=""0""/>
    </Style>

    <Style x:Key=""DangerGhostButtonStyle"" TargetType=""Button"" BasedOn=""{StaticResource GhostButtonStyle}"">
        <Setter Property=""Padding"" Value=""0""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" CornerRadius=""7"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource DangerSoftBrush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource DangerBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource DangerPressedBrush}""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""PillButtonStyle"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""{DynamicResource PaperBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""10,5""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource RoundedFocusVisual}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""13"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"" RenderTransformOrigin=""0.5,0.5"">
                        <Border.RenderTransform>
                            <ScaleTransform x:Name=""sc"" ScaleX=""1"" ScaleY=""1""/>
                        </Border.RenderTransform>
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource HoverBrush}""/>
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource BorderStrongBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource BorderBrush}""/>
                            <Trigger.EnterActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleX"" To=""0.96"" Duration=""0:0:0.08""/>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleY"" To=""0.96"" Duration=""0:0:0.08""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.EnterActions>
                            <Trigger.ExitActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleX"" To=""1"" Duration=""0:0:0.14""/>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleY"" To=""1"" Duration=""0:0:0.14""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.ExitActions>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.42""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""PillCheckBoxStyle"" TargetType=""CheckBox"">
        <Setter Property=""Background"" Value=""{DynamicResource PaperBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource MutedBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrush}""/>
        <Setter Property=""Padding"" Value=""10,5""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource RoundedFocusVisual}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""CheckBox"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""13"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"" RenderTransformOrigin=""0.5,0.5"">
                        <Border.RenderTransform>
                            <ScaleTransform x:Name=""sc"" ScaleX=""1"" ScaleY=""1""/>
                        </Border.RenderTransform>
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource HoverBrush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Trigger.EnterActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleX"" To=""0.96"" Duration=""0:0:0.08""/>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleY"" To=""0.96"" Duration=""0:0:0.08""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.EnterActions>
                            <Trigger.ExitActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleX"" To=""1"" Duration=""0:0:0.14""/>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleY"" To=""1"" Duration=""0:0:0.14""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.ExitActions>
                        </Trigger>
                        <Trigger Property=""IsChecked"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource AccentSoftBorderBrush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource AccentInkBrush}""/>
                            <Setter Property=""FontWeight"" Value=""SemiBold""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.42""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""TextBox"">
        <Setter Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""10,7""/>
        <Setter Property=""FontSize"" Value=""13.5""/>
        <Setter Property=""SelectionBrush"" Value=""{DynamicResource AccentBrush}""/>
        <Setter Property=""SelectionOpacity"" Value=""0.28""/>
        <Setter Property=""CaretBrush"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""TextBox"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" CornerRadius=""8"" SnapsToDevicePixels=""True"">
                        <ScrollViewer x:Name=""PART_ContentHost"" Margin=""0"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource BorderStrongBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsKeyboardFocused"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""BorderlessTextBoxStyle"" TargetType=""TextBox"">
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Padding"" Value=""0""/>
        <Setter Property=""SelectionBrush"" Value=""{DynamicResource AccentBrush}""/>
        <Setter Property=""SelectionOpacity"" Value=""0.28""/>
        <Setter Property=""CaretBrush"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""TextBox"">
                    <ScrollViewer x:Name=""PART_ContentHost"" Margin=""0"" Padding=""0"" VerticalScrollBarVisibility=""{TemplateBinding VerticalScrollBarVisibility}"" HorizontalScrollBarVisibility=""{TemplateBinding HorizontalScrollBarVisibility}""/>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""PasswordBox"">
        <Setter Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""10,7""/>
        <Setter Property=""FontSize"" Value=""13.5""/>
        <Setter Property=""SelectionBrush"" Value=""{DynamicResource AccentBrush}""/>
        <Setter Property=""SelectionOpacity"" Value=""0.28""/>
        <Setter Property=""CaretBrush"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""PasswordBox"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" CornerRadius=""8"" SnapsToDevicePixels=""True"">
                        <ScrollViewer x:Name=""PART_ContentHost"" Margin=""0"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource BorderStrongBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsKeyboardFocused"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""ScrollThumbStyle"" TargetType=""Thumb"">
        <Setter Property=""OverridesDefaultStyle"" Value=""True""/>
        <Setter Property=""IsTabStop"" Value=""False""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Thumb"">
                    <Border x:Name=""thumb"" Background=""{DynamicResource BorderStrongBrush}"" CornerRadius=""3"" Margin=""1""/>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""thumb"" Property=""Background"" Value=""{DynamicResource MutedBrush}""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""ScrollBar"">
        <Setter Property=""OverridesDefaultStyle"" Value=""True""/>
        <Setter Property=""Width"" Value=""8""/>
        <Setter Property=""MinWidth"" Value=""8""/>
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ScrollBar"">
                    <Grid Background=""Transparent"" SnapsToDevicePixels=""True"">
                        <Track x:Name=""PART_Track"" IsDirectionReversed=""True"">
                            <Track.Thumb>
                                <Thumb Style=""{StaticResource ScrollThumbStyle}""/>
                            </Track.Thumb>
                        </Track>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
        <Style.Triggers>
            <Trigger Property=""Orientation"" Value=""Horizontal"">
                <Setter Property=""Width"" Value=""Auto""/>
                <Setter Property=""MinWidth"" Value=""0""/>
                <Setter Property=""Height"" Value=""8""/>
                <Setter Property=""MinHeight"" Value=""8""/>
                <Setter Property=""Template"">
                    <Setter.Value>
                        <ControlTemplate TargetType=""ScrollBar"">
                            <Grid Background=""Transparent"" SnapsToDevicePixels=""True"">
                                <Track x:Name=""PART_Track"" IsDirectionReversed=""False"">
                                    <Track.Thumb>
                                        <Thumb Style=""{StaticResource ScrollThumbStyle}""/>
                                    </Track.Thumb>
                                </Track>
                            </Grid>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Trigger>
        </Style.Triggers>
    </Style>

    <Style x:Key=""CleanListBoxStyle"" TargetType=""ListBox"">
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Padding"" Value=""0""/>
        <Setter Property=""ScrollViewer.HorizontalScrollBarVisibility"" Value=""Disabled""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ListBox"">
                    <ScrollViewer Focusable=""False"" Padding=""{TemplateBinding Padding}"">
                        <ItemsPresenter SnapsToDevicePixels=""{TemplateBinding SnapsToDevicePixels}""/>
                    </ScrollViewer>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""SidebarListBoxItemStyle"" TargetType=""ListBoxItem"">
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""Padding"" Value=""10,8""/>
        <Setter Property=""Margin"" Value=""8,1.5,8,1.5""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource RoundedFocusVisual}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ListBoxItem"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""Transparent"" BorderThickness=""1"" CornerRadius=""9"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"">
                        <Grid>
                            <Grid.ColumnDefinitions>
                                <ColumnDefinition Width=""Auto""/>
                                <ColumnDefinition Width=""*""/>
                            </Grid.ColumnDefinitions>
                            <Border x:Name=""bar"" Width=""3"" Height=""18"" CornerRadius=""1.5"" Background=""{DynamicResource AccentBrush}"" Margin=""0,0,8,0"" Opacity=""0"" RenderTransformOrigin=""0.5,0.5"" VerticalAlignment=""Center"">
                                <Border.RenderTransform>
                                    <ScaleTransform x:Name=""barSc"" ScaleY=""0.35""/>
                                </Border.RenderTransform>
                            </Border>
                            <ContentPresenter Grid.Column=""1"" VerticalAlignment=""Center""/>
                        </Grid>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource HoverBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsSelected"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource AccentSoftBorderBrush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource AccentInkBrush}""/>
                            <Setter Property=""FontWeight"" Value=""SemiBold""/>
                            <Trigger.EnterActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""bar"" Storyboard.TargetProperty=""Opacity"" To=""1"" Duration=""0:0:0.18""/>
                                        <DoubleAnimation Storyboard.TargetName=""barSc"" Storyboard.TargetProperty=""ScaleY"" To=""1"" Duration=""0:0:0.24"">
                                            <DoubleAnimation.EasingFunction>
                                                <CubicEase EasingMode=""EaseOut""/>
                                            </DoubleAnimation.EasingFunction>
                                        </DoubleAnimation>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.EnterActions>
                            <Trigger.ExitActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""bar"" Storyboard.TargetProperty=""Opacity"" To=""0"" Duration=""0:0:0.12""/>
                                        <DoubleAnimation Storyboard.TargetName=""barSc"" Storyboard.TargetProperty=""ScaleY"" To=""0.35"" Duration=""0:0:0.12""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.ExitActions>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""CardListBoxItemStyle"" TargetType=""ListBoxItem"">
        <Setter Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""12,9""/>
        <Setter Property=""Margin"" Value=""0,0,0,6""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource RoundedFocusVisual}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ListBoxItem"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""9"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"">
                        <ContentPresenter VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource HoverBrush}""/>
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource BorderStrongBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsSelected"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource AccentInkBrush}""/>
                            <Setter Property=""FontWeight"" Value=""SemiBold""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""ToolTip"">
        <Setter Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderStrongBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""9,5""/>
        <Setter Property=""FontSize"" Value=""12""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ToolTip"">
                    <Grid>
                        <Border Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""7"">
                            <Border.Effect>
                                <DropShadowEffect BlurRadius=""10"" ShadowDepth=""2"" Opacity=""0.12"" Color=""#2E2623""/>
                            </Border.Effect>
                        </Border>
                        <Border Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""7"" Padding=""{TemplateBinding Padding}"">
                            <ContentPresenter/>
                        </Border>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""ContextMenu"">
        <Setter Property=""Background"" Value=""{DynamicResource MenuBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource MenuBorderBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""6""/>
        <Setter Property=""HasDropShadow"" Value=""False""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ContextMenu"">
                    <Grid Margin=""8"">
                        <Border Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""12"">
                            <Border.Effect>
                                <DropShadowEffect BlurRadius=""20"" ShadowDepth=""4"" Opacity=""0.18"" Color=""#1E1612""/>
                            </Border.Effect>
                        </Border>
                        <Border Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""12"" Padding=""{TemplateBinding Padding}"">
                            <StackPanel IsItemsHost=""True"" KeyboardNavigation.DirectionalNavigation=""Cycle""/>
                        </Border>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""Separator"">
        <Setter Property=""Height"" Value=""1""/>
        <Setter Property=""Margin"" Value=""10,5""/>
        <Setter Property=""Background"" Value=""{DynamicResource BorderBrush}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Separator"">
                    <Border Height=""1"" Background=""{TemplateBinding Background}"" CornerRadius=""0.5""/>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""MenuItem"">
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""FontSize"" Value=""13""/>
        <Setter Property=""Padding"" Value=""10,7""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""MenuItem"">
                    <Border x:Name=""bd"" Background=""Transparent"" CornerRadius=""8"" Padding=""{TemplateBinding Padding}"" Margin=""0,1"" SnapsToDevicePixels=""True"">
                        <Grid>
                            <Grid.ColumnDefinitions>
                                <ColumnDefinition Width=""20""/>
                                <ColumnDefinition Width=""*""/>
                                <ColumnDefinition Width=""16""/>
                            </Grid.ColumnDefinitions>
                            <Border x:Name=""bar"" Grid.Column=""0"" Width=""3"" Height=""16"" CornerRadius=""1.5"" Background=""{DynamicResource AccentBrush}"" Margin=""3,0,0,0"" Visibility=""Collapsed"" VerticalAlignment=""Center"" HorizontalAlignment=""Left""/>
                            <Ellipse x:Name=""dot"" Grid.Column=""0"" Width=""6"" Height=""6"" Fill=""{DynamicResource AccentBrush}"" Visibility=""Collapsed"" VerticalAlignment=""Center"" HorizontalAlignment=""Center""/>
                            <ContentPresenter Grid.Column=""1"" ContentSource=""Header"" VerticalAlignment=""Center"" RecognizesAccessKey=""True""/>
                            <Path x:Name=""arrow"" Grid.Column=""2"" Data=""M6,4 L10,8 L6,12"" Stroke=""{DynamicResource MutedBrush}"" StrokeThickness=""1.5"" StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round"" Visibility=""Collapsed"" VerticalAlignment=""Center"" HorizontalAlignment=""Right"" Stretch=""None""/>
                            <Popup x:Name=""PART_Popup"" Placement=""Right"" HorizontalOffset=""-2"" VerticalOffset=""-5"" IsOpen=""{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}}"" AllowsTransparency=""True"" Focusable=""False"" PopupAnimation=""Fade"">
                                <Grid Margin=""8"">
                                    <Border Background=""{DynamicResource MenuBrush}"" BorderBrush=""{DynamicResource MenuBorderBrush}"" BorderThickness=""1"" CornerRadius=""12"">
                                        <Border.Effect>
                                            <DropShadowEffect BlurRadius=""20"" ShadowDepth=""4"" Opacity=""0.18"" Color=""#1E1612""/>
                                        </Border.Effect>
                                    </Border>
                                    <Border Background=""{DynamicResource MenuBrush}"" BorderBrush=""{DynamicResource MenuBorderBrush}"" BorderThickness=""1"" CornerRadius=""12"" Padding=""6"">
                                        <StackPanel IsItemsHost=""True"" KeyboardNavigation.DirectionalNavigation=""Cycle""/>
                                    </Border>
                                </Grid>
                            </Popup>
                        </Grid>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""Role"" Value=""SubmenuHeader"">
                            <Setter TargetName=""arrow"" Property=""Visibility"" Value=""Visible""/>
                        </Trigger>
                        <Trigger Property=""IsHighlighted"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
                            <Setter TargetName=""bar"" Property=""Visibility"" Value=""Visible""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource AccentInkBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsChecked"" Value=""True"">
                            <Setter TargetName=""dot"" Property=""Visibility"" Value=""Visible""/>
                            <Setter TargetName=""bar"" Property=""Visibility"" Value=""Collapsed""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource AccentInkBrush}""/>
                            <Setter Property=""FontWeight"" Value=""SemiBold""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.45""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""Expander"">
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Expander"">
                    <Border Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""10"" Padding=""14,10"">
                        <StackPanel>
                            <ToggleButton x:Name=""HeaderToggle"" IsChecked=""{Binding IsExpanded, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}"" Background=""Transparent"" BorderThickness=""0"" Cursor=""Hand"" HorizontalContentAlignment=""Stretch"">
                                <ToggleButton.Template>
                                    <ControlTemplate TargetType=""ToggleButton"">
                                        <Grid Background=""Transparent"">
                                            <Grid.ColumnDefinitions>
                                                <ColumnDefinition Width=""*""/>
                                                <ColumnDefinition Width=""Auto""/>
                                            </Grid.ColumnDefinitions>
                                            <ContentPresenter Content=""{TemplateBinding Content}"" VerticalAlignment=""Center""/>
                                            <Path x:Name=""chev"" Grid.Column=""1"" Data=""M5,7 L10,12 L15,7"" Stroke=""{DynamicResource MutedBrush}"" StrokeThickness=""1.6"" StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round"" Width=""14"" Height=""14"" Stretch=""Uniform"" VerticalAlignment=""Center"" RenderTransformOrigin=""0.5,0.5"">
                                                <Path.RenderTransform>
                                                    <RotateTransform Angle=""0""/>
                                                </Path.RenderTransform>
                                            </Path>
                                        </Grid>
                                        <ControlTemplate.Triggers>
                                            <Trigger Property=""IsChecked"" Value=""True"">
                                                <Setter TargetName=""chev"" Property=""RenderTransform"">
                                                    <Setter.Value>
                                                        <RotateTransform Angle=""180""/>
                                                    </Setter.Value>
                                                </Setter>
                                            </Trigger>
                                        </ControlTemplate.Triggers>
                                    </ControlTemplate>
                                </ToggleButton.Template>
                                <ContentPresenter ContentSource=""Header"" TextElement.FontSize=""14"" TextElement.FontWeight=""SemiBold"" TextElement.Foreground=""{DynamicResource InkBrush}""/>
                            </ToggleButton>
                            <ContentPresenter x:Name=""ExpandSite"" Visibility=""Collapsed"" Margin=""0,10,0,2""/>
                        </StackPanel>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsExpanded"" Value=""True"">
                            <Setter TargetName=""ExpandSite"" Property=""Visibility"" Value=""Visible""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
    <Style TargetType=""CheckBox"">
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""FontSize"" Value=""13""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource RoundedFocusVisual}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""CheckBox"">
                    <StackPanel Orientation=""Horizontal"" Background=""Transparent"" VerticalAlignment=""Center"">
                        <Border x:Name=""box"" Width=""15"" Height=""15"" CornerRadius=""4"" BorderBrush=""{DynamicResource BorderStrongBrush}"" BorderThickness=""1.5"" Background=""{DynamicResource SurfaceBrush}"" Margin=""0,0,8,0"" VerticalAlignment=""Center"">
                            <Path x:Name=""check"" Data=""M3,7.5 L6.2,10.7 L12,4.3"" Stroke=""#FFFFFF"" StrokeThickness=""1.8"" StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round"" StrokeLineJoin=""Round"" Opacity=""0"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                        </Border>
                        <ContentPresenter VerticalAlignment=""Center"" RecognizesAccessKey=""True""/>
                    </StackPanel>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""box"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsChecked"" Value=""True"">
                            <Setter TargetName=""box"" Property=""Background"" Value=""{DynamicResource AccentBrush}""/>
                            <Setter TargetName=""box"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
                            <Setter TargetName=""check"" Property=""Opacity"" Value=""1""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.45""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""RadioButton"">
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""FontSize"" Value=""13""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource RoundedFocusVisual}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""RadioButton"">
                    <StackPanel Orientation=""Horizontal"" Background=""Transparent"" VerticalAlignment=""Center"">
                        <Grid Width=""15"" Height=""15"" Margin=""0,0,8,0"" VerticalAlignment=""Center"">
                            <Ellipse x:Name=""outer"" Stroke=""{DynamicResource BorderStrongBrush}"" StrokeThickness=""1.5"" Fill=""{DynamicResource SurfaceBrush}""/>
                            <Ellipse x:Name=""inner"" Width=""7"" Height=""7"" Fill=""{DynamicResource AccentBrush}"" Opacity=""0"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                        </Grid>
                        <ContentPresenter VerticalAlignment=""Center"" RecognizesAccessKey=""True""/>
                    </StackPanel>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""outer"" Property=""Stroke"" Value=""{DynamicResource AccentBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsChecked"" Value=""True"">
                            <Setter TargetName=""outer"" Property=""Stroke"" Value=""{DynamicResource AccentBrush}""/>
                            <Setter TargetName=""inner"" Property=""Opacity"" Value=""1""/>
                            <Setter Property=""FontWeight"" Value=""Medium""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.45""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""ComboBoxItem"">
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Padding"" Value=""10,7""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ComboBoxItem"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" CornerRadius=""6"" Padding=""{TemplateBinding Padding}"" Margin=""2,1"">
                        <ContentPresenter VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsHighlighted"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource AccentInkBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsSelected"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource AccentInkBrush}""/>
                            <Setter Property=""FontWeight"" Value=""SemiBold""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.4""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""ComboBox"">
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""10,7""/>
        <Setter Property=""FontSize"" Value=""13""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ComboBox"">
                    <Grid>
                        <ToggleButton x:Name=""Toggle"" Focusable=""False"" ClickMode=""Press"" IsChecked=""{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}"">
                            <ToggleButton.Template>
                                <ControlTemplate TargetType=""ToggleButton"">
                                    <Border x:Name=""bd"" Background=""{DynamicResource SurfaceBrush}"" BorderBrush=""{DynamicResource BorderBrush}"" BorderThickness=""1"" CornerRadius=""8"" Padding=""10,7"">
                                        <Grid>
                                            <Grid.ColumnDefinitions>
                                                <ColumnDefinition Width=""*""/>
                                                <ColumnDefinition Width=""Auto""/>
                                            </Grid.ColumnDefinitions>
                                            <Path Grid.Column=""1"" Data=""M5,7.5 L10,12.5 L15,7.5"" Stroke=""{DynamicResource MutedBrush}"" StrokeThickness=""1.5"" StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round"" Width=""11"" Height=""11"" Stretch=""Uniform"" VerticalAlignment=""Center"" Margin=""8,0,0,0""/>
                                        </Grid>
                                    </Border>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property=""IsMouseOver"" Value=""True"">
                                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource BorderStrongBrush}""/>
                                        </Trigger>
                                        <Trigger Property=""IsChecked"" Value=""True"">
                                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
                                        </Trigger>
                                    </ControlTemplate.Triggers>
                                </ControlTemplate>
                            </ToggleButton.Template>
                        </ToggleButton>
                        <ContentPresenter x:Name=""ContentSite"" IsHitTestVisible=""False"" Content=""{TemplateBinding SelectionBoxItem}"" ContentTemplate=""{TemplateBinding SelectionBoxItemTemplate}"" Margin=""11,7,30,7"" VerticalAlignment=""Center"" HorizontalAlignment=""Left""/>
                        <Popup x:Name=""Popup"" Placement=""Bottom"" IsOpen=""{TemplateBinding IsDropDownOpen}"" AllowsTransparency=""True"" Focusable=""False"" PopupAnimation=""Fade"">
                            <Grid MinWidth=""{TemplateBinding ActualWidth}"" Margin=""0,4,0,8"">
                                <Border Background=""{DynamicResource MenuBrush}"" BorderBrush=""{DynamicResource MenuBorderBrush}"" BorderThickness=""1"" CornerRadius=""10"">
                                    <Border.Effect>
                                        <DropShadowEffect BlurRadius=""16"" ShadowDepth=""4"" Opacity=""0.18"" Color=""#1E1612""/>
                                    </Border.Effect>
                                </Border>
                                <Border Background=""{DynamicResource MenuBrush}"" BorderBrush=""{DynamicResource MenuBorderBrush}"" BorderThickness=""1"" CornerRadius=""10"" Padding=""4"">
                                    <ScrollViewer MaxHeight=""240"" SnapsToDevicePixels=""True"">
                                        <StackPanel IsItemsHost=""True"" KeyboardNavigation.DirectionalNavigation=""Contained""/>
                                    </ScrollViewer>
                                </Border>
                            </Grid>
                        </Popup>
                    </Grid>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.45""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

</ResourceDictionary>";
    }
}
