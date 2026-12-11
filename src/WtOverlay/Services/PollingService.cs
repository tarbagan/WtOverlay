using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using WtOverlay.Core;

namespace WtOverlay.Services;

/// <summary>
/// Периодический опрос локального API War Thunder + обновление трекера целей.
/// Все исключения перехватываются и пишутся в лог — программа не падает.
/// </summary>
public class PollingService : IDisposable
{
    private readonly WtApiClient _api;
    private readonly TargetTracker _tracker = new();
    private DispatcherTimer? _timer;

    public int IntervalMs { get; set; } = 500;
    public bool IsRunning { get; private set; }

    /// <summary>Сюда пишутся ошибки опроса (для лога).</summary>
    public event Action<string>? ErrorOccurred;

    /// <summary>Результат трекинга (в UI-потоке).</summary>
    public event Action<TrackingResult>? TrackingUpdated;

    /// <summary>Статус соединения (в UI-потоке).</summary>
    public event Action<bool>? ConnectionChanged;

    public PollingService(WtApiClient api) => _api = api;

    public void Start()
    {
        if (IsRunning) return;
        IsRunning = true;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(IntervalMs) };
        _timer.Tick += async (_, _) => await PollSafeAsync();
        _timer.Start();
    }

    public void Stop()
    {
        IsRunning = false;
        _timer?.Stop();
        _timer = null;
    }

    private async Task PollSafeAsync()
    {
        _timer?.Stop(); // не накапливаем тики при медленном ответе
        try
        {
            await PollAsync();
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke($"Poll: {ex.Message}");
        }
        finally
        {
            if (IsRunning) _timer?.Start();
        }
    }

    private async Task PollAsync()
    {
        var info = await _api.GetMapInfoAsync();
        if (info is null || !info.Valid)
        {
            SetConnected(false);
            return;
        }
        SetConnected(true);

        var objs = await _api.GetMapObjectsAsync();
        if (objs is null)
        {
            SetConnected(false);
            return;
        }

        // Позиция игрока — объект с icon == "Player" (жёлтый маркер)
        MapObject? playerObj = null;
        var units = new List<MapObject>();

        foreach (var o in objs)
        {
            o.ComputeWorld(info);

            if (o.Icon == "Player")
            {
                playerObj = o;
                continue; // игрок сам себе цель не нужен
            }
            if (o.Icon.StartsWith("capture", StringComparison.OrdinalIgnoreCase) ||
                o.Icon.StartsWith("respawn", StringComparison.OrdinalIgnoreCase) ||
                o.Icon.StartsWith("airdrop", StringComparison.OrdinalIgnoreCase) ||
                o.Type.Contains("zone", StringComparison.OrdinalIgnoreCase))
                continue; // зоны, базы респауна и прочие не-юниты

            var (r, g, b) = WtColors.Parse(o.Color);
            if (WtColors.IsRed(r, g, b)) o.IsEnemy = true;
            units.Add(o);
        }

        var nowMs = Environment.TickCount64;
        var (px, pz) = playerObj is not null ? (playerObj.X, playerObj.Z) : (double.NaN, double.NaN);
        // Курс корпуса игрока из dx/dy маркера (для HMD-проекции)
        double? pHdg = playerObj is not null && !double.IsNaN(playerObj.Dx)
            ? Math.Atan2(playerObj.Dx, -playerObj.Dy) : null; // 0 = север, y экранный растёт на юг

        var tracking = _tracker.Update(units, info, px, pz, nowMs, pHdg);
        tracking.MapName = info.MapName ?? $"карта #{info.MapGeneration}";
        tracking.MapActive = true;
        TrackingUpdated?.Invoke(tracking);
    }

    private void SetConnected(bool connected)
    {
        if (_connected == connected) return;
        _connected = connected;
        ConnectionChanged?.Invoke(connected);
    }

    private bool _connected;

    public void Dispose()
    {
        Stop();
        _api.Dispose();
    }
}
