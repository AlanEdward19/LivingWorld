using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#1156: o céu muda o que a fonte <c>sun</c> rende: a cor da estrela, a altura do sol, o eclipse e o tempo do dia; e o corpo guarda sol.</summary>
public class PowerSunTests
{
    private const long Minute = 60_000;

    private static string Solar(string sun, string more = "", string effects = "\"attribute.strength:3\"", double start = 0.1, double max = 100_000, int regen = 100) =>
        Power("sol", effects, mode: "Passive", extra: FormattableString.Invariant($"\"Energy\": {{ \"Max\": {max}, \"Start\": {start}, \"Regen\": [\"sun:{regen}\"]{(sun.Length > 0 ? $", \"Sun\": {{ {sun} }}" : "")} }}") + more);

    private static string Star(double k) => FormattableString.Invariant($"\"Origins\": {{ \"Environment\": {{ \"StarK\": {k} }} }}");

    /// <summary>Até a próxima vez que o relógio marcar esta hora.</summary>
    private static void Until(PowerArena a, int hour)
    {
        do a.Clock.Tick(a.World);
        while (a.World.CurrentDate.Hour != hour);
    }

    private static double PerHour(PowerArena a) => PowerEnergy.RatePerHour(a.World, a.Hero, a.State, PowerEnergy.DescriptorOf(a.World, a.State)!);

    private static PowerSunView Sheet(PowerArena a) => PowersView.Of(a.World, a.Ctx, a.Hero).Sun!;

    // --- a cor da estrela ---

    private const string TwoStars = """
        "Stars": [ { "FromK": 2000, "ToK": 4000, "Percent": -50, "Power": 50, "Name": "vermelha" },
                   { "FromK": 5000, "ToK": 6500, "Percent": 200, "Effects": ["combat.resist:all:30"], "Name": "amarela" } ]
        """;

    [Fact]
    public void Two_star_colours_give_the_same_power_different_energy_and_different_effects()
    {
        var red = Of(3, Solar(TwoStars), "sol", block: Star(3200));
        var yellow = Of(3, Solar(TwoStars), "sol", block: Star(5800));
        var white = Of(3, Solar(TwoStars), "sol", block: Star(9000));
        double[] before = [red.Energy, yellow.Energy, white.Energy];
        foreach (var a in (PowerArena[])[red, yellow, white])
        {
            Until(a, 11);
            Until(a, 13);
            Assert.Null(PlayerGround.InsideBuilding(a.World, a.Hero));
        }

        Assert.Equal([-50.0, 200, 100], [PerHour(red), PerHour(yellow), PerHour(white)]);
        Assert.True(red.Energy < before[0] && yellow.Energy > before[1], $"{red.Energy} {yellow.Energy}");
        Assert.Equal([2.0, 3, 3], ((PowerArena[])[red, yellow, white]).Select(a => AttributeMechanic.StrengthMultiplier(a.World, a.Hero)));
        Assert.Contains("combat.resist:all:30", PowerEffects.Of(yellow.World, yellow.State));
        Assert.DoesNotContain("combat.resist:all:30", PowerEffects.Of(red.World, red.State));
        Assert.Contains("star:vermelha", Sheet(red).Why);
        Assert.DoesNotContain(Sheet(white).Why, why => why.StartsWith("star:", StringComparison.Ordinal));
    }

    [Fact]
    public void The_colour_comes_from_the_star_of_the_cosmos_when_the_scenario_declares_none()
    {
        CosmosRules Home(double k) => new() { Home = new HomeSystemRules { Bodies = [], Star = new StarSpec { MassSolar = 1, TempK = k } } };
        var red = Of(3, Solar(TwoStars), "sol", cosmos: Home(3200));
        var yellow = Of(3, Solar(TwoStars), "sol", cosmos: Home(5800));
        Until(red, 13);
        Until(yellow, 13);
        Assert.True(PerHour(red) < 0 && PerHour(yellow) > 0, $"{PerHour(red)} {PerHour(yellow)}");
    }

    [Fact]
    public void A_star_that_sickens_works_through_the_weakness_of_the_scenario_only_in_its_light()
    {
        string power = Solar("\"Stars\": [ { \"FromK\": 2000, \"ToK\": 4000, \"Percent\": -50, \"Sickens\": \"luz-rubra\" } ]", ", \"IntrinsicVulnerabilities\": [\"luz-rubra\"]");
        const string rule = "\"Weaknesses\": [ { \"Type\": \"luz-rubra\", \"CutPercent\": 60, \"HealthPerHour\": 2 } ]";
        PowerArena Under(double k) => Of(3, power, "sol", block: Star(k).Replace("} }", $"}}, {rule} }}"));
        var (sick, well) = (Under(3000), Under(5800));
        foreach (var a in (PowerArena[])[sick, well]) Until(a, 15);
        Assert.Equal(600, PowerWeakness.CutPm(sick.World, sick.State, "sol"));
        Assert.True(sick.Hero.Health < well.Hero.Health, $"{sick.Hero.Health} {well.Hero.Health}");
        Assert.Null(well.State.Runtime?.Weakened);
        Until(sick, 23);
        Assert.Equal(0, PowerWeakness.CutPm(sick.World, sick.State, "sol")); // de noite a luz dela não o alcança
    }

    // --- a altura do sol e a estação ---

    [Fact]
    public void The_sun_yields_by_its_height_so_noon_beats_morning_and_summer_beats_winter()
    {
        var planet = WeatherRules.Default.PlanetOrDefault();
        double At(double day, double hour, double lat = 50) => PlanetAstronomy.SunHeightSin(planet, lat, day, 360, hour / 24);
        Assert.True(At(180, 12) > At(180, 8) && At(180, 8) > 0 && At(180, 0) < 0);
        Assert.True(At(180, 12) > 2 * At(0, 12));
        Assert.True(At(0, 12, -50) > 2 * At(180, 12, -50)); // no sul, ao contrário
        // o sol nasce quando a duração do dia diz
        double half = PlanetAstronomy.DaylightHours(planet, 50, 100, 360) / 2;
        Assert.InRange(At(100, 12 - half), -0.001, 0.001);

        var a = Of(3, Solar("\"Height\": 100"), "sol");
        var rates = new double[24];
        for (int i = 0; i < 24; i++)
        {
            a.Clock.Tick(a.World);
            rates[a.World.CurrentDate.Hour] = a.State.Runtime!.EnergyPerHour;
        }
        Assert.True(rates[12] > rates[9] && rates[9] > 0 && rates[12] < 100, string.Join(' ', rates));
        Assert.Equal(0, rates[1]);
        Assert.Equal(rates[11], rates[12], 9); // a hora vale pelo meio dela: 11h30 e 12h30 são simétricas
    }

    // --- o tempo do dia ---

    [Fact]
    public void A_stormy_day_yields_less_than_rain_and_rain_less_than_a_clear_day_at_the_same_hour()
    {
        var a = Of(3, Solar("\"Weather\": { \"Rain\": 40, \"Snow\": 30, \"Storm\": 10 }"), "sol", climate: ClimateRules.Default);
        Until(a, 1);
        Until(a, 12);
        double Under(Precipitation kind, bool storm)
        {
            foreach (var region in a.World.Weather!.Regions) (region.Kind, region.Storm) = (kind, storm);
            return PerHour(a);
        }

        Assert.NotEmpty(a.World.Weather!.Regions);
        Assert.Equal([100.0, 40, 30, 10], [Under(Precipitation.None, false), Under(Precipitation.Rain, false), Under(Precipitation.Snow, false), Under(Precipitation.Rain, true)]);
        Assert.Contains("storm", Sheet(a).Why);
        Assert.Equal(10, Sheet(a).Percent);
    }

    // --- o eclipse ---

    /// <summary>Uma lua grande e um plano inclinado o bastante para a sombra passar por aqui cedo, de dia.</summary>
    private static readonly Lazy<(CosmosRules Rules, ClimateRules Climate, long FromMs, long ToMs)> Total = new(() =>
    {
        // a lua nova cai ao meio-dia do quarto dia
        var planet = WeatherRules.Default.PlanetOrDefault();
        var climate = ClimateRules.Default with
        {
            Weather = WeatherRules.Default with { Planet = planet with { Moon = planet.Moon! with { PhaseAtEpoch = 1 - 3.5 / planet.Moon.SynodicPeriodDays } } },
        };
        for (double tilt = 0; tilt <= 1.2; tilt += 0.1)
            for (int node = 0; node < 360; node += 30)
            {
                var quiet = new CosmosEventRules
                {
                    Impacts = new ImpactRules { PerYearAbove1Kt = 0 },
                    Storms = new SolarStormRules { PerYear = 0 },
                    Supernovae = new SupernovaRules { PerCentury = 0 },
                    Ends = new WorldEndRules { PerCentury = 0 },
                };
                var home = new HomeSystemRules { Bodies = [] };
                var rules = new CosmosRules { Home = home with { World = home.World with { MoonRadiusKm = 3000, MoonEccentricity = 0, MoonInclinationDeg = tilt, MoonNodeDeg = node } }, Events = quiet };
                var (world, _) = Simulation.Scenarios.ScenarioRunner.Create(3, 40, initialPopulation: 4, climateRules: climate);
                world.UseCosmos(rules);
                for (long at = 48 * WorldMillis.PerHour; at < 6 * 24 * WorldMillis.PerHour; at += 5 * Minute)
                {
                    if (at / WorldMillis.PerHour % 24 is < 9 or > 14 || EclipseShade.At(world, at) < 1) continue;
                    long from = at, to = at;
                    while (EclipseShade.At(world, from - 1) >= 1) from--;
                    while (EclipseShade.At(world, to) >= 1) to++;
                    if (to - from > 4 * Minute) return (rules, climate, from, to);
                }
            }
        throw new InvalidOperationException("nenhuma lua deu um eclipse total aqui");
    });

    [Fact]
    [Trait("Speed", "Slow")]
    public void In_a_total_eclipse_the_energy_stops_rising_and_rises_again_at_the_instant_of_the_sky()
    {
        var (rules, climate, from, to) = Total.Value;
        var fine = Of(3, Solar("\"Eclipse\": true"), "sol", climate: climate, cosmos: rules, rules: r => r with { Time = r.Time with { FineDecisions = true } });
        var hourly = Of(3, Solar("\"Eclipse\": true"), "sol", climate: climate, cosmos: rules);
        var blind = Of(3, Solar(""), "sol", climate: climate, cosmos: rules);
        long start = from - from % WorldMillis.PerHour - 3 * WorldMillis.PerHour, end = start + 7 * WorldMillis.PerHour;
        foreach (var a in (PowerArena[])[fine, hourly, blind])
        {
            var street = a.Hero.CurrentLocation;
            while (a.World.CurrentDate.TotalMilliseconds < start) a.Clock.Tick(a.World);
            Players.PlayerControlTests.Place(a.World, a.Hero, street); // os dias o levaram para dentro de casa
        }
        double[] before = [fine.Energy, hourly.Energy, blind.Energy];

        double atDark = 0, atLight = 0, partial = 0, whole = 0;
        for (long now = start; now < end;)
        {
            fine.Clock.Tick(fine.World, (int)Minute);
            now = fine.World.CurrentDate.TotalMilliseconds;
            Assert.True(PlayerGround.InsideBuilding(fine.World, fine.Hero) is null);
            double rate = fine.State.Runtime!.EnergyPerHour;
            if (now - Minute < from && now >= from) atDark = fine.Energy;
            if (now >= from && now < to)
            {
                Assert.Equal(0, rate);
                Assert.Contains("eclipse", Sheet(fine).Why);
            }
            if (now - Minute < to && now >= to) { atLight = fine.Energy; Assert.True(rate > 0); }
            if (now < from && EclipseShade.At(fine.World, now) is > 0.2 and < 0.8) partial = rate;
            whole = Math.Max(whole, rate);
        }
        while (hourly.World.CurrentDate.TotalMilliseconds < end) hourly.Clock.Tick(hourly.World);
        while (blind.World.CurrentDate.TotalMilliseconds < end) blind.Clock.Tick(blind.World);

        Assert.Equal(atDark, atLight, 2);
        Assert.InRange(partial, 1, whole - 1); // a fração coberta, não tudo ou nada
        double lost = (blind.Energy - before[2]) - (fine.Energy - before[0]);
        Assert.InRange(lost, 100 * (to - from) / (double)WorldMillis.PerHour, 400);
        Assert.InRange(hourly.Energy - before[1] - (fine.Energy - before[0]), -3, 3); // de hora em hora, a mesma energia (o tick de um minuto atrasa cada degrau)
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_shadow_in_the_middle_of_an_hour_survives_saving_and_opening_the_world()
    {
        var (rules, climate, from, to) = Total.Value;
        var a = Of(3, Solar("\"Eclipse\": true"), "sol", climate: climate, cosmos: rules, rules: r => r with { Time = r.Time with { FineDecisions = true } });
        while (a.World.CurrentDate.TotalMilliseconds + WorldMillis.PerHour <= from) a.Clock.Tick(a.World);
        while (a.World.CurrentDate.TotalMilliseconds < from - 2 * Minute) a.Clock.Tick(a.World, (int)Minute);
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(reopened));
        while (a.World.CurrentDate.TotalMilliseconds < to + 2 * Minute)
        {
            a.Clock.Tick(a.World, (int)Minute);
            a.Clock.Tick(reopened, (int)Minute);
        }
        Assert.Equal(PowerEnergy.NowMilli(a.World, a.State), PowerEnergy.NowMilli(reopened, reopened.CarrierOf(a.Hero.Id)!));
    }

    // --- o que a energia alimenta ---

    [Fact]
    public void The_strength_falls_with_the_reserve_below_the_limit_and_comes_back_with_it()
    {
        string power = Solar("", start: 1, max: 100, regen: 10).Replace("\"Max\"", "\"WeakBelow\": 50, \"Max\"");
        var a = Of(3, power, "sol");
        double Strength() => AttributeMechanic.StrengthMultiplier(a.World, a.Hero);
        Assert.Equal(3, Strength());
        PowerEnergy.Add(a.World, a.Ctx, a.Hero, -50);
        Assert.Equal(3, Strength());
        PowerEnergy.Add(a.World, a.Ctx, a.Hero, -25);
        Assert.Equal(2, Strength(), 6);
        PowerEnergy.Add(a.World, a.Ctx, a.Hero, -25);
        Assert.Equal(1, Strength());
        Until(a, 6);
        Until(a, 12);
        Assert.True(Strength() > 2, $"{Strength()} com {a.Energy}");
    }

    [Fact]
    public void The_healing_and_the_flight_end_with_the_energy_of_the_sun()
    {
        string Healing(double start) => Solar("", effects: "\"npc.health:8\"", start: start, max: 1000).Replace("\"Max\"", "\"WeakBelow\": 50, \"Max\"");
        double Healed(double start)
        {
            var a = Of(3, Healing(start), "sol", block: Star(5800));
            Until(a, 19); // sem sol até de manhã
            PowerEnergy.Add(a.World, a.Ctx, a.Hero, start * 1000 - a.Energy);
            a.Hero.SetHealth(20);
            for (int i = 0; i < 6; i++) a.Clock.Tick(a.World);
            return a.Hero.Health - 20;
        }
        double full = Healed(1), half = Healed(0.25), none = Healed(0);
        Assert.True(full > half && half > none, $"{full} {half} {none}");

        var flyer = Of(3, Power("sol", "\"movement.ascend:30:10\"", mode: "Active", costs: "\"energy.spend:1\"",
            extra: "\"Energy\": { \"Max\": 100, \"Regen\": [\"sun:100\"], \"WeakBelow\": 50 }"), "sol");
        PowerEnergy.Add(flyer.World, flyer.Ctx, flyer.Hero, -100);
        Assert.False(flyer.Service.UsePower(flyer.World, "alan", "sol", null, null, null, 20).IsSuccess);
    }

    // --- o sol guardado ---

    [Fact]
    public void Who_spent_long_in_the_sun_lasts_longer_without_it()
    {
        string Body(double start) => FormattableString.Invariant($"\"Store\": {{ \"Max\": 500, \"Keep\": 1, \"PerHour\": 5, \"Start\": {start} }}");
        var old = Of(3, Solar(Body(1), start: 0, max: 5000), "sol");
        var young = Of(3, Solar(Body(0), start: 0, max: 5000), "sol");
        foreach (var a in (PowerArena[])[old, young])
        {
            Until(a, 19);
            PowerEnergy.Add(a.World, a.Ctx, a.Hero, -5000);
        }
        double[] had = [Sheet(old).Stored!.Value, Sheet(young).Stored!.Value];
        for (int i = 0; i < 8; i++)
        {
            old.Clock.Tick(old.World);
            young.Clock.Tick(young.World);
        }

        Assert.Equal(40, old.Energy, 1);
        Assert.Equal(had[0] - 40, Sheet(old).Stored!.Value, 1); // o que voltou à reserva saiu do corpo
        Assert.True(young.Energy < old.Energy && had[1] < had[0]);
        Assert.Equal(500, Sheet(old).StoredMax);
    }

    [Fact]
    public void Through_the_night_the_body_gives_back_only_until_the_reserve_is_full_and_stores_again_at_dawn()
    {
        var a = Of(3, Solar("\"Store\": { \"Max\": 100, \"Keep\": 10, \"PerHour\": 8, \"Start\": 1 }", start: 1, max: 24), "sol");
        Until(a, 19);
        PowerEnergy.Add(a.World, a.Ctx, a.Hero, -24);
        for (int i = 0; i < 3; i++) a.Clock.Tick(a.World);
        Assert.Equal((24, 76), (a.Energy, Sheet(a).Stored!.Value));
        Until(a, 5);
        Assert.Equal((24, 76), (a.Energy, Sheet(a).Stored!.Value)); // cheia a reserva, o guardado espera
        Until(a, 10);
        Assert.Equal((24, 100), (a.Energy, Sheet(a).Stored!.Value));
    }

    [Fact]
    public void The_body_stores_part_of_the_sun_and_never_gives_back_more_than_it_has()
    {
        var a = Of(3, Solar("\"Store\": { \"Max\": 30, \"Keep\": 10, \"PerHour\": 8 }", start: 0, max: 5000), "sol");
        Until(a, 6);
        Until(a, 9);
        double stored = Sheet(a).Stored!.Value, energy = a.Energy;
        Assert.Equal(30, stored, 1); // três horas a 100, 10% de cada, sem tirar da reserva
        Until(a, 18);
        Assert.Equal(30, Sheet(a).Stored);
        double dusk = a.Energy;
        Assert.True(dusk > energy + 899, $"{energy} {dusk}");
        PowerEnergy.Add(a.World, a.Ctx, a.Hero, -5000);
        for (int i = 0; i < 9; i++) a.Clock.Tick(a.World);
        Assert.Equal(30, a.Energy, 1);
        Assert.Equal(0, Sheet(a).Stored!.Value, 1);
    }

    [Fact]
    public void Flying_high_gets_more_of_the_sun_where_the_data_says_altitude_counts()
    {
        const string sun = "\"PerKm\": 100";
        var a = Of(3, Power("sol", "\"movement.ascend:300:100\"", extra: $"\"Energy\": {{ \"Max\": 1000, \"Start\": 0.5, \"Regen\": [\"sun:100\"], \"Sun\": {{ {sun} }} }}"), "sol");
        Until(a, 12);
        double ground = PerHour(a);
        Assert.True(a.Service.UsePower(a.World, "alan", "sol", null, null, null, 300).IsSuccess);
        Assert.Equal(1.3, a.State.Runtime!.EnergyPerHour / ground, 6);
    }

    // --- o NPC ---

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_npc_who_lives_off_the_sun_goes_out_when_it_yields_and_stays_until_full()
    {
        int sunny = 0, usual = 0, worlds = 0;
        for (ulong seed = 1; seed <= 6; seed++)
        {
            // o mesmo poder, com e sem o bloco: só quem sente o céu sai atrás dele
            var seeks = Of(seed, Solar("\"Height\": 100", start: 0.05, max: 1500), "sol", player: false);
            var never = Of(seed, Solar("", start: 0.05, max: 1500), "sol", player: false);
            int Hours(PowerArena a)
            {
                int hours = 0;
                for (int i = 0; i < 10 * 24; i++)
                {
                    a.Clock.Tick(a.World);
                    if (a.World.CurrentDate.Hour is > 8 and < 16 && PlayerGround.InsideBuilding(a.World, a.Hero) is null) hours++;
                }
                return hours;
            }
            sunny += Hours(seeks);
            usual += Hours(never);
            worlds++;
        }
        Assert.True(sunny > usual, $"{sunny} contra {usual} horas ao sol em {worlds} vilas");
    }

    [Fact]
    public void The_npc_waits_for_the_high_sun_and_for_the_weather_to_open_and_shuns_the_star_that_drains_him()
    {
        const string cloudy = "\"Height\": 100, \"Weather\": { \"Storm\": 10 }";
        var a = Of(3, Solar(cloudy, start: 0.3), "sol", player: false, climate: ClimateRules.Default);
        Until(a, 1);
        void Sky(bool storm)
        {
            foreach (var region in a.World.Weather!.Regions) (region.Kind, region.Storm) = (Precipitation.None, storm);
        }
        CellCoord? At(int hour, bool storm)
        {
            Until(a, hour);
            Sky(storm);
            return PowerSunSeeking.Spot(a.World, a.Hero);
        }

        Assert.NotNull(At(12, storm: false));
        Assert.Null(At(12, storm: true));
        Assert.Null(At(2, storm: false));
        PowerEnergy.Add(a.World, a.Ctx, a.Hero, 1_000_000);
        Assert.Null(At(12, storm: false)); // cheio, nada a buscar

        var red = Of(3, Solar(TwoStars, start: 0.1), "sol", player: false, block: Star(3000));
        Until(red, 12);
        Assert.Equal(red.World.FindHousehold(red.Hero.Household!.Value)!.Location, PowerSunSeeking.Spot(red.World, red.Hero));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_npc_climbs_to_the_higher_ground_only_where_altitude_yields()
    {
        double Height(string sun)
        {
            var (world, _) = Economy.Mining.MountainVillage.Load();
            var a = Of(3, Solar(sun, start: 0.05), "sol", player: false, climate: ClimateRules.Default);
            var data = a.World.Extraordinary;
            var npc = world.Npcs.Where(n => n.IsAlive && n.Household is not null).OrderBy(n => n.Id.Value).First();
            var energy = data.Descriptors[0].Energy!.Sun!;
            var spot = PowerSunSeeking.Best(world, npc, energy, world.CurrentDate.TotalMilliseconds - world.CurrentDate.Hour * WorldMillis.PerHour + 12 * WorldMillis.PerHour)!.Value;
            return world.Map.Geology!.ElevationM(spot);
        }
        double high = Height("\"PerKm\": 1000"), near = Height("\"Height\": 10");
        Assert.True(high > near + 1, $"{high} m contra {near} m");
    }

    // --- sem os campos novos ---

    [Fact]
    public void Without_the_block_the_sun_yields_as_before_and_nothing_new_is_written()
    {
        var a = Of(3, Solar(""), "sol", climate: ClimateRules.Default);
        for (int i = 0; i < 30; i++)
        {
            a.Clock.Tick(a.World);
            foreach (var region in a.World.Weather!.Regions) region.Storm = true;
            bool day = a.World.CurrentDate.Hour is >= 6 and < 18 && PlayerGround.InsideBuilding(a.World, a.Hero) is null;
            Assert.Equal(day ? 100 : 0, PerHour(a));
        }
        string json = WorldSnapshot.Serialize(a.World);
        foreach (string field in (string[])["\"Sun\"", "SunMilli", "SunPerHour", "WeakBelow", "StarK"]) Assert.DoesNotContain(field, json, StringComparison.Ordinal);
        Assert.Null(PowersView.Of(a.World, a.Ctx, a.Hero).Sun);
    }

    [Fact]
    public void A_world_with_the_block_reopens_with_the_same_hash()
    {
        var a = Of(3, Solar(TwoStars + ", \"Height\": 80, \"Eclipse\": true, \"Weather\": { \"Rain\": 50 }, \"PerKm\": 10, \"Store\": { \"Max\": 50, \"Keep\": 10, \"PerHour\": 1 }"), "sol",
            block: Star(5800), climate: ClimateRules.Default);
        a.Clock.Run(a.World, 20);
        Assert.NotNull(a.State.Runtime!.SunMilli);
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(reopened));
        a.Clock.Run(a.World, 20);
        a.Clock.Run(reopened, 20);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(reopened));
    }

    [Theory]
    [InlineData("\"Brilho\": 1", "Energy.Sun.Brilho")]
    [InlineData("\"Height\": 101", "Energy.Sun.Height")]
    [InlineData("\"Eclipse\": 1", "Energy.Sun.Eclipse")]
    [InlineData("\"Stars\": []", "Energy.Sun.Stars")]
    [InlineData("\"Stars\": [{ \"FromK\": 5000, \"ToK\": 4000 }]", "Energy.Sun.Stars[0].ToK")]
    [InlineData("\"Stars\": [{ \"ToK\": 4000 }, { \"FromK\": 3000 }]", "Energy.Sun.Stars[1].FromK")]
    [InlineData("\"Stars\": [{ \"Effects\": [\"npc.health:5\"] }]", "Energy.Sun.Stars[0].Effects")]
    [InlineData("\"Stars\": [{ \"Sickens\": \"nada\" }]", "Energy.Sun.Stars[0].Sickens")]
    [InlineData("\"Weather\": { \"Storm\": 120 }", "Energy.Sun.Weather.Storm")]
    [InlineData("\"Store\": { \"Max\": 10 }", "Energy.Sun.Store.Keep")]
    public void A_bad_field_refuses_the_scenario_and_names_it(string sun, string field) =>
        Assert.Contains($"Extraordinary.Descriptors[sol].{field}", LoadError(Solar(sun)));

    [Fact]
    public void The_sun_block_without_a_sun_source_is_refused() =>
        Assert.Contains("Energy.Sun", LoadError(Solar("\"Height\": 10").Replace("sun:100", "base:1")));
}
