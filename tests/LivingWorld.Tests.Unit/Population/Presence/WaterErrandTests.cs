using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Presence;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Presence;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Population.Presence;

/// <summary>#68/#202: a água de uma casa a outra só passa com alguém que a leva e com quem a recebe no mesmo lugar.</summary>
public sealed class WaterErrandTests
{
    private static ResourceType Water(WorldState world) => new(world.EconomyRules.WaterResourceId);
    private static long Now(WorldState world) => world.CurrentDate.TotalHours;
    private static long Pot(WorldState world, Household home) => home.Stock.GetValueOrDefault(Water(world));

    private static long AllWater(WorldState world) =>
        world.Workplaces.Sum(w => w.Stock.GetValueOrDefault(Water(world))) + world.Households.Sum(h => Pot(world, h))
        + world.Invention!.CarriedTotal(Water(world).Id) + world.Invention.GroundTotal(Water(world).Id);

    /// <summary>Guarda cada ajuda de água e onde estavam as duas partes na hora do evento.</summary>
    private sealed class Handovers(WorldState world) : IWorldEventSink
    {
        public readonly List<(long Bearer, long Receiver, bool Together)> Seen = [];

        public void Record(WorldEvent evt)
        {
            if (evt.Kind != WorldEventKind.AidGiven || evt.Payload.Split('|') is not [var from, var to, _, "water", ..]) return;
            var bearer = long.TryParse(from, out long f) ? world.FindNpc(new NpcId(f)) : null;
            var receiver = world.FindNpc(new NpcId(long.Parse(to)));
            Seen.Add((f, receiver!.Id.Value, bearer is not null && bearer.CurrentLocation == receiver.CurrentLocation));
        }
    }

    /// <summary>A água que alguém mandou por conhecer a casa; a do vizinho mais perto (<c>casa-</c>) acode sem escolher.</summary>
    private sealed class GiftsOfTheKnown : IWorldEventSink
    {
        public int Count { get; private set; }
        public void Record(WorldEvent evt) => Count += evt.Kind == WorldEventKind.AidGiven && evt.Payload.EndsWith("|water", StringComparison.Ordinal) && !evt.Payload.StartsWith("casa-", StringComparison.Ordinal) ? 1 : 0;
    }

    /// <summary>A vila com uma criança pequena sozinha em casa, sem água, e um crescido que gosta dela (altruísmo 100) noutra casa com água.</summary>
    private static (WorldState World, WorldClock Clock, Household Home, Npc Child, Household Giver, Npc Helper) LoneChild(PresenceRules? rules)
    {
        var (world, clock) = ScenarioRunner.Create(17, presenceRules: rules);
        var child = world.Npcs.Where(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) is >= 1 and < 8).OrderBy(n => n.Id.Value).First();
        var home = world.FindHousehold(child.Household!.Value)!;
        var giver = world.Households.Where(h => h.Id != home.Id && !h.IsEmpty && !h.IsHomeless && h.City == home.City && h.Location != home.Location)
            .OrderBy(h => h.Id.Value).First(h => h.Members.Any(m => world.FindNpc(m)!.AgeYears(world.CurrentDate) >= 20));
        foreach (var m in home.Members.ToList())
            if (m != child.Id) { home.RemoveMember(m); giver.AddMember(m); world.FindNpc(m)!.JoinHousehold(giver.Id); }
        var helper = giver.Members.Select(m => world.FindNpc(m)!).First(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 20);
        foreach (var key in new[] { new RelationshipKey(helper.Id, child.Id), new RelationshipKey(child.Id, helper.Id) })
        {
            var bond = world.GetOrCreateRelationship(key, Now(world));
            for (int i = 0; i < 200 && bond.Affection < 90; i++) bond.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
        }
        foreach (var m in giver.Members) world.FindNpc(m)!.MoveTo(giver.Location, Now(world));
        child.MoveTo(home.Location, Now(world));
        home.Withdraw(Water(world), Pot(world, home));
        giver.Deposit(Water(world), 500);
        return (world, clock, home, child, giver, helper);
    }

    private static TickContext Context(WorldState world, IWorldEventSink? sink = null) => new(world, world.Rng, world.Scheduler, sink);

    /// <summary>O dia da ajuda mútua até alguém prometer (o sorteio é por dia).</summary>
    private static Encounter AskUntilPromised(WorldState world, Household home)
    {
        for (int day = 0; day < 60 && world.Encounters?.Items.FirstOrDefault(e => e.House == home.Id.Value) is null; day++)
        {
            new MutualAidSystem().Tick(world, Context(world));
            world.CurrentDate = world.CurrentDate.AddHours(world.Calendar.HoursPerDay);
        }
        return world.Encounters!.Items.First(e => e.House == home.Id.Value);
    }

    [Fact]
    public void Asking_moves_no_water_until_someone_walks_it_there()
    {
        var (world, _, home, _, giver, _) = LoneChild(PresenceRules.Default);
        long pantry = Pot(world, giver), all = AllWater(world);

        var pending = AskUntilPromised(world, home);

        Assert.Equal(0, Pot(world, home));
        Assert.Equal(pantry, Pot(world, giver));
        Assert.Equal(all, AllWater(world));
        Assert.Equal(EncounterStage.Waiting, pending.Stage);
        Assert.Contains(giver.Members, m => m.Value == pending.Actor);
    }

    /// <summary>#1262: a cultura pesa em quem leva água como em quem dá comida, com e sem a regra do encontro. O mesmo conhecido, os mesmos 60 dias.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void In_a_town_that_owes_nothing_to_anyone_nobody_who_knows_the_child_brings_water(bool byHand)
    {
        int Gifts(double collectivism)
        {
            var (world, _, home, _, giver, _) = LoneChild(byHand ? PresenceRules.Default : new PresenceRules());
            var profile = new LivingWorld.Domain.Cultures.CultureProfile(1, new Dictionary<string, double> { ["coletivismo"] = collectivism, ["individualismo"] = 100 - collectivism });
            world.UseCultures(LivingWorld.Domain.Cultures.CultureRules.Medieval with { Cultures = [profile] });
            var sink = new GiftsOfTheKnown();
            int promised = 0;
            for (int day = 0; day < 60 && promised + sink.Count == 0; day++)
            {
                home.Withdraw(Water(world), Pot(world, home));
                new MutualAidSystem().Tick(world, Context(world, sink));
                promised = world.Encounters?.Items.Count(e => e.House == home.Id.Value && giver.Members.Any(m => m.Value == e.Actor)) ?? 0;
                world.CurrentDate = world.CurrentDate.AddHours(world.Calendar.HoursPerDay);
            }
            return promised + sink.Count;
        }
        Assert.Equal(0, Gifts(0));
        Assert.True(Gifts(95) > 0);
    }

    [Fact]
    public void The_decision_trace_of_the_helper_shows_the_pending_trip_and_nobody_elses_does()
    {
        var (world, _, home, child, _, _) = LoneChild(PresenceRules.Default);
        var pending = AskUntilPromised(world, home);
        string trace = BehaviorDecisionSystem.ExplainDecision(world, world.FindNpc(new NpcId(pending.Actor))!);
        Assert.Contains($"encontros=[WaterAid#{pending.Id}->", trace);
        Assert.DoesNotContain("encontros=", BehaviorDecisionSystem.ExplainDecision(world, child));
    }

    [Fact]
    public void The_helper_carries_the_jug_and_hands_it_over_only_at_the_door()
    {
        var (world, _, home, child, giver, _) = LoneChild(PresenceRules.Default);
        var sink = new Handovers(world);
        var pending = AskUntilPromised(world, home);
        var bearer = world.FindNpc(new NpcId(pending.Actor))!;
        long all = AllWater(world), pantry = Pot(world, giver);
        child.SetThirst(5, Now(world));

        Assert.True(Encounters.WantsToGo(world, bearer, Now(world), urgentOnly: false));
        long jug = world.Invention!.CarriedQuantity(bearer.Id.Value, Water(world).Id);
        Assert.True(jug > 0 && Pot(world, giver) == pantry - jug, $"cântaro {jug}, despensa {pantry}→{Pot(world, giver)}");
        Assert.True(world.InventionRules!.UnitGramsOf(Water(world).Id) * jug <= world.InventionRules.FootCarryKg * 1000L);

        // a meio caminho: nada muda na casa que espera
        Encounters.Settle(world, Context(world, sink), bearer);
        Assert.Equal(0, Pot(world, home));
        Assert.Empty(sink.Seen);

        bearer.MoveTo(home.Location, Now(world));
        Encounters.OnArrived(world, Context(world, sink), bearer, home.Location);

        Assert.Equal(new[] { (bearer.Id.Value, child.Id.Value, true) }, sink.Seen);
        Assert.Equal(jug - 1, Pot(world, home)); // a criança bebeu na hora
        Assert.True(child.ThirstAt(Now(world)) > 50);
        Assert.Equal(all - 1, AllWater(world));
        Assert.DoesNotContain(world.Encounters!.Items, e => e.Id == pending.Id);
    }

    [Fact]
    public void With_nobody_home_the_jug_goes_back_and_the_visit_is_tried_later()
    {
        var (world, _, home, child, giver, _) = LoneChild(PresenceRules.Default);
        var pending = AskUntilPromised(world, home);
        var bearer = world.FindNpc(new NpcId(pending.Actor))!;
        Assert.True(Encounters.WantsToGo(world, bearer, Now(world), urgentOnly: false));
        long jug = world.Invention!.CarriedQuantity(bearer.Id.Value, Water(world).Id);
        child.MoveTo(giver.Location, Now(world));
        bearer.MoveTo(home.Location, Now(world));

        Encounters.OnArrived(world, Context(world), bearer, home.Location);

        Assert.Equal(0, Pot(world, home));
        Assert.Equal(jug, world.Invention.CarriedQuantity(bearer.Id.Value, Water(world).Id));
        Assert.True(pending.Stage == EncounterStage.Waiting && pending.NotBeforeTick > Now(world));
        Assert.False(Encounters.WantsToGo(world, bearer, Now(world), urgentOnly: false));
    }

    [Fact]
    public void In_the_running_village_every_jug_is_handed_over_face_to_face_and_the_child_lives()
    {
        var (world, clock, home, child, _, _) = LoneChild(PresenceRules.Default);
        var sink = new Handovers(world);
        var watched = new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink);
        child.SetThirst(20, Now(world)); // a sede já aperta; à meia-noite a orfandade o leva para outra casa
        var trail = new List<string>();
        for (int hour = 0; hour < 20 && !sink.Seen.Any(s => s.Receiver == child.Id.Value); hour++)
        {
            watched.Run(world, 1);
            trail.Add($"{hour}: sede {child.ThirstAt(Now(world))} " + string.Join(";", world.Encounters?.Items.Select(e =>
                $"{e.Actor} {e.Stage} {world.FindNpc(new NpcId(e.Actor))!.CurrentAction} {world.FindNpc(new NpcId(e.Actor))!.CurrentLocation}") ?? []));
        }

        Assert.True(sink.Seen.Any(s => s.Receiver == child.Id.Value), string.Join("\n", trail));
        Assert.All(sink.Seen, s => Assert.True(s.Together, $"{s.Bearer} deu água a {s.Receiver} de longe"));
        Assert.True(child.IsAlive);
    }

    [Fact]
    public void Without_the_rule_the_old_gift_from_afar_stays_and_nothing_is_written()
    {
        var (world, _, home, child, _, _) = LoneChild(new PresenceRules());
        var where = world.Npcs.Where(n => n.IsAlive).ToDictionary(n => n.Id, n => n.CurrentLocation);
        for (int day = 0; day < 60 && Pot(world, home) == 0; day++)
        {
            new MutualAidSystem().Tick(world, Context(world));
            world.CurrentDate = world.CurrentDate.AddHours(world.Calendar.HoursPerDay);
        }

        Assert.True(Pot(world, home) > 0); // a água chegou sem ninguém sair do lugar
        Assert.All(world.Npcs.Where(n => n.IsAlive), n => Assert.Equal(where[n.Id], n.CurrentLocation));
        Assert.Null(world.Encounters);
        string json = WorldSnapshot.Serialize(world);
        Assert.DoesNotContain("\"Encounters\"", json);
        Assert.DoesNotContain("\"PresenceRules\"", json);
    }

    [Fact]
    public void A_crying_child_calls_the_nearest_house_and_after_the_patience_the_next_one()
    {
        var (world, _, home, child, _, _) = LoneChild(PresenceRules.Default);
        child.SetThirst(3, Now(world));

        WaterErrand.Cry(world, Context(world), child, Now(world));
        var first = Assert.Single(world.Encounters!.Items);
        Assert.True(first.Urgent && Pot(world, home) == 0);
        long called = first.Actor;
        WaterErrand.Cry(world, Context(world), child, Now(world) + 1);
        Assert.Equal(called, Assert.Single(world.Encounters!.Items).Actor);

        WaterErrand.Cry(world, Context(world), child, Now(world) + PresenceRules.Default.Water!.UrgentPatienceHours);
        Assert.NotEqual(called, Assert.Single(world.Encounters!.Items).Actor);
    }

    /// <summary>#187: com a informação a distância, a criança com sede é notada até <c>NoticeRangeM</c>, não só no contato do dia a dia. Com o
    /// limite do contato, os filhos de quem trabalha longe morriam de sede sem ninguém saber.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_lives_within_the_notice_range_hears_of_the_thirsty_child(bool within)
    {
        var (world, _, home, child, _, _) = LoneChild(PresenceRules.Default);
        long nearest = world.Households.Where(h => h.Id != home.Id && !h.IsEmpty && h.City == home.City)
            .Select(h => LivingWorld.Simulation.Invention.Messages.Meters(world, home.Location, h.Location)).Min();
        world.UseInvention(world.InventionRules! with { Signals = new() { ContactM = 0, NoticeRangeM = (int)(within ? nearest : nearest - 1) } });
        child.SetThirst(3, Now(world));

        WaterErrand.Cry(world, Context(world), child, Now(world));

        Assert.True(nearest > 0, "ninguém mora na mesma célula");
        Assert.Equal(within ? 1 : 0, world.Encounters?.Items.Count ?? 0);
    }

    /// <summary>A criança chamou, e quem foi chamado já saiu com o cântaro.</summary>
    private static (WorldState World, Household Home, Npc Child, Npc Bearer) OnTheRoad()
    {
        var (world, _, home, child, _, _) = LoneChild(PresenceRules.Default);
        child.SetThirst(3, Now(world));
        WaterErrand.Cry(world, Context(world), child, Now(world));
        var bearer = world.FindNpc(new NpcId(Assert.Single(world.Encounters!.Items).Actor))!;
        Assert.True(Encounters.WantsToGo(world, bearer, Now(world), urgentOnly: true));
        Assert.NotEqual(EncounterStage.Waiting, world.Encounters!.Items[0].Stage);
        WaterErrand.Cry(world, Context(world), child, Now(world) + 1); // vem alguém: ninguém mais é chamado
        Assert.Equal(bearer.Id.Value, Assert.Single(world.Encounters!.Items).Actor);
        return (world, home, child, bearer);
    }

    [Theory]
    [InlineData("doente")]
    [InlineData("possuído")]
    [InlineData("atrasado")]
    public void When_who_carries_the_jug_cannot_go_on_another_is_called_and_the_water_stays_with_the_first(string why)
    {
        var (world, _, child, bearer) = OnTheRoad();
        int jug = world.Invention!.CarriedQuantity(bearer.Id.Value, Water(world).Id);
        long all = AllWater(world), when = Now(world) + 1;
        if (why == "doente") PutToBed(world, bearer);
        else if (why == "possuído") bearer.SetControlledAction(ActionType.Work);
        else when = world.Encounters!.Items[0].DueTick;
        Assert.True(when - Now(world) <= 24, "o prazo de quem já saiu é de horas, não de dias");

        WaterErrand.Cry(world, Context(world), child, when);

        Assert.NotEqual(bearer.Id.Value, Assert.Single(world.Encounters!.Items).Actor);
        Assert.Equal(jug, world.Invention.CarriedQuantity(bearer.Id.Value, Water(world).Id));
        Assert.Equal(all, AllWater(world));
    }

    [Fact]
    public void The_daily_pass_frees_a_trip_whose_bearer_fell_ill()
    {
        var (world, home, _, bearer) = OnTheRoad();
        PutToBed(world, bearer);
        Encounters.Prune(world, Now(world));
        Assert.Empty(world.Encounters!.For(home.Id.Value));
    }

    private static void PutToBed(WorldState world, Npc npc) =>
        world.AddInfection(new LivingWorld.Domain.Health.Infection(npc.Id, 1, Now(world) + 500) { Symptomatic = true, Bedridden = true });

    [Fact]
    public void Everyone_who_did_not_come_is_passed_over_until_a_third_is_called()
    {
        var (world, _, _, child, _, _) = LoneChild(PresenceRules.Default);
        child.SetThirst(3, Now(world));
        var called = new List<long>();
        for (int i = 0; i < 4; i++)
        {
            WaterErrand.Cry(world, Context(world), child, Now(world) + i * PresenceRules.Default.Water!.UrgentPatienceHours);
            called.Add(Assert.Single(world.Encounters!.Items).Actor);
        }
        Assert.Equal(called.Count, called.Distinct().Count());
    }

    /// <summary>A escolha de antes da #842: a cidade inteira ordenada (primeiro quem tem água sobrando, depois a distância e o id).</summary>
    private static (long From, long Bearer)? BySorting(WorldState world, Household home, CellCoord at, List<long>? passed, bool outside)
    {
        var rules = world.PresenceRules!.Water!;
        bool Dry(Household h) => Pot(world, h) - Math.Max(1, h.Members.Count) * (long)rules.ReserveDays <= 0;
        foreach (var from in world.Households
            .Where(h => !h.IsEmpty && !h.IsHomeless && (h.Id != home.Id || outside) && h.City == home.City)
            .OrderBy(Dry).ThenBy(h => Math.Abs((long)h.Location.X - at.X) + Math.Abs((long)h.Location.Y - at.Y)).ThenBy(h => h.Id.Value))
        {
            if (Dry(from) && LivingWorld.Simulation.Economy.Supply.WaterFetch.SourceFor(world, from.Location) is null) continue;
            long hours = from.Location == at ? 0 : world.StreetsOn ? LivingWorld.Simulation.Cities.Streets.StreetRoutes.Ticks(world, from.Location, at)
                : TravelTicksCache.Between(world.Map, from.Location, at);
            if (WaterErrand.BearerOf(world, from, except: passed) is { } bearer && hours <= rules.MaxWalkHours) return (from.Id.Value, bearer.Id.Value);
        }
        return null;
    }

    /// <summary>#842: a busca em volta chama a mesma pessoa que a cidade ordenada inteira chamava, com a cidade farta, meio seca e toda seca,
    /// com gente que já não veio, e depois de casas que mudam de lugar, de cidade, ou somem.</summary>
    [Theory]
    [InlineData("vila-pequena", 1)]
    [InlineData("vila-pequena", 7)]
    [InlineData("cidade-media", 2)]
    [InlineData("cidade-media", 5)]
    [InlineData("grande-metropole", 1)]
    [InlineData("grande-metropole", 3)]
    public void The_search_around_calls_whom_the_whole_town_sorted_called(string period, ulong seed)
    {
        var (world, _) = LivingWorld.Tests.Shared.Cities.MenuWorlds.Load(period, seed);
        Assert.True(WaterErrand.On(world));
        var rng = new Random((int)seed);
        int called = 0, dryCalled = 0;
        foreach (double dry in new[] { 0.0, 0.6, 0.97, 1.0 })
        {
            foreach (var h in world.Households)
            {
                h.Withdraw(Water(world), Pot(world, h));
                if (rng.NextDouble() >= dry) h.Deposit(Water(world), 200);
            }
            for (int k = 0; k < 12; k++)
            {
                var homes = world.Households.Where(h => !h.IsEmpty && !h.IsHomeless).ToList();
                var home = homes[rng.Next(homes.Count)];
                if (k == 4) home.MoveIn(home.Dwelling ?? homes[0].Dwelling!.Value, homes[rng.Next(homes.Count)].Location);
                if (k == 6) homes[rng.Next(homes.Count)].JoinCity(new CityId(Guid.Empty));
                if (k == 8) homes.First(h => h != home).Evict(Now(world));
                bool outside = k % 3 == 2;
                var at = outside ? homes[rng.Next(homes.Count)].Location : home.Location;
                List<long>? passed = null;
                for (int again = 0; again < 3; again++)
                {
                    var expected = BySorting(world, home, at, passed, outside);
                    var found = WaterErrand.Nearest(world, home, at, passed, outside);
                    Assert.Equal(expected, found is { } f ? (f.From.Id.Value, f.Bearer.Id.Value) : null);
                    if (expected is not { } e) break;
                    called++;
                    if (dry == 1.0) dryCalled++;
                    (passed ??= []).Add(e.Bearer);
                }
            }
        }
        Assert.True(called > 60, $"só {called} chamados: a prova não olhou nada");
        Assert.True(dryCalled > 0, "ninguém foi chamado com a cidade toda seca");
    }

    [Fact]
    public void Who_lives_beyond_the_reach_does_not_feel_called()
    {
        var (world, _, home, _, giver, _) = LoneChild(new PresenceRules { Water = new WaterAidRules { MaxWalkHours = 1 } });
        double near = WaterErrand.Nearness(world, giver, home);
        double twice = WaterErrand.Nearness(LoneChild(new PresenceRules { Water = new WaterAidRules { MaxWalkHours = 6 } }).World, giver, home);
        Assert.InRange(near, 0, 1);
        Assert.True(twice >= near, "alcance maior não pode esfriar a vontade");
    }

    [Fact]
    public void The_walk_shows_whom_it_is_for_and_survives_a_save()
    {
        var (world, _, home, _, _, _) = LoneChild(PresenceRules.Default);
        var pending = AskUntilPromised(world, home);
        var bearer = world.FindNpc(new NpcId(pending.Actor))!;
        Assert.True(Encounters.WantsToGo(world, bearer, Now(world), urgentOnly: false));
        bearer.SetTravelPurpose(null);
        bearer.SetCurrentAction(ActionType.Travel, Now(world));

        var market = MarketIndex.BuildForTick(world);
        Assert.Equal(home.Location, BehaviorDecisionSystem.TravelDestinationFor(world, bearer, market));
        Assert.Equal($"household:{home.Id.Value}", BehaviorDecisionSystem.TravelIntentTargetFor(world, bearer, market));

        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
        Assert.Equal(EncounterStage.Carrying, copy.Encounters!.Of(bearer.Id.Value).Single().Stage);
        Assert.Equal(world.PresenceRules, copy.PresenceRules);
    }

    [Fact]
    public void The_dead_leave_no_meeting_behind()
    {
        var (world, _, home, _, _, _) = LoneChild(PresenceRules.Default);
        var pending = AskUntilPromised(world, home);
        LivingWorld.Simulation.Invention.PersonalCarry.Forget(world, pending.Actor);
        Assert.DoesNotContain(world.Encounters!.Items, e => e.Actor == pending.Actor);
    }

    [Theory]
    [InlineData("{}", null)]
    [InlineData("""{"Presence": {}}""", null)]
    [InlineData("""{"Presence": {"Water": {"MaxWalkHours": 2}}}""", null)]
    [InlineData("""{"Presence": {"Water": {"MaxWalkHours": 0}}}""", "Presence.Water.MaxWalkHours")]
    [InlineData("""{"Presence": {"Water": {"ReliefDays": 1}}}""", "Presence.Water.ReliefDays")]
    [InlineData("""{"Presence": {"Water": {"Alcance": 2}}}""", "Alcance")]
    [InlineData("""{"Presence": {"Agua": {}}}""", "Agua")]
    public void The_scenario_block_is_checked_at_the_door(string json, string? field)
    {
        var read = PresenceScenarioBlock.Read(json);
        Assert.Equal(field is null, read.IsSuccess);
        if (field is not null) Assert.Contains(field, read.Error);
        else Assert.Equal(json.Contains("MaxWalkHours") ? 2 : (int?)null, read.Value?.Water?.MaxWalkHours);
    }

    /// <summary>#202: o mundo gravado antes da regra (sem os campos no JSON) abre sem ela, em texto e no formato posicional, com o hash de quando foi gravado.</summary>
    [Fact]
    public void A_world_saved_before_the_rule_reopens_without_it_and_keeps_its_hash()
    {
        var (world, _) = LivingWorld.Tests.Shared.Cities.MenuWorlds.Load("vila-pequena", 7);
        var saved = System.Text.Json.Nodes.JsonNode.Parse(LivingWorld.Simulation.Core.WorldSnapshot.Serialize(world))!.AsObject();
        Assert.True(saved.Remove("PresenceRules"), "o mundo de hoje grava a regra");
        saved.Remove("Encounters");

        var reopened = LivingWorld.Simulation.Core.WorldSnapshot.Deserialize(saved.ToJsonString());

        Assert.Null(reopened.PresenceRules);
        world.UsePresence(null);
        string hash = WorldSnapshot.CanonicalHash(world);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(reopened));
        var positional = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(reopened, out _));
        Assert.Null(positional.PresenceRules);
        Assert.Null(positional.Encounters);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(positional));
    }
}
