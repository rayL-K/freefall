namespace Freefall.Core;

public static class BuddyMetrics
{
    public const double Size = 28.0;
    public const double TipX = 3.0;
    public const double TipY = 3.0;
    public const double TipToCenterX = 13.0;
    public const double TipToCenterY = 13.0;
    public const double RestOffsetX = 24.0;
    public const double RestOffsetY = 20.0;
    public const double BreathPeriod = 3.6;
    public const int TrailSamples = 12;
    public const double TrailStep = 0.022;
    public const double MaxTilt = 40.0;
    public const double PillGap = 22.0;

    public static double FlightDuration(double distance) => Math.Clamp(distance / 900.0, 0.55, 1.2);
    public static double ArcLift(double distance) => Math.Min(distance * 0.22, 110.0);
}

public readonly record struct TrailSample(PointD Point, double Diameter, double Opacity);

public sealed record Flight(PointD Start, PointD Control, PointD End, double Duration, double StartTime)
{
    public static Flight Plan(PointD start, PointD end, double time)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var d = Math.Max(0.001, double.Hypot(dx, dy));
        var midX = (start.X + end.X) / 2.0;
        var midY = (start.Y + end.Y) / 2.0;
        var nx = -dy / d;
        var ny = dx / d;
        if (ny > 0 || (ny == 0 && nx > 0))
        {
            nx = -nx;
            ny = -ny;
        }
        var lift = BuddyMetrics.ArcLift(d);
        var control = new PointD(midX + nx * lift, midY + ny * lift);
        return new Flight(start, control, end, BuddyMetrics.FlightDuration(d), time);
    }

    public static double EaseInOutCubic(double u) =>
        u < 0.5 ? 4 * u * u * u : 1 - Math.Pow(-2 * u + 2, 3) / 2.0;

    public double Progress(double time) => Math.Clamp((time - StartTime) / Duration, 0.0, 1.0);
    public bool Finished(double time) => time >= StartTime + Duration;

    public PointD Point(double e)
    {
        var a = (1 - e) * (1 - e);
        var b = 2 * (1 - e) * e;
        var c = e * e;
        return new PointD(a * Start.X + b * Control.X + c * End.X, a * Start.Y + b * Control.Y + c * End.Y);
    }

    public PointD Tangent(double e) => new(
        2 * (1 - e) * (Control.X - Start.X) + 2 * e * (End.X - Control.X),
        2 * (1 - e) * (Control.Y - Start.Y) + 2 * e * (End.Y - Control.Y));

    public (PointD Point, double Tilt, double Scale) Pose(double time)
    {
        var u = Progress(time);
        var e = EaseInOutCubic(u);
        var tan = Tangent(e);
        var angle = Math.Atan2(tan.Y, tan.X) * 180.0 / Math.PI + 135.0;
        while (angle > 180.0) angle -= 360.0;
        while (angle < -180.0) angle += 360.0;
        var w = Math.Sin(Math.PI * u);
        var tilt = Math.Clamp(angle * w, -BuddyMetrics.MaxTilt, BuddyMetrics.MaxTilt);
        return (Point(e), tilt, 1.0 + 0.12 * w);
    }

    public List<TrailSample> Trail(double time)
    {
        if (Finished(time))
        {
            return [];
        }
        var list = new List<TrailSample>(BuddyMetrics.TrailSamples);
        for (var i = 1; i <= BuddyMetrics.TrailSamples; i++)
        {
            var t = time - i * BuddyMetrics.TrailStep;
            if (t <= StartTime)
            {
                break;
            }
            var k = (double)(i - 1) / (BuddyMetrics.TrailSamples - 1);
            list.Add(new TrailSample(Point(EaseInOutCubic(Progress(t))), 7.0 - 6.0 * k, 0.45 * (1.0 - k)));
        }
        return list;
    }
}
