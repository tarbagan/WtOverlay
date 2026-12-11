using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WtOverlay.Core;

/// <summary>
/// Клиент локального API War Thunder (http://127.0.0.1:8111).
/// Только чтение JSON, ничего не отправляет в игру.
/// </summary>
public class WtApiClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;

    public WtApiClient(string baseUrl = "http://127.0.0.1:8111")
    {
        _baseUrl = baseUrl.TrimEnd('/');
        _http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(800) };
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "WtOverlay/1.0");
    }

    public async Task<bool> IsGameRunningAsync(CancellationToken ct = default)
    {
        try
        {
            using var resp = await _http.GetAsync($"{_baseUrl}/", ct);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    /// <summary>map_info.json — границы карты. null, если недоступно (вне боя).</summary>
    public async Task<MapInfo?> GetMapInfoAsync(CancellationToken ct = default)
    {
        var json = await GetJsonAsync($"{_baseUrl}/map_info.json", ct);
        if (json is null) return null;
        try { return JsonSerializer.Deserialize<MapInfo>(json, JsonOpts); }
        catch (JsonException) { return null; }
    }

    /// <summary>map_obj.json — плоский массив объектов на карте. null, если недоступно.</summary>
    public async Task<List<MapObject>?> GetMapObjectsAsync(CancellationToken ct = default)
    {
        var json = await GetJsonAsync($"{_baseUrl}/map_obj.json", ct);
        if (json is null) return null;
        try { return JsonSerializer.Deserialize<List<MapObject>>(json, JsonOpts); }
        catch (JsonException) { return null; }
    }

    private async Task<string?> GetJsonAsync(string url, CancellationToken ct)
    {
        try { return await _http.GetStringAsync(url, ct); }
        catch (HttpRequestException) { return null; }
        catch (TaskCanceledException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    public static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public void Dispose() => _http.Dispose();
}
