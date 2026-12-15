using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Freefall.App.Theme;

namespace Freefall.App.Services;

/// <summary>
/// System tray icon with custom vector Drop glyph, active canopy badge,
/// left-click popover toggle, and right-click quick menu.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(nint hIcon);

    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _liveItem;
    private readonly ToolStripMenuItem _dryRunItem;
    private readonly ToolStripMenuItem _backgroundItem;
    private readonly ToolStripMenuItem _driveItem;
    private Icon? _currentIcon;
    private bool _running;

    public event Action? OnTogglePopover;
    public event Action? OnOpenSettings;
    public event Action? OnOpenHistory;
    public event Action? OnToggleLive;
    public event Action<string>? OnSelectMode;
    public event Action? OnQuit;

    public TrayIconService()
    {
        _menu = new ContextMenuStrip();
        var openItem = new ToolStripMenuItem("Open Freefall", null, (_, _) => OnTogglePopover?.Invoke());
        _liveItem = new ToolStripMenuItem("Live mode", null, (_, _) => OnToggleLive?.Invoke());
        var modeMenu = new ToolStripMenuItem("Input mode");
        _dryRunItem = new ToolStripMenuItem("Dry-run", null, (_, _) => OnSelectMode?.Invoke("dry-run"));
        _backgroundItem = new ToolStripMenuItem("Background", null, (_, _) => OnSelectMode?.Invoke("background"));
        _driveItem = new ToolStripMenuItem("Drive", null, (_, _) => OnSelectMode?.Invoke("drive"));
        modeMenu.DropDownItems.AddRange([_dryRunItem, _backgroundItem, _driveItem]);

        var historyItem = new ToolStripMenuItem("History", null, (_, _) => OnOpenHistory?.Invoke());
        var settingsItem = new ToolStripMenuItem("Settings", null, (_, _) => OnOpenSettings?.Invoke());
        var quitItem = new ToolStripMenuItem("Quit Freefall", null, (_, _) => OnQuit?.Invoke());

        _menu.Items.AddRange([
            openItem,
            new ToolStripSeparator(),
            _liveItem,
            modeMenu,
            new ToolStripSeparator(),
            historyItem,
            settingsItem,
            new ToolStripSeparator(),
            quitItem,
        ]);

        _notifyIcon = new NotifyIcon
        {
            Text = "Freefall",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _notifyIcon.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                OnTogglePopover?.Invoke();
            }
        };
        RefreshIcon(running: false, tooltip: "Freefall");
    }

    public void RefreshState(bool running, string statusLabel, bool live, string modeWire, bool driveAllowed)
    {
        _liveItem.Checked = live;
        _dryRunItem.Checked = modeWire == "dry-run";
        _backgroundItem.Checked = modeWire == "background";
        _driveItem.Checked = modeWire == "drive";
        _driveItem.Enabled = driveAllowed;

        var tip = string.IsNullOrEmpty(statusLabel) ? "Freefall" : $"Freefall — {statusLabel}";
        if (tip.Length > 63) tip = tip[..63];

        if (_running != running || _currentIcon is null)
        {
            RefreshIcon(running, tip);
        }
        else
        {
            _notifyIcon.Text = tip;
        }
    }

    private void RefreshIcon(bool running, string tooltip)
    {
        _running = running;
        var isTaskbarDark = ThemeManager.SystemPrefersDark();
        var strokeColor = isTaskbarDark ? Color.FromArgb(245, 246, 250) : Color.FromArgb(24, 26, 32);

        using var bmp = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            var k = 24.0f / 28.0f;
            float ox = 4.0f, oy = 4.0f;
            PointF P(float x, float y) => new(ox + x * k, oy + y * k);

            using var path = new GraphicsPath();
            path.AddLine(P(3, 3), P(18.43f, 7.34f));
            var r = 9.0f * k;
            var cx = ox + 16.0f * k;
            var cy = oy + 16.0f * k;
            var startDeg = (float)(Math.Atan2(7.34 - 16, 18.43 - 16) * 180.0 / Math.PI);
            var endDeg = (float)(Math.Atan2(18.43 - 16, 7.34 - 16) * 180.0 / Math.PI);
            var sweep = endDeg - startDeg;
            if (sweep < 0) sweep += 360.0f;
            path.AddArc(cx - r, cy - r, r * 2, r * 2, startDeg, sweep);
            path.CloseFigure();

            using var fill = new SolidBrush(running ? Color.FromArgb(255, 98, 51) : Color.FromArgb(45, strokeColor));
            g.FillPath(fill, path);

            using var pen = new Pen(running ? Color.White : strokeColor, 2.2f);
            g.DrawPath(pen, path);

            if (running)
            {
                using var dot = new SolidBrush(Color.FromArgb(255, 98, 51));
                g.FillEllipse(dot, 22, 22, 8, 8);
                using var dotRing = new Pen(Color.White, 1.4f);
                g.DrawEllipse(dotRing, 22, 22, 8, 8);
            }
        }

        var hIcon = bmp.GetHicon();
        var nextIcon = Icon.FromHandle(hIcon);
        var cloned = (Icon)nextIcon.Clone();
        nextIcon.Dispose();
        DestroyIcon(hIcon);

        var prev = _currentIcon;
        _currentIcon = cloned;
        _notifyIcon.Icon = cloned;
        _notifyIcon.Text = tooltip;
        prev?.Dispose();
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _currentIcon?.Dispose();
    }
}
