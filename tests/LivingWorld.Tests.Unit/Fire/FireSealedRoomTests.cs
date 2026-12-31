using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#1018: ninguém sai do prédio em chamas atravessando parede. Do cômodo sem passagem até a porta sai-se pela janela ou arrombando, e o motor diz qual;
/// o desmaiado vai pelo caminho de quem o leva, do começo ao fim.</summary>
public class FireSealedRoomTests
{
    private const int Step = 300_000;
    private static readonly FireRules Rules = FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0, GrowthPerStep = 0.1, HelpWill = 1, HelpWillAltruism = 1, WakePerStep = 1, HarmMin = 0, HarmMax = 0 };

    private static readonly (int X, int Y)[] Sides = [(0, -1), (-1, 0), (1, 0), (0, 1)];

    /// <summary>As células do térreo e a da porta, locais.</summary>
    private static (HashSet<CellCoord> Cells, CellCoord Door, CellCoord Origin) Plan(Building house)
    {
        var origin = house.Position!.Value;
        var door = PlayerGround.DoorOf(house)!.Value.Door;
        return ([.. BuildingLayoutCache.Of(house).Layout.FloorLayouts[0].Cells.Select(c => c.Cell)], new CellCoord(door.X - origin.X, door.Y - origin.Y), origin);
    }

    /// <summary>Fecha uma célula do térreo por todos os lados de dentro: encostada na rua (<paramref name="outer"/>) ou no meio da casa. Devolve a casa e a célula, do mundo.</summary>
    private static (Building House, CellCoord Cell)? Seal(FireWorlds v, bool outer)
    {
        foreach (var house in v.World.Buildings.Where(b => b.Position is not null && PlayerGround.DoorOf(b) is not null && b.Edit is null).OrderBy(b => b.Id.Value))
        {
            var (cells, door, origin) = Plan(house);
            foreach (var cell in cells.OrderBy(c => c.Y).ThenBy(c => c.X))
            {
                bool edge = Sides.Any(s => !cells.Contains(new CellCoord(cell.X + s.X, cell.Y + s.Y)));
                if (edge != outer || cell == door || Sides.Any(s => door == new CellCoord(cell.X + s.X, cell.Y + s.Y))) continue;
                house.Edit = new HomeEdit { Edges = [.. Sides.Select(s => new EdgeEdit(0, cell.X, cell.Y, cell.X + s.X, cell.Y + s.Y, "wall"))] };
                return (house, new CellCoord(origin.X + cell.X, origin.Y + cell.Y));
            }
        }

        return null;
    }

    /// <summary>As paredes que o caminho atravessa: (de dentro para a rua, de dentro para dentro).</summary>
    private static (int Outer, int Inner) Walls(WorldState world, Building house, IReadOnlyList<CellCoord> path)
    {
        int outer = 0, inner = 0;
        for (int i = 1; i < path.Count; i++)
        {
            var (a, b) = (PlayerGround.At(world, path[i - 1]), PlayerGround.At(world, path[i]));
            if (a?.Building.Id != house.Id && b?.Building.Id != house.Id) continue;
            Assert.True(Math.Max(Math.Abs(path[i].X - path[i - 1].X), Math.Abs(path[i].Y - path[i - 1].Y)) == 1, $"salto de {path[i - 1]} a {path[i]}");
            if (!(a ?? b)!.Value.Closed(path[i - 1], path[i])) continue;
            if (a is null || b is null) outer++;
            else inner++;
        }

        return (outer, inner);
    }

    [Theory]
    [InlineData(true, "Saindo pela janela")]
    [InlineData(false, "Arrombando a passagem para sair")]
    public void Who_is_shut_in_a_room_leaves_by_the_window_or_breaks_out_and_the_engine_says_which(bool outer, string label)
    {
        var v = new FireWorlds(3, Rules);
        var found = Seal(v, outer);
        Assert.True(found is not null, "nenhuma casa com uma célula assim");
        var (house, cell) = found.Value;
        var npc = v.World.AliveNpcIndex.Alive.First(n => n.City == house.City && FireCrew.Able(v.World, n) && n.CarriedBy is null && n.Arms is null && n.BodyTask is null);
        npc.ExitBuilding();
        npc.MoveTo(cell, v.Ctx.CurrentTick);
        npc.SetCurrentActionAtMs(ActionType.Idle, v.Ctx.CurrentMs);
        var fire = Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 100)!;
        var to = FireCrew.SpotsAround(v.World, fire, house)[0];
        int health = npc.Health;
        FireCrew.Send(v.World, v.Ctx, Rules, fire, npc, FireCrew.Flee, cell, to, v.Ctx.CurrentMs, 0);

        var path = FireExit.RouteOf(v.World, npc, to)!;
        Assert.Equal((cell, to), (path[0], path[^1]));
        Assert.Equal(outer ? (1, 0) : (0, 1), Walls(v.World, house, path));
        Assert.Equal(label, FireCrew.ViewOf(v.World, npc)!.Label);
        Assert.Equal(outer ? health : health - Rules.BreachHarm, npc.Health);
        Assert.Equal(!outer, npc.TravelLegEndMs - v.Ctx.CurrentMs >= Rules.BreachSeconds * 1000L);
    }

    /// <summary>As células com móvel do térreo, do mundo.</summary>
    private static HashSet<CellCoord> Furniture(WorldState world, Building house) =>
        [.. HomeFurniture.CellsOf(HomeFurniture.Of(house, world.ObjectCatalog!), world.ObjectCatalog!, 0).Select(c => new CellCoord(house.Position!.Value.X + c.X, house.Position.Value.Y + c.Y))];

    [Fact]
    public void Furniture_that_shuts_a_corner_is_climbed_over_and_the_engine_says_so_and_where_there_is_a_way_round_it_is_taken()
    {
        var (world, clock) = ScenarioLoaderV2.LoadWorld(SandboxFixtures.Parse().ToJsonString()).Value; // a vila de código não tem móvel
        world.UseFire(Rules);
        clock.Run(world, 24);
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new FireWorlds.Sink());
        int shut = 0, round = 0;
        foreach (var house in world.Buildings.Where(b => b.Position is not null && b.Edit is null && b.UnderWork is null && PlayerGround.DoorOf(b) is not null).OrderBy(b => b.Id.Value).ToList())
        {
            if (Furniture(world, house).Count == 0) continue;
            Check(house);
            // e com um canto fechado: um móvel de uma célula em cada vizinha livre da célula mais longe da porta
            var small = world.ObjectCatalog!.Objects.First(o => ObjectFootprint.SizeOf(o) == (1, 1)).Id;
            var taken = Furniture(world, house);
            var (plan, exit, corner) = Plan(house);
            var far = plan.Where(c => !taken.Contains(new CellCoord(corner.X + c.X, corner.Y + c.Y))).OrderByDescending(c => Math.Abs(c.X - exit.X) + Math.Abs(c.Y - exit.Y)).ThenBy(c => c.Y).ThenBy(c => c.X).First();
            house.Edit = new HomeEdit
            {
                Added = [.. plan.Where(c => c != far && c != exit && Math.Max(Math.Abs(c.X - far.X), Math.Abs(c.Y - far.Y)) == 1).OrderBy(c => c.Y).ThenBy(c => c.X)
                    .Select(c => new EditedPiece(small, 0, 0, c.X, c.Y, 0))],
            };
            Check(house);
        }

        Assert.True(round > 0 && shut > 0, $"contornou {round}, por cima {shut}");

        void Check(Building house)
        {
            var pieces = Furniture(world, house);
            var (cells, door, origin) = Plan(house);
            var doorstep = PlayerGround.DoorOf(house)!.Value.Doorstep;
            CellCoord Out(CellCoord c) => new(origin.X + c.X, origin.Y + c.Y);
            // de que células se chega à porta sem parede nem móvel no caminho (a mesma regra do passo)
            var open = new HashSet<CellCoord> { Out(door) };
            var queue = new Queue<CellCoord>(open);
            while (queue.TryDequeue(out var at))
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        var next = new CellCoord(at.X + dx, at.Y + dy);
                        if (!pieces.Contains(next) && cells.Contains(new CellCoord(next.X - origin.X, next.Y - origin.Y))
                            && PlayerGround.TerrainRefusal(world, 0, null, next, at, c => PlayerGround.At(world, c)) is null && open.Add(next)) queue.Enqueue(next);
                    }

            var npc = world.AliveNpcIndex.Alive.First(n => n.City == house.City && FireCrew.Able(world, n) && n.CarriedBy is null && n.Arms is null && n.BodyTask is null);
            foreach (var cell in cells.Select(Out).Where(c => !pieces.Contains(c)))
            {
                var path = FireExit.Path(world, npc, cell, doorstep);
                if (Walls(world, house, path) != (0, 0)) continue; // a planta mesma não dá passagem: é o outro caso
                bool over = path.Any(pieces.Contains);
                Assert.True(over != open.Contains(cell), $"casa {house.Id.Value}, {cell}: por cima do móvel {over}");
                if (!over) { round++; continue; }
                if (shut++ > 0) continue;
                npc.ExitBuilding();
                npc.MoveTo(cell, ctx.CurrentTick);
                npc.SetCurrentActionAtMs(ActionType.Idle, ctx.CurrentMs);
                var fire = Fires.IgniteBuilding(world, ctx, "cozinha", house, 100)!;
                FireCrew.Send(world, ctx, Rules, fire, npc, FireCrew.Flee, cell, FireCrew.SpotsAround(world, fire, house)[0], ctx.CurrentMs, 0);
                Assert.Equal("Passando por cima dos móveis", FireCrew.ViewOf(world, npc)!.Label);
            }
        }
    }

    [Fact]
    public void Who_has_a_way_to_the_door_crosses_no_wall_and_says_nothing()
    {
        var v = new FireWorlds(3, Rules);
        var house = v.SleepingHouse();
        var npc = v.Sleepers(house.Id.Value).First(n => FireCrew.Able(v.World, n));
        var fire = Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 100)!;
        var from = FireCrew.IndoorCell(v.World, npc, fire);
        var to = FireCrew.SpotsAround(v.World, fire, house)[0];
        npc.ExitBuilding();
        npc.MoveTo(from, v.Ctx.CurrentTick);
        FireCrew.Send(v.World, v.Ctx, Rules, fire, npc, FireCrew.Flee, from, to, v.Ctx.CurrentMs, 0);
        Assert.Equal((0, 0), Walls(v.World, house, FireExit.RouteOf(v.World, npc, to)!));
        Assert.Null(FireCrew.ViewOf(v.World, npc));
    }

    [Fact]
    public void The_unconscious_carries_the_route_and_the_hours_of_who_takes_them_out()
    {
        var v = new FireWorlds(3, Rules);
        var house = v.SleepingHouse();
        var who = v.Sleepers(house.Id.Value).First(n => FireCrew.Able(v.World, n));
        who.SetBodyTask(new BodyTask(Fainting.FaintAction, v.Ctx.CurrentMs, v.Ctx.CurrentMs + 40 * Step));
        Assert.NotNull(Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 100));
        Npc? bearer = null;
        for (int i = 0; i < 400 && bearer is null; i++)
        {
            v.Clock.Tick(v.World, Step / 100);
            bearer = FireRescue.BearerOf(v.World, who);
        }

        Assert.NotNull(bearer);
        var state = LivingScopeProjector.Build(v.World, new VisualScope(VisualScopeKind.City, house.City.ToString()));
        var (mine, theirs) = (state.Npcs.Single(n => n.Id == who.Id), state.Npcs.Single(n => n.Id == bearer.Id));
        Assert.NotNull(mine.Route);
        Assert.Equal(theirs.Route, mine.Route);
        Assert.Equal((theirs.RouteDepartedAtMs, theirs.RouteArrivalAtMs), (mine.RouteDepartedAtMs, mine.RouteArrivalAtMs));
        Assert.Equal((0, 0), Walls(v.World, house, mine.Route!));
        Assert.Equal(("carried", (long?)bearer.Id.Value), (mine.Observable!.Body!.Pose, mine.Observable.Body.With));

        for (int i = 0; i < 300 && FireRescue.BearerOf(v.World, who) is not null; i++) v.Clock.Tick(v.World, Step / 100);
        Assert.NotEqual(house.Id.Value, PlayerGround.InsideBuilding(v.World, who));
        Assert.Equal(bearer.CurrentLocation, who.CurrentLocation);
    }
}
