using System.Text.RegularExpressions;
using LivingWorld.Domain.Objects;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1534: confere o bloco <c>Clothes.fashion</c> (peças, lojas, uniformes, tamanhos) e diz o campo errado.</summary>
public static partial class FashionLoader
{
    private const string Root = "Clothes.fashion";

    /// <summary>O primeiro erro do bloco, ou nulo.</summary>
    public static string? Error(FashionRules r, ClothesRules clothes)
    {
        if (r.Pieces is not { Count: > 0 and <= 400 }) return $"{Root}.pieces: de 1 a 400 peças";
        for (int i = 0; i < r.Pieces.Count; i++)
        {
            var p = r.Pieces[i];
            string at = $"{Root}.pieces[{i}]";
            if (string.IsNullOrWhiteSpace(p.Id) || p.Id.Length > 32 || string.IsNullOrWhiteSpace(p.Name) || p.Name.Length > 32) return $"{at}: {{id (até 32), name (até 32)}}";
            if (r.Pieces.Count(x => x.Id == p.Id) > 1) return $"{at}.id: '{p.Id}' repetido";
            if (!Fashion.Slots.Contains(p.Slot)) return $"{at}.slot: use {string.Join("|", Fashion.Slots)}";
            if (p.Kinds is null || p.Kinds.FirstOrDefault(k => clothes.Find(k) is null) is not null) return $"{at}.kinds: lista de tipos de Clothes.kinds (vazia: só uniforme)";
            if (string.IsNullOrWhiteSpace(p.Shape) || p.Shape.Length > 24) return $"{at}.shape: o desenho da peça";
            if (p.Colors is not { Count: > 0 } || p.Colors.Any(c => !Hex().IsMatch(c))) return $"{at}.colors: cores de 6 dígitos hexadecimais";
            if (p.Price is < 0 or > 1_000_000) return $"{at}.price: de 0 a 1000000";
            if (!double.IsFinite(p.WarmthC) || p.WarmthC is < 0 or > 30) return $"{at}.warmthC: graus de 0 a 30";
            if (!double.IsFinite(p.Formal) || p.Formal is < 0 or > 1) return $"{at}.formal: de 0 a 1";
            if (!double.IsFinite(p.Weight) || p.Weight is < 0 or > 100) return $"{at}.weight: de 0 a 100";
            if (p.Ages is { } ages && (ages.Count != 2 || ages[0] < 0 || ages[1] < ages[0])) return $"{at}.ages: [mínima, máxima]";
        }

        if (r.AdultSizes is not { Count: > 0 }) return $"{Root}.adultSizes: os tamanhos de adulto, do menor ao maior";
        if (r.Stores is null) return $"{Root}.stores: lista de {{locationType, priceFactor?, tags?, used?}}";
        for (int i = 0; i < r.Stores.Count; i++)
        {
            var s = r.Stores[i];
            if (s.LocationType <= 0 || r.Stores.Count(x => x.LocationType == s.LocationType) > 1) return $"{Root}.stores[{i}].locationType: um tipo de lugar por loja, sem repetir";
            if (!double.IsFinite(s.PriceFactor) || s.PriceFactor is <= 0 or > 20) return $"{Root}.stores[{i}].priceFactor: acima de 0, até 20";
            if (s.Used is { } used && (used.Count != 2 || used[0] < clothes.WornOutBelow || used[1] < used[0] || used[1] > 100)) return $"{Root}.stores[{i}].used: a conservação [mínima, máxima], de wornOutBelow a 100";
        }

        for (int i = 0; i < (r.Uniforms?.Count ?? 0); i++)
        {
            var (trades, parts) = r.Uniforms![i];
            if (trades is not { Count: > 0 } || parts is not { Count: > 0 } || parts.Any(p => p.Piece is null || p.Color is null || r.Find(p.Piece) is null || !Hex().IsMatch(p.Color)))
                return $"{Root}.uniforms[{i}]: {{careers: [id…], pieces: [{{piece de pieces, color de 6 dígitos}}]}}";
            if (trades.FirstOrDefault(c => r.UniformOf(c) != r.Uniforms[i]) is { } twice) return $"{Root}.uniforms[{i}]: '{twice}' já tem uniforme";
        }

        if (!double.IsFinite(r.WeeklyMeans) || r.WeeklyMeans <= 0) return $"{Root}.weeklyMeans: acima de 0";
        if (r.RackDays is < 1 or > 365 || r.ReturnDays is < 0 or > 365 || r.NewShoes is not (>= 0 and <= 1)) return $"{Root}: rackDays 1-365, returnDays 0-365, newShoes 0-1";
        return null;
    }

    [GeneratedRegex("^[0-9a-fA-F]{6}$")]
    private static partial Regex Hex();
}
