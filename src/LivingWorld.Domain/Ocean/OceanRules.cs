namespace LivingWorld.Domain.Ocean;

/// <summary>#312 (ADR-0071): o oceano do planeta como dado do cenário (<c>Climate.Weather.Planet.Ocean</c>): nível do mar, correntes,
/// ressurgência, maré. Nulo = mar sem corrente (só guarda calor), nível 0 e sem maré na costa. Padrões = Terra (fontes em
/// <c>docs/domain/planet-ocean.md</c>).</summary>
public sealed record OceanRules
{
    /// <summary>Nível do mar (m) sobre o zero da tectônica: +100 afoga a planície costeira; −120 (era do gelo) descobre a plataforma.</summary>
    public double SeaLevelM { get; init; }

    /// <summary>Camada de mistura (m): o calor que o mar guarda entre o verão e o inverno (Terra 50–75).</summary>
    public double MixedLayerM { get; init; } = 60;

    /// <summary>Profundidade equivalente dos giros (m; a corrente é mais forte em cima) e largura da corrente da margem oeste (km; Stommel 1948): o Golfo tem ~100–300 km.</summary>
    public double GyreDepthM { get; init; } = 200;
    public double BoundaryWidthKm { get; init; } = 350;

    /// <summary>Calor que o mar troca com o ar por °C de diferença (W/m²/°C; Haney 1971: ~35) e até onde o ar marítimo entra em terra (km).</summary>
    public double AirSeaExchangeWm2PerC { get; init; } = 35;
    public double MarineAirKm { get; init; } = 250;

    /// <summary>Quanto a água que sobe da ressurgência é mais fria que a da superfície (°C; Peru e Benguela 5–8).</summary>
    public double UpwellingColderC { get; init; } = 7;

    /// <summary>Amplitude de equilíbrio da maré do sol (m; S2 da Terra 0,113; Pugh 1987); a da lua é ela × <c>Moon.TideRatio</c>.</summary>
    public double SolarTideM { get; init; } = 0.113;

    /// <summary>Profundidade em que a plataforma acaba (m; a quebra da Terra fica entre 130 e 200).</summary>
    public double ShelfBreakM { get; init; } = 200;

    /// <summary>Teto da ressonância da maré na plataforma (vezes a do mar aberto; o atrito do fundo limita: baía de Fundy).</summary>
    public double MaxShelfResonance { get; init; } = 5;

    /// <summary>Ressurgência (m²/s) que já dá ~2/3 do ganho de peixe, e o ganho por metro de amplitude de maré (a maré mistura o fundo e
    /// adensa o plâncton: banco de Georges, mar do Norte; Simpson e Hunter 1974).</summary>
    public double UpwellingForFishM2PerS { get; init; } = 0.8;
    public double TideFishPerM { get; init; } = 0.1;

    /// <summary>Peixe na água da costa sem ressurgência nem maré = 1; com elas, até isto (Ryther 1969: a ressurgência é ~0,1% do mar
    /// e dá metade da pesca; aqui limitado ao que a costa rende).</summary>
    public double MaxFisheryFactor { get; init; } = 5;

    public static OceanRules Earth { get; } = new();

    public static string? Validate(OceanRules r)
    {
        foreach (var (name, v, lo, hi) in new[]
        {
            ("SeaLevelM", r.SeaLevelM, -5000.0, 5000.0), ("MixedLayerM", r.MixedLayerM, 5, 500), ("GyreDepthM", r.GyreDepthM, 50, 5000),
            ("BoundaryWidthKm", r.BoundaryWidthKm, 50, 3000), ("UpwellingColderC", r.UpwellingColderC, 0, 25),
            ("AirSeaExchangeWm2PerC", r.AirSeaExchangeWm2PerC, 5, 500), ("MarineAirKm", r.MarineAirKm, 0, 3000),
            ("SolarTideM", r.SolarTideM, 0, 20), ("ShelfBreakM", r.ShelfBreakM, 10, 2000),
            ("UpwellingForFishM2PerS", r.UpwellingForFishM2PerS, 0.01, 100), ("TideFishPerM", r.TideFishPerM, 0, 5), ("MaxShelfResonance", r.MaxShelfResonance, 1, 20), ("MaxFisheryFactor", r.MaxFisheryFactor, 1, 50),
        })
            if (!(v >= lo && v <= hi)) return $"{name}: fora de [{lo}, {hi}]";
        return null;
    }
}
