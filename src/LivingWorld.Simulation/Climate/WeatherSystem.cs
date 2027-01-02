using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Climate;

/// <summary>Tempo do dia (AD-180), <c>Daily</c> na primeira hora: gera o tempo de cada região (temperatura do dia com a anomalia que
/// persiste, chuva em frentes, neve, geada, granizo, vento, neve e lama no chão, seca pela chuva da janela), fecha o mês do corpo, abre
/// o regime do ano no meio do inverno (janeiro; julho no sul) e, no mês do fator, grava o fator de safra de cada região a partir da estação que passou. Quem dorme
/// ao relento numa noite de geada arrisca morrer de frio. Sem tempo ligado, não faz nada.</summary>
[LivingCapability("WEATHER", Events = [WorldEventKind.WindStorm], Consumers = ["climate.temperature", "economy.crop", "streets.travel",
    "health.outbreak", "population.mortality", "cities.construction", "ecology.fauna", "economy.natural-water", "inspector.climate"])]
// AD-189: o vento tem direção (a advecção entra na temperatura do dia) e a folhagem sai do calor e da luz (o pasto da fauna lê)
public sealed class WeatherSystem : ISimulationSystem
{
    public const string SystemName = "weather";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (!world.WeatherOn) return;
        var climate = world.ClimateRules;
        var rules = climate.Weather!;
        var cal = world.Calendar;
        long day = ctx.CurrentTick / cal.HoursPerDay;
        var ledger = world.Weather;
        if (ledger is null)
        {
            ledger = new WeatherLedger();
            world.UseWeather(ledger);
        }
        if (ledger.Day == day) return;

        bool first = ledger.Day < 0;
        EnsureRegions(world, ledger);
        if (ledger.ReferenceCenti == int.MinValue)
            ledger.ReferenceCenti = world.Cities.OrderBy(c => c.FoundedAtTick).ThenBy(c => c.Id.Value).FirstOrDefault() is { } oldest
                && world.Map.TryGetBaseClimate(oldest.Location, out float baseC, out _)
                    ? (int)Math.Round(baseC * 100) : (int)Math.Round(rules.ReferenceBaseC * 100);
        int month = world.CurrentDate.Month, dom = world.CurrentDate.Day;
        long year = world.ClimateYearOf(ctx.CurrentTick);
        double doy = month * cal.DaysPerMonth + dom + 0.5;
        var season = world.SeasonDate(); // o ano da safra e o regime começam no meio do inverno do lugar
        bool newYear = first || (season.Month == 0 && season.Day == 0);
        bool newMonth = !first && dom == 0;

        if (newMonth)
        {
            int previous = (month + cal.MonthsPerYear - 1) % cal.MonthsPerYear;
            double normal = rules.MeanTempAt(previous * cal.DaysPerMonth + cal.DaysPerMonth / 2.0, cal.DaysPerMonth, cal.MonthsPerYear);
            foreach (var row in ledger.Regions) WeatherGenerator.CloseMonth(rules, row, normal);
        }

        if (newYear)
        {
            ulong sharedYear = world.Rng.StreamStateFor("weather-regime-shared", year);
            double sharedNormal = WeatherGenerator.Read(ref sharedYear).TempNormal;
            foreach (var row in ledger.Regions)
            {
                ulong local = world.Rng.StreamStateFor("weather-regime", unchecked(year * 1_000_003L + row.Region));
                WeatherGenerator.NewYear(climate, row, sharedNormal, WeatherGenerator.Read(ref local).TempNormal, first);
            }
        }

        // o fator de safra do ano sai da estação que passou (uma fonte só: o tempo), antes de a espiga poder amadurecer
        if (!first && season.Day == 0 && season.Month == rules.CropFactorMonth)
        {
            foreach (var row in ledger.Regions)
                world.SetClimateYear(new LivingWorld.Domain.Geography.RegionId(row.Region), year,
                    WeatherGenerator.CropFactor(climate, rules, WeatherGenerator.CropIndex(rules, row)));
            world.PurgeClimateYearsBefore(year - WorldState.ClimateYearsKept);
        }

        ulong sharedState = world.Rng.StreamStateFor("weather-shared", day);
        var shared = WeatherGenerator.Read(ref sharedState);
        // AD-189: o vento tem streams próprios (o resto do tempo do dia continua a sair dos mesmos sorteios)
        ulong sharedWindState = world.Rng.StreamStateFor("weather-wind-shared", day);
        var sharedWind = WeatherGenerator.ReadWind(ref sharedWindState);
        int daysInYear = cal.DaysPerMonth * cal.MonthsPerYear;
        double daylight = rules.DaylightHours(doy, daysInYear);
        double seasonalDay = rules.SeasonalDay(doy, daysInYear);
        var planetDay = PlanetStorms.DayOf(world, day, doy); // #311: nulo sem planeta com atmosfera
        double dustCooling = world.DustCoolingC(ctx.CurrentMs); // #688: 0 sem impacto
        var windRules = WindDamage.RulesOf(world);
        var unwarned = Unwarned(world, first); // #1187: lido antes de o tempo de hoje entrar
        Dictionary<int, int>? hurt = null; // #317: só no dia em que o vento passa do limiar
        int strongest = 0;
        foreach (var row in ledger.Regions)
        {
            int windBefore = row.WindDecims;
            ulong localState = world.Rng.StreamStateFor("weather", unchecked(day * 1_000_003L + row.Region));
            ulong localWindState = world.Rng.StreamStateFor("weather-wind", unchecked(day * 1_000_003L + row.Region));
            WeatherGenerator.Step(rules, row, shared, WeatherGenerator.Read(ref localState), doy, cal.DaysPerMonth, cal.MonthsPerYear, first,
                sharedWind, WeatherGenerator.ReadWind(ref localWindState), dustCooling, planetDay, WeatherNow.PlaceOf(world, row));
            if (windRules is not null && WindDamage.AddedPm(windRules, windBefore, row.WindDecims) is > 0 and var pm)
            {
                (hurt ??= []).Add(row.Region, pm);
                strongest = Math.Max(strongest, row.WindDecims);
            }
            WeatherGenerator.Foliage(rules, row, seasonalDay, cal.DaysPerMonth, cal.MonthsPerYear, daylight, first);
            if (!WeatherNow.OutdoorWorkable(rules, row)) row.OutdoorLostDays++;
        }

        ledger.Day = day;
        ledger.DaylightMinutes = (int)Math.Round(daylight * 60);
        world.TouchWeather();
        if (hurt is not null) WindDamage.Strike(world, ctx, hurt, strongest);
        Exposure(world, ctx, rules, ledger, day, unwarned);
    }

    /// <summary>Uma linha por região do mapa, em ordem de id (região nova entra com o regime do ano em zero).</summary>
    private static void EnsureRegions(WorldState world, WeatherLedger ledger)
    {
        if (ledger.Regions.Count == world.Map.Regions.Count) return;
        var known = new HashSet<int>(ledger.Regions.Select(r => r.Region));
        foreach (var region in world.Map.Regions)
            if (known.Add(region.Id.Value)) ledger.Regions.Add(new WeatherRegionRow { Region = region.Id.Value });
        ledger.Regions.Sort((a, b) => a.Region.CompareTo(b.Region));
        ledger.Reindex();
    }

    /// <summary>A sensação (°C) da noite para quem dorme ao relento (sem teto, ou a pequena que ficou só fora de casa, #201), com o agasalho que tem (#316: ele esquenta a noite fora); abaixo de zero, pode matar.
    /// Nulo para quem tem teto. #908: o cliente avisa o jogador pela mesma conta.</summary>
    internal static double? RoughNightC(WorldState world, Npc npc)
    {
        if (!world.WeatherOn || world.ClimateRules.Weather is not { RoughSleepDeathPerDegNight: > 0 }) return null;
        var home = npc.Household is { } h ? world.FindHousehold(h) : null;
        if (home is { LostHome: false } && !(world.Stranded is not null && LivingWorld.Simulation.Population.Family.StrandedChildren.LiesOut(world, npc))) return null;
        if (LivingWorld.Simulation.Crime.CellNursling.UnderRoof(world, npc)) return null; // #1258
        // #831: no abrigo improvisado não há vento nem chuva e a noite é alguns graus mais quente; ainda é mais fria que uma casa
        bool sheltered = home is { ShelterSinceTick: not null } && npc.CurrentLocation == home.Location;
        return WeatherNow.RowAt(world, npc.CurrentLocation) is { } row
            ? (sheltered ? row.MinCenti / 100.0 + world.StreetRules.ShelterOf.WarmthC : WeatherNow.ApparentC(row.MinCenti / 100.0, row)) + LivingWorld.Simulation.Objects.Wardrobe.BestWarmthC(world, npc)
                + LivingWorld.Simulation.Hearth.HearthNow.GarmentC(world, npc.Id) : null; // #189: e a roupa de inverno
    }

    /// <summary>#1187: os personagens próprios que esperam a ordem e que o tempo de ontem não avisou do frio (<see cref="Players.CareWatch"/>). A geada
    /// é sorteada e age no mesmo tique: a primeira só os enfraquece e avisa; a seguinte já pode matar. No primeiro dia
    /// do tempo as linhas ainda estão vazias e não avisaram ninguém. Nulo sem jogador.</summary>
    private static HashSet<NpcId>? Unwarned(WorldState world, bool first)
    {
        HashSet<NpcId>? list = null;
        foreach (var npc in world.AliveNpcIndex.Driven)
            if (Players.BodyCare.Waits(world, npc) && (first || !(RoughNightC(world, npc) < world.Players.Time.EarlyColdC))) (list ??= []).Add(npc.Id);
        return list;
    }

    /// <summary>A noite ao relento (AD-180): quem não tem casa dorme onde está; numa noite abaixo de zero (sensação, com o vento) o
    /// risco de morrer de frio cresce com os graus abaixo de zero, maior para criança pequena e velho. Só nas noites de geada, e só
    /// quem não tem casa: a casa protege, o abrigo improvisado (#831) só em parte.</summary>
    private static void Exposure(WorldState world, TickContext ctx, Domain.Climate.WeatherRules rules, WeatherLedger ledger, long day, HashSet<NpcId>? unwarned)
    {
        if (rules.RoughSleepDeathPerDegNight <= 0) return;
        bool anyFrost = false;
        foreach (var row in ledger.Regions) anyFrost |= row.Frost;
        if (!anyFrost) return;

        var alive = world.AliveNpcIndex.Alive;
        List<Npc>? dying = null;
        for (int i = 0; i < alive.Count; i++)
        {
            var npc = alive[i];
            if (RoughNightC(world, npc) is not { } night || night >= 0) continue;
            double age = Math.Max(0, ctx.CurrentTick - npc.BirthDate.TotalHours) / (double)world.Calendar.HoursPerYear;
            double p = rules.RoughSleepDeathPerDegNight * -night * (age < 5 || age >= 60 ? rules.RoughSleepVulnerableFactor : 1);
            if (world.Rng.DrawFor("weather-exposure", unchecked(npc.Id.Value * 1_000_003L + day)) < p && unwarned?.Contains(npc.Id) != true) (dying ??= []).Add(npc);
            // quem passa a noite gelada e não morre acorda mais fraco (a saúde dinâmica do AD-134 recupera com comida e sono)
            else if (rules.RoughSleepHealthPerDegNight > 0)
                npc.SetHealth(npc.Health - (int)Math.Ceiling(rules.RoughSleepHealthPerDegNight * -night));
        }

        if (dying is null) return;
        foreach (var npc in dying)
            if (npc.IsAlive) NpcDeath.Apply(world, ctx, npc, WorldEventKind.Death, "frio");
    }
}
