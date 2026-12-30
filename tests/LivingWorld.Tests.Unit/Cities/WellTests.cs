using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Wells;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#194: poço e chafariz nascem de uma decisão (as horas de buscar água passam do que a obra custa), por quem sabe cavar, com obra
/// paga; viram fonte de quem o dono deixa; secam na estiagem, sujam entre as casas, gastam-se e somem sem cuidado.</summary>
public class WellTests
{
    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static (WorldState World, WorldClock Clock, Sink Sink) Village(ulong seed = 2, Func<StreetRules, StreetRules>? streets = null)
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", seed, streets: streets);
        var sink = new Sink();
        return (world, new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink), sink);
    }

    private static TickContext Ctx(WorldState world, Sink? sink = null) => new(world, world.Rng, world.Scheduler, sink);

    private static City Town(WorldState world) => world.ActiveCities().OrderBy(c => c.Id.Value).First();

    /// <summary>A cidade nova começa sem moeda no tesouro: com ela, pode mandar fazer.</summary>
    private static void Fund(City city) => city.CreditTreasury(new Money(5000));

    private static void Teach(WorldState world, City city, int skillAxis = 3)
    {
        world.AddTechnology(new Technology(world.Npcs.First().Culture, WellTechnique.Category, new TechnologyVector([3, skillAxis, 3]), 0, city.Id, null, [city.Id]));
        Assert.Contains(world.Npcs, n => n.IsAlive && n.City == city.Id && n.Skills.Values.Values.Any(v => v >= world.PavingRules.MinSkill));
    }

    /// <summary>Um poço pronto no quintal de uma casa (ou, sem casa, da cidade), com água.</summary>
    private static Well Dig(WorldState world, City city, CellCoord cell, Household? home, long level = 300, int depth = 5, WellKind kind = WellKind.Well)
    {
        var well = new Well
        {
            Id = world.Ground!.NextWorkId++,
            City = city.Id.Value,
            Kind = kind,
            X = cell.X,
            Y = cell.Y,
            Building = home?.Dwelling!.Value.Value ?? -1,
            DepthM = depth,
            Hours = depth * 20,
            Level = level,
        };
        (world.Ground.Wells ??= []).Add(well);
        WellSources.Changed(world);
        return well;
    }

    private static List<Household> Homes(WorldState world, City city) =>
        world.Households.Where(h => h.City == city.Id && !h.IsEmpty && !h.IsHomeless).OrderBy(h => h.Id.Value).ToList();

    private static long Coins(WorldState world) =>
        world.Npcs.Where(n => n.IsAlive).Sum(n => n.Wallet.Amount) + world.Cities.Sum(c => c.Treasury.Amount)
        + world.Workplaces.Sum(w => w.Treasury.Amount);

    [Fact]
    public void Without_the_technique_or_with_the_rule_off_the_world_is_the_same()
    {
        var (on, onClock, onSink) = Village();
        var (off, offClock, _) = Village(streets: r => r with { Wells = null });
        for (int day = 0; day < 40; day += 20)
        {
            onClock.Run(on, 24 * 20);
            offClock.Run(off, 24 * 20);
        }
        Assert.Null(on.Ground!.Wells);
        Assert.DoesNotContain("\"Wells\":[", WorldSnapshot.Serialize(on));
        Assert.DoesNotContain(onSink.Events, e => e.Kind == WorldEventKind.BuildWorkStarted && e.Payload.Contains("|poco|"));
        Assert.Equal(WithoutRule(off, 0), WithoutRule(on, 1)); // tudo igual menos o texto da própria regra no retrato
    }

    /// <summary>Épica #687: o mundo gravado antes do poço (sem a regra no JSON) reabre com o mesmo hash, e nele a regra fica desligada.</summary>
    [Fact]
    public void A_world_saved_before_the_wells_reopens_with_the_same_hash_and_the_rule_off()
    {
        var (world, clock, _) = Village();
        clock.Run(world, 24 * 40);
        var (removed, same, reopened) = SavedBefore.Reopen(world, "Wells");
        Assert.Equal(1, removed);
        Assert.True(same);
        Assert.Null(reopened.StreetRules.Wells);
        Assert.NotNull(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).StreetRules.Wells); // o gravado com ela a mantém
    }

    /// <summary>O cenário que escreve só parte de <c>Streets</c> continua com o poço ligado; <c>null</c> o desliga.</summary>
    [Fact]
    public void A_scenario_with_part_of_the_street_rules_keeps_the_wells()
    {
        Assert.NotNull(Load("{\"ClearAroundBuildingsCells\": 4}").Wells);
        Assert.Null(Load("{\"Wells\": null}").Wells);

        static StreetRules Load(string streets)
        {
            var root = System.Text.Json.Nodes.JsonNode.Parse(LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor("vila-pequena"))!.AsObject();
            root["CityLayout"]!["Streets"] = System.Text.Json.Nodes.JsonNode.Parse(streets);
            return LivingWorld.Simulation.Cities.CityScenarioLoader.Load(root.ToJsonString()).Value!.Rules.EffectiveLayout().Streets;
        }
    }

    /// <summary>O retrato sem o bloco <c>Wells</c> das regras de rua (a regra viaja no retrato, então o hash inteiro muda só por ele).</summary>
    private static string WithoutRule(WorldState world, int rules)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        int removed = 0;
        Strip(root);
        Assert.Equal(rules, removed);
        return root.ToJsonString();

        void Strip(System.Text.Json.Nodes.JsonNode? node)
        {
            if (node is System.Text.Json.Nodes.JsonObject o)
            {
                if (o.ContainsKey("CrewHoursPerDay") && o.Remove("Wells")) removed++;
                foreach (var (_, child) in o.ToList()) Strip(child);
            }
            else if (node is System.Text.Json.Nodes.JsonArray list)
                foreach (var child in list) Strip(child);
        }
    }

    [Fact]
    public void A_city_that_knows_how_opens_the_work_that_saves_more_than_it_costs()
    {
        var (world, clock, sink) = Village();
        clock.Run(world, 24);
        var city = Town(world);
        WellDecision.Monthly(world, Ctx(world, sink));
        Assert.DoesNotContain(world.Ground!.Builds, b => b.IsWater); // ninguém sabe cavar
        Teach(world, city);
        var plan = WellDecision.Best(world, city)!.Value;
        Assert.True(plan.Net > 0 && plan.Cost > 0 && plan.Hours > 0);
        WellDecision.Monthly(world, Ctx(world, sink));
        var work = Assert.Single(world.Ground!.Builds, b => b.IsWater);
        Assert.Equal((plan.Cell.X, plan.Cell.Y, plan.Hours), (work.X, work.Y, work.HoursTotal));
        Assert.Null(WellSources.At(world, plan.Cell)); // a obra ainda não é fonte
        WellDecision.Monthly(world, Ctx(world, sink));
        Assert.Single(world.Ground.Builds, b => b.IsWater); // uma por vez
        var started = Assert.Single(sink.Events, e => e.Kind == WorldEventKind.BuildWorkStarted && e.Payload.StartsWith($"{work.Id}|", StringComparison.Ordinal));
        for (int day = 0; day < 240 && world.Ground.Builds.Contains(work); day++) clock.Run(world, 24);
        Assert.DoesNotContain(work, world.Ground.Builds);
        var well = Assert.Single(world.Ground.Wells!, w => w.Id == work.Id);
        Assert.True(work.HoursByCrew + work.HoursByHelpers >= plan.Hours);
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.BuildWorkDone && e.CauseEventId == started.EventId);
        Assert.True(well.Level > 0);
    }

    [Fact]
    public void No_work_opens_when_it_costs_more_than_the_hours_it_saves()
    {
        var (world, clock, _) = Village(streets: r => r with { Wells = r.Wells! with { HoursPerMeter = 4000 } });
        clock.Run(world, 24);
        var city = Town(world);
        Teach(world, city);
        Assert.Null(WellDecision.Best(world, city));
    }

    [Fact]
    public void The_crew_of_a_city_well_is_paid_by_the_treasury_and_no_coin_appears()
    {
        var (world, clock, sink) = Village();
        clock.Run(world, 24);
        var city = Town(world);
        Teach(world, city);
        Fund(city);
        var work = WellWorks.Open(world, Ctx(world, sink), city, WellDecision.Public(world, city, WellDecision.UsesOf(world, city.Id))!.Value);
        var worker = world.Npcs.First(n => n.IsAlive && n.City == city.Id);
        (work.X, work.Y) = (worker.CurrentLocation.X, worker.CurrentLocation.Y); // está no lote
        work.MaterialOnSite = work.MaterialNeeded; // o material já chegou
        work.Crew.Add(worker.Id.Value);
        SiteWork.Touch(world);
        foreach (var region in world.Weather?.Regions ?? []) (region.PrecipTenths, region.SnowMm, region.MeanCenti) = (0, 0, 1500); // dia de trabalho
        long coins = Coins(world), treasury = city.Treasury.Amount, wallet = worker.Wallet.Amount, left = work.HoursLeft;
        long now = Ctx(world).CurrentTick;
        SiteWork.Clock(world, Ctx(world, sink), worker, now - 8, now);
        long paid = worker.Wallet.Amount - wallet;
        Assert.True(paid > 0 && work.HoursLeft < left, $"pago {paid}, horas {left} → {work.HoursLeft}");
        Assert.Equal((treasury - paid, coins, paid), (city.Treasury.Amount, Coins(world), work.Paid));
    }

    [Fact]
    public void The_yard_well_gives_water_without_a_trip_and_the_neighbour_pays_the_owner()
    {
        var (world, clock, _) = Village();
        clock.Run(world, 24);
        var city = Town(world);
        var homes = Homes(world, city);
        var (owner, neighbour) = (homes[0], homes[1]);
        var cell = new CellCoord(neighbour.Location.X + 1, neighbour.Location.Y);
        var well = Dig(world, city, cell, owner);
        Assert.True(WaterFetch.SourceOf(world, owner)!.Value.Own);
        (well.Access, well.Price) = (WellAccess.Free, 0);
        WellSources.Changed(world);
        Assert.Same(well, WaterFetch.SourceOf(world, neighbour)!.Value.Well);
        (well.Access, well.Price) = (WellAccess.Private, 0);
        WellSources.Changed(world);
        Assert.Null(WaterFetch.SourceOf(world, neighbour)!.Value.Well); // o dono não deixa: volta à água da natureza
        (well.Access, well.Price) = (WellAccess.Paid, 2);
        WellSources.Changed(world);
        var fetcher = world.FindNpc(neighbour.Head)!;
        fetcher.CreditWallet(new Money(10));
        var head = world.FindNpc(owner.Head)!;
        long coins = Coins(world), before = fetcher.Wallet.Amount, purse = head.Wallet.Amount, level = well.Level;
        Assert.Equal(5, WellSources.Draw(world, fetcher, neighbour, well, 5));
        Assert.Equal((before - 2, purse + 2, coins, level - 5, 2L), (fetcher.Wallet.Amount, head.Wallet.Amount, Coins(world), well.Level, well.Income));
        WellSources.Draw(world, head, owner, well, 5);
        Assert.Equal(2, well.Income); // a casa dona não paga

        // #165: quem busca sem moeda paga com a de alguém da casa, não com a de quem está preso
        var others = neighbour.Members.Select(m => world.FindNpc(m)!).Where(n => n.IsAlive && n != fetcher).ToList();
        foreach (var n in others.Append(fetcher)) n.TryDebitWallet(n.Wallet);
        var saver = others[0];
        saver.CreditWallet(new Money(10));
        LivingWorld.Simulation.Crime.CourtCustody.Put(world, saver, LivingWorld.Simulation.Crime.CustodyKind.Sentence, 0, saver.CurrentLocation, null, world.CurrentDate.TotalHours);
        WellSources.Draw(world, fetcher, neighbour, well, 1);
        Assert.Equal((10L, 2L), (saver.Wallet.Amount, well.Income));
        world.Crime!.Court!.Custody.Clear();
        WellSources.Draw(world, fetcher, neighbour, well, 1);
        Assert.Equal((8L, 4L), (saver.Wallet.Amount, well.Income));
    }

    /// <summary>A pergunta pela fonte roda a cada escolha de cada pessoa: o preço mais caro e os poços mais perto saem do memo, sem alocar, e
    /// são os mesmos de uma conta feita do zero, também depois que um dono muda de regra ou um poço seca.</summary>
    [Fact]
    public void The_source_kept_in_memory_is_the_one_a_full_count_finds_and_asking_allocates_nothing()
    {
        var (world, clock, _) = Village();
        clock.Run(world, 24);
        var city = Town(world);
        var homes = Homes(world, city);
        for (int i = 0; i < homes.Count; i++)
        {
            var well = Dig(world, city, new CellCoord(homes[i].Location.X + 1, homes[i].Location.Y), homes[i]);
            (well.Access, well.Price) = ((WellAccess)(i % 3), i % 3 == 1 ? i : 0);
        }
        WellSources.Changed(world);

        void Check()
        {
            var wells = world.Ground!.Wells!;
            long top = wells.Where(w => w.Access == WellAccess.Paid).Max(w => w.Price);
            foreach (var home in homes)
            {
                Assert.Equal(PavingDecision.MeansOf(world, home.Id.Value) >= top, WellSources.CanPay(world, home));
                foreach (bool pays in new[] { false, true })
                {
                    var near = wells.Where(w => !w.Dry && w.Access != WellAccess.Private && (pays || w.Access != WellAccess.Paid))
                        .OrderBy(w => (w.X - home.Location.X) * (w.X - home.Location.X) + (w.Y - home.Location.Y) * (w.Y - home.Location.Y)).ThenBy(w => w.Id)
                        .Take(4).ToList();
                    if (WellSources.For(world, home.Location, building: -1, pays) is not { Well: { } chosen }) continue;
                    Assert.Contains(chosen, near);
                    double Cost(Well w) => 2 * StreetRoutes.CostOf(world, home.Location, w.Cell).Cost * WellSources.HourValue(world) + w.Price;
                    Assert.Equal(near.Min(Cost), Cost(chosen));
                }
            }
        }

        Check();
        foreach (var home in homes)
            foreach (var id in home.Members)
                if (world.FindNpc(id) is { IsAlive: true } member) member.CreditWallet(new Money(homes.Count));
        Assert.Contains(homes, h => WellSources.CanPay(world, h));
        var dearest = world.Ground!.Wells!.Where(w => w.Access == WellAccess.Paid).MaxBy(w => w.Price)!;
        dearest.Price = 1_000_000;
        WellSources.Changed(world);
        Assert.DoesNotContain(homes, h => WellSources.CanPay(world, h));
        dearest.Access = WellAccess.Private;
        world.Ground.Wells!.First(w => w.Access == WellAccess.Free).Dry = true;
        WellSources.Changed(world);
        Assert.Contains(homes, h => WellSources.CanPay(world, h));
        Check();

        foreach (var home in homes) WaterFetch.SourceOf(world, home); // a primeira pergunta preenche o memo
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
            foreach (var home in homes) WaterFetch.SourceOf(world, home);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void The_owner_decides_by_character_who_may_draw()
    {
        var (world, clock, _) = Village();
        clock.Run(world, 24);
        var city = Town(world);
        var seen = new HashSet<WellAccess>();
        foreach (var home in Homes(world, city).Where(h => WellSources.OfBuilding(world, h.Dwelling!.Value.Value) is null))
        {
            var well = Dig(world, city, new CellCoord(home.Location.X, home.Location.Y + 1), home);
            WellSystem.Decide(world, well);
            if (!ReferenceEquals(WellSources.Owner(world, well), home)) continue;
            int giving = world.FindNpc(home.Head)!.Personality.Altruism;
            var rules = world.StreetRules.Wells!;
            Assert.Equal(giving < rules.PrivateAltruism ? WellAccess.Private : giving < rules.FreeAltruism ? WellAccess.Paid : WellAccess.Free, well.Access);
            seen.Add(well.Access);
        }
        Assert.True(seen.Count >= 2, "todos os donos decidiram igual");
    }

    [Fact]
    public void Worn_wells_give_less_and_collapse_when_nobody_cares()
    {
        var (world, clock, sink) = Village(streets: r => r with { Wells = r.Wells! with { WellDecayPmPerYear = 12_000 } });
        clock.Run(world, 24);
        var city = Town(world);
        var well = Dig(world, city, new CellCoord(Homes(world, city)[0].Location.X, Homes(world, city)[0].Location.Y + 1), null);
        long full = WellSystem.InflowPerDay(world, well);
        clock.Run(world, 24 * 15); // sem técnica na cidade... e a obra de conserto só abre na virada do mês
        Assert.True(well.Condition < 600 && WellSystem.InflowPerDay(world, well) < full, $"condição {well.Condition}");
        world.Ground!.Builds.RemoveAll(b => b.IsWater);
        clock.Run(world, 24 * 14);
        well.Condition = Math.Min(well.Condition, 10);
        clock.Run(world, 24 * 2);
        Assert.DoesNotContain(world.Ground!.Wells ?? [], w => w.Id == well.Id);
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.WellAbandoned && e.Payload.StartsWith($"{well.Id}|", StringComparison.Ordinal));
    }

    /// <summary>O último poço do mundo podia cair no próprio dia do mês em que os donos cuidam deles, e o mundo parava com erro.</summary>
    [Fact]
    public void The_last_well_may_collapse_on_the_day_of_the_month_the_owners_look_after_them()
    {
        var (world, clock, sink) = Village(streets: r => r with { Wells = r.Wells! with { WellDecayPmPerYear = 360_000 } });
        clock.Run(world, 24);
        long day = world.Calendar.HoursPerDay;
        while (world.CurrentDate.TotalHours / day % world.Calendar.DaysPerMonth != world.Calendar.DaysPerMonth - 1) clock.Run(world, day);
        var city = Town(world);
        var well = Dig(world, city, new CellCoord(Homes(world, city)[0].Location.X, Homes(world, city)[0].Location.Y + 1), null);
        Assert.Single(world.Ground!.Wells!);
        well.Condition = 1;

        clock.Run(world, 2 * day);

        var fell = Assert.Single(sink.Events, e => e.Kind == WorldEventKind.WellAbandoned);
        Assert.Equal(0, fell.Tick / day % world.Calendar.DaysPerMonth);
        Assert.Null(world.Ground.Wells);
    }

    [Fact]
    public void The_city_mends_its_worn_well_and_the_flow_comes_back()
    {
        var (world, clock, sink) = Village();
        clock.Run(world, 24);
        var city = Town(world);
        Teach(world, city);
        Fund(city);
        var plan = WellDecision.Public(world, city, WellDecision.UsesOf(world, city.Id))!.Value;
        var well = Dig(world, city, plan.Cell, null, depth: plan.DepthM);
        well.Condition = 500;
        Assert.True(WellWorks.TryRepair(world, Ctx(world, sink), city, well, WellDecision.UsesOf(world, city.Id)));
        var work = Assert.Single(world.Ground!.Builds, b => b.Repairs == well.Id);
        Assert.True(work.HoursTotal < well.Hours);
        for (int day = 0; day < 120 && world.Ground.Builds.Contains(work); day++) clock.Run(world, 24);
        Assert.DoesNotContain(work, world.Ground.Builds);
        Assert.True(well.Condition > 950, $"condição {well.Condition}");
        Assert.Single(world.Ground.Wells!, w => w.Id == well.Id); // o conserto não faz outro poço
    }

    /// <summary>#1338: a casa vazia que queima sai do mundo; o poço do quintal dela não fica preso a uma casa que não existe.</summary>
    [Fact]
    public void The_well_of_an_empty_house_that_burns_down_becomes_the_citys_and_is_mended_again()
    {
        var (world, clock, sink) = Village();
        clock.Run(world, 24);
        var city = Town(world);
        Teach(world, city);
        Fund(city);
        var plan = WellDecision.Public(world, city, WellDecision.UsesOf(world, city.Id))!.Value;
        var home = Homes(world, city).First(h => LivingWorld.Simulation.Cities.Works.BuildWorks.IsHouseType(world, world.FindBuilding(h.Dwelling!.Value)!.BuildingTypeId)
            && world.Workplaces.All(w => w.Building != h.Dwelling) && world.Households.Count(o => !o.IsEmpty && o.Dwelling == h.Dwelling) == 1);
        var house = world.FindBuilding(home.Dwelling!.Value)!;
        var well = Dig(world, city, plan.Cell, home, depth: plan.DepthM);
        (well.Condition, well.Access, well.Price) = (500, WellAccess.Paid, 3);
        var other = Dig(world, city, Homes(world, city).First(h => h.Dwelling != home.Dwelling).Location, Homes(world, city).First(h => h.Dwelling != home.Dwelling));
        home.Evict(world.CurrentDate.TotalHours);

        if (world.Fire is null) world.UseFire(new LivingWorld.Domain.Fire.FireRules());
        LivingWorld.Simulation.Fire.FireLosses.Settle(world, Ctx(world, sink),
            new LivingWorld.Simulation.Fire.ActiveFire { Id = 1, Kind = LivingWorld.Simulation.Fire.FireTarget.Building, Target = house.Id.Value, X = house.Position!.Value.X, Y = house.Position.Value.Y, BurntPm = 1000 }, 0, 0);

        Assert.Null(world.FindBuilding(house.Id));
        Assert.True(well.IsPublic);
        Assert.Equal((WellAccess.Free, 0L), (well.Access, well.Price));
        Assert.False(other.IsPublic); // só o da casa que sumiu
        Assert.True(WellWorks.TryRepair(world, Ctx(world, sink), city, well, WellDecision.UsesOf(world, city.Id)));
    }

    [Fact]
    public void A_well_finished_after_its_house_is_gone_belongs_to_the_city()
    {
        var (world, clock, sink) = Village();
        clock.Run(world, 24);
        var city = Town(world);
        var home = Homes(world, city)[0];
        var (gone, stands) = (world.FindBuilding(home.Dwelling!.Value)!, Homes(world, city).First(h => h.Dwelling != home.Dwelling));
        var cell = new CellCoord(home.Location.X, home.Location.Y + 1);
        var orphan = WellWorks.Draft(city, new WellPlan(WellKind.Well, cell, home, 5, 40, 1, 0, 0, 0));
        var kept = WellWorks.Draft(city, new WellPlan(WellKind.Well, new CellCoord(cell.X, cell.Y + 1), stands, 5, 40, 1, 0, 0, 0));
        (orphan.Id, kept.Id) = (world.Ground!.NextWorkId++, world.Ground.NextWorkId++);
        world.RemoveBuilding(gone);
        WellWorks.Finished(world, Ctx(world, sink), orphan, 0);
        WellWorks.Finished(world, Ctx(world, sink), kept, 0);
        Assert.True(world.Ground.Wells!.Single(w => w.Id == orphan.Id).IsPublic);
        Assert.Equal(stands.Dwelling!.Value.Value, world.Ground.Wells!.Single(w => w.Id == kept.Id).Building);
    }

    [Fact]
    public void A_house_of_children_only_orders_no_repair_and_the_well_does_not_reopen_it_every_month()
    {
        var (world, clock, sink) = Village();
        clock.Run(world, 24);
        var city = Town(world);
        Teach(world, city);
        var home = Homes(world, city)[0];
        var well = Dig(world, city, new CellCoord(home.Location.X, home.Location.Y + 1), home);
        well.Condition = 500;
        Assert.True(LivingWorld.Simulation.Cities.Works.BuildWorks.CanOrder(world, home));
        foreach (var id in home.Members) // todos crianças: nasceram há três anos
            typeof(LivingWorld.Domain.Population.Npc).GetProperty("BirthDate")!.SetValue(world.FindNpc(id)!, world.CurrentDate.AddHours(-3 * world.Calendar.HoursPerYear));
        Assert.False(WellWorks.TryRepair(world, Ctx(world, sink), city, well, WellDecision.UsesOf(world, city.Id)));
        Assert.DoesNotContain(world.Ground!.Builds, b => b.Repairs == well.Id);
    }

    [Fact]
    public void An_empty_well_dries_nobody_goes_to_it_and_it_refills()
    {
        var (world, clock, sink) = Village();
        clock.Run(world, 24);
        var city = Town(world);
        var home = Homes(world, city)[0];
        var well = Dig(world, city, new CellCoord(home.Location.X + 1, home.Location.Y), null, level: 12);
        Assert.Same(well, WaterFetch.SourceOf(world, home)!.Value.Well);
        Assert.Equal(10, WellSources.Draw(world, world.FindNpc(home.Head)!, home, well, 10));
        Assert.True(well.Dry);
        Assert.Null(WaterFetch.SourceOf(world, home)!.Value.Well);
        clock.Run(world, 24 * 2);
        Assert.False(well.Dry);
        Assert.Same(well, WaterFetch.SourceOf(world, home)!.Value.Well);
        Assert.DoesNotContain(sink.Events, e => e.Kind == WorldEventKind.WellDried); // encheu no mesmo dia: não foi seca
    }

    [Fact]
    public void A_well_among_many_houses_is_dirtier_than_the_piped_spring()
    {
        var (world, clock, _) = Village();
        clock.Run(world, 24);
        var city = Town(world);
        var house = world.Buildings.Where(b => b.City == city.Id && b.BuildingTypeId == -1 && b.UnderWork is null)
            .OrderByDescending(b => world.Buildings.Count(o => o.Position is { } p && b.Position is { } q && Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y) < 16)).First();
        var home = world.Households.First(h => h.Dwelling == house.Id);
        var well = Dig(world, city, new CellCoord(home.Location.X + 1, home.Location.Y), home);
        double atWell = Quarter.PlaceSqualor(world, house);
        well.Condition = 200;
        WellSources.Changed(world);
        double worn = Quarter.PlaceSqualor(world, house);
        (well.Condition, well.Kind) = (1000, WellKind.Fountain);
        WellSources.Changed(world);
        double piped = Quarter.PlaceSqualor(world, house);
        Assert.True(piped < atWell && atWell < worn, $"chafariz {piped:F3}, poço {atWell:F3}, poço gasto {worn:F3}");
    }

    [Fact]
    public void Wells_survive_the_snapshot_and_the_same_seed_gives_the_same_world()
    {
        var (world, clock, _) = Village();
        clock.Run(world, 24);
        var city = Town(world);
        Teach(world, city, skillAxis: 7);
        Fund(city);
        clock.Run(world, world.Calendar.HoursPerMonth * 8);
        Assert.NotEmpty(world.Ground!.Wells ?? []);
        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
        clock.Run(world, 24 * 20);
        new WorldClock(clock.Systems, clock.MaxIterationsPerTick, new Sink()).Run(copy, 24 * 20);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
    }

    /// <summary>Quem vai tirar água do poço da cidade ajuda a cavá-lo nas horas livres, sem jornal; quem já tem poço no quintal, não.</summary>
    [Fact]
    public void Those_who_will_draw_from_the_city_well_help_dig_it()
    {
        var (world, clock, sink) = Village();
        clock.Run(world, 24);
        var city = Town(world);
        Teach(world, city);
        Fund(city);
        var plan = WellDecision.Public(world, city, WellDecision.UsesOf(world, city.Id))!.Value;
        var work = WellWorks.Open(world, Ctx(world, sink), city, plan);
        Assert.NotEmpty(work.Helpers);
        var users = WellWorks.Users(world, work).Select(u => u.Npc.Id.Value).ToHashSet();
        Assert.All(work.Helpers, id => Assert.Contains(id, users));
        var home = world.FindHousehold(world.FindNpc(new NpcId(work.Helpers[0]))!.Household!.Value)!;
        Dig(world, city, new CellCoord(home.Location.X, home.Location.Y + 1), home);
        Assert.DoesNotContain(WellWorks.Users(world, work), u => home.Members.Contains(u.Npc.Id));
    }

    /// <summary>O par de mesma semente, com e sem a regra, em dez sementes da vila pequena do menu: a técnica nasce sozinha (ninguém a ensina), e
    /// no 4º ano a casa vai menos vezes buscar água e gasta menos hora de rota com ela. Ninguém morre de sede.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Same_seed_pairs_fetch_water_less_often_and_walk_less_for_it()
    {
        var rows = new (double TripsOn, double TripsOff, double RouteOn, double RouteOff, int Thirst, int Wells)[10];
        Parallel.For(0, rows.Length, i =>
        {
            var on = Run((ulong)i + 1, null);
            var off = Run((ulong)i + 1, r => r with { Wells = null });
            rows[i] = (on.Trips, off.Trips, on.Route, off.Route, on.Thirst, on.Wells);
        });
        string table = string.Join("\n", rows.Select((r, i) => $"s{i + 1}: idas/casa-mês {r.TripsOff:F2} → {r.TripsOn:F2}; rota h/casa-mês {r.RouteOff:F3} → {r.RouteOn:F3}; poços {r.Wells}; sede {r.Thirst}"));
        Assert.True(rows.Count(r => r.TripsOn < r.TripsOff) >= 9, table);
        Assert.True(rows.Count(r => r.RouteOn < r.RouteOff) >= 9, table);
        Assert.True(rows.All(r => r.Thirst == 0), table);

        static (double Trips, double Route, int Thirst, int Wells) Run(ulong seed, Func<StreetRules, StreetRules>? streets)
        {
            var (world, clock, sink) = Village(seed, streets);
            clock.Run(world, world.Calendar.HoursPerYear * 3);
            var before = (world.InventionTally.WaterTripsHome, world.InventionTally.WaterRouteHours);
            long houseMonths = 0;
            for (int m = 0; m < world.Calendar.MonthsPerYear; m++)
            {
                clock.Run(world, world.Calendar.HoursPerMonth);
                houseMonths += world.Households.Count(h => !h.IsEmpty && !h.IsHomeless);
            }
            return ((world.InventionTally.WaterTripsHome - before.WaterTripsHome) / (double)houseMonths,
                (world.InventionTally.WaterRouteHours - before.WaterRouteHours) / houseMonths,
                sink.Events.Count(e => e.Kind == WorldEventKind.Dehydration),
                world.Ground!.Wells?.Count ?? 0);
        }
    }
}
