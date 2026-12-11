using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WtOverlay.Core;

/// <summary>
/// Конфиг оверлея (config.json рядом с exe).
/// map_zone — зона игровой мини-карты в долях экрана (0..1), калибруется один раз.
/// </summary>
public class OverlayConfig
{
    [JsonPropertyName("map_zone")] public RectZone MapZone { get; set; } = new();
    [JsonPropertyName("hmd_fov_deg")] public double FovDeg { get; set; } = 60.0;
    [JsonPropertyName("hmd_height_frac")] public double HmdHeightFrac { get; set; } = 0.5;
    // Смещение рамки цели ниже игровой надписи (пиксели на дистанции 250 м),
    // растёт при сближении (перспектива), уменьшается вдали
    [JsonPropertyName("hmd_drop_px")] public double HmdDropPx { get; set; } = 30.0;
    [JsonPropertyName("show_hmd")] public bool ShowHmd { get; set; } = true;
    [JsonPropertyName("show_map_overlay")] public bool ShowMapOverlay { get; set; } = true;
    [JsonPropertyName("show_threat_list")] public bool ShowThreatList { get; set; } = true;
    // Пикселей на метр для наложения на мини-карту (при высоте 1080); калибруется PgUp/PgDn
    [JsonPropertyName("map_scale_px_per_m")] public double MapScalePxPerM { get; set; } = 0.115;

    public class RectZone
    {
        [JsonPropertyName("x")] public double X { get; set; } = 0.775;
        [JsonPropertyName("y")] public double Y { get; set; } = 0.62;
        [JsonPropertyName("w")] public double W { get; set; } = 0.222;
        [JsonPropertyName("h")] public double H { get; set; } = 0.378;
    }

    private static string FilePath =>
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");

    public static OverlayConfig Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var cfg = JsonSerializer.Deserialize<OverlayConfig>(File.ReadAllText(FilePath));
                if (cfg is not null) return cfg;
            }
        }
        catch { /* битый конфиг — используем дефолт */ }

        var def = new OverlayConfig();
        def.Save();
        return def;
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(FilePath,
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* лог не должен ронять приложение */ }
    }
}
