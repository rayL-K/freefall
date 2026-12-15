using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Freefall.App.Controls;
using Freefall.App.Theme;
using Freefall.Client;
using Freefall.Core;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;
using WpfSize = System.Windows.Size;

namespace Freefall.App.Overlay;

internal sealed class OverlayDrawingHost : FrameworkElement
{
    public BuddyModel? Model { get; set; }
    public DisplayGeometry Display { get; set; } = new(1, 0, 0, 1920, 1080, 1.0, true);
    public double DpiScale { get; set; } = 1.0;

    protected override void OnRender(DrawingContext dc)
    {
        if (Model is null) return;
        var s = DpiScale > 0 ? DpiScale : 1.0;
        WpfPoint Local(double gx, double gy) => new((gx - Display.X) / s, (gy - Display.Y) / s);
        double Len(double px) => px / s;

        var pose = Model.Pose;
        var tip = Local(pose.Tip.X, pose.Tip.Y);
        var center = new WpfPoint(tip.X + BuddyMetrics.TipToCenterX, tip.Y + BuddyMetrics.TipToCenterY);
        var widthDip = Display.WidthPt / s;
        var heightDip = Display.HeightPt / s;

        // 1. Ink overlays
        foreach (var ink in Model.Ink)
        {
            var topLeft = Local(ink.Rect.X, ink.Rect.Y);
            var w = Math.Max(4, Len(ink.Rect.Width));
            var h = Math.Max(4, Len(ink.Rect.Height));
            var canopy = ThemeManager.ResourceBrush("BrushCanopy", WpfColor.FromRgb(0xFF, 0x62, 0x33));
            if (ink.Shape == "circle")
            {
                dc.DrawEllipse(null, new WpfPen(canopy, 2.5), new WpfPoint(topLeft.X + w / 2, topLeft.Y + h / 2), w / 2, h / 2);
            }
            else if (ink.Shape == "text" && !string.IsNullOrEmpty(ink.Text))
            {
                var ft = new FormattedText(
                    ink.Text,
                    CultureInfo.CurrentUICulture,
                    System.Windows.FlowDirection.LeftToRight,
                    new Typeface(new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                    13,
                    canopy,
                    VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(ft, topLeft);
            }
            else
            {
                var pen = new WpfPen(canopy, 2.0) { DashStyle = new DashStyle([6, 4], 0) };
                dc.DrawRoundedRectangle(null, pen, new WpfRect(topLeft.X, topLeft.Y, w, h), 6, 6);
            }
        }

        // 2. Trail dots
        if (pose.Trail.Count > 0)
        {
            var canopyColor = ThemeManager.IsDark ? WpfColor.FromRgb(0xFF, 0x72, 0x46) : WpfColor.FromRgb(0xFF, 0x62, 0x33);
            foreach (var d in pose.Trail)
            {
                var p = Local(d.Point.X, d.Point.Y);
                var alpha = (byte)Math.Clamp(d.Opacity * 255, 0, 255);
                var brush = new SolidColorBrush(WpfColor.FromArgb(alpha, canopyColor.R, canopyColor.G, canopyColor.B));
                dc.DrawEllipse(brush, null, p, d.Diameter / 2.0, d.Diameter / 2.0);
            }
        }

        // 3. Click ripple
        if (Model.Ripple is { } rip)
        {
            var k = (pose.Time - rip.Time) / 0.6;
            if (k >= 0 && k <= 1)
            {
                var rp = Local(rip.Point.X, rip.Point.Y);
                var r = 13.0 * (0.4 + 1.2 * k);
                var alpha = (byte)Math.Clamp(0.7 * (1.0 - k) * 255, 0, 255);
                var c = WpfColor.FromArgb(alpha, 0xFF, 0x62, 0x33);
                dc.DrawEllipse(null, new WpfPen(new SolidColorBrush(c), 2.0), rp, r, r);
            }
        }

        var onThisScreen = tip.X >= -60 && tip.X <= widthDip + 60 && tip.Y >= -60 && tip.Y <= heightDip + 60;
        if (!Model.Visible || !onThisScreen) return;

        // 4. Listening rings & Done burst around Drop center
        var dropOrigin = new WpfPoint(tip.X - 3 + pose.Shake, tip.Y - 3 - 1.5 * pose.Breath);
        var dropCenter = new WpfPoint(dropOrigin.X + 16, dropOrigin.Y + 16);

        if (Model.State == BuddyState.Listening)
        {
            var lv = Model.MicLevel;
            var r1 = 11.0 * (1.0 + lv * 0.9);
            var r2 = 11.0 * (1.3 + lv * 1.3);
            dc.DrawEllipse(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(140, 0xFF, 0x62, 0x33)), 1.6), dropCenter, r1, r1);
            dc.DrawEllipse(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(56, 0xFF, 0x62, 0x33)), 1.2), dropCenter, r2, r2);
        }
        if (Model.BurstStart is double bs && pose.Time - bs < 0.6)
        {
            var b = pose.Time - bs;
            var rb = 11.0 * (0.6 + 1.6 * (b / 0.6));
            var alpha = (byte)Math.Clamp(0.5 * (1.0 - b / 0.6) * 255, 0, 255);
            dc.DrawEllipse(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(alpha, 0x1F, 0xA9, 0x71)), 2.0), dropCenter, rb, rb);
        }

        // 5. The Drop body (with scale, tilt, breath, gradient, highlight, border, glyph)
        var totalScale = pose.Scale * (1.0 + 0.035 * pose.Breath);
        dc.PushTransform(new TranslateTransform(dropOrigin.X, dropOrigin.Y));
        dc.PushTransform(new ScaleTransform(totalScale, totalScale, 16, 16));
        dc.PushTransform(new RotateTransform(pose.Tilt, 16, 16));

        var dropGeom = DropMarkControl.CreateDropGeometry(28);
        var bodyBrush = Model.State switch
        {
            BuddyState.Waiting or BuddyState.Paused => new LinearGradientBrush(
                WpfColor.FromRgb(0xFF, 0xBB, 0x2E), WpfColor.FromRgb(0xD4, 0x8A, 0x00), new WpfPoint(0, 0), new WpfPoint(1, 1)),
            BuddyState.Error => new LinearGradientBrush(
                WpfColor.FromRgb(0xFF, 0x55, 0x77), WpfColor.FromRgb(0xE3, 0x36, 0x5A), new WpfPoint(0, 0), new WpfPoint(1, 1)),
            _ => new LinearGradientBrush(
                WpfColor.FromRgb(0xFF, 0x8F, 0x61), WpfColor.FromRgb(0xE3, 0x4A, 0x1C), new WpfPoint(0, 0), new WpfPoint(1, 1)),
        };

        // Soft drop shadow
        dc.PushTransform(new TranslateTransform(0, 2.5));
        var shadowAlpha = Model.State == BuddyState.Working ? (byte)95 : (byte)65;
        var shadowColor = Model.State is BuddyState.Waiting or BuddyState.Paused
            ? WpfColor.FromArgb(shadowAlpha, 0xF2, 0xA6, 0x00)
            : Model.State == BuddyState.Error
                ? WpfColor.FromArgb(shadowAlpha, 0xE3, 0x36, 0x5A)
                : WpfColor.FromArgb(shadowAlpha, 0xFF, 0x62, 0x33);
        dc.DrawGeometry(new SolidColorBrush(shadowColor), null, dropGeom);
        dc.Pop();

        dc.DrawGeometry(bodyBrush, null, dropGeom);

        // Shimmer band when Thinking
        if (Model.State == BuddyState.Thinking)
        {
            dc.PushClip(dropGeom);
            var phase = (pose.Time % 1.1) / 1.1;
            var sx = -24.0 + 48.0 * phase;
            var shimmer = new LinearGradientBrush(
                [
                    new GradientStop(WpfColor.FromArgb(0, 255, 255, 255), 0.0),
                    new GradientStop(WpfColor.FromArgb(204, 255, 255, 255), 0.45),
                    new GradientStop(WpfColor.FromArgb(140, 0x5E, 0x9B, 0xFF), 0.65),
                    new GradientStop(WpfColor.FromArgb(0, 255, 255, 255), 1.0),
                ],
                new WpfPoint(0, 0), new WpfPoint(1, 0));
            dc.PushTransform(new RotateTransform(25, 14, 14));
            dc.DrawRectangle(shimmer, null, new WpfRect(sx, -10, 14, 48));
            dc.Pop();
            dc.Pop();
        }

        // Specular highlight
        dc.PushTransform(new RotateTransform(-45, 12.5, 12.5));
        dc.DrawEllipse(new SolidColorBrush(WpfColor.FromArgb(90, 255, 255, 255)), null, new WpfPoint(12.5, 12.5), 4.5, 3.0);
        dc.Pop();

        // Crisp white stroke
        dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(242, 255, 255, 255)), 1.6), dropGeom);

        // Inner state glyph
        DrawInnerGlyph(dc, Model.State, VisualTreeHelper.GetDpi(this).PixelsPerDip);

        dc.Pop(); // Rotate
        dc.Pop(); // Scale
        dc.Pop(); // Translate

        // 6. Speech bubble
        if (Model.Bubble is { } bubble)
        {
            DrawSpeechBubble(dc, bubble, pose.Time, center, widthDip);
        }
    }

    private static void DrawInnerGlyph(DrawingContext dc, BuddyState state, double pixelsPerDip)
    {
        var white = System.Windows.Media.Brushes.White;
        switch (state)
        {
            case BuddyState.Paused:
            case BuddyState.Waiting:
                dc.DrawRoundedRectangle(white, null, new WpfRect(12.8, 12.5, 2.2, 7), 0.8, 0.8);
                dc.DrawRoundedRectangle(white, null, new WpfRect(17.0, 12.5, 2.2, 7), 0.8, 0.8);
                break;
            case BuddyState.Error:
            {
                var ft = new FormattedText(
                    "!",
                    CultureInfo.InvariantCulture,
                    System.Windows.FlowDirection.LeftToRight,
                    new Typeface(new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Heavy, FontStretches.Normal),
                    10,
                    white,
                    pixelsPerDip);
                dc.DrawText(ft, new WpfPoint(16 - ft.Width / 2, 16 - ft.Height / 2));
                break;
            }
            case BuddyState.Done:
            {
                var pen = new WpfPen(white, 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(new WpfPoint(12.5, 16.2), false, false);
                    ctx.LineTo(new WpfPoint(15.0, 18.6), true, true);
                    ctx.LineTo(new WpfPoint(19.5, 13.6), true, true);
                }
                dc.DrawGeometry(null, pen, g);
                break;
            }
        }
    }

    private void DrawSpeechBubble(DrawingContext dc, BuddyBubble bubble, double time, WpfPoint center, double screenWidthDip)
    {
        var shownCount = bubble.VisibleChars(time);
        var shown = shownCount > 0 ? bubble.Text[..shownCount] : "";
        var opacity = bubble.Opacity(time);
        if (opacity <= 0.01) return;

        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var textColor = bubble.Style == BuddyBubble.BubbleStyle.Transcript
            ? ThemeManager.ResourceBrush("BrushInk2", WpfColor.FromRgb(0x5A, 0x60, 0x6C))
            : ThemeManager.ResourceBrush("BrushInk", WpfColor.FromRgb(0x15, 0x17, 0x1C));

        var ft = new FormattedText(
            shown.Length == 0 ? " " : shown,
            CultureInfo.CurrentUICulture,
            System.Windows.FlowDirection.LeftToRight,
            new Typeface(new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal),
            13.5,
            textColor,
            pixelsPerDip)
        {
            MaxTextWidth = 216,
            MaxLineCount = 4,
            Trimming = TextTrimming.CharacterEllipsis,
        };

        var boxW = Math.Max(36, Math.Min(240, ft.Width + 24));
        var boxH = Math.Max(34, ft.Height + 18);
        const double tail = 8.0;
        var flip = center.X + 24 + 240 > screenWidthDip;
        var tailOnLeft = !flip;

        var yTop = center.Y - boxH / 2.0 - 4.0 * (1.0 - opacity);
        var xLeft = tailOnLeft ? center.X + 16 : center.X - 16 - (boxW + tail);

        var rect = new WpfRect(tailOnLeft ? xLeft + tail : xLeft, yTop, boxW, boxH);
        var r = Math.Min(14.0, rect.Height / 2.0);
        var cy = yTop + boxH / 2.0;

        var geom = new PathGeometry();
        var bodyRect = new RectangleGeometry(rect, r, r);
        geom = Geometry.Combine(geom, bodyRect, GeometryCombineMode.Union, null);
        var tailFig = new PathFigure { IsClosed = true, IsFilled = true };
        if (tailOnLeft)
        {
            tailFig.StartPoint = new WpfPoint(rect.Left + 1, cy - 5);
            tailFig.Segments.Add(new LineSegment(new WpfPoint(rect.Left - tail, cy), true));
            tailFig.Segments.Add(new LineSegment(new WpfPoint(rect.Left + 1, cy + 5), true));
        }
        else
        {
            tailFig.StartPoint = new WpfPoint(rect.Right - 1, cy - 5);
            tailFig.Segments.Add(new LineSegment(new WpfPoint(rect.Right + tail, cy), true));
            tailFig.Segments.Add(new LineSegment(new WpfPoint(rect.Right - 1, cy + 5), true));
        }
        var tailGeom = new PathGeometry([tailFig]);
        geom = Geometry.Combine(geom, tailGeom, GeometryCombineMode.Union, null);

        dc.PushOpacity(opacity);
        var bg = ThemeManager.ResourceBrush("BrushOverlaySurface", WpfColor.FromArgb(240, 255, 255, 255));
        var border = ThemeManager.ResourceBrush("BrushHairline", WpfColor.FromArgb(30, 21, 23, 28));
        dc.DrawGeometry(bg, new WpfPen(border, 0.8), geom);
        dc.DrawText(ft, new WpfPoint(rect.Left + 12, rect.Top + 9));

        if (bubble.Style == BuddyBubble.BubbleStyle.Transcript && (time % 1.0) < 0.5)
        {
            var cx = rect.Left + 12 + ft.Width + 2;
            dc.DrawRectangle(
                ThemeManager.ResourceBrush("BrushCanopy", WpfColor.FromRgb(0xFF, 0x62, 0x33)),
                null,
                new WpfRect(cx, rect.Top + 10, 1.5, 15));
        }
        dc.Pop();
    }
}

public partial class OverlayWindow : Window
{
    public DisplayGeometry Display { get; }
    private readonly BuddyModel _model;
    private readonly OverlayDrawingHost _host;
    private nint _hwnd;
    private bool _ignoresMouse = true;
    private double _dpiScale = 1.0;

    public OverlayWindow(DisplayGeometry display, BuddyModel model)
    {
        Display = display;
        _model = model;
        _dpiScale = display.Scale > 0 ? display.Scale : 1.0;

        InitializeComponent();

        _host = new OverlayDrawingHost { Model = model, Display = display, DpiScale = _dpiScale };
        DrawingLayer.Children.Add(_host);

        SourceInitialized += OnSourceInitialized;
        Closed += (_, _) => OwnWindows.Unregister(_hwnd);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        var source = HwndSource.FromHwnd(_hwnd);
        if (source?.CompositionTarget is not null)
        {
            _dpiScale = source.CompositionTarget.TransformToDevice.M11;
            _host.DpiScale = _dpiScale;
        }

        var exStyle = (object?)null; // configured via OwnWindows
        _ = exStyle;
        OwnWindows.ConfigureOverlayWindow(
            _hwnd,
            (int)Math.Round(Display.X),
            (int)Math.Round(Display.Y),
            (int)Math.Round(Display.WidthPt),
            (int)Math.Round(Display.HeightPt));
    }

    public void SetVisibleToCapture(bool visible) => OwnWindows.SetCaptureVisible(_hwnd, visible);

    public void SetClickThrough(bool clickThrough)
    {
        if (_hwnd == 0 || _ignoresMouse == clickThrough) return;
        _ignoresMouse = clickThrough;
        OwnWindows.SetClickThrough(_hwnd, clickThrough);
    }

    public RectD? RefreshAndGetGlobalPillRect()
    {
        _host.InvalidateVisual();

        var s = _dpiScale > 0 ? _dpiScale : 1.0;
        var pose = _model.Pose;
        var tipDipX = (pose.Tip.X - Display.X) / s;
        var tipDipY = (pose.Tip.Y - Display.Y) / s;
        var centerX = tipDipX + BuddyMetrics.TipToCenterX;
        var centerY = tipDipY + BuddyMetrics.TipToCenterY;
        var widthDip = Display.WidthPt / s;
        var heightDip = Display.HeightPt / s;
        var onScreen = _model.Visible && tipDipX >= -60 && tipDipX <= widthDip + 60 && tipDipY >= -60 && tipDipY <= heightDip + 60;

        if (!onScreen)
        {
            PillContainer.Visibility = Visibility.Collapsed;
            return null;
        }

        if (_model.Confirm is { } c)
        {
            ConfirmPillBorder.Visibility = Visibility.Visible;
            LabelPillBorder.Visibility = Visibility.Collapsed;
            PillContainer.Visibility = Visibility.Visible;

            var rem = c.Remaining(pose.Time);
            var secs = (int)Math.Ceiling(rem);
            ConfirmSecondsRing.Text = secs.ToString(CultureInfo.InvariantCulture);
            ConfirmSummaryText.Text = c.Summary;
            ConfirmInText.Text = $"in {secs} s";
            UpdateCountdownRing(c.Total > 0 ? Math.Clamp(rem / c.Total, 0, 1) : 0);
        }
        else if (_model.State != BuddyState.Idle && !string.IsNullOrEmpty(_model.LabelText))
        {
            ConfirmPillBorder.Visibility = Visibility.Collapsed;
            LabelPillBorder.Visibility = Visibility.Visible;
            PillContainer.Visibility = Visibility.Visible;

            LabelPillText.Text = _model.LabelText;
            LabelDot.Fill = _model.State switch
            {
                BuddyState.Waiting or BuddyState.Paused => ThemeManager.ResourceBrush("BrushHold", WpfColor.FromRgb(0xF2, 0xA6, 0x00)),
                BuddyState.Error => ThemeManager.ResourceBrush("BrushCutaway", WpfColor.FromRgb(0xE3, 0x36, 0x5A)),
                BuddyState.Done => ThemeManager.ResourceBrush("BrushLanded", WpfColor.FromRgb(0x1F, 0xA9, 0x71)),
                _ => ThemeManager.ResourceBrush("BrushCanopy", WpfColor.FromRgb(0xFF, 0x62, 0x33)),
            };
            LabelDot.Opacity = _model.State == BuddyState.Listening ? 0.55 + 0.45 * Math.Cos(2.0 * Math.PI * pose.Time / 1.2) : 1.0;
        }
        else
        {
            PillContainer.Visibility = Visibility.Collapsed;
            return null;
        }

        PillContainer.Measure(new WpfSize(600, 60));
        var desired = PillContainer.DesiredSize;
        var pillLeft = Math.Clamp(centerX - desired.Width / 2.0, 8, Math.Max(8, widthDip - desired.Width - 8));
        var pillTop = Math.Clamp(centerY + BuddyMetrics.PillGap, 8, Math.Max(8, heightDip - desired.Height - 8));
        Canvas.SetLeft(PillContainer, pillLeft);
        Canvas.SetTop(PillContainer, pillTop);

        return new RectD(
            Display.X + pillLeft * s,
            Display.Y + pillTop * s,
            desired.Width * s,
            desired.Height * s);
    }

    private void UpdateCountdownRing(double fraction)
    {
        if (fraction <= 0.001)
        {
            ConfirmRingArc.Data = null;
            return;
        }
        if (fraction >= 0.999)
        {
            ConfirmRingArc.Data = new EllipseGeometry(new WpfPoint(11, 11), 9.5, 9.5);
            return;
        }
        const double cx = 11.0, cy = 11.0, r = 9.5;
        var startAngle = -Math.PI / 2.0;
        var endAngle = startAngle + fraction * 2.0 * Math.PI;
        var sx = cx + r * Math.Cos(startAngle);
        var sy = cy + r * Math.Sin(startAngle);
        var ex = cx + r * Math.Cos(endAngle);
        var ey = cy + r * Math.Sin(endAngle);
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new WpfPoint(sx, sy), false, false);
            ctx.ArcTo(new WpfPoint(ex, ey), new WpfSize(r, r), 0, fraction > 0.5, SweepDirection.Clockwise, true, true);
        }
        ConfirmRingArc.Data = g;
    }

    private void OnStopClick(object sender, RoutedEventArgs e) => _model.OnStop?.Invoke();
    private void OnConfirmApproveClick(object sender, RoutedEventArgs e) => _model.AnswerConfirm(true);
    private void OnConfirmCancelClick(object sender, RoutedEventArgs e) => _model.AnswerConfirm(false);
    private void OnConfirmMouseEnter(object sender, System.Windows.Input.MouseEventArgs e) => _model.HoverConfirm(true);
    private void OnConfirmMouseLeave(object sender, System.Windows.Input.MouseEventArgs e) => _model.HoverConfirm(false);
}
