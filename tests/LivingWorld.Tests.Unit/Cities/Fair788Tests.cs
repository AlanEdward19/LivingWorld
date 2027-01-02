using LivingWorld.Api.Visual.Projection;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#788: a feira de sábado se vê: as barracas no largo e quem foi a elas, só enquanto ela está aberta. A feira daqui é a que abre sozinha, com as quatro barracas (<see cref="SandboxFixtures.WithoutFairSellers"/>);
/// quem vende nelas é de <see cref="FairSellers1027Tests"/>.</summary>
public class Fair788Tests
{
    private const long Hour = WorldMillis.PerHour, Day = 24 * Hour;

    private static LivingScopeState CityOf(WorldState world) =>
        LivingScopeProjector.Build(world, new VisualScope(VisualScopeKind.City, world.ActiveCities().Single().Id.ToString()));

    [Theory]
    [InlineData(275)]
    [InlineData(11)]
    [InlineData(280)]
    public void On_saturday_the_stalls_are_in_the_square_with_who_went_and_on_sunday_there_is_nothing(ulong seed)
    {
        var run = Couple(body: false, 7, seed, root => SandboxFixtures.WithoutFashion(SandboxFixtures.WithoutFairSellers(root))); // #1534: a cena precisa de casa com a despensa baixa no sábado; em 24 sementes, ninguém vai à feira em 2 sem as lojas novas e em 3 com elas
        LivingScopeState? before = null;
        var seen = new HashSet<NpcId>();
        int open = 0;
        bool eight = false;
        Live(run, 7, world =>
        {
            long now = world.CurrentDate.TotalMilliseconds, day = now / Day, hour = now % Day / Hour;
            if (day < 5) return;
            var state = CityOf(world);
            Assert.Equal(day == 5 && hour is >= 7 and < 13, state.Fairs.Count == 1);
            if (before is not null) Assert.Equal(state, LivingDeltaReducer.Apply(before, ScopeDeltaBuilder.Diff(state.Tick, before, state))); // o delta leva a feira que abre, muda e fecha
            before = state;
            var there = world.Npcs.Where(n => FairGround.StallOf(world, n) is not null).ToList();
            if (state.Fairs.Count == 0) { Assert.Empty(there); return; }

            open++;
            var fair = state.Fairs[0];
            eight |= hour == 8;
            Assert.Equal((5 * Day + 7 * Hour, 5 * Day + 13 * Hour), (fair.OpensAtMs, fair.ClosesAtMs));
            Assert.Equal(4, fair.Stalls.Count);
            var good = Assert.Single(fair.Goods);
            var store = world.Workplaces.Single(w => w.Id.Value == fair.Id);
            Assert.Equal((store.Stock.GetValueOrDefault(new(good.ResourceId)), store.Prices[new(good.ResourceId)]), (good.Quantity, good.Price));
            foreach (var npc in there) // quem está na feira está no retrato, numa célula de barraca; o motor segue com ele fora
            {
                seen.Add(npc.Id);
                Assert.True(CareerWork.IsAway(world, npc));
                var drawn = state.Npcs.Single(n => n.Id == npc.Id);
                Assert.Contains(drawn.Location, fair.Stalls.Select(s => s.Cell));
                Assert.Equal("stall", drawn.ActionTarget?.Kind); // virado para a mesa
                Assert.Contains(CityProjector.Build(world, npc.City).Value!.Residents, r => r.Id == npc.Id && fair.Stalls.Any(s => s.Cell == r.Location));
            }

            foreach (var npc in world.Npcs.Where(n => n.IsAlive && CareerWork.IsAway(world, n) && !there.Contains(n) && !DailyCar.OnRoad(world, n))) Assert.DoesNotContain(state.Npcs, n => n.Id == npc.Id); // no turno (ao volante na rua, a #296 o mostra), a caminho ou em outra loja
        });
        Assert.True(open > 0 && eight);
        Assert.NotEmpty(seen);
        Assert.True(seen.Count >= run.World.Food!.Houses.Count(h => h.FairRuns > 0), $"{seen.Count} pessoas vistas na feira"); // toda casa que foi foi vista
    }

    /// <summary>#1143: a cidade do local muda no meio da hora (fundada ou fundida) e a rua dela passa por outro lugar: as barracas de agora são as que o mundo reaberto monta, não as da conta de antes.</summary>
    [Fact]
    public void The_stalls_follow_the_city_within_the_hour_in_the_reopened_world_too()
    {
        var run = Couple(body: false, 7, 275, root => SmallMaps.OldNeighborhood(root)); // #468: no chão de antes, em que a rua da cidade ao lado passa pelas barracas
        while (run.World.CurrentDate.TotalMilliseconds < 5 * Day + 8 * Hour) run.Host.Cycle(run.Service);
        var world = run.World;
        var store = Assert.Single(FairGround.OpenIn(world, world.ActiveCities().Single().Id));
        var before = FairGround.PlacesOf(world, store);
        // outra cidade com o largo ao lado: a rua dela passa onde estavam as barracas
        var beside = new CellCoord(before[0].Cell.X - 8, before[0].Cell.Y);
        var other = new LivingWorld.Domain.Cities.City(world.NextCityId(), beside, world.CurrentDate.TotalHours, store.City, LivingWorld.Domain.Cities.AggregatePopulationPool.Empty, name: "Outra");
        world.AddCity(other);
        store.JoinCity(other.Id);
        var after = FairGround.PlacesOf(world, store); // antes de reabrir: carregar prédios já refaz a conta
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

        Assert.Equal(FairGround.PlacesOf(reopened, reopened.FindWorkplace(store.Id)!), after);
        Assert.NotEqual(before, after);
    }

    /// <summary>#468: no bairro antigo e no de hoje, em que a parede mais perto do largo fica na calçada (fora do traçado das ruas).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_stalls_lean_on_the_walls_and_close_no_street_and_no_door(bool tight)
    {
        var run = Couple(body: false, 7, 275, root => { SandboxFixtures.WithoutFairSellers(root); if (tight) SmallMaps.OldNeighborhood(root); });
        while (run.World.CurrentDate.TotalMilliseconds < 5 * Day + 8 * Hour) run.Host.Cycle(run.Service);
        var world = run.World;
        var fair = Assert.Single(CityOf(world).Fairs);
        var roads = CityOf(world).Roads.ToDictionary(r => r.Cell);
        var streets = CityStreets.Of(world, world.ActiveCities().Single()).Cells.ToHashSet();
        var doors = world.Buildings.Select(b => PlayerGround.DoorOf(b)).Where(d => d is not null).Select(d => d!.Value.Doorstep).ToHashSet();
        Assert.Equal(fair.Stalls.Count, fair.Stalls.Select(s => s.Cell).Distinct().Count());
        Assert.All(fair.Stalls, stall =>
        {
            Assert.Null(PlayerGround.BuildingIdAt(world, stall.Cell));
            Assert.DoesNotContain(stall.Cell, doors);
            if (roads.TryGetValue(stall.Cell, out var road)) Assert.True(road.Square || !streets.Contains(stall.Cell), $"{stall.Cell} é rua"); // só o largo e a calçada dele
            var (dx, dy) = stall.Side switch { 0 => (0, -1), 1 => (1, 0), 2 => (0, 1), _ => (-1, 0) };
            Assert.NotNull(PlayerGround.BuildingIdAt(world, new CellCoord(stall.Cell.X + dx, stall.Cell.Y + dy))); // a mesa na parede: o meio da célula fica livre
        });
    }

    [Fact]
    public void Without_the_number_of_stalls_nobody_and_nothing_shows_and_the_drawing_never_changes_the_world()
    {
        string Week(int? stalls, bool look)
        {
            var run = Couple(body: false, 7, 275, root =>
            {
                SandboxFixtures.WithoutFairSellers(root);
                var fair = SandboxFixtures.Shopping349(root)["groceries"]!["stores"]![1]!["fair"]!.AsObject();
                if (stalls is null) fair.Remove("stalls");
            });
            Live(run, 7, world =>
            {
                if (!look && stalls is not null) return;
                var state = CityOf(world);
                if (stalls is null) Assert.True(state.Fairs.All(f => f.Stalls.Count == 0) && world.Npcs.All(n => FairGround.StallOf(world, n) is null));
            });
            return WorldSnapshot.Serialize(run.World);
        }

        string plain = Week(4, look: false);
        Assert.Equal(plain, Week(4, look: true)); // olhar não muda o mundo
        Assert.Equal(plain.Replace(",\"Stalls\":4", ""), Week(null, look: true)); // nem o dado do desenho
    }

    /// <summary>O mundo gravado antes da #788 (sem o número de barracas no JSON) reabre e se grava igual, byte por byte.</summary>
    [Fact]
    public void A_world_saved_before_the_issue_reopens_to_the_same_canonical_hash()
    {
        string now = WorldSnapshot.Serialize(Couple(body: false, 7, 275, root => SandboxFixtures.WithoutFairSellers(root)).World), before = now.Replace(",\"Stalls\":4", "");
        Assert.NotEqual(now, before);
        Assert.Equal(before, WorldSnapshot.Serialize(WorldSnapshot.Deserialize(before)));
    }

    /// <summary>O sábado gravado no meio de uma ida à feira, sem a barraca escolhida no JSON (como antes do campo): reabre com o mesmo hash canônico do mundo com o campo nulo.</summary>
    [Fact]
    public void A_saturday_saved_in_the_middle_of_a_trip_without_the_chosen_stall_reopens_the_same()
    {
        var run = Couple(body: false, 7, 275, root => SandboxFixtures.WithoutFairSellers(root));
        var world = run.World;
        while (world.Food?.Houses.Any(h => h.Trip?.Stall is not null) != true)
        {
            Assert.True(world.CurrentDate.TotalMilliseconds < 6 * Day, "ninguém foi à feira");
            run.Host.Cycle(run.Service);
        }

        string now = WorldSnapshot.Serialize(world), before = System.Text.RegularExpressions.Regex.Replace(now, ",\"Stall\":\\d+", "");
        Assert.NotEqual(now, before);
        var reopened = WorldSnapshot.Deserialize(before);
        foreach (var house in world.Food!.Houses.Where(h => h.Trip is not null)) house.Trip!.Stall = null;
        world.FoodChanged();
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened)); // só a barraca saiu do mundo
        foreach (var npc in world.Npcs) Assert.Equal(FairGround.StallOf(world, npc), FairGround.StallOf(reopened, reopened.FindNpc(npc.Id)!)); // a ida antiga usa a conta pelo id
    }

    private static Workplace FairOf(WorldState world) => world.Workplaces.Single(w => w.LocationType.Id == 7);

    private static void Until(Run run, long ms)
    {
        while (run.World.CurrentDate.TotalMilliseconds < ms) run.Host.Cycle(run.Service);
    }

    /// <summary>Quem chega vai para a barraca vazia; só com todas ocupadas duas pessoas repartem uma. E ninguém troca de barraca quando os outros vão embora.</summary>
    [Fact]
    public void Who_arrives_goes_to_the_empty_stall_and_keeps_it_when_the_others_leave()
    {
        var run = Couple(body: false, 8, 275, root => SandboxFixtures.WithoutFairSellers(root));
        Until(run, 5 * Day + 8 * Hour);
        var world = run.World;
        long now = world.CurrentDate.TotalMilliseconds;
        var store = FairOf(world);
        Assert.Equal(4, FairGround.StallsOf(world, store).Count);
        var people = world.Households.Select(h => (House: world.Food!.Of(h.Id.Value)!, Npc: h.Members.Select(m => world.FindNpc(m)!).First(n => n.IsAlive))).Where(p => p.House is not null).ToList();
        Assert.Equal(5, people.Count);
        foreach (var (house, _) in people) house.Trip = null;
        world.FoodLedger().Out = people.Count;
        foreach (var (house, npc) in people)
            house.Trip = new GroceryTrip { Npc = npc.Id.Value, Store = store.Id.Value, AtMs = now, BackMs = now + Hour, Fair = true, Stall = FairGround.Pick(world, store, npc, now) };

        var at = people.Select(p => FairGround.StallOf(world, p.Npc)!.Value.Cell).ToList();
        Assert.Equal(4, at.Take(4).Distinct().Count()); // quatro barracas, quatro pessoas
        Assert.Equal([1, 1, 1, 2], at.GroupBy(c => c).Select(g => g.Count()).Order()); // a quinta reparte uma só
        foreach (var (house, _) in people.Take(4)) house.Trip = null;
        Assert.Equal(at[4], FairGround.StallOf(world, people[4].Npc)!.Value.Cell); // sozinha, fica onde estava
        // a ida gravada antes não tem a barraca: vale a conta pelo id
        people[4].House.Trip!.Stall = null;
        Assert.Equal(FairGround.StallsOf(world, store)[(int)(people[4].Npc.Id.Value % 4)], FairGround.StallOf(world, people[4].Npc));
    }

    /// <summary>Um largo de raio 5 com a feira neste ponto.</summary>
    private static void BigSquare(System.Text.Json.Nodes.JsonObject root, (int X, int Y) at)
    {
        SandboxFixtures.WithoutFairSellers(root);
        root["CityLayout"]!["SquareRadiusCells"] = 5;
        var fair = root["Workplaces"]!.AsArray().Single(w => (int)w!["LocationTypeId"]! == 7)!;
        (fair["X"], fair["Y"]) = at;
    }

    /// <summary>O primeiro ponto do bairro, na ordem das linhas, em que as quatro barracas encostam na parede a mais de três células: a planta do bairro pode mudar sem mexer aqui.</summary>
    private static readonly Lazy<(int X, int Y)?> FarFromTheWalls = new(() =>
    {
        (int X, int Y)[] sides = [(0, -1), (1, 0), (0, 1), (-1, 0)];
        foreach (var at in Enumerable.Range(0, 30).SelectMany(y => Enumerable.Range(0, 30).Select(x => (X: x, Y: y))))
        {
            var world = Couple(body: false, 8, 275, root => BigSquare(root, at)).World;
            var store = FairOf(world);
            if (!PlayerGround.Walkable(world, store.Location)) continue;
            var stalls = FairGround.StallsOf(world, store);
            if (stalls.Count == 4 && stalls.All(s => BuildingGroundIndex.Covered(world, new CellCoord(s.Cell.X + sides[s.Side].X, s.Cell.Y + sides[s.Side].Y)) && Cheb(s.Cell, store.Location) > 3)) return at;
        }

        return null;
    });

    private static int Cheb(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>De cada casa se chega a pé a cada barraca e ao ponto da feira, e com quatro pessoas comprando ninguém divide a célula com ninguém nem está dentro de um prédio.</summary>
    [Theory]
    [InlineData(275)]
    [InlineData(11)]
    [InlineData(280)]
    public void Every_stall_is_reached_on_foot_from_every_home_and_nobody_stands_on_anyone(ulong seed)
    {
        var run = Couple(body: false, 7, seed, root => SandboxFixtures.WithoutFairSellers(root));
        Until(run, 5 * Day + 8 * Hour);
        var world = run.World;
        var store = FairOf(world);
        var stalls = FairGround.StallsOf(world, store);
        Assert.Equal(4, stalls.Count);
        Assert.DoesNotContain(store.Location, stalls.Select(s => s.Cell)); // no ponto para quem vem ver gente
        foreach (var home in world.Households)
        {
            var door = PlayerGround.DoorOf(world.FindBuilding(home.Dwelling!.Value)!)!.Value.Doorstep;
            var who = world.FindNpc(home.Members[0])!;
            foreach (var goal in stalls.Select(s => s.Cell).Append(store.Location))
                Assert.True(goal == door || PlayerWalk.Route(world, who, 0, door, goal, c => PlayerGround.At(world, c)) is { Count: > 0 }, $"de {door} não se chega a {goal}");
        }

        while (world.CurrentDate.TotalMilliseconds < 5 * Day + 13 * Hour)
        {
            run.Host.Cycle(run.Service);
            var there = world.Npcs.Where(n => FairGround.StallOf(world, n) is not null).Select(n => FairGround.StallOf(world, n)!.Value.Cell).ToList();
            if (there.Count <= stalls.Count) Assert.Equal(there.Count, there.Distinct().Count());
            foreach (var cell in there)
            {
                Assert.Null(PlayerGround.BuildingIdAt(world, cell));
                Assert.DoesNotContain(world.Npcs, n => n.IsAlive && !CareerWork.IsAway(world, n) && n.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Travel && n.Interior is null && PlayerGround.PoseOf(world, n) == cell);
            }
        }
    }

    /// <summary>Em frente a qualquer barraca o jogador tem "comprar", também na que fica longe do ponto da feira; fora do alcance delas, não.</summary>
    [Fact]
    public void In_front_of_any_stall_the_player_can_buy()
    {
        var run = Couple(body: true, 8, 275, root => BigSquare(root, FarFromTheWalls.Value!.Value));
        Until(run, 5 * Day + 8 * Hour);
        for (int i = 0; i < 60 && run.Marina.CurrentAction == ActionType.Travel; i++) run.Host.Cycle(run.Service); // quem está a caminho tem a pose da rota, não a célula em que o teste a põe
        var world = run.World;
        var store = FairOf(world);
        var stalls = FairGround.StallsOf(world, store);
        Assert.Contains(stalls, s => Cheb(s.Cell, store.Location) > 1); // o caso da revisão: a barraca além do ponto
        run.Marina.CreditWallet(new Money(100));
        if (run.Marina.Interior is not null) run.Marina.ExitBuilding(); // e quem está em casa sai antes
        InteractionOffer? Stall() => PlayerInteractions.Offers(world, run.Marina).SingleOrDefault(o => o.Kind == "stall" && o.Id == store.Id.Value);
        foreach (var stall in stalls)
        {
            run.Marina.MoveTo(stall.Cell, world.CurrentDate.TotalHours);
            Assert.Contains("buy", Stall()!.Verbs);
        }

        var far = Enumerable.Range(0, 30).SelectMany(x => Enumerable.Range(0, 30).Select(y => new CellCoord(x, y)))
            .First(c => Cheb(c, store.Location) > 1 && stalls.All(s => Cheb(c, s.Cell) > 1) && PlayerGround.Walkable(world, c));
        run.Marina.MoveTo(far, world.CurrentDate.TotalHours);
        Assert.Null(Stall());
    }

    /// <summary>O largo maior: as barracas procuram a parede até a borda dele, em vez de se juntarem no meio (o alcance fixo era de três células).</summary>
    [Fact]
    public void In_a_bigger_square_the_stalls_still_lean_on_the_walls() => Assert.NotNull(FarFromTheWalls.Value);
}
