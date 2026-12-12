using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using WtOverlay.Core;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;
using Application = System.Windows.Application;

namespace WtOverlay.Views;

/// <summary>
/// Полноэкранный HMD-оверлей (как нашлемный дисплей лётчика):
/// рамки целей на игровом пространстве по азимуту, стрелки к целям вне поля зрения,
/// наложение целей на игровую мини-карту. Полностью click-through.
/// </summary>
public partial class HmdWindow : Window
{
    private readonly OverlayConfig _cfg;
    private TrackingResult? _last;

    // Калибровка зоны мини-карты: стрелки — сдвиг, PgUp/PgDn — масштаб.
    // Окно click-through и фокус у игры, поэтому опрашиваем клавиши через GetAsyncKeyState
    // (только пока включён режим калибровки — вне её клавиатура работает как обычно).
    private bool _calibrating;
    private DispatcherTimer? _calTimer;
    private DateTime _lastNudge = DateTime.MinValue;

    private const int VK_LEFT = 0x25, VK_RIGHT = 0x27, VK_UP = 0x26, VK_DOWN = 0x28;
    private const int VK_PRIOR = 0x21, VK_NEXT = 0x22; // PgUp / PgDn

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private void EnsureCalTimer()
    {
        if (_calTimer is not null) return;
        _calTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _calTimer.Tick += (_, _) => PollCalibrationKeys();
    }

    private void PollCalibrationKeys()
    {
        if (!_calibrating) { _calTimer?.Stop(); return; }

        // Антидребезг: не чаще чем раз в 120 мс на срабатывание
        if ((DateTime.Now - _lastNudge).TotalMilliseconds < 120) return;
        var pressed = false;
        const double step = 0.004;   // сдвиг зоны, доли экрана
        const double zstep = 0.06;   // шаг масштаба (6%)

        if (GetAsyncKeyState(VK_LEFT) < 0) { NudgeMapZone(-step, 0); pressed = true; }
        else if (GetAsyncKeyState(VK_RIGHT) < 0) { NudgeMapZone(step, 0); pressed = true; }
        else if (GetAsyncKeyState(VK_UP) < 0) { NudgeMapZone(0, -step); pressed = true; }
        else if (GetAsyncKeyState(VK_DOWN) < 0) { NudgeMapZone(0, step); pressed = true; }
        else if (GetAsyncKeyState(VK_PRIOR) < 0) { NudgeMapZone(0, 0, zstep, zstep); pressed = true; }   // PgUp — крупнее
        else if (GetAsyncKeyState(VK_NEXT) < 0) { NudgeMapZone(0, 0, -zstep, -zstep); pressed = true; }  // PgDn — мельче

        if (pressed) _lastNudge = DateTime.Now;
    }

    public void ToggleCalibration()
    {
        _calibrating = !_calibrating;
        EnsureCalTimer();
        if (_calibrating) _calTimer?.Start();
        else _calTimer?.Stop();
        App.Log($"Calibration: {(_calibrating ? "ON (стрелки — сдвиг, PgUp/PgDn — масштаб)" : "OFF")}");
    }

    public HmdWindow(OverlayConfig cfg)
    {
        InitializeComponent();
        _cfg = cfg;

        // Полноэкранность без WindowState=Maximized (WPF запрещает Maximized + ShowActivated=False,
        // а перехватывать фокус у игры нельзя) — задаём размер вручную
        WindowState = WindowState.Normal;
        Left = 0; Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;

        SourceInitialized += (_, _) => MakeClickThrough();
        Deactivated += HmdWindow_Deactivated;
        Topmost = true;
    }

    private void HmdWindow_Deactivated(object sender, EventArgs e) => Topmost = true;

    private void MakeClickThrough()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            _ = SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW);
        }
        catch (Exception ex) { App.Log($"HMD ClickThrough: {ex.Message}"); }
    }

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20;
    private const int WS_EX_LAYERED = 0x80000;
    private const int WS_EX_TOOLWINDOW = 0x80;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    // ---------- Публичный вход ----------

    public void Update(TrackingResult r)
    {
        try
        {
            _last = r;
            Root.Children.Clear();
            if (_cfg.ShowHmd) RenderHmd(r);
            if (_cfg.ShowMapOverlay) RenderMapOverlay(r);
            RenderAlerts(r);
            PlayWarningSound(r);
        }
        catch (Exception ex)
        {
            App.Log($"Hmd.Update: {ex}");
        }
    }

    // ---------- Оповещения на экране + звук ----------

    private void RenderAlerts(TrackingResult r)
    {
        if (r.Alerts.Count == 0) return;
        for (var i = 0; i < r.Alerts.Count; i++)
        {
            var a = new TextBlock
            {
                Text = r.Alerts[i],
                Foreground = Red,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Background = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)),
                Padding = new Thickness(8, 4, 8, 4),
                Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 0, Opacity = 0.9 },
            };
            Canvas.SetLeft(a, ActualWidth / 2 - 140);
            Canvas.SetTop(a, ActualHeight * 0.18 + i * 34);
            Root.Children.Add(a);
        }
    }

    private DateTime _lastBeep = DateTime.MinValue;

    private void PlayWarningSound(TrackingResult r)
    {
        // Звуковой сигнал при входящей угрозе, не чаще раза в 3 с
        if (!r.Alerts.Any() || (DateTime.Now - _lastBeep).TotalSeconds < 3) return;
        _lastBeep = DateTime.Now;
        try
        {
            Task.Run(() =>
            {
                for (var i = 0; i < 3; i++)
                {
                    Console.Beep(1400, 120);
                    System.Threading.Thread.Sleep(80);
                }
            });
        }
        catch { /* звук не критичен */ }
    }

    // ---------- HMD: проекция на игровое пространство ----------

    private void RenderHmd(TrackingResult r)
    {
        var w = ActualWidth;   // ширина окна = экрана
        var h = ActualHeight;
        if (w <= 1 || h <= 1 || double.IsNaN(r.PlayerHeadingRad)) return;

        var cx = w / 2;
        var cy = h * _cfg.HmdHeightFrac; // горизонт по центру экрана (приближение)
        var fovRad = _cfg.FovDeg * Math.PI / 180.0;
        var pxPerRad = (w / 2) / (fovRad / 2); // пикселей на радиан отклонения азимута

        // Шкала азимута вдоль горизонта (как у вертолётных HMD)
        DrawAzimuthScale(cx, cy, w, pxPerRad, r.PlayerHeadingRad);

        var screenHfovHalf = Math.Atan2(w / 2, pxPerRad); // половина видимого угла

        foreach (var t in r.Targets)
        {
            var bearing = Math.Atan2(t.X - r.PlayerX, t.Z - r.PlayerZ);
            var rel = Normalize180(bearing - r.PlayerHeadingRad); // -180..180, 0 = по курсу
            var absRel = Math.Abs(rel);

            if (absRel <= screenHfovHalf && t.Distance < 9999)
            {
                // Рамка на цели: ниже игровой надписи (надпись висит выше корпуса).
                // Чем ближе цель, тем ниже на экране её корпус — drop растёт при сближении.
                var drop = _cfg.HmdDropPx * Math.Clamp(250.0 / Math.Max(t.Distance, 50), 0.4, 3.0);
                DrawTargetBox(cx + rel * pxPerRad, cy + drop, t, rel);
            }
            else if (t.IsEnemy && t.Distance < 2000)
            {
                // Вражеская цель вне поля зрения и близко — стрелка у края экрана
                var edge = rel > 0 ? w - 40 : 40;
                DrawEdgeArrow(edge, cy, rel > 0, t);
            }
        }

        // Центральная метка (по курсу)
        Root.Children.Add(new Line
        {
            X1 = cx - 12, Y1 = cy, X2 = cx + 12, Y2 = cy,
            Stroke = Green, StrokeThickness = 1.4,
        });
        Root.Children.Add(new Line
        {
            X1 = cx, Y1 = cy - 12, X2 = cx, Y2 = cy + 12,
            Stroke = Green, StrokeThickness = 1.4,
        });
    }

    private void DrawAzimuthScale(double cx, double cy, double w, double pxPerRad, double heading)
    {
        // Каждые 30° подпись: N/NE/E..., тики каждые 10°
        var deg = heading * 180 / Math.PI;
        string[] names = { "С", "СВ", "В", "ЮВ", "Ю", "ЮЗ", "З", "СЗ" };
        for (var d = -90; d <= 90; d += 10)
        {
            var world = ((deg + d) % 360 + 360) % 360;
            var x = cx + d / 360.0 * 2 * Math.PI * pxPerRad; // d в градусах -> рад
            x = cx + (d * Math.PI / 180) * pxPerRad;
            if (x < 20 || x > w - 20) continue;

            var isMajor = world % 30 == 0;
            Root.Children.Add(new Line
            {
                X1 = x, Y1 = cy - (isMajor ? 14 : 7),
                X2 = x, Y2 = cy,
                Stroke = Green, StrokeThickness = 1,
            });
            if (isMajor)
            {
                var idx = (int)Math.Round(world / 45) % 8;
                var lbl = new TextBlock
                {
                    Text = world % 90 == 0 ? names[idx] : $"{world:0}",
                    Foreground = Green,
                    FontSize = 12,
                    FontWeight = FontWeights.Bold,
                };
                Canvas.SetLeft(lbl, x - 8);
                Canvas.SetTop(lbl, cy - 34);
                Root.Children.Add(lbl);
            }
        }
    }

    private void DrawTargetBox(double x, double y, TrackedTarget t, double rel)
    {
        // Цвет по угрозе: входящая ракета/сближение — пульсирующий красный,
        // высокая угроза — красный, союзник — синий
        var color = t.IsIncomingThreat ? IncomingColor : t.IsEnemy ? Red : Blue;
        var s = t.IsEnemy ? 22.0 : 16.0;

        if (t.IsEnemy)
        {
            // Углы рамки
            Line[] l =
            {
                new() { X1 = x - s, Y1 = y - s, X2 = x - s + 8, Y2 = y - s },
                new() { X1 = x - s, Y1 = y - s, X2 = x - s, Y2 = y - s + 8 },
                new() { X1 = x + s, Y1 = y - s, X2 = x + s - 8, Y2 = y - s },
                new() { X1 = x + s, Y1 = y - s, X2 = x + s, Y2 = y - s + 8 },
                new() { X1 = x - s, Y1 = y + s, X2 = x - s + 8, Y2 = y + s },
                new() { X1 = x - s, Y1 = y + s, X2 = x - s, Y2 = y + s - 8 },
                new() { X1 = x + s, Y1 = y + s, X2 = x + s - 8, Y2 = y + s },
                new() { X1 = x + s, Y1 = y + s, X2 = x + s, Y2 = y + s - 8 },
            };
            foreach (var line in l)
            {
                line.Stroke = color;
                line.StrokeThickness = 1.6;
                Root.Children.Add(line);
            }

            // Подпись: тип + дистанция (+ маркер входящей угрозы)
            var lbl = new TextBlock
            {
                Text = (t.IsIncomingThreat ? "⚠ " : "") + $"{t.Description}  {t.Distance / 1000:0.0} км",
                Foreground = color,
                FontSize = 11,
                Effect = new DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = 0.9 },
            };
            Canvas.SetLeft(lbl, x - s);
            Canvas.SetTop(lbl, y + s + 3);
            Root.Children.Add(lbl);

            // Линия к цели от центра (упрощённо — вниз к центру)
            Root.Children.Add(new Line
            {
                X1 = x, Y1 = y + s,
                X2 = x, Y2 = y + s + 10,
                Stroke = color, StrokeThickness = 1,
            });
        }
        else
        {
            // Союзник — маленький ромбик
            var poly = new Polygon
            {
                Points = new PointCollection(new[]
                {
                    new Point(x, y - 7), new Point(x + 7, y),
                    new Point(x, y + 7), new Point(x - 7, y),
                }),
                Fill = Brushes.Transparent,
                Stroke = color,
                StrokeThickness = 1.3,
            };
            Root.Children.Add(poly);
        }
    }

    private void DrawEdgeArrow(double x, double y, bool right, TrackedTarget t)
    {
        var dir = right ? 1 : -1;
        var poly = new Polygon
        {
            Points = new PointCollection(new[]
            {
                new Point(x + dir * 14, y),
                new Point(x - dir * 6, y - 9),
                new Point(x - dir * 6, y + 9),
            }),
            Fill = Red,
            Opacity = 0.85,
        };
        Root.Children.Add(poly);

        var lbl = new TextBlock
        {
            Text = $"{t.Distance:000}м",
            Foreground = Red,
            FontSize = 10,
        };
        Canvas.SetLeft(lbl, x - 12);
        Canvas.SetTop(lbl, y + 12);
        Root.Children.Add(lbl);
    }

    // ---------- Наложение на игровую мини-карту ----------

    private void RenderMapOverlay(TrackingResult r)
    {
        var z = _cfg.MapZone;
        var zx = z.X * ActualWidth;
        var zy = z.Y * ActualHeight;
        var zw = z.W * ActualWidth;
        var zh = z.H * ActualHeight;

        // Рамка зоны (слева видна только при калибровке; обычно прозрачна)
        if (_calibrating)
        {
            Root.Children.Add(new Rectangle
            {
                Width = zw, Height = zh,
                Stroke = Yellow, StrokeThickness = 2,
                StrokeDashArray = new DoubleCollection { 4, 3 },
            });
            Canvas.SetLeft(Root.Children[^1], zx);
            Canvas.SetTop(Root.Children[^1], zy);
        }

        if (double.IsNaN(r.PlayerX)) return;
        // Мини-карта аркадного режима движется вместе с игроком и показывает
        // ограниченную зону вокруг него — центрируем проекцию на игроке.
        // MapScalePxPerM калибруется стрелками (PageUp/PageDown), сохраняется в конфиг.
        var scale = _cfg.MapScalePxPerM * (ActualHeight / 1080.0); // масштабируем к высоте экрана
        var cxm = zx + zw / 2.0;
        var cym = zy + zh / 2.0;

        double Mx(double wx) => cxm + (wx - r.PlayerX) * scale;
        double My(double wz) => cym - (wz - r.PlayerZ) * scale; // мировой Z растёт на север = вверх экрана

        // Сетка-крест для контроля калибровки
        if (_calibrating)
        {
            Root.Children.Add(new Line { X1 = cxm, Y1 = zy, X2 = cxm, Y2 = zy + zh, Stroke = Yellow, StrokeThickness = 0.7, StrokeDashArray = new DoubleCollection { 3, 3 } });
            Root.Children.Add(new Line { X1 = zx, Y1 = cym, X2 = zx + zw, Y2 = cym, Stroke = Yellow, StrokeThickness = 0.7, StrokeDashArray = new DoubleCollection { 3, 3 } });

            var hint = new TextBlock
            {
                Text = "КАЛИБРОВКА: стрелки — двигать зону, PgUp/PgDn — масштаб, Ctrl+Alt+C — готово",
                Foreground = Yellow,
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Background = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)),
                Padding = new Thickness(6, 3, 6, 3),
            };
            Canvas.SetLeft(hint, zx);
            Canvas.SetTop(hint, zy - 28);
            Root.Children.Add(hint);
        }

        // Цели на мини-карте
        foreach (var t in r.Targets)
        {
            // След цели (история движения)
            if (t.Trail.Count > 1)
            {
                var pts = t.Trail.Select(p => new Point(Mx(p.X), My(p.Z))).ToList();
                Root.Children.Add(new Polyline
                {
                    Points = new PointCollection(pts),
                    Stroke = new SolidColorBrush(
                        t.IsEnemy
                            ? Color.FromArgb(110, 0xFF, 0x50, 0x50)
                            : Color.FromArgb(110, 0x50, 0xA0, 0xFF)),
                    StrokeThickness = 1.2,
                });
            }

            var x = Mx(t.X);
            var y = My(t.Z);
            if (x < zx - 5 || y < zy - 5 || x > zx + zw + 5 || y > zy + zh + 5) continue;

            var size = t.IsEnemy ? 10 : 8;
            var dot = new Ellipse
            {
                Width = size, Height = size,
                Fill = new SolidColorBrush(t.IsEnemy ? Color.FromRgb(0xFF, 0x30, 0x30) : Color.FromRgb(0x30, 0x9B, 0xFF)),
                Stroke = new SolidColorBrush(Colors.White),
                StrokeThickness = 1,
                Effect = new DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = 0.9 },
            };
            Canvas.SetLeft(dot, x - size / 2.0);
            Canvas.SetTop(dot, y - size / 2.0);
            Root.Children.Add(dot);
        }

        // Игрок на мини-карте
        var px = Mx(r.PlayerX);
        var py = My(r.PlayerZ);
        var me = new Polygon
        {
            Points = new PointCollection(new[]
            {
                new Point(px, py - 7),
                new Point(px + 5, py + 6),
                new Point(px - 5, py + 6),
            }),
            Fill = Yellow,
            Stroke = new SolidColorBrush(Colors.White),
            StrokeThickness = 0.8,
        };
        if (!double.IsNaN(r.PlayerHeadingRad))
            me.RenderTransform = new RotateTransform(r.PlayerHeadingRad * 180 / Math.PI, px, py);
        Root.Children.Add(me);
    }

    // ---------- Калибровка зоны мини-карты ----------

    protected override void OnPreviewMouseRightButtonDown(MouseButtonEventArgs e)
    {
        // окно click-through — события мыши до нас не дойдут; калибровка через панель
        base.OnPreviewMouseRightButtonDown(e);
    }

    /// <summary>Сдвиг/размер зоны мини-карты (в долях экрана). Сохраняется в config.json.</summary>
    public void NudgeMapZone(double dx, double dy, double dw = 0, double dh = 0)
    {
        var z = _cfg.MapZone;
        z.X = Math.Clamp(z.X + dx, 0, 1);
        z.Y = Math.Clamp(z.Y + dy, 0, 1);
        z.W = Math.Clamp(z.W + dw, 0.05, 1);
        z.H = Math.Clamp(z.H + dh, 0.05, 1);
        _cfg.Save();
    }

    public bool Calibrating => _calibrating;

    // ---------- Утилиты ----------

    private static double Normalize180(double deg)
    {
        deg %= 360;
        if (deg > 180) deg -= 360;
        if (deg < -180) deg += 360;
        return deg;
    }

    private static Color GreenC => Color.FromRgb(0x35, 0xE0, 0x55);
    private static Brush Green => new SolidColorBrush(GreenC);
    private static Brush Red => new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30));
    private static Brush Blue => new SolidColorBrush(Color.FromRgb(0x35, 0xA0, 0xFF));
    private static Brush Yellow => new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x1E));

    /// <summary>Цвет входящей угрозы (ракета/быстрое сближение) — ярко-оранжевый.</summary>
    private static Brush IncomingColor => new SolidColorBrush(Color.FromRgb(0xFF, 0x9E, 0x00));

    public void Shutdown() => Application.Current.Shutdown();
}
