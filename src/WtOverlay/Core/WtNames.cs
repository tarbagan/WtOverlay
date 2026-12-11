using System;
using System.Collections.Generic;

namespace WtOverlay.Core;

/// <summary>Преобразование внутренних имён API в читаемые русские названия.</summary>
public static class WtNames
{
    private static readonly (string Key, string Ru)[] Map =
    {
        ("spaa", "ЗСУ (SPAA)"),
        ("sam", "ЗРК (SAM)"),
        ("tank_destroyer", "ПТ-САУ"),
        ("tankdestroyer", "ПТ-САУ"),
        ("medium_tank", "Средний танк"),
        ("mediumtank", "Средний танк"),
        ("heavy_tank", "Тяжёлый танк"),
        ("heavytank", "Тяжёлый танк"),
        ("light_tank", "Лёгкий танк"),
        ("lighttank", "Лёгкий танк"),
        ("base_tank", "Танк (база)"),
        ("fighter", "Истребитель"),
        ("bomber", "Бомбардировщик"),
        ("assault", "Штурмовик"),
        ("heli", "Вертолёт"),
        ("destroyer", "Эсминец"),
        ("cruiser", "Крейсер"),
        ("battleship", "Линкор"),
        ("carrier", "Авианосец"),
        ("submarine", "Подлодка"),
        ("torpedo_boat", "Торпедный катер"),
        ("gunboat", "Канонерка"),
        ("barge", "Баржа"),
        ("artillery", "Артиллерия"),
        ("capture_zone", "Зона захвата"),
        ("airdrop", "Сброс груза"),
        ("respawn_base", "База респауна"),
        ("ucav", "БПЛА (UCAV)"),
    };

    public static string Prettify(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Цель";
        var s = raw.Trim().ToLowerInvariant().Replace(" ", "_");
        foreach (var (key, ru) in Map)
            if (s.Contains(key)) return ru;
        return raw; // неизвестное — показываем как есть
    }
}
