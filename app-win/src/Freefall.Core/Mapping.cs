namespace Freefall.Core;

public readonly record struct PointD(double X, double Y);
public readonly record struct SizeD(double Width, double Height);
public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public double MinX => X;
    public double MinY => Y;
    public double MaxX => X + Width;
    public double MaxY => Y + Height;
    public double MidX => X + Width / 2.0;
    public double MidY => Y + Height / 2.0;

    public bool Contains(double px, double py) => px >= X && px < X + Width && py >= Y && py < Y + Height;
}

/// <summary>
/// A display in global desktop points (origin at primary top-left, Y down;
/// on Windows with Per-Monitor V2 DPI awareness these are physical screen pixels
/// and Scale is DPI / 96.0).
/// </summary>
public sealed record DisplayGeometry(
    uint Id,
    double X,
    double Y,
    double WidthPt,
    double HeightPt,
    double Scale,
    bool IsMain = false
)
{
    public bool Contains(double gx, double gy) =>
        gx >= X && gx < X + WidthPt && gy >= Y && gy < Y + HeightPt;
}

/// <summary>
/// Screenshot pixels &lt;-&gt; desktop coordinates. Mirrors FreefallCore/Mapping.swift &amp; act/mapping.py.
/// </summary>
public sealed record Mapping(int ShotW, int ShotH, DisplayGeometry Display)
{
    public int SafeShotW { get; } = Math.Max(1, ShotW);
    public int SafeShotH { get; } = Math.Max(1, ShotH);

    public static (int Width, int Height) FrameSize(double widthPt, double heightPt, double scale, int maxEdge = 1280)
    {
        var pw = widthPt * scale;
        var ph = heightPt * scale;
        var longest = Math.Max(pw, ph);
        var k = longest > maxEdge ? maxEdge / longest : 1.0;
        return (Math.Max(1, (int)Math.Round(pw * k)), Math.Max(1, (int)Math.Round(ph * k)));
    }

    public static (int Width, int Height) FitPixelSize(int pixelW, int pixelH, int maxEdge = 1280)
    {
        var longest = Math.Max(pixelW, pixelH);
        if (longest <= maxEdge || longest <= 0)
        {
            return (Math.Max(1, pixelW), Math.Max(1, pixelH));
        }
        var k = (double)maxEdge / longest;
        return (Math.Max(1, (int)Math.Round(pixelW * k)), Math.Max(1, (int)Math.Round(pixelH * k)));
    }

    public (double X, double Y) ToGlobal(double x, double y)
    {
        var cx = Math.Clamp(x, 0.0, SafeShotW - 1.0);
        var cy = Math.Clamp(y, 0.0, SafeShotH - 1.0);
        var gx = Display.X + (cx + 0.5) * Display.WidthPt / SafeShotW;
        var gy = Display.Y + (cy + 0.5) * Display.HeightPt / SafeShotH;
        return (Math.Round(gx * 10.0) / 10.0, Math.Round(gy * 10.0) / 10.0);
    }

    public (int X, int Y)? ToShot(double gx, double gy)
    {
        var lx = gx - Display.X;
        var ly = gy - Display.Y;
        if (lx < 0 || lx >= Display.WidthPt || ly < 0 || ly >= Display.HeightPt)
        {
            return null;
        }
        return ((int)(lx * SafeShotW / Display.WidthPt), (int)(ly * SafeShotH / Display.HeightPt));
    }

    public (double Dx, double Dy) ScaleDelta(double dx, double dy) =>
        (dx * Display.WidthPt / SafeShotW, dy * Display.HeightPt / SafeShotH);
}
