using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace SonosWindowsBridge.App.Views;

/// <summary>Pegelbalken mit Farbverlauf und Peak-Hold-Strich; Werte 0 bis 100.</summary>
public sealed partial class LevelMeter : UserControl
{
    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(double), typeof(LevelMeter), new PropertyMetadata(0d, OnValueChanged));

    public static readonly DependencyProperty PeakProperty = DependencyProperty.Register(
        nameof(Peak), typeof(double), typeof(LevelMeter), new PropertyMetadata(0d, OnValueChanged));

    public LevelMeter() => InitializeComponent();

    public double Level
    {
        get => (double)GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    public double Peak
    {
        get => (double)GetValue(PeakProperty);
        set => SetValue(PeakProperty, value);
    }

    private static void OnValueChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((LevelMeter)sender).Draw();

    private void OnSizeChanged(object sender, SizeChangedEventArgs args) => Draw();

    private void Draw()
    {
        var width = Track.ActualWidth;
        var height = Track.ActualHeight;
        Bar.Width = width;
        Bar.Height = Hold.Height = height;
        BarClip.Rect = new Rect(0, 0, width * Math.Clamp(Level, 0, 100) / 100, height);
        Canvas.SetLeft(Hold, Math.Max(0, (width * Math.Clamp(Peak, 0, 100) / 100) - Hold.Width));
        Hold.Visibility = Peak > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
