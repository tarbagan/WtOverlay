using System.Text.Json.Serialization;

namespace WtOverlay.Core;

/// <summary>Объект на карте из map_obj.json (реальный формат — плоский массив объектов).</summary>
public class MapObject
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("icon")] public string Icon { get; set; } = "";
    [JsonPropertyName("icon_bg")] public string IconBg { get; set; } = "";
    [JsonPropertyName("color")] public string Color { get; set; } = "";
    [JsonPropertyName("blink")] public int Blink { get; set; }

    // Нормализованные координаты 0..1 (доля от размера карты)
    [JsonPropertyName("x")] public double XNorm { get; set; }
    [JsonPropertyName("y")] public double YNorm { get; set; }

    // Единичный вектор направления (есть не у всех объектов)
    [JsonPropertyName("dx")] public double Dx { get; set; } = double.NaN;
    [JsonPropertyName("dy")] public double Dy { get; set; } = double.NaN;

    // ---- служебные поля, заполняются при обработке ----
    [JsonIgnore] public long Id { get; set; }
    [JsonIgnore] public double X { get; set; }   // метры, мировые
    [JsonIgnore] public double Z { get; set; }   // метры, мировые
    [JsonIgnore] public bool IsEnemy { get; set; }
    [JsonIgnore] public bool IsPlayer { get; set; }

    /// <summary>Конвертация нормализованных координат в метры карты.</summary>
    public void ComputeWorld(MapInfo info)
    {
        X = XNorm * info.WidthM + info.MinX;
        Z = YNorm * info.HeightM + info.MinZ;
    }
}

/// <summary>Информация о карте из map_info.json (реальный формат).</summary>
public class MapInfo
{
    [JsonPropertyName("valid")] public bool Valid { get; set; }
    [JsonPropertyName("hud_type")] public int HudType { get; set; }
    [JsonPropertyName("map_generation")] public long MapGeneration { get; set; }
    [JsonPropertyName("map_min")] public double[]? MapMin { get; set; }
    [JsonPropertyName("map_max")] public double[]? MapMax { get; set; }
    [JsonPropertyName("grid_size")] public double[]? GridSize { get; set; }
    [JsonPropertyName("grid_steps")] public double[]? GridSteps { get; set; }
    [JsonPropertyName("grid_zero")] public double[]? GridZero { get; set; }
    [JsonPropertyName("map_image")] public string? MapImage { get; set; }   // может отсутствовать
    [JsonPropertyName("map_name")] public string? MapName { get; set; }     // может отсутствовать

    [JsonIgnore] public double MinX => GridZero is { Length: > 0 } ? GridZero[0]
        : (MapMin is { Length: > 0 } ? MapMin[0] : 0);
    [JsonIgnore] public double MinZ => GridZero is { Length: > 1 } ? GridZero[1]
        : (MapMin is { Length: > 1 } ? MapMin[1] : 0);
    [JsonIgnore] public double MaxX => GridZero is { Length: > 0 } && GridSize is { Length: > 0 } ? GridZero[0] + GridSize[0]
        : (MapMax is { Length: > 0 } ? MapMax[0] : 1000);
    [JsonIgnore] public double MaxZ => GridZero is { Length: > 1 } && GridSize is { Length: > 1 } ? GridZero[1] + GridSize[1]
        : (MapMax is { Length: > 1 } ? MapMax[1] : 1000);
    [JsonIgnore] public double WidthM => MaxX - MinX;   // размер карты в метрах
    [JsonIgnore] public double HeightM => MaxZ - MinZ;
}

/// <summary>Классификация объектов по цвету маркера War Thunder.</summary>
public static class WtColors
{
    public static (byte R, byte G, byte B) Parse(string hex)
    {
        if (string.IsNullOrEmpty(hex)) return (0, 0, 0);
        hex = hex.TrimStart('#');
        if (hex.Length == 8) hex = hex.Substring(2); // alpha-префикс
        if (hex.Length != 6) return (0, 0, 0);
        try
        {
            var r = Convert.ToByte(hex.Substring(0, 2), 16);
            var g = Convert.ToByte(hex.Substring(2, 2), 16);
            var b = Convert.ToByte(hex.Substring(4, 2), 16);
            return (r, g, b);
        }
        catch
        {
            return (0, 0, 0);
        }
    }

    public static bool IsRed(byte r, byte g, byte b) => r > 140 && r > g + 50 && r > b + 50;
    public static bool IsBlue(byte r, byte g, byte b) => b > 140 && b > r + 50 && b > g + 40;
    public static bool IsYellow(byte r, byte g, byte b) => r > 180 && g > 140 && b < 120;
}
