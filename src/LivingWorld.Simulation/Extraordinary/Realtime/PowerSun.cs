using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#1156: o que o sol rende ao corpo agora (em % do que o dado declara), por que, e o sol guardado no corpo.</summary>
/// <param name="Why">O que o muda: <c>indoors</c>, <c>night</c>, <c>low</c>, <c>eclipse</c>, <c>rain</c>, <c>snow</c>, <c>storm</c>, <c>cloud</c> ou <c>star:&lt;nome da faixa&gt;</c>.</param>
public sealed record PowerSunView(double Percent, IReadOnlyList<string> Why,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Stored = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? StoredMax = null);

/// <summary>#1156: o céu como fonte: a cor da estrela, a altura do sol, o eclipse, o tempo do dia e a altitude mudam o que a fonte <c>sun</c> rende, como
/// <see cref="PowerSunDescriptor"/> diz. Só lê o que o mundo já tem (cosmo, clima, relevo) e não sabe de quem é o corpo.</summary>
internal static class PowerSun
{
    internal const string EventKind = "sky";

    /// <summary>A superfície do nosso Sol: a estrela de quem não declara outra nem tem cosmo.</summary>
    private const double UsualK = 5772;

    internal static double StarK(WorldState world) => world.Extraordinary.Origins?.Environment?.StarK ?? world.Cosmos?.Home.Star.TempK ?? UsualK;

    /// <summary>A faixa da estrela daqui (o índice no dado), ou -1.</summary>
    internal static int BandAt(WorldState world, PowerSunDescriptor sun)
    {
        if (sun.Stars.Count == 0) return -1;
        double k = StarK(world);
        for (int i = 0; i < sun.Stars.Count; i++)
            if (k >= sun.Stars[i].FromK && k < sun.Stars[i].ToK) return i;
        return -1;
    }

    private static PowerStarBand? BandOf(WorldState world, PowerSunDescriptor sun) => BandAt(world, sun) is >= 0 and var i ? sun.Stars[i] : null;

    /// <summary>Quanto a fonte rende agora, vezes o que o dado declara por hora.</summary>
    internal static double Yield(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, PowerEnergyDescriptor energy)
    {
        if (energy.Sun is not { } sun)
            return IsNight(world, world.CurrentDate.TotalMilliseconds) || PlayerGround.InsideBuilding(world, npc) is not null ? 0 : PowerBody.StarFactor(world, carrier);
        if (Height(world, sun, world.CurrentDate.TotalMilliseconds) == 0 || PlayerGround.InsideBuilding(world, npc) is not null) return 0;
        return LightOn(world, npc, carrier, sun) * PowerBody.StarFactor(world, carrier) * (BandOf(world, sun)?.Percent ?? 100) / 100;
    }

    /// <summary>A luz que chega ao corpo ao ar livre neste instante (1 = sol a pino, céu limpo, ao nível do mar).</summary>
    private static double LightOn(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, PowerSunDescriptor sun)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        double sky = Height(world, sun, now);
        if (sky == 0) return 0;
        double air = carrier.Runtime?.Air is { Kind: PowerAir.Flight } flight ? flight.ToCm / 100.0 : 0;
        return sky * (1 - Covered(world, sun, now, world.FineTime)) * Through(world, sun, npc.CurrentLocation) * Altitude(world, sun, npc.CurrentLocation, air);
    }

    /// <summary>A luz ao ar livre na célula, na média da hora que começa em <paramref name="hourMs"/>, com o tempo de hoje: o que se espera do céu.</summary>
    internal static double Expected(WorldState world, PowerSunDescriptor sun, CellCoord cell, long hourMs) =>
        Height(world, sun, hourMs) is > 0 and var sky ? sky * (1 - Covered(world, sun, hourMs, fine: false)) * Through(world, sun, cell) * Altitude(world, sun, cell, 0) : 0;

    /// <summary>A hora que começa segue rendendo o que rendia: era e é noite, e a troca com o guardado não muda.</summary>
    internal static bool Steady(WorldState world, ExtraordinaryCarrierState carrier, PowerSunDescriptor sun)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (Height(world, sun, now) > 0 || now < WorldMillis.PerHour || Height(world, sun, now - WorldMillis.PerHour) > 0) return false;
        if (sun.Store is not { } store) return true;
        if (carrier.Runtime is not { } runtime) return false;
        var (has, max) = PowerEnergy.Reserve(world, carrier);
        long stored = StoredMilli(world, carrier, store);
        return runtime.SunPerHour < 0 ? has < max && stored >= -1000 * runtime.SunPerHour : stored == 0 || has >= max && runtime.EnergyPerHour >= 0;
    }

    /// <summary>De dia ou de noite para quem não declara a altura: o mesmo relógio de <c>world:is-night</c>.</summary>
    internal static bool IsNight(WorldState world, long ms) => WorldMillis.ToHourFloor(ms) % world.Calendar.HoursPerDay is >= 18 or < 6;

    /// <summary>A hora inteira rende pela altura do meio dela: o saldo vale de hora em hora, e acertá-lo no meio não o muda.</summary>
    private static double Height(WorldState world, PowerSunDescriptor sun, long ms)
    {
        if (sun.Height == 0) return IsNight(world, ms) ? 0 : 1;
        double sine = HeightSin(world, ms);
        return sine <= 0 ? 0 : 1 - sun.Height / 100 + sun.Height / 100 * sine;
    }

    /// <summary>O seno da altura do sol no lugar do mundo, no meio da hora de <paramref name="ms"/>.</summary>
    private static double HeightSin(WorldState world, long ms)
    {
        long hour = WorldMillis.ToHourFloor(ms);
        var day = Skies.GetValue(world, static _ => new Hour[24]);
        ref var known = ref day[(int)(hour % day.Length)];
        if (known?.Index != hour) known = new Hour(hour, HeightSinOf(world, hour));
        return known.Sine;
    }

    /// <summary>A altura do sol de cada hora do dia, a mesma para todo mundo dali: contada uma vez e refeita do dado, fora do estado.</summary>
    private sealed record Hour(long Index, double Sine);

    private static readonly ConditionalWeakTable<WorldState, Hour?[]> Skies = [];

    private static double HeightSinOf(WorldState world, long hour)
    {
        var calendar = world.Calendar;
        var planet = (world.ClimateRules.Weather ?? WeatherRules.Default).PlanetOrDefault();
        long ofYear = hour % calendar.HoursPerYear;
        return PlanetAstronomy.SunHeightSin(planet, world.Place.LatitudeDeg, ofYear / calendar.HoursPerDay + 0.5,
            calendar.DaysPerMonth * calendar.MonthsPerYear, (hour % calendar.HoursPerDay + 0.5) / calendar.HoursPerDay);
    }

    /// <summary>No passo fino, a fração deste instante; de hora em hora, a média da hora: a energia da hora é a mesma.</summary>
    private static double Covered(WorldState world, PowerSunDescriptor sun, long ms, bool fine)
    {
        if (!sun.Eclipse) return 0;
        if (fine) return EclipseShade.At(world, ms);
        long hour = ms - ms % WorldMillis.PerHour;
        return EclipseShade.Mean(world, hour, hour + WorldMillis.PerHour);
    }

    private static double Through(WorldState world, PowerSunDescriptor sun, CellCoord cell) => sun.Weather is not { } cover ? 1 : WeatherNow.RowAt(world, cell) switch
    {
        { Storm: true } => cover.Storm / 100,
        { Kind: Precipitation.Rain } => cover.Rain / 100,
        { Kind: Precipitation.Snow } => cover.Snow / 100,
        { } dry when cover.Cloud is { } passes => 1 - (1 - passes / 100) * WeatherNow.CloudPm(world, dry) / 1000.0,
        _ => 1,
    };

    /// <summary>O que a altitude acrescenta na célula, a <paramref name="airM"/> metros do chão.</summary>
    internal static double Altitude(WorldState world, PowerSunDescriptor sun, CellCoord cell, double airM)
    {
        if (sun.PerKm == 0) return 1;
        double ground = world.Map.Geology is { } relief && relief.IndexOf(cell) >= 0 ? relief.ElevationM(cell) : 0;
        return 1 + sun.PerKm / 100 * Math.Max(0, ground + airM) / 1000;
    }

    // --- o que a estrela e a reserva deixam dos efeitos ---

    private const int Steps = 10; // o efeito cai em décimos com a reserva: cada degrau é uma lista montada uma vez

    /// <summary>Os efeitos deste poder mudam com a estrela ou com a reserva?</summary>
    internal static bool Varies(PowerDescriptor power) => power.Energy is { WeakBelow: > 0 } || VariesByStar(power);

    internal static bool VariesByStar(PowerDescriptor power) => power.Energy?.Sun?.Stars is { Count: > 0 } stars && stars.Any(band => band.Power < 100 || band.Effects.Count > 0);

    /// <summary>Quanto dos efeitos do poder falta agora (milésimos), pela cor da estrela e pela reserva baixa.</summary>
    internal static int CutPm(WorldState world, ExtraordinaryCarrierState carrier, PowerDescriptor power) =>
        power.Energy is null ? 0 : Cuts(world, power, PowerEnergy.Percent(PowerEnergy.Reserve(world, carrier))).Own;

    /// <summary>O mesmo, e o que falta dos efeitos que a própria estrela dá (esses, só a reserva os corta), com a reserva em <paramref name="full"/> %.</summary>
    internal static (int Own, int Gift) Cuts(WorldState world, PowerDescriptor power, double full)
    {
        if (power.Energy is not { } energy) return (0, 0);
        double fed = full >= energy.WeakBelow ? 1 : Math.Ceiling(Steps * full / energy.WeakBelow) / Steps;
        return (Cut((energy.Sun is { } sun ? BandOf(world, sun)?.Power ?? 100 : 100) / 100 * fed), Cut(fed));
    }

    private static int Cut(double left) => (int)Math.Round(1000 * (1 - left));

    // --- a luz que adoece ---

    private const int NearSteps = 20;

    /// <summary>Quanto a luz desta estrela, agora, vale como contato com a fraqueza da regra (milésimos, em <see cref="NearSteps"/> passos).</summary>
    internal static int SickPm(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, PowerWeaknessRule rule)
    {
        int most = 0;
        foreach (var power in PowerEffects.Powers(world, carrier))
        {
            if (power.Energy?.Sun is not { } sun || BandOf(world, sun)?.Sickens is not { } type || !string.Equals(type, rule.Type, StringComparison.Ordinal)
                || PlayerGround.InsideBuilding(world, npc) is not null) continue;
            most = Math.Max(most, 1000 / NearSteps * (int)Math.Ceiling(NearSteps * Math.Min(1, LightOn(world, npc, carrier, sun))));
        }
        return most;
    }

    // --- o sol guardado no corpo ---

    /// <summary>O que o corpo tem guardado agora, em milésimos. Só lê.</summary>
    internal static long StoredMilli(WorldState world, ExtraordinaryCarrierState carrier, PowerSunStore store)
    {
        if (carrier.Runtime is not { SunMilli: { } stored } runtime) return (long)Math.Round(store.Max * 1000 * store.Start);
        long elapsed = Math.Max(0, world.CurrentDate.TotalMilliseconds - runtime.EnergyAtMs);
        return (long)Math.Clamp(Math.Round(stored + runtime.SunPerHour * 1000 * elapsed / WorldMillis.PerHour), 0, Math.Round(store.Max * 1000));
    }

    /// <summary>Quanto entra no corpo (positivo) ou volta dele à reserva (negativo) por hora, com o que o sol rende agora e o saldo
    /// <paramref name="rate"/> sem isto. A reserva vem antes: enquanto falta e o sol dá menos que o corpo pode devolver, ele completa; cheia, só recebe o que
    /// está gastando. O fim do guardado se estica, sem passar do que há.</summary>
    internal static double StoreRate(WorldState world, ExtraordinaryCarrierState carrier, PowerSunStore store, double sun, double rate, double left)
    {
        double stored = StoredMilli(world, carrier, store) / 1000.0, most = store.PerHour * left;
        double needed = PowerEnergy.Reserve(world, carrier) is var (now, max) && now >= max ? -rate : most - Math.Max(0, sun);
        if (needed > 0) return -Math.Min(Math.Min(needed, most), stored);
        return sun > 0 && stored < store.Max ? sun * store.Keep / 100 : 0;
    }

    // --- o instante do céu ---

    /// <summary>No passo fino, marca os instantes desta hora em que a sombra de um eclipse muda.</summary>
    internal static void Schedule(WorldState world, TickContext ctx)
    {
        if (!world.FineTime || world.Cosmos is null || !world.Extraordinary.Descriptors.Any(power => power.Energy?.Sun is { Eclipse: true })) return;
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (long at in EclipseShade.Changes(world, now, now - now % WorldMillis.PerHour + WorldMillis.PerHour - 1))
            ctx.ScheduleEventAtMs(at, PowerRealtimeSystem.SystemName, EventKind);
    }

    /// <summary>O mundo entrou no passo fino no meio de uma sombra: a média da hora dá lugar ao instante.</summary>
    internal static void OnFineEntry(WorldState world)
    {
        if (!world.Extraordinary.Enabled || world.Cosmos is null) return;
        var ctx = PowerEmissions.BetweenTicks(world);
        Schedule(world, ctx);
        if (EclipseShade.At(world, world.CurrentDate.TotalMilliseconds) > 0) OnSky(world, ctx);
    }

    /// <summary>A sombra mudou: quem vive do sol passa a render pelo que ela deixa.</summary>
    internal static void OnSky(WorldState world, TickContext ctx)
    {
        foreach (var (state, npc) in world.LivingCarriers())
            if (PowerEnergy.DescriptorOf(world, state)?.Sun is { Eclipse: true } || PowerEffects.FeelsStars(world, state)) PowerEnergy.OnCondition(world, npc);
    }

    // --- a ficha ---

    /// <summary>O que a ficha mostra, ou nulo se o dado não diz nada do céu.</summary>
    internal static PowerSunView? View(WorldState world, Npc npc, ExtraordinaryCarrierState carrier)
    {
        if (PowerEnergy.DescriptorOf(world, carrier) is not { Sun: { } sun } energy) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        var why = new List<string>();
        double height = Height(world, sun, now);
        if (PlayerGround.InsideBuilding(world, npc) is not null) why.Add("indoors");
        if (height == 0) why.Add("night");
        else
        {
            if (height < 0.5) why.Add("low");
            if (Covered(world, sun, now, world.FineTime) > 0) why.Add("eclipse");
            if (Through(world, sun, npc.CurrentLocation) < 1)
                why.Add(WeatherNow.RowAt(world, npc.CurrentLocation)! switch { { Storm: true } => "storm", { Kind: Precipitation.Snow } => "snow", { Kind: Precipitation.Rain } => "rain", _ => "cloud" });
        }
        if (BandOf(world, sun) is { Name: { } name }) why.Add($"star:{name}");
        return new PowerSunView(Math.Round(100 * Yield(world, npc, carrier, energy), 1), why,
            sun.Store is { } store ? Math.Round(StoredMilli(world, carrier, store) / 1000.0, 1) : null, sun.Store?.Max);
    }
}
