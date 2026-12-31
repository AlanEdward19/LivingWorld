using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Behavior.Needs;
using LivingWorld.Domain.Ecology;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Hearth;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Hearth;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Wildlife;
using LivingWorld.Tests.Unit.Fire;

namespace LivingWorld.Tests.Unit.Hearth;

/// <summary>#1338 com a #1311: a lenha, a caça e o fogo (#189, #167, #210, #831) diante da folga e da festa (#149), da necessidade de segurança (#147), do luto (#146) e
/// do turno que segue a luz.</summary>
public sealed class WinterMeetsRoutineTests
{
    private const int Day = 24;
    private static readonly ResourceType Fuel = new(HearthRules.Default.FuelResourceId);
    private static readonly LivingRhythmRules Year = ScenarioRunner.OfTheYear(ScenarioRunner.DefaultLivingRhythm);
    private static readonly FireRules Alone = FireWorlds.Quiet with { HelpWill = 0, HelpWillAltruism = 0 };

    private static WorldState Village(ulong seed = 1, int people = 40) =>
        ScenarioRunner.Create(seed, initialPopulation: people, actionCatalog: ScenarioRunner.DefaultActionCatalog with { Rhythm = Year }).World;

    /// <summary>Uma casa em que todo adulto tem trabalho por dia (#172).</summary>
    private static Household AllAtWork(WorldState world)
    {
        var home = world.Households.First(h => !h.LostHome && h.Members.Any(id => world.FindNpc(id) is { Health: >= 50, PregnantUntil: null } n && Adult(world, n)));
        foreach (var npc in home.Members.Select(id => world.FindNpc(id)!).Where(n => n.AgeYears(world.CurrentDate) >= 12))
        {
            npc.Fire();
            world.DayLabourBook.Add(new LivingWorld.Simulation.Economy.Labor.Daily.DayJob { Npc = npc.Id.Value, Payer = home.Id.Value, UntilTick = 900_000 });
        }
        return home;
    }

    private static bool Adult(WorldState world, Npc npc) => world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Adult;

    /// <summary>Leva o relógio do mundo à meia-noite do próximo dia que serve.</summary>
    private static long To(WorldState world, Func<long, bool> day)
    {
        long d = world.CurrentDate.TotalHours / Day + 1;
        while (!day(d)) d++;
        world.CurrentDate = world.CurrentDate.AddHours((int)(d * Day - world.CurrentDate.TotalHours));
        return d;
    }

    // ---------------------------------------------------------------- a festa e o fogo

    /// <summary>A família inteira numa festa além do alcance do alarme: a notícia chega no tempo de alguém correr, e ninguém dela fica lá. Os outros convidados, sem
    /// vontade de ajudar (o controle), ficam.</summary>
    [Fact]
    public void Nobody_of_the_house_stays_at_the_feast_while_it_burns()
    {
        var v = new FireWorlds(rules: Alone with { AlarmCells = 20, ShoutCells = 10 }, hours: 36, rhythm: Year);
        var (home, house, family) = Family(v);
        var feast = FarFrom(v.World, house.Position!.Value);
        var others = v.World.AliveNpcIndex.Alive.Where(n => n.Household != home.Id && Adult(v.World, n)).Take(6).ToList();
        long now = v.World.CurrentDate.TotalHours;
        foreach (var npc in family.Concat(others)) Feasting(v.World, npc, feast, now);

        Fires.IgniteBuilding(v.World, v.Ctx, "raio", house, 300);
        v.World.Fire!.Active[0].NoticedMs = v.World.CurrentDate.TotalMilliseconds; // alguém da rua viu
        v.Clock.Tick(v.World, 60_000 * 2);
        Assert.All(family, n => Assert.False(Fires.Holds(n), "soube antes de alguém poder chegar lá"));
        v.Clock.Run(v.World, 10, 60_000 * 2);

        Assert.All(family.Where(n => n.IsAlive), n => Assert.True(Fires.Holds(n) || v.World.Fire!.Active.Count == 0, $"{n.Name} ficou na festa"));
        Assert.Contains(v.World.Fire!.Active.SelectMany(f => f.Crew), h => family.Any(n => n.Id.Value == h.Npc));
        Assert.All(others, n => Assert.False(Fires.Holds(n)));
    }

    /// <summary>Com a fila dos baldes cheia, a família vem do mesmo jeito e fica por perto.</summary>
    [Fact]
    public void With_the_bucket_line_full_the_family_still_comes()
    {
        var v = new FireWorlds(rules: Alone with { MaxCrew = 0 }, hours: 36, rhythm: Year);
        var (_, house, family) = Family(v);
        var feast = FarFrom(v.World, house.Position!.Value);
        foreach (var npc in family) Feasting(v.World, npc, feast, v.World.CurrentDate.TotalHours);
        Fires.IgniteBuilding(v.World, v.Ctx, "raio", house, 300);
        v.World.Fire!.Active[0].NoticedMs = v.World.CurrentDate.TotalMilliseconds;
        v.Clock.Run(v.World, 10, 60_000 * 2);
        Assert.All(family.Where(n => n.IsAlive), n => Assert.True(Fires.Holds(n), n.Name));
        Assert.Empty(v.World.Fire!.Active.SelectMany(f => f.Crew));
    }

    [Fact]
    public void The_feast_in_a_burnt_house_is_off_and_the_wake_moves_to_the_square()
    {
        var v = new FireWorlds(hours: 36, rhythm: Year);
        var (home, house, family) = Family(v);
        var place = home.Location;
        long now = v.World.CurrentDate.TotalHours;
        var guests = v.World.AliveNpcIndex.Alive.Where(n => n.Household != home.Id && Adult(v.World, n)).Take(3).ToList();
        guests[0].Invite(new Invitation(CustomKind.Christening, place.X, place.Y, now + 48, now + 51, 1));
        guests[1].Invite(new Invitation(CustomKind.Funeral, place.X, place.Y, now + 24, now + 27, 2));
        guests[2].Invite(new Invitation(CustomKind.Christening, place.X + 40, place.Y, now + 48, now + 51, 3)); // controle: a festa em outra casa segue
        FireHomes.Unhouse(v.World, v.Ctx, home, house);

        Assert.Null(guests[0].Invitation);
        var square = v.World.FindCity(home.City)!.Location;
        Assert.Equal((CustomKind.Funeral, square.X, square.Y), (guests[1].Invitation!.Kind, guests[1].Invitation!.X, guests[1].Invitation!.Y));
        Assert.Equal(place.X + 40, guests[2].Invitation!.X);
    }

    private static (Household Home, LivingWorld.Domain.Cities.Buildings.Building House, List<Npc> Family) Family(FireWorlds v)
    {
        var world = v.World;
        var home = world.Households.Where(h => h.Dwelling is not null && h.Members.Count >= 2 && !world.Households.Any(o => o.Id != h.Id && o.Dwelling == h.Dwelling))
            .OrderByDescending(h => h.Members.Count(id => Adult(world, world.FindNpc(id)!))).First();
        return (home, world.FindBuilding(home.Dwelling!.Value)!, home.Members.Select(id => world.FindNpc(id)!).Where(n => FireCrew.Able(world, n)).ToList());
    }

    private static CellCoord FarFrom(WorldState world, CellCoord house)
    {
        foreach (int dx in new[] { 60, -60, 90, -90 })
            for (int dy = 0; dy < 40; dy++)
                if (world.Map.TryGetCell(new CellCoord(house.X + dx, house.Y + dy), out var ground) && !ground.HasWater
                    && LivingWorld.Simulation.Cities.BuildingGroundIndex.Covering(world, new CellCoord(house.X + dx, house.Y + dy)) is null) return new CellCoord(house.X + dx, house.Y + dy);
        throw new InvalidOperationException("sem lugar longe");
    }

    private static void Feasting(WorldState world, Npc npc, CellCoord feast, long now)
    {
        npc.ExitBuilding();
        npc.MoveTo(feast, now);
        npc.SetCurrentActionAtMs(ActionType.Socialize, world.CurrentDate.TotalMilliseconds);
        npc.Invite(new Invitation(CustomKind.Wedding, feast.X, feast.Y, now, now + 5, 9));
    }

    // ---------------------------------------------------------------- a folga, a lenha e a caça

    /// <summary>Uma casa só de quem tem emprego, com pouca lenha e sem moeda: num dia de serviço ninguém larga o posto por isso; na folga alguém passa o dia na mata, e o
    /// largo só o chama à noite.</summary>
    [Fact]
    public void On_the_day_off_a_worker_goes_for_the_wood_and_joins_the_square_after_dark()
    {
        long Gatherer(bool rest, out WorldState world, out Household home, out long day)
        {
            world = Village();
            var w = world;
            home = AllAtWork(world);
            day = To(world, d => (w.Calendar.WeekdayOf(d) == 6) == rest);
            foreach (var npc in world.Npcs) npc.TryDebitWallet(npc.Wallet);
            if (home.Stock.GetValueOrDefault(Fuel) is > 0 and var units) home.Withdraw(Fuel, units);
            home.Deposit(Fuel, 1); // ainda há um feixe: no dia de serviço ninguém perde o dia
            var house = world.Hearth!.HouseOrNew(home.Id.Value);
            house.EmberMilli = 0;
            foreach (var fed in home.Members) world.FindNpc(fed)!.SetHunger(100, world.CurrentDate.TotalHours); // o salto no tempo não deu de comer a ninguém
            new HearthSystem().Tick(world, new TickContext(world, world.Rng, world.Scheduler, new FireWorlds.Sink()));
            return house.GatherDay == day ? house.Gatherer : -1;
        }

        Assert.Equal(-1, Gatherer(rest: false, out _, out _, out _));
        long id = Gatherer(rest: true, out var world, out var home, out long day);
        Assert.Contains(home.Members, m => m.Value == id);

        var who = world.FindNpc(new NpcId(id))!;
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new FireWorlds.Sink());
        ActionType At(int hour)
        {
            world.CurrentDate = world.CurrentDate.AddHours((int)(day * Day + hour - world.CurrentDate.TotalHours));
            return BehaviorDecisionSystem.MoodShapesRoutine(world, ctx, who, ActionType.Socialize, world.CurrentDate.TotalHours);
        }

        Assert.Equal(ActionType.Idle, At(12));
        long now = world.CurrentDate.TotalHours;
        who.Invite(new Invitation(CustomKind.Wedding, 1, 1, now, now + 3, 9)); // o casamento chama até quem foi à lenha
        Assert.Equal(ActionType.Socialize, At(12));
        who.Invite(null);
        Assert.Equal(ActionType.Socialize, At(20));
    }

    /// <summary>Na folga fria demais para a roupa que tem, a pessoa fica junto do fogo em vez de passar o dia no largo; o casamento a tira de casa, e o dia ameno também. A
    /// conversa do fim da tarde num dia de serviço segue como era.</summary>
    [Fact]
    public void A_freezing_day_keeps_who_has_no_winter_clothes_by_the_fire()
    {
        int Kept(int meanCenti, bool clothes, bool wedding, bool rest = true)
        {
            var (world, clock) = ScenarioRunner.Create(1, initialPopulation: 30, actionCatalog: ScenarioRunner.DefaultActionCatalog with { Rhythm = Year });
            clock.Run(world, 3 * Day + 12);
            foreach (var region in world.Weather!.Regions) region.MeanCenti = meanCenti;
            long day = To(world, d => (world.Calendar.WeekdayOf(d) == 6) == rest);
            world.CurrentDate = world.CurrentDate.AddHours(12);
            long now = world.CurrentDate.TotalHours;
            var ctx = new TickContext(world, world.Rng, world.Scheduler, new FireWorlds.Sink());
            int kept = 0;
            foreach (var npc in world.Npcs.Where(n => n.IsAlive && Adult(world, n) && !HearthNow.GathersToday(world, n, day) && world.Wildlife?.OutToday(n.Id.Value, day) != true))
            {
                if (world.Hearth!.GarmentOf(npc.Id.Value) is { } garment) garment.Condition = clothes ? 10_000 : 0;
                if (wedding) npc.Invite(new Invitation(CustomKind.Wedding, 1, 1, now, now + 3, 9));
                if (BehaviorDecisionSystem.MoodShapesRoutine(world, ctx, npc, ActionType.Socialize, now) == ActionType.Idle) kept++;
            }
            return kept;
        }

        int bare = Kept(-900, clothes: false, wedding: false), dressed = Kept(-900, clothes: true, wedding: false);
        Assert.True(bare > dressed, $"sem roupa {bare}, com roupa {dressed}");
        Assert.True(Kept(-900, clothes: false, wedding: true) < bare);
        int mild = Kept(1500, clothes: false, wedding: false);
        Assert.True(mild < dressed, "no dia ameno só o luto segura");
        Assert.True(Kept(-900, clothes: false, wedding: false, rest: false) < dressed, "no dia de serviço o frio não mexe na conversa");
    }

    /// <summary>O acamado não vai à mata nem à caça, mesmo sem mais ninguém na casa que vá.</summary>
    [Fact]
    public void Who_is_in_bed_goes_neither_for_wood_nor_hunting()
    {
        var world = Village();
        foreach (var npc in world.Npcs) { npc.Fire(); npc.TryDebitWallet(npc.Wallet); }
        var home = world.Households.First(h => !h.LostHome && HuntingSystem.Hunter(world, WildlifeRules.Default.Hunting, h, hungry: true) is not null);
        long day = To(world, _ => true);
        foreach (var id in home.Members)
            world.AddInfection(new LivingWorld.Domain.Health.Infection(id, 1, world.CurrentDate.TotalHours + 500) { Symptomatic = true, Bedridden = true });
        if (home.Stock.GetValueOrDefault(Fuel) is > 0 and var units) home.Withdraw(Fuel, units);
        world.Hearth!.HouseOrNew(home.Id.Value).EmberMilli = 0;
        new HearthSystem().Tick(world, new TickContext(world, world.Rng, world.Scheduler, new FireWorlds.Sink()));
        Assert.NotEqual(day, world.Hearth.House(home.Id.Value)!.GatherDay);
        Assert.Null(HuntingSystem.Hunter(world, WildlifeRules.Default.Hunting, home, hungry: true));
    }

    /// <summary>Quem tem velório ou casamento hoje não é o que vai à mata, se há outro.</summary>
    [Fact]
    public void Who_is_called_to_a_custom_today_leaves_the_woods_to_another_of_the_house()
    {
        var world = Village();
        foreach (var npc in world.Npcs) { npc.Fire(); npc.TryDebitWallet(npc.Wallet); }
        var hunting = WildlifeRules.Default.Hunting;
        var home = world.Households.First(h => !h.LostHome && h.Members.Count(id => world.FindNpc(id) is { Health: >= 50, PregnantUntil: null } n && Adult(world, n)) >= 2);
        long day = To(world, _ => true);
        var hunter = HuntingSystem.Hunter(world, hunting, home, hungry: false)!;
        hunter.Invite(new Invitation(CustomKind.Funeral, 1, 1, day * Day + 14, day * Day + 17, 9));
        Assert.NotEqual(hunter.Id, HuntingSystem.Hunter(world, hunting, home, hungry: false)?.Id);

        hunter.Invite(null);
        long Gatherer()
        {
            if (home.Stock.GetValueOrDefault(Fuel) is > 0 and var units) home.Withdraw(Fuel, units);
            foreach (var fed in home.Members) world.FindNpc(fed)!.SetHunger(100, world.CurrentDate.TotalHours);
            world.Hearth!.HouseOrNew(home.Id.Value).EmberMilli = 0;
            world.Hearth.Day = -1;
            new HearthSystem().Tick(world, new TickContext(world, world.Rng, world.Scheduler, new FireWorlds.Sink()));
            var house = world.Hearth.House(home.Id.Value)!;
            Assert.Equal(day, house.GatherDay);
            return house.Gatherer;
        }

        long first = Gatherer();
        world.FindNpc(new NpcId(first))!.Invite(new Invitation(CustomKind.Funeral, 1, 1, day * Day + 14, day * Day + 17, 9));
        Assert.NotEqual(first, Gatherer());
    }

    [Fact]
    public void On_the_day_off_who_works_may_hunt_and_on_a_working_day_only_when_hungry()
    {
        var world = Village();
        var hunting = WildlifeRules.Default.Hunting;
        var home = AllAtWork(world);
        To(world, d => world.Calendar.WeekdayOf(d) == 2);
        Assert.Null(HuntingSystem.Hunter(world, hunting, home, hungry: false));
        Assert.NotNull(HuntingSystem.Hunter(world, hunting, home, hungry: true));
        To(world, d => world.Calendar.WeekdayOf(d) == 6);
        Assert.NotNull(HuntingSystem.Hunter(world, hunting, home, hungry: false));
    }

    // ---------------------------------------------------------------- a segurança

    /// <summary>Casa fria, abrigo e casa queimada tiram a segurança; a casa aquecida, não. A mesma pessoa, a mesma despensa.</summary>
    [Fact]
    public void A_cold_house_a_shelter_and_a_fire_take_the_safety_of_who_lives_there()
    {
        double After(Action<FireWorlds, Household, Npc> what)
        {
            var v = new FireWorlds(hours: 36, needs: DefaultNeeds.ApplyTo(ScenarioRunner.DefaultNeedsRules));
            var (home, house, family) = Family(v);
            var who = family.First(n => Adult(v.World, n));
            v.World.Hearth!.HouseOrNew(home.Id.Value).ChillCenti = 0;
            what(v, home, who);
            var tables = InnerNeeds.TablesOf(v.World.NeedsRules)!;
            int safety = tables.Inner.ToList().FindIndex(n => n.Id == "safety");
            InnerNeeds.Lived(who);
            InnerNeeds.Settle(v.World, tables, who, v.World.CurrentDate.TotalMilliseconds);
            return who.InnerNeeds!.StateRates()[safety];
        }

        double warm = After((_, _, _) => { });
        double cold = After((v, home, _) => v.World.Hearth!.HouseOrNew(home.Id.Value).ChillCenti = 800);
        double colder = After((v, home, _) => v.World.Hearth!.HouseOrNew(home.Id.Value).ChillCenti = 1_600);
        double shelter = After((v, home, _) => { home.Evict(v.World.CurrentDate.TotalHours); home.TakeShelter(home.Location, v.World.CurrentDate.TotalHours); });
        double street = After((v, home, _) => home.Evict(v.World.CurrentDate.TotalHours));
        double burnt = After((v, _, who) => PsycheMechanic.Experience(v.World, who, LivingWorld.Domain.Cognition.LifeEventKind.HouseFire, 0, v.World.CurrentDate.TotalHours, 1.0, v.World.FireRules!.HomeLost));
        string all = $"aquecida {warm}, fria {cold}, gelada {colder}, abrigo {shelter}, rua {street}, fogo {burnt}";
        Assert.True(colder < cold && cold < warm, all);
        Assert.True(street < shelter && shelter < warm, all);
        Assert.True(burnt < warm, all);
    }

    /// <summary>A casa que passa a sentir frio relê a segurança de quem mora nela, e o save por diferença enxerga isso: o hash com o que já estava guardado é o do mundo reaberto.</summary>
    [Fact]
    public void Reading_the_needs_again_is_seen_by_the_saved_world()
    {
        var v = new FireWorlds(hours: 36, needs: DefaultNeeds.ApplyTo(ScenarioRunner.DefaultNeedsRules));
        var who = v.World.Npcs.First(n => n.IsAlive && n.InnerNeeds is { ReviewedDay: not NeedLevels.Unreviewed });
        string before = WorldSnapshot.CanonicalHash(v.World);
        InnerNeeds.Lived(who);
        string after = WorldSnapshot.CanonicalHash(v.World);
        Assert.NotEqual(before, after);
        Assert.Equal(WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(v.World))), after);
    }

    /// <summary>O frio só pesa em quem o sente: a roupa de inverno segura uma parte.</summary>
    [Fact]
    public void The_winter_garment_keeps_part_of_the_safety()
    {
        var world = Village();
        var home = world.Households.First(h => !h.LostHome && h.Members.Any(id => Adult(world, world.FindNpc(id)!)));
        var who = world.FindNpc(home.Members.First(id => Adult(world, world.FindNpc(id)!)))!;
        world.NeedsRules = DefaultNeeds.ApplyTo(world.NeedsRules);
        world.Hearth!.HouseOrNew(home.Id.Value).ChillCenti = 800;
        double Cold() => InnerNeeds.StateOf(world, who, NeedState.Cold, default, world.CurrentDate.TotalHours);
        world.Hearth.RemoveGarments(g => g.Npc == who.Id.Value);
        double bare = Cold();
        world.Hearth.Dress(new WinterGarment { Npc = who.Id.Value, Condition = 10_000 });
        Assert.InRange(Cold(), 0.01, bare - 0.01);
    }

    /// <summary>O catálogo gravado antes desta fatia ganha os dois estados na segurança, uma vez só, e nada mais dele muda.</summary>
    [Fact]
    public void A_need_catalog_saved_before_the_cold_house_learns_to_feel_it()
    {
        var saved = new System.Text.Json.Nodes.JsonObject();
        DefaultNeeds.AddTo(saved);
        string whole = saved.ToJsonString();
        var safety = saved[DefaultNeeds.Block]!["Needs"]!.AsArray().First(n => n!["Id"]!.ToString() == "safety")!["SatisfiedBy"]!.AsArray();
        var held = safety[^1]!;
        safety.Remove(held);
        foreach (var gone in safety.Where(s => s!["State"]?.ToString() is "Cold" or "Shelter").ToList()) safety.Remove(gone);
        safety.Add(held);
        int before = safety.Count;
        DefaultNeeds.FeelTheCold(saved);
        Assert.Equal(before + 2, safety.Count);
        string once = saved.ToJsonString();
        DefaultNeeds.FeelTheCold(saved);
        Assert.Equal(once, saved.ToJsonString());
        Assert.Equal(whole.Length, once.Length); // as mesmas fontes, noutra ordem
    }

    // ---------------------------------------------------------------- o luto

    /// <summary>Quem perde alguém no fogo chora na medida do afeto, e os seus são chamados ao velório. O controle é a mesma morte com quem não gostava do morto.</summary>
    [Fact]
    public void Who_loses_someone_to_the_fire_grieves_by_affection_and_is_called_to_the_wake()
    {
        (double Grief, bool Wake) Lose(double affection)
        {
            var v = new FireWorlds(hours: 36, rhythm: Year);
            var (home, house, _) = Family(v);
            var pair = home.Members.Select(id => v.World.FindNpc(id)!).Where(n => Adult(v.World, n)).Take(2).ToList();
            var (gone, left) = (pair[0], pair[1]);
            left.RewritePersonality(left.Personality with { EmotionalStability = 100 }); // longe do teto da emoção
            var bond = v.World.GetOrCreateRelationship(new(left.Id, gone.Id), v.World.CurrentDate.TotalHours);
            bond.Shift(RelationshipAxis.Affection, affection - bond.Affection);
            Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 300);
            FireCrew.Hurt(v.World, v.Ctx, v.World.Fire!.Active[0], gone, 0);
            Assert.False(gone.IsAlive);
            return (PsycheMechanic.AffectOf(v.World, left, v.World.CurrentDate.TotalHours).Grief, left.Invitation?.Kind == CustomKind.Funeral);
        }

        var (loved, wake) = Lose(90);
        var (disliked, _) = Lose(0);
        Assert.True(wake);
        Assert.True(loved > disliked && loved > 0.2, $"querido {loved:F2}, indiferente {disliked:F2}");
    }

    // ---------------------------------------------------------------- o turno pela luz

    /// <summary>No inverno a jornada da roça encolhe com o dia e acaba com sol; sem candeia em casa deita-se antes, e a jornada é a mesma: a noite escura come a conversa,
    /// não o trabalho.</summary>
    [Fact]
    public void The_winter_shift_ends_by_daylight_and_a_dark_house_takes_the_evening_not_the_work()
    {
        (int Work, int LastWorkHour, int Awake) Of(bool lamp, long minutes)
        {
            var (world, clock) = ScenarioRunner.Create(1, initialPopulation: 40, actionCatalog: ScenarioRunner.DefaultActionCatalog with { Rhythm = Year });
            clock.Run(world, 5 * Day);
            long day = To(world, d => world.Calendar.WeekdayOf(d) == 2);
            world.Weather!.Day = day;
            world.Weather.DaylightMinutes = (int)minutes;
            var farmer = world.Npcs.First(n => n.Employer is not null && Adult(world, n) && PersonalRhythm.FollowsTheLight(world, n) && n.Household is not null);
            var house = world.Hearth!.HouseOrNew(farmer.Household!.Value.Value);
            (house.LampOn, house.BurnedMilli) = (lamp, 0);
            var hours = Enumerable.Range(0, Day).Select(h => CareerRoutine.At(world, farmer, world.ActionCatalog, farmer.Profession, LifeStage.Adult, day * Day + h)).ToList();
            return (hours.Count(a => a == ActionType.Work), hours.FindLastIndex(a => a == ActionType.Work), hours.Count(a => a != ActionType.Sleep));
        }

        var winter = Of(lamp: true, 8 * 60);
        var dark = Of(lamp: false, 8 * 60);
        var summer = Of(lamp: true, 16 * 60);
        string all = $"inverno {winter}, sem candeia {dark}, verão {summer}";
        Assert.True(winter.Work < summer.Work, all);
        Assert.True(winter.LastWorkHour < 16, all);
        Assert.Equal((winter.Work, winter.LastWorkHour), (dark.Work, dark.LastWorkHour));
        Assert.True(dark.Awake < winter.Awake, all);
    }
}
