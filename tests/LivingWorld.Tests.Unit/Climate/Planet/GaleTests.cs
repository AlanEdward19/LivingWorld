using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Economy.Relief;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.Climate.Planet;

/// <summary>#317: no vendaval as pessoas largam a rua, e quem fica nela pode se ferir. Para o primeiro vendaval vir logo, a vila fica
/// numa costa de furacões e o planeta tem cinco vezes as tempestades da Terra; a conta do vento, a do caminho e a do abrigo são as de sempre.</summary>
public sealed class GaleTests
{
    private sealed class Log : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private sealed record Village(WorldState World, WorldClock Clock, Log Log, long End, double Wind);

    /// <summary>A vila uma hora antes do primeiro vendaval que chega entre 9 h e 15 h e ainda cresce por 6 h; <paramref name="gale"/> nulo = sem a regra.</summary>
    private static Village BeforeTheGale(string? gale, int hoursBefore = 1, int from = 9, int to = 15)
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!;
        root["Seed"] = 7;
        root["Multiverse"] = new JsonObject(); // para a linha do tempo filha
        root["Dearth"] = new JsonObject { ["Kitchen"] = new JsonObject(), ["Theft"] = new JsonObject() }; // a vila comida, e não a que passa fome: o menu não traz mais o socorro (#1197, #1211)
        root.AsObject().Remove("Hearth"); // #189: a vila de antes da lenha; com ela a rua também está vazia quando o vento chega, mas outra pessoa ainda anda para casa na hora anterior
        root["Climate"]!["Weather"]!["LatitudeDeg"] = 21;
        var planet = root["Climate"]!["Weather"]!["Planet"]!;
        planet["Tectonics"]!["SiteLongitudeDeg"] = 120;
        planet["Atmosphere"] = new JsonObject
        {
            ["Storms"] = new JsonObject { ["TropicalSeedsPerDay"] = 0.5, ["Gale"] = gale is null ? null : JsonNode.Parse(gale) },
        };
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        var (weather, site) = (PlanetClimates.Of(world)!.WeatherFor(world.Calendar), world.ClimateRules.Weather!.Site!);
        var winds = PlanetStorms.WindsFrom(weather, site, 0, (int)(3 * world.Calendar.HoursPerYear) + 7, 17.2);
        Assert.NotNull(winds);
        double Wind(long hour) => winds[hour];
        long at = world.CurrentDate.TotalHours + 48;
        while (Wind(at) < 17.2 || Wind(at - 1) >= 17.2 || Wind(at + 6) < 19 || at % 24 < from || at % 24 > to) Assert.True(++at < 3 * world.Calendar.HoursPerYear, "nenhum vendaval em 3 anos");
        var log = new Log();
        var clock = new WorldClock(loaded.Value.Clock.Systems, loaded.Value.Clock.MaxIterationsPerTick, log);
        clock.Run(world, at - hoursBefore - world.CurrentDate.TotalHours);
        log.Events.Clear(); // os vendavais de antes, que chegaram noutra hora
        long end = at;
        while (Wind(end) >= 17.2) end++;
        return new Village(world, clock, log, end, Wind(at));
    }

    private static int InTheOpen(WorldState world) => world.AliveNpcIndex.Alive.Count(n => Gales.InTheOpen(world, n));

    [Fact]
    public void When_the_gale_arrives_everyone_leaves_the_street_and_goes_back_when_it_ends()
    {
        var v = BeforeTheGale("{}");
        int before = InTheOpen(v.World);
        Assert.True(before >= 10, $"{before} na rua antes");
        Assert.Equal(0, Gales.WindNow(v.World));

        v.Clock.Run(v.World, 1);
        Assert.Equal(v.Wind, Gales.WindNow(v.World));
        int during = InTheOpen(v.World);
        Assert.True(during <= before / 10, $"{during} de {before} ainda na rua");
        var began = Assert.Single(v.Log.Events, e => e.Kind == WorldEventKind.GaleBegan);
        Assert.InRange(int.Parse(began.Payload.Split('|')[1], System.Globalization.CultureInfo.InvariantCulture), 10, v.World.AliveNpcIndex.Alive.Count);

        while (Gales.WindNow(v.World) > 0) { Assert.True(InTheOpen(v.World) <= before / 10); v.Clock.Run(v.World, 1); }
        int most = 0;
        for (int h = 0; h < 24; h++) { v.Clock.Run(v.World, 1); most = Math.Max(most, InTheOpen(v.World)); }
        Assert.True(most >= 10, $"no dia seguinte, no máximo {most} na rua");
    }

    /// <summary>No relógio do jogador (minuto a minuto) a corrida se vê: a rua cheia, gente a caminho, a rua vazia poucos minutos depois.</summary>
    [Fact]
    public void On_the_players_clock_people_are_seen_running_for_shelter()
    {
        var v = BeforeTheGale("{}");
        const int Minute = 60_000;
        for (int m = 0; m < 59; m++) v.Clock.Tick(v.World, Minute);
        int before = InTheOpen(v.World);
        Assert.True(before >= 10, $"{before} na rua um minuto antes");
        int walking = 0, minutes = 0;
        do
        {
            v.Clock.Tick(v.World, Minute);
            walking = Math.Max(walking, v.World.AliveNpcIndex.Alive.Count(n => n.CurrentAction == ActionType.Travel));
        }
        while (InTheOpen(v.World) > before / 10 && ++minutes < 60);
        Assert.True(walking >= before / 2, $"{walking} a caminho");
        Assert.InRange(minutes, 1, 20);
    }

    [Fact]
    public void Without_the_rule_the_same_wind_moves_nobody()
    {
        var v = BeforeTheGale(null);
        v.Clock.Run(v.World, 1);
        Assert.Equal(0, Gales.WindNow(v.World));
        Assert.True(InTheOpen(v.World) >= 10);
        Assert.DoesNotContain(v.Log.Events, e => e.Kind is WorldEventKind.GaleBegan or WorldEventKind.GaleInjury);
    }

    /// <summary>Quem não sai da rua (aqui, por ordem de fora) se fere; quem está debaixo de teto, não. Fraco demais, morre do vendaval.</summary>
    [Fact]
    public void Whoever_stays_in_the_street_is_hurt()
    {
        var v = BeforeTheGale("""{ "HurtMs": 17.2, "HurtPerHourPerMs": 1 }""");
        var outside = v.World.AliveNpcIndex.Alive.Where(n => !n.IsAway
            && v.World.LifeStageRules.LifeStageOf(n.AgeYears(v.World.CurrentDate)) == LifeStage.Child).Take(2).ToList(); // criança não sai sozinha na folga; o adulto à toa voltaria para casa
        foreach (var npc in outside)
        {
            var street = npc.CurrentLocation;
            while (BuildingGroundIndex.Covered(v.World, street)) street = new CellCoord(street.X + 1, street.Y);
            npc.ExitBuilding();
            npc.MoveTo(street, v.World.CurrentDate.TotalHours);
            Assert.True(npc.Incarnate($"fora-{npc.Id.Value}").IsSuccess); // conduzida de verdade: sem isso ela acorda, decide e pode voltar para casa
            npc.SetControlledAction(ActionType.Idle);
        }
        v.Clock.Run(v.World, 1);
        Assert.DoesNotContain(v.Log.Events, e => e.Kind == WorldEventKind.GaleInjury); // a hora de correr
        outside[0].SetHealth(80);
        outside[1].SetHealth(5);
        while (Gales.WindNow(v.World) > 0) v.Clock.Run(v.World, 1);

        var hurt = v.Log.Events.Where(e => e.Kind == WorldEventKind.GaleInjury).Select(e => long.Parse(e.Payload.Split('|')[0], System.Globalization.CultureInfo.InvariantCulture)).ToHashSet();
        Assert.Contains(outside[0].Id.Value, hurt);
        Assert.True(outside[0].Health < 80);
        Assert.False(outside[1].IsAlive);
        Assert.Contains(v.Log.Events, e => e.Kind == WorldEventKind.Death && e.Payload.Contains("vendaval", StringComparison.Ordinal));
        Assert.True(hurt.Count <= 5, $"{hurt.Count} feridos: quem se abrigou não se fere");
    }

    /// <summary>Quem o vendaval pega no caminho ou no canteiro segue de onde o corpo está: do começo ao fim dele, minuto a minuto, ninguém que
    /// estava na rua anda mais do que o passo permite. Antes a pessoa saltava para a origem da ida, ou chegava ao abrigo no mesmo instante.</summary>
    [Fact]
    public void Nobody_caught_on_the_way_jumps()
    {
        var v = BeforeTheGale("{}");
        var jumps = new List<string>();
        int atStart = CaughtAtTheHour(v.World, v.Clock, jumps, begins: true);
        while (v.World.CurrentDate.TotalHours < v.End - 1) v.Clock.Run(v.World, 1);
        int atEnd = CaughtAtTheHour(v.World, v.Clock, jumps, begins: false);
        Assert.True(atStart >= 5 && atEnd >= 5, $"largaram a ida no meio: {atStart} no começo, {atEnd} no fim");
        Assert.True(jumps.Count == 0, $"{jumps.Count} saltos: {string.Join("; ", jumps.Take(8))}");
    }

    /// <summary>De hora cheia: 12 s antes da próxima, quarenta pessoas saem para longe; dali em diante, de 2 em 2 s por 10 min, mede o passo de quem está na rua.</summary>
    private static int CaughtAtTheHour(WorldState world, WorldClock clock, List<string> jumps, bool begins)
    {
        const int Step = 2_000;
        const double MaxMps = 3; // ninguém anda a isto
        for (int m = 0; m < 59; m++) clock.Tick(world, 60_000);
        for (int s = 0; s < 48; s += 2) clock.Tick(world, Step);
        double Far(Npc n, Workplace w) => Math.Pow(w.Location.X - n.CurrentLocation.X, 2) + Math.Pow(w.Location.Y - n.CurrentLocation.Y, 2);
        foreach (var npc in world.AliveNpcIndex.Alive.Where(n => n.Employer is not null && n.CurrentAction != ActionType.Travel && !n.IsAway && n.BodyTask is null).Take(40).ToList())
        {
            npc.Hire(world.Workplaces.MaxBy(w => (Far(npc, w), -w.Id.Value))!.Id);
            BehaviorDecisionSystem.GoToWorkNow(world, new TickContext(world, world.Rng, world.Scheduler), npc);
        }

        var last = new Dictionary<long, (CellCoord Pose, bool Outside, CellCoord? To)>();
        int caught = 0;
        for (int s = 0; s < 600; s += 2)
        {
            clock.Tick(world, Step);
            if (world.CurrentDate.MillisecondOfHour == 0) Assert.Equal(begins, Gales.WindNow(world) > 0);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                var pose = PlayerGround.PoseOf(world, npc);
                if (npc.CarriedBy is { } arms) // #201: a do colo não anda: está onde está quem a leva, e é o passo dele que se mede
                {
                    var who = world.FindNpc(new NpcId(arms))!;
                    Assert.True(PlayerGround.PoseOf(world, who) == pose, $"{s} s, {npc.Id} {npc.CurrentAction} {npc.CurrentLocation} {npc.Interior} pose {pose}; quem leva {who.CurrentAction} {who.CurrentLocation} {who.Interior} pose {PlayerGround.PoseOf(world, who)}");
                    last.Remove(npc.Id.Value);
                    continue;
                }

                if (last.TryGetValue(npc.Id.Value, out var was) && was.Outside)
                {
                    double Meters(CellCoord to) => Math.Sqrt(Math.Pow(to.X - was.Pose.X, 2) + Math.Pow(to.Y - was.Pose.Y, 2)) * WorldScale.CellMeters;
                    double meters = Meters(pose);
                    bool arrived = was.To is { } to && npc.CurrentLocation == to // a porta e, dela, o lugar no piso
                        || npc.Interior is not null && Meters(npc.CurrentLocation) <= MaxMps * Step / 1000; // ou outra porta a um passo de onde o corpo estava
                    if (world.CurrentDate.MillisecondOfHour == 0 && was.To is not null && !arrived && npc.TravelLegTo != was.To) caught++;
                    if (!arrived && meters > MaxMps * Step / 1000) jumps.Add($"{(begins ? "começo" : "fim")} {s} s, pessoa {npc.Id.Value} ({npc.CurrentAction}): {meters:F0} m");
                }
                last[npc.Id.Value] = (pose, npc.ControllerId is null && Gales.InTheOpen(world, npc), npc.CurrentAction == ActionType.Travel ? npc.TravelLegTo : null);
            }
        }
        return caught;
    }

    /// <summary>A oficina que abriga muita gente a recebe espalhada pelo piso, não numa célula só.</summary>
    [Fact]
    public void A_full_shelter_spreads_the_people_over_its_floor()
    {
        var v = BeforeTheGale("""{ "HomeWalkMinutes": 0 }""");
        for (int m = 0; m < 59; m++) v.Clock.Tick(v.World, 60_000);
        var smithy = v.World.Workplaces.First(w => !WorkStands.IsField(w)).Location;
        var street = smithy;
        while (BuildingGroundIndex.Covered(v.World, street)) street = new CellCoord(street.X + 1, street.Y);
        foreach (var npc in v.World.AliveNpcIndex.Alive.Where(n => !n.IsAway && n.CurrentAction != ActionType.Travel).Take(16).ToList())
        {
            npc.ExitBuilding();
            npc.SetCurrentActionAtMs(ActionType.Idle, v.World.CurrentDate.TotalMilliseconds);
            npc.MoveTo(street, v.World.CurrentDate.TotalHours);
        }
        for (int m = 0; m < 10; m++) v.Clock.Tick(v.World, 60_000);
        var inShelter = v.World.AliveNpcIndex.Alive.Where(n => n.CurrentLocation == smithy && n.CurrentAction != ActionType.Travel).ToList();
        Assert.True(inShelter.Count >= 12, $"só {inShelter.Count} na oficina");
        int crowd = inShelter.GroupBy(n => (n.Interior?.Building, n.Interior?.Floor, n.Interior?.LocalCell)).Max(g => g.Count());
        Assert.True(crowd == 1, $"{crowd} de {inShelter.Count} na mesma célula");
    }

    /// <summary>A criança ou o doente de cama à beira de morrer numa casa sem nada na despensa: um adulto dela sai no vendaval, os outros ficam, e quem
    /// espera por ele também.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Someone_goes_out_for_a_starving_child_or_for_the_sick(bool thirst, bool sick)
    {
        var v = BeforeTheGale("{}");
        v.Clock.Run(v.World, 2);
        long now = v.World.CurrentDate.TotalHours;
        bool Child(Npc n) => v.World.LifeStageRules.LifeStageOf(n.AgeYears(v.World.CurrentDate)) == LifeStage.Child;
        var home = v.World.Households.First(h => h.Members.Select(m => v.World.FindNpc(m)!) is var all && (sick || all.Any(Child))
            && all.Count(n => !Child(n) && n.Wallet.Amount >= 1 && Gales.Shelters(v.World, n, now)) >= (sick ? 3 : 2));
        var members = home.Members.Select(m => v.World.FindNpc(m)!).ToList();
        var resource = new ResourceType(thirst ? v.World.EconomyRules.WaterResourceId : v.World.EconomyRules.FoodResourceId);
        var waits = sick ? members.First(n => !Child(n)) : members.First(Child);
        if (sick) v.World.AddInfection(new Infection(waits.Id, 1, now + 500) { Symptomatic = true, Bedridden = true });
        if (thirst) waits.SetThirst(3, now); else waits.SetHunger(3, now);
        home.Deposit(resource, 1);
        Assert.All(members.Where(n => n != waits), n => Assert.True(Gales.Shelters(v.World, n, now))); // há na despensa: ninguém sai por ele
        Assert.True(home.Withdraw(resource, home.Stock[resource]).IsSuccess);
        var first = Assert.Single(members, n => !Gales.Shelters(v.World, n, now));
        CourtCustody.Put(v.World, first, LivingWorld.Simulation.Crime.CustodyKind.Sentence, 0, first.CurrentLocation, null, now); // #165: preso, não sai por ninguém: vai outro
        Assert.NotEqual(first, Assert.Single(members, n => !Gales.Shelters(v.World, n, now)));
        v.World.Crime!.Court!.Custody.Clear();
        var goes = Assert.Single(members, n => !Gales.Shelters(v.World, n, now));
        if (goes.CurrentAction == ActionType.Sleep) goes.SetCurrentActionAtMs(ActionType.Idle, v.World.CurrentDate.TotalMilliseconds); // #149: no inverno o turno já acabou e ele cochila; aqui se prova a saída, não o sono
        bool left = false;
        for (int m = 0; m < 120 && !left; m++)
        {
            v.Clock.Tick(v.World, 60_000);
            Assert.DoesNotContain(members, n => n != goes && n.IsAlive && Gales.Shelters(v.World, n, v.World.CurrentDate.TotalHours) && Gales.InTheOpen(v.World, n));
            left = goes.CurrentAction == ActionType.Travel;
        }
        Assert.True(left, $"{goes.Id.Value} não saiu: {goes.CurrentAction}");
    }

    /// <summary>Na carestia: ninguém tem comida nem moeda, e o celeiro serve. Uma casa com uma criança que não vai só, todos nela, sem fome nem sede.</summary>
    private static (Household Home, Npc Child, Workplace Farm) Dearth(WorldState world)
    {
        long now = world.CurrentDate.TotalHours;
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        world.UseDearth(DearthRules.Default);
        world.Invention?.Carried.Clear();
        foreach (var home in world.Households)
        {
            foreach (var (resource, units) in home.Stock.ToList()) if (resource != water && units > 0) home.Withdraw(resource, units);
            foreach (var id in home.Members) if (world.FindNpc(id) is { } m && m.Wallet.Amount > 0) m.TryDebitWallet(m.Wallet);
        }
        var farm = world.Workplaces.OrderBy(w => w.Id.Value).First(w => w.LocationType.Id == CropSystem.DefaultFarmLocationTypeId && world.FindCropAt(w.Location) is not null);
        world.FindCropAt(farm.Location)!.StoreBarn(200_000);
        DearthKitchen.Open(world, farm, rationing: true, 200_000, seedMissing: 0, days: 100);
        bool Waits(Npc n) => world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Child && !DearthKitchen.CanGo(world, n);
        var house = world.Households.OrderBy(h => h.Id.Value).First(h => !h.IsHomeless && h.City == farm.City && h.Location != farm.Location
            && h.Members.Select(m => world.FindNpc(m)!) is var all && all.Any(Waits) && all.Count(n => DearthKitchen.CanGo(world, n)) >= 2);
        house.Deposit(water, 100);
        foreach (var m in house.Members.Select(id => world.FindNpc(id)!))
        {
            m.ExitBuilding();
            m.MoveTo(house.Location, now);
            m.SetCurrentAction(ActionType.Idle, now);
            m.SetHunger(95, now);
            m.SetThirst(100, now);
            m.SetSleep(100, now);
        }
        return (house, house.Members.Select(m => world.FindNpc(m)!).First(Waits), farm);
    }

    /// <summary>A pessoa decide agora: sai para comer dentro da hora?</summary>
    private static bool LeavesToEat(Village v, Npc npc)
    {
        v.World.ReplaceNpcWakeAtMs(npc.Id.Value, v.World.CurrentDate.TotalMilliseconds + 60_000);
        for (int m = 0; m < 55; m++)
        {
            v.Clock.Tick(v.World, 60_000);
            if (npc is { CurrentAction: ActionType.Travel, TravelPurpose: ActionType.Eat }) return true;
        }
        return false;
    }

    /// <summary>#966 com a cozinha do celeiro (#191): na carestia, a ida para comer lá espera em casa com o vendaval a uma hora; à beira de morrer, vai.</summary>
    [Theory]
    [InlineData("{}", 25, true)]
    [InlineData("""{ "WarningHours": 3 }""", 25, false)]
    [InlineData("""{ "WarningHours": 3 }""", 3, true)]
    public void The_walk_to_the_granary_waits_out_a_warned_gale(string gale, int hunger, bool goes)
    {
        var v = BeforeTheGale(gale);
        var (home, _, farm) = Dearth(v.World);
        long now = v.World.CurrentDate.TotalHours;
        var hungry = home.Members.Select(m => v.World.FindNpc(m)!).First(n => DearthKitchen.CanGo(v.World, n));
        hungry.SetHunger(hunger, now);
        Assert.Equal(farm.Location, DearthKitchen.Calls(v.World, hungry, now)!.Value.Cell);
        Assert.Equal(goes, LeavesToEat(v, hungry));
        if (!goes) Assert.False(Gales.InTheOpen(v.World, hungry));
    }

    /// <summary>Na carestia ninguém tem com que pagar, mas o celeiro serve: um crescido sai no vendaval pela criança à beira de morrer de fome.</summary>
    [Fact]
    public void Someone_without_a_coin_goes_to_the_granary_for_a_starving_child()
    {
        var v = BeforeTheGale("{}");
        v.Clock.Run(v.World, 1);
        Assert.True(Gales.WindNow(v.World) > 0);
        var (home, child, _) = Dearth(v.World);
        long now = v.World.CurrentDate.TotalHours;
        child.SetHunger(3, now);
        var goes = Assert.Single(home.Members.Select(m => v.World.FindNpc(m)!), n => !Gales.Shelters(v.World, n, now));
        Assert.NotEqual(child.Id, goes.Id);
        Assert.True(LeavesToEat(v, goes));
    }

    /// <summary>O vento de cada hora sai do caminho da tempestade, não do snapshot: salvo no meio do vendaval, na hora cheia ou com gente no meio do
    /// caminho, nos dois formatos, o mundo reaberto segue igual.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(10, false)]
    [InlineData(10, true)]
    public void A_world_saved_in_the_gale_goes_on_the_same(int seconds, bool json)
    {
        var v = BeforeTheGale("{}");
        if (seconds == 0) v.Clock.Run(v.World, 1);
        else
        {
            for (int m = 0; m < 60; m++) v.Clock.Tick(v.World, 60_000);
            v.Clock.Tick(v.World, seconds * 1000);
        }
        if (seconds > 0) Assert.Contains(v.World.AliveNpcIndex.Alive, n => n.CurrentAction == ActionType.Travel);
        Assert.True(Gales.WindNow(v.World) > 0);
        var reopened = json ? WorldSnapshot.Deserialize(WorldSnapshot.Serialize(v.World)) : PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(v.World, out _));
        Follow(v.Clock, v.World, seconds);
        Follow(new WorldClock(v.Clock.Systems, v.Clock.MaxIterationsPerTick, new Log()), reopened, seconds);
        Assert.Equal(WorldSnapshot.CanonicalHash(v.World), WorldSnapshot.CanonicalHash(reopened));
    }

    private static void Follow(WorldClock clock, WorldState world, int seconds)
    {
        for (int s = seconds; s is > 0 and < 3600; s += 10) clock.Tick(world, 10_000);
        clock.Run(world, 12);
    }

    /// <summary>#674: na rua com o vendaval ferindo, quem está no fundo de um quintal pula a cerca se o portão é mais longe: chega antes, a pose e o desenho
    /// seguem a mesma corrida, e o mundo reaberto no meio dela segue igual. Em dia calmo, a mesma ida é pelo portão.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // com um incêndio em outra casa: a rota de quem corre não pode perguntar onde ele está, que sai dela mesma
    public void In_the_gale_whoever_is_in_a_yard_jumps_the_fence_and_the_world_reopened_midway_runs_the_same(bool burning)
    {
        var v = BeforeTheGale("{}");
        if (burning) v.World.UseFire(Fire.FireWorlds.Quiet);
        while (Gales.WindNow(v.World) < 20.8) v.Clock.Run(v.World, 1);
        Assert.True(Gales.Hurts(v.World, v.World.CurrentDate.TotalHours));
        v.Clock.Run(v.World, 1, 2000);
        var world = v.World;
        if (burning) Assert.NotNull(LivingWorld.Simulation.Fire.Fires.IgniteBuilding(world, new TickContext(world, world.Rng, world.Scheduler), "cozinha", LivingWorld.Simulation.Cities.CityStreets.Placed(world, world.ActiveCities().First()).First().Building, 100));
        int jumped = 0;
        foreach (var city in world.ActiveCities().ToList())
            foreach (var lot in LivingWorld.Simulation.Cities.CityStreets.Placed(world, city).Select(p => LivingWorld.Simulation.Cities.CityStreets.LotOf(world, city, p.Building, p.Origin, p.Croft)).Where(l => l.Croft.Count > 0 && l.Gates.Count > 0).ToList())
            {
                var npc = world.AliveNpcIndex.Alive.First(n => n.Household is not null && n.ControllerId is null);
                foreach (var cell in lot.Croft)
                {
                    npc.ExitBuilding();
                    npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
                    npc.MoveTo(cell, world.CurrentDate.TotalHours);
                    if (Gales.RefugeFor(world, npc) is not { } refuge || LivingWorld.Simulation.Cities.Streets.Escape.FromTheGale(world, npc, cell, refuge) is not { } run || run.Share > 0.9) continue;

                    npc.SetCurrentActionAtMs(ActionType.Travel, world.CurrentDate.TotalMilliseconds);
                    long usual = LivingWorld.Simulation.Emergence.Mobility.TravelMs(world, npc, cell, refuge, LivingWorld.Simulation.Behavior.Needs.BodyMechanic.MovementCostMultiplier(world, npc));
                    world.PosePaths.Exits.Clear(); // a rota se acha com ele já correndo
                    long trip = LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.TripMs(world, npc, cell, refuge);
                    Assert.True(trip < usual, $"{trip} ms contra {usual} pelo portão");
                    npc.SetTravelLeg(refuge, npc.ActionStartedAtMs + trip);
                    var drawn = LivingWorld.Simulation.Behavior.Decision.TravelPose.TripPath(world, npc, refuge);
                    Assert.Equal(run.Cells, drawn);
                    Assert.Contains(LivingWorld.Simulation.Players.PlayerGround.PoseOf(world, npc), drawn);
                    Assert.True(LivingWorld.Simulation.Cities.Streets.Escape.Fences(world, drawn) > 0);
                    var again = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
                    Assert.Equal(drawn, LivingWorld.Simulation.Behavior.Decision.TravelPose.TripPath(again, again.FindNpc(npc.Id)!, refuge));
                    long middle = npc.ActionStartedAtMs + trip / 2;
                    Assert.Equal(LivingWorld.Simulation.Behavior.Decision.TravelPose.CellAt(world, npc, middle), LivingWorld.Simulation.Behavior.Decision.TravelPose.CellAt(again, again.FindNpc(npc.Id)!, middle));
                    Assert.Equal(0, LivingWorld.Simulation.Cities.Streets.Escape.Fences(world, LivingWorld.Simulation.Cities.Streets.StreetRoutes.PathOf(world, cell, refuge)));
                    jumped++;
                    break;
                }
            }

        Assert.True(jumped >= 3, $"{jumped} quintais de onde se pula");
        while (Gales.WindNow(world) > 0) v.Clock.Run(world, 1);
        v.Clock.Run(world, 3);
        Assert.False(Gales.Hurts(world, world.CurrentDate.TotalHours));
    }

    /// <summary>#966: com o aviso, o céu fecha três horas antes, o trabalho no campo segue, e na hora anterior a rua se recolhe: o vendaval só encontra
    /// na rua quem a sede ou a fome obriga, também quando ele chega logo depois da meia-noite. No fim, uma notícia com as horas e o maior vento.</summary>
    [Theory]
    [InlineData(9, 15)]
    [InlineData(1, 2)]
    public void A_warned_village_is_indoors_when_the_gale_arrives(int from, int to)
    {
        var v = BeforeTheGale("""{ "WarningHours": 3 }""", hoursBefore: 4, from, to);
        long arrives = v.World.CurrentDate.TotalHours + 4;
        Assert.DoesNotContain(v.Log.Events, e => e.Kind == WorldEventKind.GaleWarning);
        v.Clock.Run(v.World, 1);
        var warning = Assert.Single(v.Log.Events, e => e.Kind == WorldEventKind.GaleWarning);
        Assert.Equal($"{Math.Round(v.Wind * 10)}|3", warning.Payload);
        int working = InTheOpen(v.World);
        v.Clock.Run(v.World, 1);
        if (from == 9) Assert.True(working >= 5 && InTheOpen(v.World) >= 5, $"na rua a três horas: {working}; a duas: {InTheOpen(v.World)}");
        v.Clock.Run(v.World, 1);
        // na rua, só quem está à beira de morrer de fome ou de sede (na vila da madrugada, uma pessoa sozinha com sede) e quem já corre para o abrigo da ponta do campo
        var exposed = v.World.AliveNpcIndex.Alive.Where(n => Gales.InTheOpen(v.World, n)).ToList();
        Assert.All(exposed.Where(n => Gales.Shelters(v.World, n, v.World.CurrentDate.TotalHours)), n => Assert.Equal(ActionType.Travel, n.CurrentAction));
        Assert.True(exposed.Count <= 1, $"{exposed.Count} na rua");
        v.Clock.Run(v.World, 1);
        Assert.Equal(arrives, v.World.CurrentDate.TotalHours);
        // e o vendaval não encontra na rua ninguém que se guarde
        Assert.DoesNotContain(v.World.AliveNpcIndex.Alive, n => Gales.InTheOpen(v.World, n) && Gales.Shelters(v.World, n, arrives));
        Assert.Equal($"{Math.Round(v.Wind * 10)}|{exposed.Count}", Assert.Single(v.Log.Events, e => e.Kind == WorldEventKind.GaleBegan).Payload);

        v.Clock.Run(v.World, v.End - arrives);
        var passed = Assert.Single(v.Log.Events, e => e.Kind == WorldEventKind.GalePassed).Payload.Split('|').Select(int.Parse).ToArray();
        Assert.Equal(Math.Min(72, v.End - arrives), passed[1]);
        Assert.True(passed[0] >= Math.Round(v.Wind * 10));
        Assert.Single(v.Log.Events, e => e.Kind == WorldEventKind.GaleWarning);
    }

    /// <summary>De hora em hora, as sobras das idas de segundos somam até ocupar uma hora de caminho (#353). Quem corre do vendaval não a paga nessa hora:
    /// a corrida de dois minutos acaba debaixo de teto, e a sobra fica para a próxima ida.</summary>
    [Fact]
    public void The_minutes_owed_from_earlier_trips_do_not_hold_anyone_in_the_street_when_the_gale_comes()
    {
        var v = BeforeTheGale("""{ "WarningHours": 3 }""", hoursBefore: 2);
        Assert.True(InTheOpen(v.World) >= 5, $"{InTheOpen(v.World)} na rua");
        int owed = (int)(LivingWorld.Domain.Shared.WorldMillis.PerHour / 2) - 1;
        foreach (var npc in v.World.AliveNpcIndex.Alive) npc.SetTravelCarryMs(owed);
        v.Clock.Run(v.World, 1);
        Assert.DoesNotContain(v.World.AliveNpcIndex.Alive, n => Gales.InTheOpen(v.World, n) && Gales.Shelters(v.World, n, v.World.CurrentDate.TotalHours));
        Assert.Contains(v.World.AliveNpcIndex.Alive, n => n.TravelCarryMs == owed);
    }

    /// <summary>#966: a família que ia mudar de cidade não parte com o vendaval já avisado; sem aviso, a mesma família parte.</summary>
    [Theory]
    [InlineData("""{ "WarningHours": 3 }""", false)]
    [InlineData("{}", true)]
    public void Nobody_moves_to_another_city_under_a_warning(string gale, bool leaves)
    {
        var v = BeforeTheGale(gale, hoursBefore: 2);
        var near = v.World.Cities[0].Location;
        var other = new CityId(new Guid(77, 0, 0, new byte[8]));
        v.World.AddCity(new LivingWorld.Domain.Cities.City(other, new CellCoord(near.X + 12, near.Y), v.World.CurrentDate.TotalHours, null, LivingWorld.Domain.Cities.AggregatePopulationPool.Empty)); // a vila pode ter uma cidade só nesta semana
        foreach (var here in v.World.Workplaces)
            foreach (var (good, held) in here.Stock.ToList()) here.Withdraw(good, held);
        long shop = 1_000_000;
        foreach (int trade in v.World.EconomyCatalog.LocationTypeByProfession.Values.Distinct().Order().ToList()) // #141: vila deserta sem nada não atrai; esta tem vaga de todo ofício e celeiro
            v.World.AddWorkplace(new Workplace(new WorkplaceId(shop++), new LocationType(trade), new CellCoord(near.X + 12, near.Y), 40, [],
                new Dictionary<ResourceType, long> { [new ResourceType(v.World.EconomyRules.FoodResourceId)] = 5_000 }, Money.Zero, new Dictionary<ResourceType, long>(), city: other));
        foreach (var household in v.World.Households)
        {
            household.Evict(v.World.CurrentDate.TotalHours); // sem teto e sem comida, toda casa procura outra cidade
            foreach (var (good, held) in household.Stock.ToList()) household.Withdraw(good, held);
        }
        Assert.Equal(!leaves, Gales.HoldsDepartures(v.World));
        new LivingWorld.Simulation.Cities.Migration.MigrationSystem().Tick(v.World, new TickContext(v.World, v.World.Rng, v.World.Scheduler));
        Assert.Equal(leaves, v.World.Households.Any(h => h.PendingRelocationCity is not null));
    }

    /// <summary>#966: sem o campo não há aviso nem notícia do fim, e a rua só se esvazia quando o vento chega.</summary>
    [Fact]
    public void An_unwarned_village_is_caught_in_the_street()
    {
        var v = BeforeTheGale("{}", hoursBefore: 4);
        v.Clock.Run(v.World, v.End - v.World.CurrentDate.TotalHours + 1);
        Assert.DoesNotContain(v.Log.Events, e => e.Kind is WorldEventKind.GaleWarning or WorldEventKind.GalePassed);
        Assert.True(int.Parse(Assert.Single(v.Log.Events, e => e.Kind == WorldEventKind.GaleBegan).Payload.Split('|')[1]) >= 5);
    }

    /// <summary>A linha do tempo filha aberta no meio do vendaval tem outra semente, mas o mesmo planeta: o mesmo vento, hora a hora, e a gente dela
    /// segue abrigada.</summary>
    [Fact]
    public void A_child_timeline_opened_in_the_gale_has_the_same_gale()
    {
        var v = BeforeTheGale("{}");
        v.Clock.Run(v.World, 2);
        var child = PositionalSnapshot.DecodeFork(PositionalSnapshot.EncodeFull(v.World, out _), v.World.CurrentDate.TotalHours, null, _ => null,
            tree => WorldFork.Rewrite(tree, new BranchId(1), "teste"), out _);
        Assert.NotEqual(v.World.Seed, child.Seed);
        int open = InTheOpen(child);
        Assert.Equal(InTheOpen(v.World), open);
        var clock = new WorldClock(v.Clock.Systems, v.Clock.MaxIterationsPerTick, new Log());
        for (int h = 0; h < 8; h++)
        {
            Assert.Equal(Gales.WindNow(v.World), Gales.WindNow(child));
            if (Gales.WindNow(child) > 0) Assert.True(InTheOpen(child) <= open + 1, $"{InTheOpen(child)} na rua da linha filha");
            v.Clock.Run(v.World, 1);
            clock.Run(child, 1);
        }
    }

    [Fact]
    public void The_gale_lays_the_standing_grain_down()
    {
        var v = BeforeTheGale("""{ "CropLoss": 0.3 }""");
        Assert.Equal(0.3, Gales.CropLoss(v.World)); // o dia inteiro do vendaval
        const long Standing = 1_000_000;
        long Left(WorldState world)
        {
            var log = new Log();
            foreach (var farm in world.Workplaces.Where(WorkStands.IsField)) world.CropBatches.Single(c => c.Plot == farm.Location).Ripen(world.CurrentDate.TotalHours, Standing);
            new CropSystem().Tick(world, new TickContext(world, world.Rng, world.Scheduler, log));
            return world.CropBatches.Sum(c => c.Standing);
        }
        int fields = v.World.Workplaces.Count(WorkStands.IsField);
        Assert.True(fields > 0);
        long left = Left(v.World);
        Assert.InRange(left, 1, (long)(0.7 * Standing * fields)); // o vendaval levou 30% antes de qualquer ceifa
        while (Gales.CropLoss(v.World) > 0) v.Clock.Run(v.World, 1);
        Assert.Equal(0, v.World.CurrentDate.TotalHours % 24); // acaba com o dia
        long after = Left(v.World);
        Assert.True(after > left + 0.2 * Standing * fields, $"{after} no dia seguinte, {left} no do vendaval");
    }

    [Theory]
    [InlineData(20.8, 0)]
    [InlineData(30.8, 0.03)]
    [InlineData(500, 1)]
    public void The_risk_grows_with_the_wind(double wind, double chance) => Assert.Equal(chance, new GaleRules().HurtChance(wind), 1e-9);

    [Theory]
    [InlineData(2, 20.8, 0.2, "Gale.WindMs")]
    [InlineData(17.2, 15, 0.2, "Gale.HurtMs")]
    [InlineData(17.2, 20.8, 2, "Gale.CropLoss")]
    public void A_bad_rule_fails_naming_the_field(double wind, double hurt, double crop, string field) =>
        Assert.StartsWith(field, StormRules.Validate(new StormRules { Gale = new() { WindMs = wind, HurtMs = hurt, CropLoss = crop } }));

    /// <summary>#966: os campos do aviso e do ciclone também se conferem na borda, e ausentes não vão ao snapshot.</summary>
    [Theory]
    [InlineData(-0.1, 3, "Gale.CycloneWindShare")]
    [InlineData(2.1, 3, "Gale.CycloneWindShare")]
    [InlineData(1.0, 0, "Gale.WarningHours")]
    [InlineData(1.0, 13, "Gale.WarningHours")]
    public void A_bad_warning_or_cyclone_share_fails_naming_the_field(double share, int hours, string field)
    {
        Assert.StartsWith(field, StormRules.Validate(new StormRules { Gale = new() { CycloneWindShare = share, WarningHours = hours } }));
        string absent = System.Text.Json.JsonSerializer.Serialize(new GaleRules());
        Assert.DoesNotContain("CycloneWindShare", absent);
        Assert.DoesNotContain("WarningHours", absent);
    }
}
