using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WtOverlay.Core;

/// <summary>Отслеживаемая цель: сглаживание позиции, оценка скорости/курса, прогноз.</summary>
public class TrackedTarget
{
    public long Id { get; set; }
    public string Type { get; set; } = "";
    public string Icon { get; set; } = "";
    public bool IsEnemy { get; set; }

    public double X { get; set; }   // метры (мир)
    public double Z { get; set; }
    public double HeadingRad { get; set; } = double.NaN; // курс цели (из dx/dy)

    public double VelX { get; set; }  // м/с
    public double VelZ { get; set; }

    public double LastSeen { get; set; }   // Environment.TickCount64, мс
    public double FirstSeen { get; set; }
    public int Updates { get; set; }

    [JsonIgnore] public double Distance { get; set; }   // до игрока, м
    [JsonIgnore] public double Threat { get; set; }     // 0..100
    [JsonIgnore] public double ClosingSpeed { get; set; } // м/с, >0 = сближается

    /// <summary>След цели (мировые координаты, старые → новые), для истории движения на HMD.</summary>
    [JsonIgnore] public Queue<(double X, double Z)> Trail { get; } = new();

    /// <summary>Ракета/бомба в воздухе, летящая в игрока (blink-маркер + сближение).</summary>
    [JsonIgnore] public bool IsIncomingThreat { get; set; }

    public string SpeedKmh => $"{Math.Sqrt(VelX * VelX + VelZ * VelZ) * 3.6:0}";

    public string Description
    {
        get
        {
            var raw = string.IsNullOrEmpty(Icon) || Icon == "none" ? Type : Icon;
            return WtNames.Prettify(raw);
        }
    }
}

public class TrackingResult
{
    public List<TrackedTarget> Targets { get; set; } = new();
    public double PlayerX { get; set; } = double.NaN;
    public double PlayerZ { get; set; } = double.NaN;
    public double PlayerHeadingRad { get; set; } = double.NaN;
    public string MapName { get; set; } = "";
    public bool MapActive { get; set; }

    // Границы карты в метрах — для масштабирования радара
    public double MapMinX { get; set; }
    public double MapMinZ { get; set; }
    public double MapMaxX { get; set; }
    public double MapMaxZ { get; set; }

    /// <summary>События для оповещения (новая угроза, ракета приближается).</summary>
    public List<string> Alerts { get; } = new();
}

/// <summary>
/// Трекер целей: сопоставление объектов между кадрами (жадный nearest-neighbor),
/// оценка скорости, классификация по цвету, расчёт угрозы.
/// </summary>
public class TargetTracker
{
    private readonly Dictionary<long, TrackedTarget> _tracks = new();
    private long _nextId = 1;

    private double _lastPlayerX = double.NaN;
    private double _lastPlayerZ = double.NaN;
    private double _lastPlayerT = double.NaN;
    private double _playerHeading = double.NaN;

    private const double MatchRadiusM = 250;    // макс. смещение для сопоставления (танки медленные)
    private const double TrackTimeoutMs = 10000;
    private double _lastIncomingAlertMs;

    public TrackingResult Update(
        List<MapObject> objects, MapInfo info,
        double playerX, double playerZ, double nowMs, double? playerHeadingRad = null)
    {
        var result = new TrackingResult
        {
            PlayerX = playerX,
            PlayerZ = playerZ,
            PlayerHeadingRad = _playerHeading,
            MapActive = info.Valid,
            MapMinX = info.MinX, MapMinZ = info.MinZ,
            MapMaxX = info.MaxX, MapMaxZ = info.MaxZ,
        };

        // Курс игрока: приоритет — направление корпуса из API (dx/dy),
        // иначе оценка по собственному движению
        if (playerHeadingRad is { } h && !double.IsNaN(h))
            _playerHeading = h;
        else if (!double.IsNaN(_lastPlayerX) && !double.IsNaN(playerX) && nowMs > _lastPlayerT)
        {
            var dt = (nowMs - _lastPlayerT) / 1000.0;
            var dx = playerX - _lastPlayerX;
            var dz = playerZ - _lastPlayerZ;
            var dist = Math.Sqrt(dx * dx + dz * dz);
            if (dist > 10 && dt > 0.1)
                _playerHeading = Math.Atan2(dx, dz);
        }
        if (!double.IsNaN(playerX)) { _lastPlayerX = playerX; _lastPlayerZ = playerZ; _lastPlayerT = nowMs; }

        var now = nowMs;

        // Сопоставление с существующими треками
        foreach (var obj in objects)
        {
            TrackedTarget? best = null;
            var bestDist = double.MaxValue;
            foreach (var t in _tracks.Values)
            {
                var ddx = t.X - obj.X; var ddz = t.Z - obj.Z;
                var d = Math.Sqrt(ddx * ddx + ddz * ddz);
                if (d < bestDist && d < MatchRadiusM) { bestDist = d; best = t; }
            }

            if (best is not null)
            {
                var dt = (now - best.LastSeen) / 1000.0;
                if (dt > 0.05)
                {
                    var nvx = (obj.X - best.X) / dt;
                    var nvz = (obj.Z - best.Z) / dt;
                    // фильтр нереальной скорости (телепорт при ошибке сопоставления)
                    if (Math.Sqrt(nvx * nvx + nvz * nvz) < 300)
                    {
                        var k = best.Updates >= 3 ? 0.6 : 0.3;
                        best.VelX = best.Updates == 0 ? nvx : best.VelX + (nvx - best.VelX) * k;
                        best.VelZ = best.Updates == 0 ? nvz : best.VelZ + (nvz - best.VelZ) * k;
                    }
                }
                best.X = obj.X; best.Z = obj.Z;
                if (!double.IsNaN(obj.Dx)) best.HeadingRad = Math.Atan2(obj.Dx, obj.Dy);
                best.LastSeen = now;
                best.Updates++;
                best.IsEnemy = obj.IsEnemy;
                best.Type = obj.Type;
                best.Icon = obj.Icon;
            }
            else
            {
                var t = new TrackedTarget
                {
                    Id = _nextId++,
                    X = obj.X, Z = obj.Z,
                    LastSeen = now, FirstSeen = now, Updates = 1,
                    IsEnemy = obj.IsEnemy,
                    Type = obj.Type,
                    Icon = obj.Icon,
                };
                if (!double.IsNaN(obj.Dx)) t.HeadingRad = Math.Atan2(obj.Dx, obj.Dy);
                _tracks[t.Id] = t;
            }
        }

        // Чистка устаревших треков
        var expired = _tracks.Where(kv => now - kv.Value.LastSeen > TrackTimeoutMs).Select(kv => kv.Key).ToList();
        foreach (var k in expired) _tracks.Remove(k);

        // Дистанция/скорость сближения/угроза + следы + входящие угрозы
        var hasPlayer = !double.IsNaN(playerX);
        result.Alerts.Clear();
        foreach (var t in _tracks.Values)
        {
            if (hasPlayer)
            {
                var ddx = t.X - playerX; var ddz = t.Z - playerZ;
                t.Distance = Math.Sqrt(ddx * ddx + ddz * ddz);
                var rel = ddx * t.VelX + ddz * t.VelZ;
                t.ClosingSpeed = t.Distance > 1 ? -rel / t.Distance : 0;
            }
            t.Threat = ComputeThreat(t);

            // След цели: точка каждые ~25 м перемещения, хран последних 20
            if (t.Trail.Count == 0 ||
                Math.Abs(t.X - t.Trail.Last().X) + Math.Abs(t.Z - t.Trail.Last().Z) > 25)
            {
                t.Trail.Enqueue((t.X, t.Z));
                while (t.Trail.Count > 20) t.Trail.Dequeue();
            }

            // Входящая угроза: быстро движущийся объект, сближающийся на >25 м/с ближе 1.5 км
            var speed = Math.Sqrt(t.VelX * t.VelX + t.VelZ * t.VelZ);
            t.IsIncomingThreat = t.IsEnemy && t.Distance < 1500 && t.ClosingSpeed > 25 && speed > 40;
            if (t.IsIncomingThreat && now - _lastIncomingAlertMs > 3000)
            {
                result.Alerts.Add($"⚠ {t.Description}: сближение {t.ClosingSpeed:0} м/с, {t.Distance:0} м");
                _lastIncomingAlertMs = now;
            }
        }

        result.Targets = _tracks.Values.OrderByDescending(t => t.Threat).ToList();
        return result;
    }

    private static double ComputeThreat(TrackedTarget t)
    {
        // Эвристика угрозы: близость + сближение + враждебность
        var proximity = Math.Clamp(1.0 - t.Distance / 3000.0, 0, 1);
        var closing = Math.Clamp(t.ClosingSpeed / 20.0, 0, 1);
        var enemy = t.IsEnemy ? 1.0 : 0.25;
        return Math.Clamp(proximity * 55 + closing * 25 + enemy * 20, 0, 100);
    }
}
