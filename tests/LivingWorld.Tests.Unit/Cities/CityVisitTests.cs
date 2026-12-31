using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Visits;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#204: a visita de lazer ao bairro denso de outra cidade. O mundo de teste é a vila do menu com um povoado novo a algumas horas de
/// caminho, para onde uma família curiosa se mudou, e três casas coladas na vila (o bairro que começa a apinhar).</summary>
public class CityVisitTests
{
    private const int House = LivingWorld.Simulation.Population.PopulationSeeder.InitialHouseBuildingTypeId;

    internal sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Visits { get; } = [];
        public void Record(WorldEvent evt)
        {
            if (evt.Kind is WorldEventKind.VisitorArrived or WorldEventKind.VisitorLeft) Visits.Add(evt);
        }
    }

    internal sealed record Scene(WorldState World, WorldClock Clock, Sink Events, City Town, City Hamlet, Household Family)
    {
        public Npc Head => World.FindNpc(Family.Head)!;
        public long Now => World.CurrentDate.TotalHours;
    }

    internal static Scene Set(ulong seed = 1, bool on = true, Func<CityVisitRules, CityVisitRules>? tune = null, bool dense = true)
    {
        var rules = (tune ?? (r => r))(CityVisitRules.Default with { FullFameHouses = 1 });
        var (world, clock) = MenuWorlds.Load("vila-pequena", seed, streets: r => r with { CityVisits = on ? rules : null });
        var town = world.ActiveCities().First();
        var hamlet = new City(world.NextCityId(), FreeCorner(world, town, int.MaxValue), world.CurrentDate.TotalHours, town.Id, AggregatePopulationPool.Empty);
        world.AddCity(hamlet);
        long now = world.CurrentDate.TotalHours;
        // a família com menos crianças: com uma em casa, um adulto fica com ela
        var family = world.Households.Where(h => !h.IsEmpty)
            .OrderBy(h => h.Members.Count(m => world.FindNpc(m)!.AgeYears(world.CurrentDate) < 16)).ThenByDescending(h => h.Members.Count).ThenBy(h => h.Id.Value).First();
        var home = new Building(world.NextBuildingIdAndAdvance(), hamlet.Id, House, now, hamlet.Location, 0, croftCells: 0);
        world.AddBuilding(home);
        var cell = DwellingCapacity.InteriorCellOf(home, hamlet.Location);
        family.JoinCity(hamlet.Id, cell);
        family.MoveIn(home.Id, cell);
        foreach (var id in family.Members)
        {
            var npc = world.FindNpc(id)!;
            npc.JoinCity(hamlet.Id);
            npc.ExitBuilding();
            npc.MoveTo(cell, now);
            npc.RewritePersonality(Curious);
        }
        foreach (int resource in new[] { world.EconomyRules.FoodResourceId, world.EconomyRules.WaterResourceId }) family.Deposit(new ResourceType(resource), 4000);
        if (dense)
        {
            var at = FreeCorner(world, town, 12);
            for (int i = 0; i < 3; i++)
                world.AddBuilding(new Building(world.NextBuildingIdAndAdvance(), town.Id, House, now, new CellCoord(at.X + 3 * i, at.Y), 0, croftCells: 0));
        }
        StreetGroundSystem.Occupied(world, now);
        var sink = new Sink();
        return new Scene(world, new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink), sink, town, hamlet, family);
    }

    private static readonly Personality Curious = Personality.Create(60, 50, 50, 100, 100, 50, 50, 50, 50, 0).Value!;

    /// <summary>Um canto seco e livre, com lugar para três casas lado a lado, a cerca de <paramref name="away"/> células do centro da vila,
    /// ou o mais longe que houver se o mapa não chega lá.</summary>
    private static CellCoord FreeCorner(WorldState world, City town, int away)
    {
        var state = StreetRoutes.StateOf(world);
        CellCoord? best = null;
        int bestMiss = int.MaxValue;
        for (int y = 2; y + 5 < world.Map.Height; y++)
            for (int x = 2; x + 12 < world.Map.Width; x++)
            {
                int d = Math.Max(Math.Abs(x - town.Location.X), Math.Abs(y - town.Location.Y));
                int miss = Math.Abs(away - d);
                if (miss >= bestMiss) continue;
                bool ok = true;
                for (int dy = -1; dy <= 4 && ok; dy++)
                    for (int dx = -1; dx <= 10 && ok; dx++)
                        ok = world.Map.TryGetCell(new CellCoord(x + dx, y + dy), out var c) && !c.HasWater && state.Owner[(y + dy) * state.W + x + dx] == 0;
                if (ok && double.IsFinite(StreetRoutes.CostOf(world, town.Location, new CellCoord(x, y)).Cost)) (best, bestMiss) = (new CellCoord(x, y), miss);
            }
        Assert.NotNull(best);
        return best!.Value;
    }

    /// <summary>Faz o casal conhecer <paramref name="count"/> moradores da vila (é por eles que o bairro é falado).</summary>
    internal static void Meet(Scene s, int count)
    {
        var people = s.World.Npcs.Where(n => n.IsAlive && n.City == s.Town.Id).OrderBy(n => n.Id.Value).Take(count).ToList();
        Assert.Equal(count, people.Count);
        foreach (var me in s.Family.Members)
            foreach (var other in people) s.World.GetOrCreateRelationship(new RelationshipKey(me, other.Id), s.Now);
    }

    internal static void Free(Scene s, long money = 20_000)
    {
        foreach (var id in s.Family.Members)
        {
            var npc = s.World.FindNpc(id)!;
            if (npc.Employer is not null) npc.Fire();
            if (npc.Wallet.Amount < money) npc.CreditWallet(new Money(money - npc.Wallet.Amount));
            else npc.TryDebitWallet(new Money(npc.Wallet.Amount - money));
        }
    }

    /// <summary>Amontoa famílias na casa da mais antiga da vila: a casa suja em que mora o acusado, que é o que a aversão conta.</summary>
    private static Household Cram(Scene s)
    {
        var homes = s.World.Households.Where(h => !h.IsEmpty && h.City == s.Town.Id && h.Dwelling is not null).OrderBy(h => h.Id.Value).ToList();
        var house = s.World.FindBuilding(homes[0].Dwelling!.Value)!;
        foreach (var other in homes.Skip(1).Take(8)) other.MoveIn(house.Id, DwellingCapacity.InteriorCellOf(house, house.Position!.Value));
        return homes[0];
    }

    private static void KnowCrime(Scene s, long knower, int cases)
    {
        var accused = Cram(s);
        for (int i = 0; i < cases; i++)
            s.World.Crime!.Cases.Add(new CrimeCase
            {
                Id = 9_000 + i,
                Kind = CrimeKind.Theft,
                Offender = accused.Head.Value,
                Accused = accused.Head.Value,
                Victim = knower,
                City = s.Town.Id.Value,
                Tick = s.Now,
            });
    }

    [Fact]
    public void The_curious_with_time_money_and_news_of_the_place_goes_and_the_verdict_says_why()
    {
        var s = Set();
        Free(s);
        Assert.Equal("sem-fama", VisitChoice.Decide(s.World, s.Head, s.Now).Reason); // ninguém lhe falou do bairro
        Meet(s, 4);
        var verdict = VisitChoice.Decide(s.World, s.Head, s.Now);
        Assert.Equal(("vai", true, s.Town.Id), (verdict.Reason, verdict.Goes, verdict.City));
        Assert.True(verdict.Curiosity > 0 && verdict.Fame > 0 && verdict.WalkHours >= 1 && verdict.Purse > 0);
    }

    [Fact]
    public void Without_money_curiosity_or_a_dense_quarter_nobody_goes()
    {
        var poor = Set();
        Free(poor, money: 50);
        Meet(poor, 4);
        Assert.Equal("dinheiro", VisitChoice.Decide(poor.World, poor.Head, poor.Now).Reason);

        var timid = Set();
        Free(timid);
        Meet(timid, 4);
        timid.Head.RewritePersonality(Personality.Create(50, 50, 50, 20, 20, 50, 50, 50, 50, 90).Value!);
        Assert.Equal("sem-curiosidade", VisitChoice.Decide(timid.World, timid.Head, timid.Now).Reason);

        // a mesma vila com o bairro e sem ele: a fama vem das casas que destoam, não de um nome na lista de cidades
        var with = Set();
        Meet(with, 4);
        var without = Set(dense: false);
        Meet(without, 4);
        Assert.True(CitySights.DensePart(with.World, with.Town).Houses > CitySights.DensePart(without.World, without.Town).Houses);
    }

    [Fact]
    public void Known_crime_of_the_quarter_cuts_the_visit()
    {
        var s = Set();
        Free(s);
        Meet(s, 4);
        KnowCrime(s, s.Head.Id.Value, 3);
        var verdict = VisitChoice.Decide(s.World, s.Head, s.Now);
        Assert.False(verdict.Goes);
        Assert.Equal("medo", verdict.Reason);
        Assert.True(verdict.Fear > 0);
    }

    /// <summary>Anda até a primeira visita chegar ao fim (ou <paramref name="days"/>).</summary>
    private static void RunVisit(Scene s, int days = 40)
    {
        for (int h = 0; h < days * 24 && !(s.Events.Visits.Any(e => e.Kind == WorldEventKind.VisitorLeft) && s.World.Ground!.Visits!.Now.Count == 0); h++)
            s.Clock.Run(s.World, 1);
    }

    [Fact]
    public void The_visit_is_a_real_trip_with_arrival_and_departure_at_a_place_and_the_money_stays_in_the_visited_city()
    {
        var s = Set();
        Free(s);
        Meet(s, 4);
        RunVisit(s);
        var arrived = s.Events.Visits.First(e => e.Kind == WorldEventKind.VisitorArrived);
        var a = arrived.Payload!.Split('|');
        Assert.Equal(s.Town.Id.Value.ToString(), a[2]);
        Assert.True(int.Parse(a[5]) >= 1); // andou horas de verdade
        var left = s.Events.Visits.First(e => e.Kind == WorldEventKind.VisitorLeft && e.Payload!.Split('|')[0] == a[0]);
        Assert.True(left.Tick > arrived.Tick);
        var income = Assert.Single(s.World.Ground!.Visits!.Income);
        Assert.Equal(s.Town.Id.Value, income.City);
        Assert.True(income.Market > 0, "não comeu no mercado de lá: " + arrived.Payload + " / " + left.Payload);
        Assert.True(income.Lodging > 0 && income.Nights > 0, "não pagou cama: " + left.Payload);
        // e voltou: a pessoa está em casa
        Assert.Empty(s.World.Ground.Visits.Now);
        var npc = s.World.FindNpc(new NpcId(long.Parse(a[0])))!;
        Assert.Equal(s.Hamlet.Id, npc.City);
    }

    [Fact]
    public void Crime_heard_during_the_stay_shortens_it()
    {
        long Hours(bool crime)
        {
            var s = Set();
            Free(s);
            Meet(s, 4);
            for (int h = 0; h < 40 * 24 && s.Events.Visits.Count == 0; h++) s.Clock.Run(s.World, 1);
            var arrived = s.Events.Visits.First();
            long who = long.Parse(arrived.Payload!.Split('|')[0]);
            if (crime) KnowCrime(s, who, 3);
            for (int h = 0; h < 10 * 24 && !s.Events.Visits.Any(e => e.Kind == WorldEventKind.VisitorLeft && e.Payload!.StartsWith(who + "|", StringComparison.Ordinal)); h++)
                s.Clock.Run(s.World, 1);
            var left = s.Events.Visits.First(e => e.Kind == WorldEventKind.VisitorLeft && e.Payload!.StartsWith(who + "|", StringComparison.Ordinal));
            if (crime) Assert.True(left.Payload!.EndsWith("|medo", StringComparison.Ordinal), left.Payload);
            return left.Tick - arrived.Tick;
        }
        Assert.True(Hours(crime: true) < Hours(crime: false));
    }

    [Fact]
    public void The_same_seed_and_the_same_hours_give_the_same_world()
    {
        string Hash()
        {
            var s = Set();
            Free(s);
            Meet(s, 4);
            RunVisit(s);
            return WorldSnapshot.CanonicalHash(s.World);
        }
        Assert.Equal(Hash(), Hash());
    }

    [Fact]
    public void A_world_saved_before_the_visits_reopens_with_the_same_hash_and_nobody_travels()
    {
        var s = Set(); // com a regra e a viagem em curso: há o que apagar
        Free(s);
        Meet(s, 4);
        for (int h = 0; h < 40 * 24 && s.Events.Visits.Count == 0; h++) s.Clock.Run(s.World, 1);
        Assert.NotEmpty(s.World.Ground!.Visits!.Now);
        var (removed, same, reopened) = SavedBefore.Reopen(s.World, "CityVisits", "Visits");
        Assert.Equal(2, removed); // a regra e o livro das visitas
        Assert.True(same);
        Assert.Null(reopened.StreetRules.CityVisits);
        Assert.Null(reopened.Ground!.Visits);
        Assert.Equal("sem-regra", VisitChoice.Decide(reopened, reopened.FindNpc(s.Head.Id)!, s.Now).Reason);
    }

    [Fact]
    public void A_visit_under_way_survives_saving_and_goes_on_the_same()
    {
        var s = Set();
        Free(s);
        Meet(s, 4);
        for (int h = 0; h < 40 * 24 && s.Events.Visits.Count == 0; h++) s.Clock.Run(s.World, 1);
        Assert.NotEmpty(s.World.Ground!.Visits!.Now);
        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(s.World));
        Assert.Equal(WorldSnapshot.CanonicalHash(s.World), WorldSnapshot.CanonicalHash(copy));
        new WorldClock(s.Clock.Systems, s.Clock.MaxIterationsPerTick, new Sink()).Run(copy, 72);
        s.Clock.Run(s.World, 72);
        Assert.Equal(WorldSnapshot.CanonicalHash(s.World), WorldSnapshot.CanonicalHash(copy));
    }

    private static long Coins(WorldState world) =>
        world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.Cities.Sum(c => c.Treasury.Amount);

    [Fact]
    public void Bed_and_meal_move_coin_from_the_visitor_to_the_visited_city_without_making_or_losing_any()
    {
        var s = Set();
        Free(s);
        var npc = s.Head;
        var visit = new CityVisit(npc.Id.Value, s.Hamlet.Id.Value, s.Town.Id.Value, VisitPhase.There, 0, 0, s.Now, s.Now, s.Now + 48, 1_000);
        s.World.Ground!.Visits = new VisitLedger();
        s.World.Ground.Visits.Put(visit);
        var market = s.World.Workplaces.First(w => w.City == s.Town.Id && w.Prices.ContainsKey(new ResourceType(s.World.EconomyRules.FoodResourceId)));
        market.Deposit(new ResourceType(s.World.EconomyRules.FoodResourceId), 5, s.World.EconomyRules);
        npc.SetHunger(10, s.Now);
        long all = Coins(s.World), mine = npc.Wallet.Amount, till = market.Treasury.Amount;
        VisitSpending.EatOut(s.World, npc, market, ref visit, s.Now);
        Assert.True(market.Treasury.Amount > till);
        var bed = VisitSpending.RoomFor(s.World, npc, s.Town, visit)!;
        Assert.Equal(s.Town.Id, bed.Host!.City);
        long host = bed.Host.Wallet.Amount;
        Assert.True(VisitSpending.PayBed(s.World, npc, bed, ref visit, s.Now));
        Assert.Equal(host + bed.Price, bed.Host.Wallet.Amount);
        Assert.Equal(all, Coins(s.World));
        Assert.Equal(mine - visit.Lodging - visit.Market, npc.Wallet.Amount);
        var income = Assert.Single(s.World.Ground.Visits.Income);
        Assert.Equal((visit.Lodging, visit.Market), (income.Lodging, income.Market));
    }

    [Fact]
    public void The_report_adds_up_what_the_visitors_left_in_the_city()
    {
        var s = Set();
        Free(s);
        Meet(s, 4);
        RunVisit(s);
        var tally = new LivingWorld.Simulation.Observation.VisitTally();
        foreach (var evt in s.Events.Visits) tally.Record(evt);
        var income = Assert.Single(s.World.Ground!.Visits!.Income);
        var row = Assert.Single(tally.ByCity).Value;
        Assert.Equal((income.Visitors, (long)income.Nights, income.Lodging, income.Market), (row.Visitors, row.Nights, row.Lodging, row.Market));
        Assert.Contains($"cama={income.Lodging} mercado={income.Market}", LivingWorld.Simulation.Observation.VisitTally.Summarize([(1, tally)]));
    }

    /// <summary>Pares de mesma semente: só muda o que o par diz. Em cada um a viagem e a renda aparecem de um lado e não do outro.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void In_same_seed_pairs_the_rule_the_news_and_the_crime_decide_the_income_of_the_visited_city()
    {
        const int seeds = 20;
        int rule = 0, news = 0, crime = 0;
        for (ulong seed = 1; seed <= seeds; seed++)
        {
            // `cram`: a casa suja fica cheia os dias todos (sozinhas as famílias se mudam em poucos dias), com o crime e sem ele
            long Income(bool on = true, bool told = true, bool cram = false, bool robbed = false)
            {
                var s = Set(seed, on);
                Free(s);
                if (told) Meet(s, 4);
                if (robbed) foreach (var id in s.Family.Members) KnowCrime(s, id.Value, 3);
                for (int day = 0; day < 21; day++)
                {
                    if (cram) Cram(s);
                    s.Clock.Run(s.World, 24);
                }
                return s.World.Ground!.Visits?.Income.Sum(i => i.Lodging + i.Market) ?? 0;
            }
            long with = Income();
            if (with > Income(on: false)) rule++;
            if (with > Income(told: false)) news++;
            if (Income(cram: true) > Income(cram: true, robbed: true)) crime++;
        }
        Assert.True(rule >= 18 && news >= 18 && crime >= 18, $"regra {rule}, notícia {news}, crime {crime} de {seeds}");
    }

    [Fact]
    public void Who_came_back_happy_makes_the_quarter_better_known_and_who_came_back_unhappy_less()
    {
        double Fame(bool? good)
        {
            var s = Set(tune: r => r with { FullFameHouses = 1, KnownByContacts = 6 });
            Free(s);
            Meet(s, 3);
            var other = s.World.Npcs.First(n => n.IsAlive && n.City == s.Town.Id && s.World.RelationshipTargetsOf(s.Head.Id).All(t => t != n.Id));
            other.JoinCity(s.Hamlet.Id); // conhecido que mora no povoado
            s.World.GetOrCreateRelationship(new RelationshipKey(s.Head.Id, other.Id), s.Now);
            s.World.Ground!.Visits = new VisitLedger();
            if (good is { } g) s.World.Ground.Visits.Remember(new PastVisit(other.Id.Value, s.Town.Id.Value, s.Now, g));
            return VisitChoice.Decide(s.World, s.Head, s.Now).Fame;
        }
        Assert.True(Fame(true) > Fame(null));
        Assert.True(Fame(null) > Fame(false));
    }

    /// <summary>A pessoa numa visita na fase pedida, na célula pedida, e de cama se <paramref name="ill"/>.</summary>
    private static CityVisit Put(Scene s, VisitPhase phase, CellCoord at, bool ill, long bedUntil = 0)
    {
        var npc = s.Head;
        npc.MoveTo(at, s.Now);
        npc.SetHunger(100, s.Now);
        npc.SetThirst(100, s.Now);
        var sight = CitySights.DensePart(s.World, s.Town).Sight!.Value;
        var spot = phase == VisitPhase.There ? at : sight;
        var visit = new CityVisit(npc.Id.Value, s.Hamlet.Id.Value, s.Town.Id.Value, phase, spot.X, spot.Y, s.Now - 5, s.Now - 5, s.Now - 1, 1_000) with { BedUntil = bedUntil, BedX = at.X, BedY = at.Y };
        (s.World.Ground!.Visits ??= new VisitLedger()).Put(visit);
        if (ill) s.World.AddInfection(new LivingWorld.Domain.Health.Infection(npc.Id, 1, s.Now + 200) { Symptomatic = true, Bedridden = true });
        return visit;
    }

    private static LivingWorld.Domain.Behavior.ActionType Steer(Scene s, LivingWorld.Domain.Behavior.ActionType candidate) =>
        CityVisits.Steer(s.World, new LivingWorld.Simulation.Scheduling.TickContext(s.World, s.World.Rng, s.World.Scheduler, s.Events), s.Head, candidate, s.Now);

    [Fact]
    public void Who_falls_ill_during_the_stay_keeps_to_the_bed_instead_of_strolling()
    {
        var well = Set();
        Free(well);
        Put(well, VisitPhase.There, well.Town.Location, ill: false, bedUntil: well.Now + 5);
        Assert.Equal(LivingWorld.Domain.Behavior.ActionType.Travel, Steer(well, LivingWorld.Domain.Behavior.ActionType.Idle)); // são: acabou o tempo, volta

        var ill = Set();
        Free(ill);
        Put(ill, VisitPhase.There, ill.Town.Location, ill: true, bedUntil: ill.Now + 5);
        Assert.Equal(LivingWorld.Domain.Behavior.ActionType.Sleep, Steer(ill, LivingWorld.Domain.Behavior.ActionType.Eat)); // de cama e sem fome: no quarto pago
        Assert.Equal(VisitPhase.There, CityVisits.Of(ill.World, ill.Head.Id.Value)!.Phase);

        var broke = Set();
        Free(broke, money: 0);
        Put(broke, VisitPhase.There, broke.Town.Location, ill: true);
        Assert.Equal(LivingWorld.Domain.Behavior.ActionType.Travel, Steer(broke, LivingWorld.Domain.Behavior.ActionType.Sleep)); // sem cama que pague: vai para a de casa
        Assert.Equal(VisitPhase.Returning, CityVisits.Of(broke.World, broke.Head.Id.Value)!.Phase);
    }

    [Fact]
    public void Who_falls_ill_before_arriving_turns_back_or_does_not_leave()
    {
        var atHome = Set();
        Put(atHome, VisitPhase.Going, atHome.Family.Location, ill: true);
        Assert.Equal(LivingWorld.Domain.Behavior.ActionType.Sleep, Steer(atHome, LivingWorld.Domain.Behavior.ActionType.Sleep));
        Assert.Null(CityVisits.Of(atHome.World, atHome.Head.Id.Value));

        var onTheWay = Set();
        Put(onTheWay, VisitPhase.Going, new CellCoord(onTheWay.Family.Location.X + 1, onTheWay.Family.Location.Y), ill: true);
        Assert.Equal(LivingWorld.Domain.Behavior.ActionType.Travel, Steer(onTheWay, LivingWorld.Domain.Behavior.ActionType.Sleep));
        var back = CityVisits.Of(onTheWay.World, onTheWay.Head.Id.Value)!;
        Assert.Equal((VisitPhase.Returning, onTheWay.Family.Location), (back.Phase, new CellCoord(back.X, back.Y)));
    }

    /// <summary>#165: quem é preso durante a visita deixa de ser visitante; solto, não retoma o passeio.</summary>
    [Fact]
    public void Who_is_arrested_during_the_stay_is_no_longer_a_visitor()
    {
        var s = Set();
        Free(s);
        Put(s, VisitPhase.There, s.Town.Location, ill: false);
        LivingWorld.Simulation.Crime.CourtCustody.Put(s.World, s.Head, LivingWorld.Simulation.Crime.CustodyKind.Awaiting, 1, s.Hamlet.Location, null, s.Now);
        s.Clock.Run(s.World, 48);
        Assert.Null(CityVisits.Of(s.World, s.Head.Id.Value));
        var left = Assert.Single(s.Events.Visits, e => e.Payload.StartsWith($"{s.Head.Id.Value}|", StringComparison.Ordinal));
        Assert.Equal((WorldEventKind.VisitorLeft, "preso"), (left.Kind, left.Payload.Split('|')[^1]));
    }

    private static string Reason(Scene s) => VisitChoice.Decide(s.World, s.Head, s.Now).Reason;

    /// <summary>Uma cena em que o chefe da casa iria, com um adulto a mais morando com ele.</summary>
    private static (Scene Scene, Npc Other) WithCompany()
    {
        var s = Set();
        Free(s);
        Meet(s, 4);
        foreach (var id in s.Family.Members.Where(m => m != s.Head.Id).ToList())
        {
            s.Family.RemoveMember(id);
            s.World.FindNpc(id)!.LeaveHousehold(s.World.CurrentDate);
        }
        var other = Lodge(s);
        Assert.Equal("vai", Reason(s));
        return (s, other);
    }

    /// <summary>Um adulto da vila passa a morar com a família.</summary>
    private static Npc Lodge(Scene s)
    {
        var npc = s.World.Npcs.Where(n => n.IsAlive && n.City == s.Town.Id && n.AgeYears(s.World.CurrentDate) is > 20 and < 50 && n.Household is { } h && s.World.FindHousehold(h)!.Head != n.Id)
            .OrderBy(n => n.Id.Value).First();
        s.World.FindHousehold(npc.Household!.Value)!.RemoveMember(npc.Id);
        npc.LeaveHousehold(s.World.CurrentDate);
        s.Family.AddMember(npc.Id);
        npc.JoinHousehold(s.Family.Id);
        npc.JoinCity(s.Hamlet.Id);
        npc.MoveTo(s.Family.Location, s.Now);
        return npc;
    }

    private static void Elder(Scene s, Npc who, Npc? caregiver = null) =>
        s.World.RestoreHouseholdCare(new CareLedger { Elders = [new() { Npc = who.Id.Value, Dependent = true, Caregiver = caregiver?.Id.Value }] });

    /// <summary>#151: quem depende de outro não viaja a passeio.</summary>
    [Fact]
    public void Who_depends_on_others_does_not_go()
    {
        var (s, other) = WithCompany();
        Elder(s, s.Head, other);
        Assert.Equal("dependente", Reason(s));
    }

    /// <summary>#151: quem mora com um idoso dependente fica, no dia de cuidar ou não, a menos que outro adulto fique; e com o cuidador fora,
    /// quem ficou é quem não sai.</summary>
    [Fact]
    public void Who_cares_for_an_elder_goes_only_when_another_adult_stays()
    {
        var (s, elder) = WithCompany();
        Elder(s, elder, s.Head);
        for (int day = 0; day < 10; day++) // o livro, e não o sorteio do dia
            Assert.Equal("cuida-de-idoso", VisitChoice.Needed(s.World, s.Head, s.Family, s.Now + 24 * day));
        Assert.Equal("cuida-de-idoso", Reason(s));

        var third = Lodge(s);
        Assert.Equal("vai", Reason(s));
        Elder(s, elder, third);
        (s.World.Ground!.Visits ??= new VisitLedger()).Put(new CityVisit(third.Id.Value, s.Hamlet.Id.Value, s.Town.Id.Value, VisitPhase.There, 0, 0, s.Now, s.Now, s.Now + 9, 0));
        Assert.Equal("cuida-de-idoso", Reason(s));
    }

    /// <summary>#151: a parida no resguardo fica em casa, e quem a cobre também.</summary>
    [Fact]
    public void The_new_mother_and_her_helper_stay()
    {
        var (s, other) = WithCompany();
        long birth = s.Now - 3 * 24;
        s.Head.SetReproduction(new LivingWorld.Domain.Population.Body.ReproductiveState(1, birth - 270 * 24, birth));
        s.World.RestoreHouseholdCare(new CareLedger { Mothers = [new() { Npc = s.Head.Id.Value, Helper = other.Id.Value }] });
        Assert.Equal("resguardo", Reason(s));

        s.Head.SetReproduction(null);
        s.World.RestoreHouseholdCare(new CareLedger { Mothers = [new() { Npc = other.Id.Value, Helper = s.Head.Id.Value }] });
        Assert.Equal("ajuda-em-casa", Reason(s));
    }

    /// <summary>#151: o idoso passa a depender dele durante a visita: ela encurta, e a partida diz por quê; no caminho, ele volta.</summary>
    [Fact]
    public void An_elder_who_starts_to_need_the_visitor_shortens_the_visit()
    {
        var (s, elder) = WithCompany();
        (s.World.Ground!.Visits ??= new VisitLedger()).Put(Put(s, VisitPhase.There, s.Town.Location, ill: false) with { LeaveTick = s.Now + 24 });
        Assert.Equal(LivingWorld.Domain.Behavior.ActionType.Socialize, Steer(s, LivingWorld.Domain.Behavior.ActionType.Idle));
        Elder(s, elder, s.Head);
        Assert.Equal(LivingWorld.Domain.Behavior.ActionType.Travel, Steer(s, LivingWorld.Domain.Behavior.ActionType.Idle));
        Assert.Equal(VisitPhase.Returning, CityVisits.Of(s.World, s.Head.Id.Value)!.Phase);
        Assert.Equal((WorldEventKind.VisitorLeft, "cuida-de-idoso"), (s.Events.Visits[^1].Kind, s.Events.Visits[^1].Payload.Split('|')[^1]));

        Put(s, VisitPhase.Going, new CellCoord(s.Family.Location.X + 1, s.Family.Location.Y), ill: false);
        Assert.Equal(LivingWorld.Domain.Behavior.ActionType.Travel, Steer(s, LivingWorld.Domain.Behavior.ActionType.Idle));
        Assert.Equal(VisitPhase.Returning, CityVisits.Of(s.World, s.Head.Id.Value)!.Phase);
    }

    /// <summary>#165: o banido não vai a passeio à cidade que o expulsou.</summary>
    [Fact]
    public void Who_was_banished_does_not_visit_the_city_that_banished()
    {
        var s = Set();
        Free(s);
        Meet(s, 4);
        Assert.Equal("vai", VisitChoice.Decide(s.World, s.Head, s.Now).Reason);
        (s.World.Crime!.Court ??= new LivingWorld.Simulation.Crime.CourtLedger()).Outlaws.Add(new LivingWorld.Simulation.Crime.Outlaw { Npc = s.Head.Id.Value, City = s.Town.Id.Value });
        Assert.Equal((false, "sem-outra-cidade"), (VisitChoice.Decide(s.World, s.Head, s.Now).Goes, VisitChoice.Decide(s.World, s.Head, s.Now).Reason));
    }

    /// <summary>O painel do cérebro mostra <see cref="VisitChoice.Decide"/>: ele tem de recusar a mesma gente que o motor não manda.</summary>
    [Fact]
    public void The_verdict_refuses_the_people_the_engine_never_sends()
    {
        var s = Set();
        Free(s);
        Meet(s, 4);
        Assert.Equal("vai", VisitChoice.Decide(s.World, s.Head, s.Now).Reason);
        s.Head.SetExtraNeed("banho", new LazyNeed(50, s.Now, 1));
        Assert.Equal((false, "necessidades-da-casa"), (VisitChoice.Decide(s.World, s.Head, s.Now).Goes, VisitChoice.Decide(s.World, s.Head, s.Now).Reason));
        Assert.True(s.Head.Incarnate("jogador").IsSuccess);
        Assert.Equal((false, "conduzido"), (VisitChoice.Decide(s.World, s.Head, s.Now).Goes, VisitChoice.Decide(s.World, s.Head, s.Now).Reason));
    }

    /// <summary>A conta guardada por cidade é a de agora: muda com prédio novo e com morador que chega, e perguntar outra vez não aloca.</summary>
    [Fact]
    public void What_is_kept_about_a_city_follows_its_houses_and_people_and_asking_again_allocates_nothing()
    {
        var s = Set();
        Free(s);
        Meet(s, 4);
        VisitChoice.Decide(s.World, s.Head, s.Now);
        double before = CitySights.DensePart(s.World, s.Town).Houses;
        var at = FreeCorner(s.World, s.Town, 14);
        for (int i = 0; i < 3; i++)
            s.World.AddBuilding(new Building(s.World.NextBuildingIdAndAdvance(), s.Town.Id, House, s.Now, new CellCoord(at.X + 3 * i, at.Y), 0, croftCells: 0));
        StreetGroundSystem.Occupied(s.World, s.Now);
        Assert.True(CitySights.DensePart(s.World, s.Town).Houses > before);
        foreach (var npc in s.World.Npcs.Where(n => n.IsAlive && n.City == s.Town.Id).ToList())
        {
            npc.JoinCity(s.Hamlet.Id);
            foreach (var city in s.World.Cities)
                Assert.Equal(CityOccupancy.ResolveGrownBounds(s.World, city, LivingWorld.Simulation.Cities.Queries.CityPopulationQuery.Population(s.World, city.Id)).Bounds,
                    CitySights.BoundsOf(s.World, city));
        }

        var fresh = Set();
        Free(fresh);
        Meet(fresh, 4);
        for (int i = 0; i < 3; i++) VisitChoice.Decide(fresh.World, fresh.Head, fresh.Now);
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) VisitChoice.Decide(fresh.World, fresh.Head, fresh.Now);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - start < 100 * 64, $"{GC.GetAllocatedBytesForCurrentThread() - start} B em 100 perguntas");
    }

    /// <summary>#194: o poço muda a água, e com ela a sujeira, das casas em volta; a fama do bairro guardada tem de ver o que seca sem que
    /// prédio nem rua mudem.</summary>
    [Fact]
    public void A_well_of_the_quarter_that_dries_changes_what_is_kept_about_it()
    {
        var s = Set();
        var home = s.World.BuildingsIn(s.Town.Id).First(b => b.Position is not null && CityOccupancy.IsDwelling(s.World, b.BuildingTypeId)).Position!.Value;
        var well = new LivingWorld.Simulation.Cities.Wells.Well
        {
            Id = s.World.Ground!.NextWorkId++,
            City = s.Town.Id.Value,
            X = home.X - 1,
            Y = home.Y - 1,
            DepthM = 6,
            Level = 400,
        };
        (s.World.Ground.Wells ??= []).Add(well);
        LivingWorld.Simulation.Cities.Wells.WellSources.Changed(s.World);
        double full = CitySights.DensePart(s.World, s.Town).Houses;
        well.Dry = true;
        LivingWorld.Simulation.Cities.Wells.WellSources.Changed(s.World);
        Assert.NotEqual(full, CitySights.DensePart(s.World, s.Town).Houses);
    }
}
