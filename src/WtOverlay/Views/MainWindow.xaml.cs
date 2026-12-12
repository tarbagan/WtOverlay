using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WtOverlay.Core;
using WtOverlay.Services;
using Color = System.Windows.Media.Color;
using Application = System.Windows.Application;

namespace WtOverlay.Views;

public partial class MainWindow : Window
{
    private readonly WtApiClient _api = new();
    private PollingService? _poller;
    private HmdWindow? _hmd;
    private OverlayConfig _cfg = new();

    // Трей
    private NotifyIcon? _tray;

    // Горячие клавиши
    private const int HOTKEY_HMD = 1;
    private const int HOTKEY_MAP = 2;
    private const int HOTKEY_CAL = 3;
    private const int HOTKEY_QUIT = 4;

    public MainWindow()
    {
        InitializeComponent();
        _cfg = OverlayConfig.Load();
        Loaded += async (_, _) => await StartAsync();
        Closed += (_, _) => Cleanup();
    }

    private async Task StartAsync()
    {
        _poller = new PollingService(_api) { IntervalMs = 500 };
        _poller.TrackingUpdated += OnTracking;
        _poller.ConnectionChanged += OnConnection;
        _poller.ErrorOccurred += msg => App.Log(msg);
        _poller.Start();

        // HMD-оверлей на весь экран
        _hmd = new HmdWindow(_cfg);
        _hmd.Show();

        InitTray();
        RegisterHotkeys();
        await Task.CompletedTask;
    }

    // ---------- Трей ----------

    private void InitTray()
    {
        _tray = new NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? "WtOverlay.exe"),
            Text = "WtOverlay — оверлей War Thunder",
            Visible = true,
        };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Показать/скрыть HMD (Ctrl+Alt+H)", null, (_, _) => ToggleHmd());
        menu.Items.Add("Наложение карты (Ctrl+Alt+M)", null, (_, _) => ToggleMap());
        menu.Items.Add(new ToolStripSeparator());
        var cal = new ToolStripMenuItem("Калибровка карты (Ctrl+Alt+C)") { CheckOnClick = true };
        cal.Click += (_, _) => _hmd?.ToggleCalibration();
        menu.Items.Add(cal);
        _calMenuItem = cal;
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Анализ скриншота (оффлайн)", null, (_, _) => OpenAnalyzer());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => Application.Current.Shutdown());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => ToggleHmd();
    }

    private ToolStripMenuItem? _calMenuItem;
    private AnalyzeWindow? _analyzer;

    private void OpenAnalyzer()
    {
        if (_analyzer is null) _analyzer = new AnalyzeWindow();
        _analyzer.Show();
        _analyzer.Activate();
    }

    private void ToggleHmd()
    {
        if (_hmd is null) return;
        _cfg.ShowHmd = !_cfg.ShowHmd;
        _cfg.Save();
    }

    private void ToggleMap()
    {
        if (_hmd is null) return;
        _cfg.ShowMapOverlay = !_cfg.ShowMapOverlay;
        _cfg.Save();
    }

    // ---------- Горячие клавиши (работают при фокусе у игры) ----------

    private void RegisterHotkeys()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        RegisterHotKey(hwnd, HOTKEY_HMD, MOD_CONTROL | MOD_ALT, VK_H);
        RegisterHotKey(hwnd, HOTKEY_MAP, MOD_CONTROL | MOD_ALT, VK_M);
        RegisterHotKey(hwnd, HOTKEY_CAL, MOD_CONTROL | MOD_ALT, VK_C);
        RegisterHotKey(hwnd, HOTKEY_QUIT, MOD_CONTROL | MOD_ALT, VK_Q);
        HwndSource.FromHwnd(hwnd)?.AddHook(HwndHook);
    }

    private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_HOTKEY || _hmd is null) return IntPtr.Zero;
        switch (wParam.ToInt32())
        {
            case HOTKEY_HMD: ToggleHmd(); break;
            case HOTKEY_MAP: ToggleMap(); break;
            case HOTKEY_CAL:
                _hmd.ToggleCalibration();
                if (_calMenuItem is not null) _calMenuItem.Checked = _hmd.Calibrating;
                break;
            case HOTKEY_QUIT: Application.Current.Shutdown(); break;
        }
        handled = true;
        return IntPtr.Zero;
    }

    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_ALT = 0x0001;
    private const int VK_H = 0x48, VK_M = 0x4D, VK_C = 0x43, VK_Q = 0x51;

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, int vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    // ---------- Обновление UI ----------

    private void OnConnection(bool connected)
    {
        ConnText.Text = connected ? "API активен" : "нет связи / вне боя";
        ConnText.Foreground = new SolidColorBrush(
            connected ? Color.FromRgb(0x77, 0xDD, 0x77) : Color.FromRgb(0xFF, 0x66, 0x66));
    }

    private void OnTracking(TrackingResult r)
    {
        try
        {
            MapText.Text = r.MapActive ? r.MapName : "вне боя";
            RenderThreats(r);
            _hmd?.Update(r);
            if (_calMenuItem is not null) _calMenuItem.Checked = _hmd is { Calibrating: true };
        }
        catch (Exception ex)
        {
            App.Log($"OnTracking: {ex}");
        }
    }

    private sealed class ThreatRow
    {
        public string DotColor { get; set; } = "";
        public string Name { get; set; } = "";
        public string Distance { get; set; } = "";
        public string Threat { get; set; } = "";
        public string ThreatColor { get; set; } = "";
    }

    private void RenderThreats(TrackingResult r)
    {
        if (!_cfg.ShowThreatList) { Hide(); return; }

        var rows = new List<ThreatRow>();
        foreach (var t in r.Targets.Where(t => t.IsEnemy).Take(6))
        {
            rows.Add(new ThreatRow
            {
                DotColor = "#FF4444",
                Name = t.Description,
                Distance = double.IsNaN(t.Distance) ? "—" : $"{t.Distance / 1000:0.0} км",
                Threat = $"угроза {t.Threat:0}",
                ThreatColor = t.Threat > 60 ? "#FF4444" : t.Threat > 30 ? "#FFCC66" : "#77DD77",
            });
        }
        ThreatList.ItemsSource = rows;
        NoThreats.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Window_MouseDrag(object sender, MouseButtonEventArgs e)
    {
        try { DragMove(); } catch { }
    }

    // ---------- Завершение ----------

    private void Cleanup()
    {
        try
        {
            UnregisterHotkeys();
            if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); }
            _poller?.Dispose();
        }
        catch { }
    }

    private void UnregisterHotkeys()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            UnregisterHotKey(hwnd, HOTKEY_HMD);
            UnregisterHotKey(hwnd, HOTKEY_MAP);
            UnregisterHotKey(hwnd, HOTKEY_CAL);
            UnregisterHotKey(hwnd, HOTKEY_QUIT);
        }
        catch { }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        Application.Current.Shutdown();
    }
}
