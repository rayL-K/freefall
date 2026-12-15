using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Freefall.App.Services;
using Freefall.App.Theme;
using Freefall.App.ViewModels;
using Freefall.Core;
using Freefall.Core.Localization;
using InputMode = Freefall.Core.InputMode;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;
using WpfShapes = System.Windows.Shapes;

namespace Freefall.App.Views;

public partial class HistoryWindow : Window
{
    private readonly AppState _state;
    private string? _selectedId;
    private string _query = "";

    public HistoryWindow(AppState state)
    {
        _state = state;
        InitializeComponent();
        _selectedId = (_state.Tasks.FirstOrDefault(t => t.State != "active") ?? _state.Tasks.FirstOrDefault())?.Id;
        _state.StateChanged += Render;
        Loc.LanguageChanged += Render;
        Closed += (_, _) =>
        {
            _state.StateChanged -= Render;
            Loc.LanguageChanged -= Render;
        };
        Render();
    }

    private static string[] GetClockNames() =>
    [
        Loc.T("History.Clock.See"),
        Loc.T("History.Clock.Send"),
        Loc.T("History.Clock.Think"),
        Loc.T("History.Clock.Act"),
        Loc.T("History.Clock.App"),
        Loc.T("History.Clock.Check"),
    ];

    private void Render()
    {
        RenderSidebar();
        RenderDetail();
    }

    private void RenderSidebar()
    {
        TaskListPanel.Children.Clear();
        var font = new System.Windows.Media.FontFamily(Loc.UiFontFamilyName);
        var filtered = string.IsNullOrWhiteSpace(_query)
            ? _state.Tasks.ToList()
            : _state.Tasks.Where(t => t.Title.Contains(_query, StringComparison.OrdinalIgnoreCase)).ToList();

        var today = DateTime.Today;
        var yesterday = today.AddDays(-1);
        var groups = new (string Label, List<TaskRecord> Items)[]
        {
            (Loc.T("History.Today"), filtered.Where(t => t.Started.Date == today).ToList()),
            (Loc.T("History.Yesterday"), filtered.Where(t => t.Started.Date == yesterday).ToList()),
            (Loc.T("History.Earlier"), filtered.Where(t => t.Started.Date < yesterday).ToList()),
        };

        foreach (var (label, items) in groups)
        {
            if (items.Count == 0) continue;
            TaskListPanel.Children.Add(new TextBlock
            {
                Text = label,
                FontFamily = font,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C)),
                Margin = new Thickness(8, 8, 0, 4),
            });

            foreach (var t in items)
            {
                var selected = t.Id == _selectedId;
                var grid = new Grid { Height = 38 };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var glyph = PopoverWindow.BuildStepGlyph(
                    t.State == "active" ? StepStatus.Active : t.Landed ? StepStatus.Done : StepStatus.Failed);
                glyph.Margin = new Thickness(0, 0, 8, 0);
                Grid.SetColumn(glyph, 0);
                grid.Children.Add(glyph);

                var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                stack.Children.Add(new TextBlock
                {
                    Text = t.Title,
                    FontFamily = font,
                    FontSize = 12.5,
                    FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = ThemeManager.ResourceBrush("BrushInk", WpfColor.FromRgb(0x15, 0x17, 0x1C)),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                stack.Children.Add(new TextBlock
                {
                    Text = t.Started.ToString("HH:mm", CultureInfo.InvariantCulture),
                    FontSize = 10.5,
                    Foreground = ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C)),
                });
                Grid.SetColumn(stack, 1);
                grid.Children.Add(stack);

                var dur = new TextBlock
                {
                    Text = PopoverWindow.FormatDuration(t.DurationSeconds),
                    FontFamily = font,
                    FontSize = 11,
                    Foreground = ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6, 0, 0, 0),
                };
                Grid.SetColumn(dur, 2);
                grid.Children.Add(dur);

                var card = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(8, 2, 8, 2),
                    Background = selected
                        ? ThemeManager.ResourceBrush("BrushCanopySoft", WpfColor.FromArgb(30, 0xFF, 0x62, 0x33))
                        : System.Windows.Media.Brushes.Transparent,
                    Child = grid,
                };
                var btn = new System.Windows.Controls.Button { Cursor = System.Windows.Input.Cursors.Hand, Margin = new Thickness(0, 0, 0, 2) };
                var tpl = new ControlTemplate(typeof(System.Windows.Controls.Button));
                tpl.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
                btn.Template = tpl;
                btn.Content = card;
                var taskId = t.Id;
                btn.Click += (_, _) => { _selectedId = taskId; Render(); };
                TaskListPanel.Children.Add(btn);
            }
        }
    }

    private void RenderDetail()
    {
        DetailPanel.Children.Clear();
        var font = new System.Windows.Media.FontFamily(Loc.UiFontFamilyName);
        var t = _state.Tasks.FirstOrDefault(x => x.Id == _selectedId)
            ?? _state.Tasks.FirstOrDefault(x => x.State != "active")
            ?? _state.Tasks.FirstOrDefault();

        if (t is null)
        {
            DetailPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("History.Empty"),
                FontFamily = font,
                FontSize = 13,
                Foreground = ThemeManager.ResourceBrush("BrushInk2", WpfColor.FromRgb(0x5A, 0x60, 0x6C)),
                Margin = new Thickness(0, 24, 0, 0),
            });
            return;
        }

        DetailPanel.Children.Add(new TextBlock
        {
            Text = t.Title,
            FontFamily = font,
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeManager.ResourceBrush("BrushInk", WpfColor.FromRgb(0x15, 0x17, 0x1C)),
            TextWrapping = TextWrapping.Wrap,
        });

        var waited = t.Steps.Sum(s => s.WaitedMs ?? 0.0);
        DetailPanel.Children.Add(new TextBlock
        {
            Text = FormatMeta(t, waited),
            FontFamily = font,
            FontSize = 11.5,
            Foreground = ThemeManager.ResourceBrush("BrushInk2", WpfColor.FromRgb(0x5A, 0x60, 0x6C)),
            Margin = new Thickness(0, 4, 0, 14),
        });

        if (t.Notes.Count > 0)
        {
            DetailPanel.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12),
                Margin = new Thickness(0, 0, 0, 14),
                Background = ThemeManager.ResourceBrush("BrushSurfaceSunken", WpfColor.FromRgb(0xF2, 0xF3, 0xF5)),
                Child = new TextBlock
                {
                    Text = string.Join(" ", t.Notes),
                    FontFamily = font,
                    FontSize = 12.5,
                    Foreground = ThemeManager.ResourceBrush("BrushInk2", WpfColor.FromRgb(0x5A, 0x60, 0x6C)),
                    TextWrapping = TextWrapping.Wrap,
                },
            });
        }

        var colors = GetClockColors();
        var clockNames = GetClockNames();
        DetailPanel.Children.Add(BuildLegend(colors, clockNames));

        var scale = Math.Max(1.0, t.Steps.Count > 0 ? t.Steps.Max(s => s.TotalMs) : 1.0);
        var list = new StackPanel { Margin = new Thickness(0, 10, 0, 14) };
        for (var i = 0; i < t.Steps.Count; i++)
        {
            list.Children.Add(BuildActionRow(i + 1, t.Steps[i], scale, colors, clockNames));
            if (i < t.Steps.Count - 1)
            {
                list.Children.Add(new WpfShapes.Rectangle
                {
                    Height = 1,
                    Fill = ThemeManager.ResourceBrush("BrushHairline", WpfColor.FromArgb(26, 21, 23, 28)),
                });
            }
        }
        DetailPanel.Children.Add(list);

        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        var replay = new System.Windows.Controls.Button { Content = Loc.T("History.ReplayDryRun"), Margin = new Thickness(0, 0, 8, 0), Cursor = System.Windows.Input.Cursors.Hand };
        OnboardingWindow.ApplySecondaryStyle(replay);
        replay.Click += (_, _) =>
        {
            _state.Mode = InputMode.DryRun;
            _state.Ask(t.Title);
        };
        var copy = new System.Windows.Controls.Button { Content = Loc.T("History.CopyLog"), Cursor = System.Windows.Input.Cursors.Hand };
        OnboardingWindow.ApplySecondaryStyle(copy);
        copy.Click += (_, _) =>
        {
            var text = string.Join("\n", t.Steps.Select(s =>
                string.Create(CultureInfo.InvariantCulture, $"{s.Line}\t{s.TotalMs / 1000.0:F2} s")));
            try { System.Windows.Clipboard.SetText(text); } catch { }
        };
        btns.Children.Add(replay);
        btns.Children.Add(copy);
        DetailPanel.Children.Add(btns);
    }

    private static WpfBrush[] GetClockColors()
    {
        var ink3 = ThemeManager.IsDark ? WpfColor.FromRgb(0x6D, 0x73, 0x80) : WpfColor.FromRgb(0x8C, 0x91, 0x9C);
        var canopy = ThemeManager.IsDark ? WpfColor.FromRgb(0xFF, 0x72, 0x46) : WpfColor.FromRgb(0xFF, 0x62, 0x33);
        var canopyHi = ThemeManager.IsDark ? WpfColor.FromRgb(0xFF, 0x9C, 0x73) : WpfColor.FromRgb(0xFF, 0x8F, 0x61);
        var sky = ThemeManager.IsDark ? WpfColor.FromRgb(0x7E, 0xAF, 0xFF) : WpfColor.FromRgb(0x5E, 0x9B, 0xFF);
        return
        [
            new SolidColorBrush(ink3),
            new SolidColorBrush(WpfColor.FromArgb(128, ink3.R, ink3.G, ink3.B)),
            new SolidColorBrush(canopy),
            new SolidColorBrush(WpfColor.FromArgb(153, canopyHi.R, canopyHi.G, canopyHi.B)),
            new SolidColorBrush(sky),
            new SolidColorBrush(WpfColor.FromArgb(115, sky.R, sky.G, sky.B)),
        ];
    }

    private static DrawingBrush CreateHatchBrush()
    {
        var holdColor = ThemeManager.IsDark ? WpfColor.FromRgb(0xFF, 0xBB, 0x2E) : WpfColor.FromRgb(0xF2, 0xA6, 0x00);
        var bg = new GeometryDrawing(
            new SolidColorBrush(WpfColor.FromArgb(64, holdColor.R, holdColor.G, holdColor.B)),
            null,
            new RectangleGeometry(new WpfRect(0, 0, 6, 6)));
        var stripe = new GeometryDrawing(
            null,
            new System.Windows.Media.Pen(new SolidColorBrush(holdColor), 1.4),
            new LineGeometry(new WpfPoint(0, 6), new WpfPoint(6, 0)));
        var group = new DrawingGroup();
        group.Children.Add(bg);
        group.Children.Add(stripe);
        return new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new WpfRect(0, 0, 6, 6),
            ViewportUnits = BrushMappingMode.Absolute,
        };
    }

    private static UIElement BuildLegend(WpfBrush[] colors, string[] clockNames)
    {
        var font = new System.Windows.Media.FontFamily(Loc.UiFontFamilyName);
        var panel = new WrapPanel();
        for (var i = 0; i < clockNames.Length; i++)
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 4) };
            item.Children.Add(new Border
            {
                Width = 8,
                Height = 8,
                CornerRadius = new CornerRadius(2),
                Background = colors[i],
                Margin = new Thickness(0, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            item.Children.Add(new TextBlock
            {
                Text = clockNames[i],
                FontFamily = font,
                FontSize = 11,
                Foreground = ThemeManager.ResourceBrush("BrushInk2", WpfColor.FromRgb(0x5A, 0x60, 0x6C)),
            });
            panel.Children.Add(item);
        }
        var waitItem = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        waitItem.Children.Add(new Border
        {
            Width = 8,
            Height = 8,
            CornerRadius = new CornerRadius(2),
            Background = CreateHatchBrush(),
            Margin = new Thickness(0, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        waitItem.Children.Add(new TextBlock
        {
            Text = Loc.T("History.WaitedForYou"),
            FontFamily = font,
            FontSize = 11,
            Foreground = ThemeManager.ResourceBrush("BrushInk2", WpfColor.FromRgb(0x5A, 0x60, 0x6C)),
        });
        panel.Children.Add(waitItem);
        return panel;
    }

    private static UIElement BuildActionRow(int n, StepRecord s, double scale, WpfBrush[] colors, string[] clockNames)
    {
        var font = new System.Windows.Media.FontFamily(Loc.UiFontFamilyName);
        var values = new[] { s.See ?? 0, s.Send ?? 0, s.Think ?? 0, s.Act ?? 0, s.App ?? 0, s.Check ?? 0 };
        const double barWidth = 175.0;

        var row = new Grid { Margin = new Thickness(0, 9, 0, 9) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(165) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });

        var num = new TextBlock
        {
            Text = n.ToString(CultureInfo.InvariantCulture),
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11,
            Foreground = ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(num, 0);
        row.Children.Add(num);

        var cmdStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        cmdStack.Children.Add(new TextBlock
        {
            Text = s.Line,
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11,
            Foreground = ThemeManager.ResourceBrush("BrushInk", WpfColor.FromRgb(0x15, 0x17, 0x1C)),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        cmdStack.Children.Add(new TextBlock
        {
            Text = s.Text,
            FontFamily = font,
            FontSize = 11,
            Foreground = ThemeManager.ResourceBrush("BrushInk3", WpfColor.FromRgb(0x8C, 0x91, 0x9C)),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        Grid.SetColumn(cmdStack, 1);
        row.Children.Add(cmdStack);

        var icon = new WpfShapes.Path
        {
            Data = Geometry.Parse(s.Ok ? "M1,4.5 L3.5,7 L8,1.5" : "M1.5,1.5 L6.5,6.5 M6.5,1.5 L1.5,6.5"),
            Stroke = s.Ok
                ? ThemeManager.ResourceBrush("BrushCanopy", WpfColor.FromRgb(0xFF, 0x62, 0x33))
                : ThemeManager.ResourceBrush("BrushCutaway", WpfColor.FromRgb(0xE3, 0x36, 0x5A)),
            StrokeThickness = 1.6,
            Width = 9,
            Height = 8,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(icon, 2);
        row.Children.Add(icon);

        var barWrap = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var barStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Width = barWidth,
            Height = 10,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            ToolTip = string.Join("  ", clockNames.Zip(values, (name, v) => $"{name} {(int)v} ms")),
        };

        for (var i = 0; i < 6; i++)
        {
            var w = Math.Max(0, values[i] / scale * barWidth);
            if (w <= 0) continue;
            if (i == 3 && s.WaitedMs is double waited && waited > 0)
            {
                var ww = Math.Min(w, waited / scale * barWidth);
                if (w - ww >= 1.0)
                {
                    barStack.Children.Add(new Border { Width = w - ww, Height = 10, CornerRadius = new CornerRadius(2), Background = colors[3], Margin = new Thickness(0, 0, 1, 0) });
                }
                barStack.Children.Add(new Border { Width = Math.Max(2, ww), Height = 10, CornerRadius = new CornerRadius(2), Background = CreateHatchBrush(), Margin = new Thickness(0, 0, 1, 0) });
            }
            else
            {
                barStack.Children.Add(new Border
                {
                    Width = Math.Max(2.0, w),
                    Height = 10,
                    CornerRadius = new CornerRadius(2),
                    Background = colors[i],
                    Margin = new Thickness(0, 0, 1, 0),
                });
            }
        }
        barWrap.Children.Add(barStack);
        if (s.WaitedMs is double wMs && wMs > 0)
        {
            barWrap.Children.Add(new TextBlock
            {
                Text = Loc.F("History.WaitedInline", string.Create(CultureInfo.InvariantCulture, $"{wMs / 1000.0:F1}")),
                FontFamily = font,
                FontSize = 9.5,
                Foreground = ThemeManager.ResourceBrush("BrushHold", WpfColor.FromRgb(0xF2, 0xA6, 0x00)),
                Margin = new Thickness(0, 2, 0, 0),
            });
        }
        Grid.SetColumn(barWrap, 3);
        row.Children.Add(barWrap);

        var total = new TextBlock
        {
            Text = Loc.F("Unit.Sec", string.Create(CultureInfo.InvariantCulture, $"{s.TotalMs / 1000.0:F2}")),
            FontFamily = font,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeManager.ResourceBrush("BrushInk", WpfColor.FromRgb(0x15, 0x17, 0x1C)),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(total, 4);
        row.Children.Add(total);

        return row;
    }

    private static string FormatMeta(TaskRecord t, double waitedMs)
    {
        var day = t.Started.Date == DateTime.Today ? Loc.T("History.Today")
            : t.Started.Date == DateTime.Today.AddDays(-1) ? Loc.T("History.Yesterday")
            : Loc.Current == ResolvedLanguage.En
                ? t.Started.ToString("MMM d", Loc.Culture)
                : t.Started.ToString("M月d日", Loc.Culture);
        var modeTitle = LocalizationCatalog.ModeTitle(Loc.Current, InputModeExtensions.ParseWire(t.Mode, InputMode.DryRun));
        var timeStr = t.Started.ToString("HH:mm", CultureInfo.InvariantCulture);
        var durStr = string.Create(CultureInfo.InvariantCulture, $"{t.DurationSeconds:F1}");
        var s = Loc.F("History.Meta", day, timeStr, modeTitle, t.Steps.Count, durStr);
        if (waitedMs > 0)
        {
            s += Loc.F("History.MetaWaitedSuffix", string.Create(CultureInfo.InvariantCulture, $"{waitedMs / 1000.0:F1}"));
        }
        return s;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _query = SearchBox.Text;
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(_query) ? Visibility.Visible : Visibility.Collapsed;
        RenderSidebar();
    }

    private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
