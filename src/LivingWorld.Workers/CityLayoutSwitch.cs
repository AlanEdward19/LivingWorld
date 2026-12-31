using LivingWorld.Domain.Cities;

namespace LivingWorld.Workers;

/// <summary>Medição do traçado da cidade (AD-173) e da rua de verdade (AD-176), só para os relatórios: <c>LW_CITY_LAYOUT=off</c>
/// volta à colocação de antes (sem ruas nem lotes); <c>LW_STREETS=off</c> volta ao deslocamento em linha reta, sem pisoteio nem
/// calçamento; <c>LW_AD179=off</c> tira o que a AD-179 mudou na vila de código (o chão da história e a carga que pesa no passo);
/// <c>LW_AD184=off</c> volta a obra da AD-179 (casa e oficina sem obra, fila sem turma, sem oferta que sobe);
/// <c>LW_AD185=off</c> tira o que a AD-185 mudou (a ida de verdade à água, em <see cref="NaturalWaterRules"/>, e o emprego mais perto
/// de casa); <c>LW_AD192</c> ver <see cref="StreetRules.WithAd192Mode"/>; <c>LW_RIVER=on</c> liga a água funda, a ponte e a régua por célula
/// (#184, desligadas no padrão); vazio = padrão (ligado).</summary>
public static class CityLayoutSwitch
{
    public static CityLayoutRules? Rules()
    {
        bool layoutOff = Environment.GetEnvironmentVariable("LW_CITY_LAYOUT") == "off";
        bool streetsOff = Environment.GetEnvironmentVariable("LW_STREETS") == "off";
        bool ad179Off = Environment.GetEnvironmentVariable("LW_AD179") == "off";
        string? ad184 = Environment.GetEnvironmentVariable("LW_AD184");
        bool ad184Off = ad184 == "off";
        bool ad184Part = ad184 is "nohelpers" or "nobid" or "nohouse" or "nofavor" || ad184?.StartsWith("own", StringComparison.Ordinal) == true; // AD-184: uma regra só, para atribuir o efeito
        bool ad194Off = Environment.GetEnvironmentVariable("LW_AD194") == "off"; // AD-194: material em horas, sem eventos de dia perdido
        string? ad192 = Environment.GetEnvironmentVariable("LW_AD192");
        string? ad195 = Environment.GetEnvironmentVariable("LW_AD195"); // AD-195: off|nowalk|nohome
        bool placesOff = Environment.GetEnvironmentVariable("LW_195") == "off"; // #195: a oficina no lote mais perto do largo
        bool shopOff = Environment.GetEnvironmentVariable("LW_900") == "off"; // #900: todos sabem de longe o preço de cada oficina
        bool wellsOff = Environment.GetEnvironmentVariable("LW_194") == "off"; // #194: sem poço nem chafariz
        bool river = Environment.GetEnvironmentVariable("LW_RIVER") == "on"; // #184
        if (!river && !layoutOff && !placesOff && !shopOff && !wellsOff && !streetsOff && !ad179Off && !Ad185Off && !ad184Off && !ad184Part && ad192 is null && !ad194Off && ad195 is null) return null;
        var rules = layoutOff ? CityLayoutRules.Off : LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultCityLayout;
        if (streetsOff) return rules with { Streets = StreetRules.Off };
        if (river) rules = rules with { Streets = rules.Streets with { Crossing = new RiverCrossingRules(), LineByCell = true } };
        if (Ad185Off) rules = rules with { Streets = rules.Streets with { NearestJob = false } };
        if (ad184Off) rules = rules with { Streets = rules.Streets.WithoutAd184() }; // AD-184: obra como na AD-179
        if (placesOff) rules = rules with { Streets = rules.Streets with { Places = null } };
        if (shopOff && rules.Streets.Places is { } shops) rules = rules with { Streets = rules.Streets with { Places = shops with { Compare = null } } };
        if (wellsOff) rules = rules with { Streets = rules.Streets with { Wells = null } };
        if (ad194Off) rules = rules with { Streets = rules.Streets.WithoutAd194() };
        if (ad184 == "nohelpers") rules = rules with { Streets = rules.Streets with { HelpersBuild = false } };
        if (ad184 == "nohouse") rules = rules with { Streets = rules.Streets with { HouseIsWork = false } };
        if (ad184 == "nofavor") rules = rules with { Streets = rules.Streets with { LodgeWithParents = false } };
        if (ad184?.StartsWith("own", StringComparison.Ordinal) == true) rules = rules with { Streets = rules.Streets with { OwnHomeDaysPerYear = int.Parse(ad184[3..], System.Globalization.CultureInfo.InvariantCulture) } };
        if (ad184 == "nobid") rules = rules with { Streets = rules.Streets with { QuitMargin = 1e9, QuitMarginSlack = 1e9, QuitMarginPeak = 1e9 } };
        if (ad192 is not null) rules = rules with { Streets = rules.Streets.WithAd192Mode(ad192) };
        if (ad195 is not null) rules = rules with { Streets = rules.Streets.WithAd195Mode(ad195) };
        return ad179Off ? rules with { Streets = rules.Streets with { HistoryRounds = 0, CarryPmPerKg = 0, SiteLoadKg = 0 } } : rules;
    }

    private static bool Ad185Off => Environment.GetEnvironmentVariable("LW_AD185") == "off";

    /// <summary>AD-185: a água da natureza sem a ida de verdade (<c>LW_AD185=off</c>); nulo = padrão do cenário.</summary>
    public static LivingWorld.Domain.Economy.NaturalWaterRules? NaturalWaterRules() =>
        Ad185Off ? LivingWorld.Domain.Economy.NaturalWaterRules.Default with { Fetch = LivingWorld.Domain.Economy.WaterFetchRules.Off }
        : Ad191.Off ? LivingWorld.Domain.Economy.NaturalWaterRules.Default with { Fetch = LivingWorld.Domain.Economy.WaterFetchRules.Default with { NoEmptyTrips = false } }
        : DrinkOff ? LivingWorld.Domain.Economy.NaturalWaterRules.Default with { Fetch = LivingWorld.Domain.Economy.WaterFetchRules.Default with { DrinkAtMealLine = false } }
        : null;

    /// <summary>AD-184: sem a hora de beber (<c>LW_DRINK=off</c>): só a urgência e a ceia.</summary>
    private static bool DrinkOff => Environment.GetEnvironmentVariable("LW_DRINK") == "off";
}
