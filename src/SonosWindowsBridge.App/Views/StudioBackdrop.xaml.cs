using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SonosWindowsBridge.App.Views;

/// <summary>Dunkler bzw. heller Verlauf mit zwei weichen Lichtflecken hinter dem Fensterinhalt.</summary>
public sealed partial class StudioBackdrop : UserControl
{
    private const double GlowRadius = 0.6;

    public StudioBackdrop() => InitializeComponent();

    // Die Flecken bleiben bei jedem Seitenverhältnis kreisrund.
    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var (width, height) = (e.NewSize.Width, e.NewSize.Height);
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var radius = GlowRadius * Math.Max(width, height);
        GreenGlow.RadiusX = BlueGlow.RadiusX = radius / width;
        GreenGlow.RadiusY = BlueGlow.RadiusY = radius / height;
    }
}
