using System.Text.Json;
using LivingWorld.Domain.Objects;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1426: confere o que o dado diz de um veículo além do que <see cref="HomeLoader"/> já conferia: números, cores e as peças da forma (docs/domain/vehicle-shapes.md).</summary>
internal static class VehicleLoader
{
    public const int MaxParts = 120; // o editor avisa antes; acima disso a malha pesa na rua cheia

    /// <summary>Os modelos que o jogo já traz (<c>scenarios/catalog/vehicles.json</c>), um lugar só para todos os mundos.</summary>
    private static readonly Lazy<IReadOnlyList<HomeVehicle>> Ready = new(() =>
        HomeLifeLoader.Embedded("vehicles")?["VehicleCatalog"].Deserialize<List<HomeVehicle>>(new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? throw new InvalidOperationException("vehicles.json: vazio"));

    /// <summary>A frota cita os modelos por id: o que o cenário ou um pacote declara em <c>Home.haul.vehicles</c> vence, e o que falta vem do catálogo pronto.</summary>
    internal static HomeCatalog WithReadyModels(HomeCatalog catalog)
    {
        if (catalog.Haul is not { Fleet: { } fleet, Vehicles: { } own } haul) return catalog;
        var missing = Ready.Value.Where(v => fleet.Contains(v.Id) && own.All(o => o.Id != v.Id)).ToList();
        return missing.Count == 0 ? catalog : catalog with { Haul = haul with { Vehicles = [.. own, .. missing] } };
    }

    /// <summary>#1367: um modelo do catálogo pronto, pelo id.</summary>
    internal static HomeVehicle? Model(string id) => Ready.Value.FirstOrDefault(v => v.Id == id);

    internal static string? Error(HomeVehicle v, string at)
    {
        if (v.Wheels is < 0 or > 16 || v.Seats is < 1 or > 80) return $"{at}: wheels de 0 a 16 e seats de 1 a 80";
        if (Out(v.MassKg, 1, 60_000) || Out(v.TurnRadiusM, 0, 30) || Out(v.LitersPer100, 0, 200) || Out(v.LifeYears, 1, 200) || Out(v.Weight, -100, 100)) return $"{at}: massKg (1 a 60000), turnRadiusM (0 a 30), litersPer100 (0 a 200), lifeYears (1 a 200) e weight (-100 a 100)";
        if (v.Price is < 0 or > 10_000_000 || v.MinAge is < 0 or > 120) return $"{at}: price de 0 a 10000000 e minAge de 0 a 120";
        if (v.Colors is { } colors && (colors.Count == 0 || !colors.All(Hex))) return $"{at}.colors: ao menos uma cor de 6 dígitos hexadecimais";
        if (v.TradeOnly == true && v.Trades is not { Count: > 0 }) return $"{at}.tradeOnly: diga os ofícios em trades";
        foreach (var point in v.UsePoints ?? [])
            if (point.Offset is not { Count: 3 } || !point.Offset.All(double.IsFinite) || point.Pose is { } pose && !VehicleMatter.Poses.Contains(pose)) return $"{at}.usePoints: offset de 3 números e pose {string.Join("|", VehicleMatter.Poses)}";
        if (v.Shape is not { } shape) return null;
        if (shape.Count is 0 or > MaxParts) return $"{at}.shape: de 1 a {MaxParts} peças";
        if (v.SizeM is null) return $"{at}.sizeM: a forma precisa do tamanho";
        for (int i = 0; i < shape.Count; i++)
            if (Error(shape[i], $"{at}.shape[{i}]") is { } wrong) return wrong;
        return null;
    }

    internal static string? Error(VehiclePart p, string at)
    {
        if (p.Shape is null || !VehicleMatter.Shapes.TryGetValue(p.Shape, out int sizes)) return $"{at}.shape: use {string.Join("|", VehicleMatter.Shapes.Keys)}";
        if (p.Size is null || p.Size.Count != sizes || p.Size.Any(s => !double.IsFinite(s) || s is <= 0 or > 20)) return $"{at}.size: {sizes} medidas em metros, de 0 a 20";
        if (p.Offset is not { Count: 3 } || p.Offset.Any(o => !double.IsFinite(o) || Math.Abs(o) > 20)) return $"{at}.offset: 3 números em metros";
        if (p.Color is null || !Hex(p.Color) || p.Accent is { } accent && !Hex(accent)) return $"{at}.color: 6 dígitos hexadecimais";
        if (p.Material is { } m && !VehicleMatter.Density.ContainsKey(m)) return $"{at}.material: use {string.Join("|", VehicleMatter.Density.Keys)}";
        if (p.Symmetry is { } s1 && !VehicleMatter.Symmetries.Contains(s1)) return $"{at}.symmetry: use {string.Join("|", VehicleMatter.Symmetries)}";
        if (p.Rotation is { } r && (r.Count != 3 || !r.All(double.IsFinite))) return $"{at}.rotation: 3 números em graus";
        if (p.Taper is { } t && (t.Count != 3 || p.Shape is not ("box" or "cabin") || t.Any(x => !double.IsFinite(x)) || t[0] + t[1] > p.Size[0] || 2 * t[2] > p.Size[2])) return $"{at}.taper: [frente, trás, lados] em metros, só em box e cabin, e o topo não some";
        if (p.Spokes is < 0 or > 40 || p.Posts is < 0 or > 12) return $"{at}: spokes de 0 a 40 e posts de 0 a 12";
        if (p.Motion is { } motion && (motion.Kind is not ("spin" or "swing") || motion.Pivot is not { Count: 2 } || !motion.Pivot.All(double.IsFinite) || !double.IsFinite(motion.RadPerM) || !double.IsFinite(motion.Deg) || !double.IsFinite(motion.PhaseDeg)))
            return $"{at}.motion: {{kind spin|swing, pivot [x, y], radPerM, deg, phaseDeg}}";
        if (p.Breaks is { } b && (!VehicleMatter.Breaks.Contains(b) || string.IsNullOrWhiteSpace(p.Name) || p.StrengthJ is not > 0 || !double.IsFinite(p.StrengthJ.Value))) return $"{at}.breaks: {string.Join("|", VehicleMatter.Breaks)}, com name e strengthJ maior que 0";
        return null;
    }

    internal static string? Error(HomeVehiclePick p) =>
        new[] { p.IncomeMonths, p.Seat, p.Spare, p.Trade, p.Price, p.Taste, p.UsedYears }.Any(x => !double.IsFinite(x) || x is < 0 or > 120) ? "Home.haul.pick: números de 0 a 120" : null;

    internal static string? Error(HomeCrash c) =>
        Out(c.PerMillion, 0, 1_000_000) || new[] { c.Night, c.Rain, c.Tired, c.Hasty, c.Novice, c.OpenFactor }.Any(x => Out(x, 1, 100)) || Out(c.SleepBelow, 0, 100) || c.HastyFrom is < 0 or > 100 || c.NoviceYears is < 0 or > 60
        || Out(c.BodyJPerKg, 0.1, 10_000) || Out(c.WallJ, 1, 1_000_000) || Out(c.SafeMps, 0, 100) || Out(c.HarmPerMps, 0, 100) || c.BrokenPm is < 2 or > 1000 || Out(c.SlowShare, 0, 0.9) || Out(c.CostShare, 0, 10)
        || Out(c.FullHours, 0, 10_000) || Out(c.PatchHours, 0, 10_000) || Out(c.ShyDays, 0, 3650) || Out(c.WaitS, 0, 600) || Out(c.TreeJ, 1, 1_000_000)
            ? "Home.haul.crash: perMillion de 0 a 1000000, fatores de 1 a 100, brokenPm de 2 a 1000 e o resto como em docs/domain/vehicle-crash.md" : null;

    private static bool Out(double? value, double min, double max) => value is { } x && (!double.IsFinite(x) || x < min || x > max);

    private static bool Hex(string color) => color.Length == 6 && color.All(Uri.IsHexDigit);
}
