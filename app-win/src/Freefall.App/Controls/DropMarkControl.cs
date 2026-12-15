using System.Windows;
using System.Windows.Media;
using WpfPoint = System.Windows.Point;
using WpfSize = System.Windows.Size;

namespace Freefall.App.Controls;

/// <summary>
/// Renders the Drop brand mark: circle (r=9, center 16,16 in 28x28) tangent to tip (3,3).
/// Matches DropShape and DropMark in BuddyViews.swift / Components.swift.
/// </summary>
public sealed class DropMarkControl : FrameworkElement
{
    public static readonly DependencyProperty MarkColorProperty = DependencyProperty.Register(
        nameof(MarkColor),
        typeof(string),
        typeof(DropMarkControl),
        new FrameworkPropertyMetadata("canopy", FrameworkPropertyMetadataOptions.AffectsRender));

    public string MarkColor
    {
        get => (string)GetValue(MarkColorProperty);
        set => SetValue(MarkColorProperty, value);
    }

    public static Geometry CreateDropGeometry(double boxSize)
    {
        var k = boxSize / 28.0;
        WpfPoint P(double x, double y) => new(x * k, y * k);

        var fig = new PathFigure
        {
            StartPoint = P(3, 3),
            IsClosed = true,
            IsFilled = true,
        };
        fig.Segments.Add(new LineSegment(P(18.43, 7.34), true));
        fig.Segments.Add(new ArcSegment(
            P(7.34, 18.43),
            new WpfSize(9 * k, 9 * k),
            0,
            isLargeArc: true,
            SweepDirection.Clockwise,
            isStroked: true));

        var geom = new PathGeometry();
        geom.Figures.Add(fig);
        geom.Freeze();
        return geom;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth > 0 ? ActualWidth : Width, ActualHeight > 0 ? ActualHeight : Height);
        if (size <= 0 || double.IsNaN(size)) size = 16;

        var geom = CreateDropGeometry(size);
        var grad = MarkColor switch
        {
            "hold" => new LinearGradientBrush(
                System.Windows.Media.Color.FromRgb(0xFF, 0xBB, 0x2E),
                System.Windows.Media.Color.FromRgb(0xD4, 0x8A, 0x00),
                new WpfPoint(0, 0), new WpfPoint(1, 1)),
            "error" => new LinearGradientBrush(
                System.Windows.Media.Color.FromRgb(0xFF, 0x55, 0x77),
                System.Windows.Media.Color.FromRgb(0xE3, 0x36, 0x5A),
                new WpfPoint(0, 0), new WpfPoint(1, 1)),
            _ => new LinearGradientBrush(
                System.Windows.Media.Color.FromRgb(0xFF, 0x8F, 0x61),
                System.Windows.Media.Color.FromRgb(0xE3, 0x4A, 0x1C),
                new WpfPoint(0, 0), new WpfPoint(1, 1)),
        };

        var pen = new System.Windows.Media.Pen(
            new SolidColorBrush(System.Windows.Media.Color.FromArgb(235, 255, 255, 255)),
            Math.Max(0.9, size / 18.0));
        dc.DrawGeometry(grad, pen, geom);

        // Specular highlight
        var k = size / 28.0;
        dc.PushTransform(new RotateTransform(-45, 12.5 * k, 12.5 * k));
        dc.DrawEllipse(
            new SolidColorBrush(System.Windows.Media.Color.FromArgb(90, 255, 255, 255)),
            null,
            new WpfPoint(12.5 * k, 12.5 * k),
            4.5 * k,
            3.0 * k);
        dc.Pop();
    }
}
