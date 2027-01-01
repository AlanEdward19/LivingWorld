using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState: anos de safra por região (weather-drought).
public sealed partial class WorldState
{
    /// <summary>Anos que o livro de clima guarda além do corrente; os mais velhos saem.</summary>
    public const int ClimateYearsKept = 3;

    /// <summary>Quanto a estação do lugar está à frente do calendário: meio ano ao sul do equador, com o tempo ligado.</summary>
    internal long SeasonShiftHours => WeatherOn && ClimateRules.Weather!.SouthernSeasons ? Calendar.HoursPerYear / 2 : 0;

    /// <summary>A data pela estação do lugar: o mês 0 é o meio do inverno (janeiro no norte, julho no sul). Toda regra que fixa um mês pela
    /// estação (semear no outono, cria na primavera, catarro no inverno) lê esta, não a do calendário.</summary>
    public WorldDate SeasonDate() => SeasonShiftHours is > 0 and var shift ? CurrentDate.AddHours(shift) : CurrentDate;

    /// <summary>O ano da safra: vai de um inverno ao outro (no sul, de julho a junho), então a semeadura e a colheita dela não se partem.</summary>
    public long ClimateYearOf(long tick) => (tick + SeasonShiftHours) / Calendar.HoursPerYear;

    /// <summary>Fator de safra da região no ano, em milésimos: o do clima vezes o que o céu deixou (#739).</summary>
    public int ClimateFactorMilli(RegionId region, long year) => UnderSky(DrawnClimateMilli(region, year), year);

    /// <summary>O fator depois da poeira e da radiação; com o céu limpo é ele mesmo, sem conta.</summary>
    private int UnderSky(int factor, long year) => Sky is { Dust: null, Ozone: null } or null ? factor : (int)((long)factor * SkyHarvestMilli(year) / 1000);

    /// <summary>O fator que o clima deu, sem o céu: o sorteado, ou 1000 (ano médio) com clima desligado ou sem sorteio ainda. É dele que sai o do ano seguinte.</summary>
    internal int DrawnClimateMilli(RegionId region, long year)
    {
        if (!ClimateRules.Enabled) return 1000;
        int index = _climateYears.FindIndex(c => c.Region == region && c.Year == year);
        return index < 0 ? 1000 : _climateYears[index].FactorMilli;
    }

    /// <summary>Fator de safra no ponto e no tick; com clima desligado e o céu limpo volta 1000 sem tocar no mapa (caminho quente da colheita),
    /// e um ponto fora de qualquer região vale 1000 em vez de estourar.</summary>
    public int ClimateFactorAt(CellCoord at, long tick) =>
        !ClimateRules.Enabled || !Map.TryGetBaseClimate(at, out _, out var region) ? UnderSky(1000, ClimateYearOf(tick)) : ClimateFactorMilli(region, ClimateYearOf(tick));

    /// <summary>Grava o fator do (região, ano); um fator por par, nunca reescrito depois de sorteado.</summary>
    public void SetClimateYear(RegionId region, long year, int factorMilli)
    {
        if (_climateYears.Any(c => c.Region == region && c.Year == year)) return;
        var created = new ClimateYear(region, year, factorMilli);
        int at = _climateYears.BinarySearch(created, Comparer<ClimateYear>.Create(
            (a, b) => a.Region.Value != b.Region.Value ? a.Region.Value.CompareTo(b.Region.Value) : a.Year.CompareTo(b.Year)));
        _climateYears.Insert(at < 0 ? ~at : at, created);
        CanonicalHashCache.MarkPropertyDirty(nameof(ClimateYears));
    }

    public void PurgeClimateYearsBefore(long year)
    {
        if (_climateYears.RemoveAll(c => c.Year < year) > 0)
            CanonicalHashCache.MarkPropertyDirty(nameof(ClimateYears));
    }
}
