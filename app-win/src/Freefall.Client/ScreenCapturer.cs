using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Freefall.Client.Win32;
using Freefall.Core;

namespace Freefall.Client;

public sealed class CaptureOptions
{
    public double Fps { get; set; } = 4.0;
    public int MaxEdge { get; set; } = 1280;
    public long JpegQuality { get; set; } = 70;
    public int ChangeThreshold { get; set; } = 6;
    public double HeartbeatSeconds { get; set; } = 2.0;
    public string? TargetApp { get; set; }
    public bool IncludeOwnWindows { get; set; }
    public uint? DisplayId { get; set; }
}

public sealed record CapturedFrame(
    uint Seq,
    double Ts,
    byte[] Jpeg,
    FrameMeta Meta,
    Mapping Mapping,
    int[]? ChangedRect
);

/// <summary>
/// Captures display or target-app windows, downscales to maxEdge, change-gates via FrameGate,
/// encodes JPEG, and emits CapturedFrame records on a background loop.
/// </summary>
public sealed class ScreenCapturer : IDisposable
{
    private readonly CaptureOptions _options;
    private readonly SessionClock _clock;
    private readonly Action<CapturedFrame> _onFrame;
    private readonly FrameGate _gate;
    private readonly ImageCodecInfo _jpegCodec;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private uint _seq;
    private double _lastSentTs = double.NegativeInfinity;
    private int? _lastWindowsCount;
    private uint? _lastDisplayId;
    private (int W, int H) _lastSize;

    public ProcessIdentity? Bound { get; private set; }
    public event Action<string>? OnLog;
    public event Action<string>? OnError;

    public ScreenCapturer(CaptureOptions options, SessionClock clock, Action<CapturedFrame> onFrame)
    {
        _options = options;
        _clock = clock;
        _onFrame = onFrame;
        _gate = new FrameGate(options.ChangeThreshold);
        _jpegCodec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
    }

    public void Start()
    {
        if (_cts is not null) return;
        if (!string.IsNullOrWhiteSpace(_options.TargetApp))
        {
            using var proc = WindowFinder.FindProcess(_options.TargetApp);
            if (proc is null)
            {
                OnError?.Invoke($"target app '{_options.TargetApp}' not running");
                return;
            }
            Bound = ProcessIdentity.Of(proc.Id);
            if (Bound is null)
            {
                OnError?.Invoke($"target app '{_options.TargetApp}' exited");
                return;
            }
            OnLog?.Invoke($"capture bound to {_options.TargetApp} (pid {Bound.Value.Pid})");
        }

        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => LoopAsync(_cts.Token));
    }

    public void Stop()
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts is null) return;
        cts.Cancel();
        try { _loopTask?.Wait(1000); } catch { }
        cts.Dispose();
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        var intervalMs = Math.Max(50, (int)Math.Round(1000.0 / Math.Max(0.25, _options.Fps)));
        while (!ct.IsCancellationRequested)
        {
            var start = Environment.TickCount64;
            try
            {
                CaptureOnce();
            }
            catch (Exception ex)
            {
                OnError?.Invoke($"capture failed: {ex.Message}");
            }
            var elapsed = (int)(Environment.TickCount64 - start);
            var delay = Math.Max(10, intervalMs - elapsed);
            try
            {
                await Task.Delay(delay, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void CaptureOnce()
    {
        var now = _clock.Now();
        if (!string.IsNullOrWhiteSpace(_options.TargetApp))
        {
            CaptureTargetApp(now);
        }
        else
        {
            CaptureDisplay(now);
        }
    }

    private void CaptureDisplay(double now)
    {
        var displays = Displays.All();
        if (displays.Count == 0) return;

        DisplayGeometry? d = null;
        if (_options.DisplayId is uint id)
        {
            d = displays.FirstOrDefault(x => x.Id == id);
        }
        if (d is null)
        {
            var ptr = Displays.Pointer();
            d = displays.FirstOrDefault(x => x.Contains(ptr.X, ptr.Y)) ?? displays[0];
        }

        if (_lastDisplayId != d.Id)
        {
            _gate.Reset();
            _lastDisplayId = d.Id;
        }

        var srcW = Math.Max(1, (int)Math.Round(d.WidthPt));
        var srcH = Math.Max(1, (int)Math.Round(d.HeightPt));
        using var raw = CaptureDesktopRect((int)d.X, (int)d.Y, srcW, srcH);
        var (shotW, shotH) = Mapping.FitPixelSize(srcW, srcH, _options.MaxEdge);
        using var scaled = ResizeIfNeeded(raw, shotW, shotH);
        EmitIfNeeded(scaled, now, d, region: null, windowsCount: null);
    }

    private void CaptureTargetApp(double now)
    {
        if (Bound is not ProcessIdentity bound) return;
        if (!ProcessIdentity.StillBound(bound, ProcessIdentity.Of(bound.Pid)))
        {
            OnError?.Invoke("target app exited");
            return;
        }

        var wins = WindowFinder.WindowsForPid(bound.Pid);
        if (wins.Count == 0)
        {
            return;
        }

        var minX = wins.Min(w => w.Bounds.MinX);
        var minY = wins.Min(w => w.Bounds.MinY);
        var maxX = wins.Max(w => w.Bounds.MaxX);
        var maxY = wins.Max(w => w.Bounds.MaxY);
        var regionW = Math.Max(1, (int)Math.Ceiling(maxX - minX));
        var regionH = Math.Max(1, (int)Math.Ceiling(maxY - minY));
        var rx = (int)Math.Floor(minX);
        var ry = (int)Math.Floor(minY);

        using var canvas = new Bitmap(regionW, regionH, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(canvas))
        {
            g.Clear(Color.Black);
            // Draw back-to-front so frontmost windows sit on top; areas outside app windows remain masked black.
            for (var i = wins.Count - 1; i >= 0; i--)
            {
                var w = wins[i];
                var wx = (int)Math.Round(w.Bounds.X) - rx;
                var wy = (int)Math.Round(w.Bounds.Y) - ry;
                var ww = Math.Max(1, (int)Math.Round(w.Bounds.Width));
                var wh = Math.Max(1, (int)Math.Round(w.Bounds.Height));
                using var wBmp = CaptureWindowImage(w.Hwnd, (int)Math.Round(w.Bounds.X), (int)Math.Round(w.Bounds.Y), ww, wh);
                g.DrawImageUnscaled(wBmp, wx, wy);
            }
        }

        var display = Displays.ForPoint((minX + maxX) / 2.0, (minY + maxY) / 2.0)
            ?? new DisplayGeometry(1, rx, ry, regionW, regionH, 1.0, true);
        var cropDisplay = new DisplayGeometry(display.Id, rx, ry, regionW, regionH, display.Scale, display.IsMain);
        var (shotW, shotH) = Mapping.FitPixelSize(regionW, regionH, _options.MaxEdge);
        using var scaled = ResizeIfNeeded(canvas, shotW, shotH);
        EmitIfNeeded(scaled, now, cropDisplay, [rx, ry, regionW, regionH], wins.Count);
    }

    private void EmitIfNeeded(Bitmap bmp, double now, DisplayGeometry display, double[]? region, int? windowsCount)
    {
        if (_lastSize != (bmp.Width, bmp.Height))
        {
            _gate.Reset();
            _lastSize = (bmp.Width, bmp.Height);
        }

        var grid = SampleBitmapLuma(bmp);
        var changedRect = _gate.Feed(grid, bmp.Width, bmp.Height);
        var windowsChanged = windowsCount != _lastWindowsCount;
        _lastWindowsCount = windowsCount;

        if (changedRect is null && windowsChanged)
        {
            changedRect = [0, 0, bmp.Width, bmp.Height];
        }

        var heartbeatDue = now - _lastSentTs >= _options.HeartbeatSeconds;
        if (changedRect is null && !heartbeatDue)
        {
            return;
        }

        var wireChanged = changedRect ?? [];
        var jpeg = EncodeJpeg(bmp, _options.JpegQuality);
        var seq = Interlocked.Increment(ref _seq);
        _lastSentTs = now;
        var mapping = new Mapping(bmp.Width, bmp.Height, display);
        var meta = new FrameMeta(seq, bmp.Width, bmp.Height, display.Id, display.Scale, wireChanged, region, windowsCount);
        _onFrame(new CapturedFrame(seq, now, jpeg, meta, mapping, changedRect));
    }

    private static Bitmap CaptureDesktopRect(int x, int y, int width, int height)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        var hdcDest = g.GetHdc();
        var hdcSrc = NativeMethods.GetDC(0);
        try
        {
            NativeMethods.BitBlt(hdcDest, 0, 0, width, height, hdcSrc, x, y, NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT);
        }
        finally
        {
            NativeMethods.ReleaseDC(0, hdcSrc);
            g.ReleaseHdc(hdcDest);
        }
        return bmp;
    }

    private static Bitmap CaptureWindowImage(nint hwnd, int x, int y, int width, int height)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        var hdc = g.GetHdc();
        var ok = false;
        try
        {
            ok = NativeMethods.PrintWindow(hwnd, hdc, NativeMethods.PW_RENDERFULLCONTENT);
        }
        finally
        {
            g.ReleaseHdc(hdc);
        }
        if (ok) return bmp;
        bmp.Dispose();
        return CaptureDesktopRect(x, y, width, height);
    }

    private static Bitmap ResizeIfNeeded(Bitmap src, int targetW, int targetH)
    {
        if (src.Width == targetW && src.Height == targetH)
        {
            return new Bitmap(src);
        }
        var dst = new Bitmap(targetW, targetH, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(dst);
        g.InterpolationMode = InterpolationMode.Bilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(src, 0, 0, targetW, targetH);
        return dst;
    }

    private static unsafe byte[] SampleBitmapLuma(Bitmap bmp)
    {
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var stride = Math.Abs(data.Stride);
            var span = new ReadOnlySpan<byte>((void*)data.Scan0, stride * bmp.Height);
            return FrameGate.SampleGridBgra(span, bmp.Width, bmp.Height, stride);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    private byte[] EncodeJpeg(Bitmap bmp, long quality)
    {
        using var ms = new MemoryStream();
        using var ep = new EncoderParameters(1);
        ep.Param[0] = new EncoderParameter(Encoder.Quality, Math.Clamp(quality, 20L, 100L));
        bmp.Save(ms, _jpegCodec, ep);
        return ms.ToArray();
    }

    public void Dispose() => Stop();
}
