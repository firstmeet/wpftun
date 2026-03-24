using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace WpfApp1.Services;

public sealed class HighlightOverlayWindow : Window
{
    public HighlightOverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        IsHitTestVisible = false;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;

        Content = new Rectangle
        {
            Stroke = new SolidColorBrush(Color.FromRgb(34, 211, 238)),
            StrokeThickness = 4,
            RadiusX = 18,
            RadiusY = 18,
            Fill = Brushes.Transparent
        };
    }

    public void UpdateBounds(Rect bounds)
    {
        Left = bounds.Left - 4;
        Top = bounds.Top - 4;
        Width = Math.Max(0, bounds.Width + 8);
        Height = Math.Max(0, bounds.Height + 8);
    }
}
