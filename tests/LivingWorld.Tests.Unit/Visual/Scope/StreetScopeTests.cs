using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Visual.Scope;

/// <summary>AD-176: a rua de verdade chega ao cliente no escopo Cidade e no delta (só o que mudou), e quem viaja leva as células
/// da rota real, para o boneco andar por elas e não cortar caminho na tela.</summary>
public class StreetScopeTests
{
    private static StreetCellView Road(int x, StreetSurface surface, int band = 0, StreetWorkView? work = null) =>
        new(new CityId(Guid.Empty), new CellCoord(x, 0), surface, 5, false, false) { UseBand = band, Work = work };

    [Fact]
    public void Only_changed_road_cells_go_in_the_delta_and_the_reducer_rebuilds_the_same_roads()
    {
        var before = LivingScopeState.Empty with { Roads = [Road(1, StreetSurface.Trail), Road(2, StreetSurface.Dirt), Road(3, StreetSurface.Dirt)] };
        var after = LivingScopeState.Empty with
        {
            Roads = [Road(1, StreetSurface.Trail), Road(2, StreetSurface.Dirt, work: new StreetWorkView(StreetSurface.Gravel, 40, false, "treasury"))],
        };

        var delta = ScopeDeltaBuilder.Diff(1, before, after);

        Assert.Equal([new CellCoord(2, 0)], delta.RoadUpserts.Select(r => r.Cell));
        Assert.Equal([new CellCoord(3, 0)], delta.RoadRemoved);
        Assert.Equal(after.Roads, LivingDeltaReducer.Apply(before, delta).Roads);
    }

    [Fact]
    public void City_scope_carries_the_trodden_streets_of_the_city()
    {
        var (world, clock) = ScenarioRunner.Create(1);
        clock.Run(world, world.Calendar.HoursPerMonth * 4);
        var city = world.ActiveCities().First();

        var state = LivingScopeProjector.Build(world, new VisualScope(VisualScopeKind.City, city.Id.Value.ToString()));

        Assert.NotEmpty(state.Roads);
        Assert.All(state.Roads, r => Assert.Equal(city.Id, r.City));
    }

    [Fact]
    public void A_travelling_npc_carries_its_real_route_from_where_it_is_to_where_it_goes()
    {
        // #353: na vila de 1,5 m a ida de segundos chega no mesmo tick; no mapa de região (célula de ~250 m) a ida leva horas
        var (world, clock) = ScenarioRunner.Create(1, costWeights: ScenarioRunner.RegionalCostWeights);
        var city = world.ActiveCities().First();
        var scope = new VisualScope(VisualScopeKind.City, city.Id.Value.ToString());
        for (int hour = 0; hour < 48; hour++)
        {
            clock.Tick(world);
            var state = LivingScopeProjector.Build(world, scope);
            var walker = state.Npcs.FirstOrDefault(n => n.CurrentAction == ActionType.Travel && n.Route is { Count: > 2 });
            if (walker is null) continue;
            Assert.Equal(walker.Location, walker.Route![0]);
            for (int i = 1; i < walker.Route.Count; i++)
                Assert.True(Math.Max(Math.Abs(walker.Route[i].X - walker.Route[i - 1].X), Math.Abs(walker.Route[i].Y - walker.Route[i - 1].Y)) <= 1,
                    "a rota anda célula a célula");
            Assert.NotNull(walker.RouteArrivalAtMs);
            return;
        }
        Assert.Fail("ninguém viajou por mais de duas células em dois dias");
    }

    /// <summary>#597 (AD-406): no passo fino (1× a 300×) a rota chega ao cliente com a saída e a chegada do motor ao milissegundo, e o
    /// boneco que anda por ela no tempo entre as duas vai no passo real da pessoa. Antes, a hora cheia da saída e a hora de cima da chegada:
    /// a ida de um minuto saía desenhada numa hora inteira (0,01–0,05 m/s) e, na chegada de verdade, o boneco cruzava o resto da rota
    /// correndo (a praça da Cidade a 60×: 4,4 m/s; saltos de 30–45 m quando a rota aparecia no meio da hora).</summary>
    [Fact]
    public void In_the_fine_step_the_route_carries_the_engine_leg_to_the_millisecond_and_draws_a_walking_pace()
    {
        var (world, clock) = ScenarioRunner.Create(1);
        clock.Run(world, 30); // a rotina assentada, de hora em hora
        var city = world.ActiveCities().First();
        var scope = new VisualScope(VisualScopeKind.City, city.Id.Value.ToString());
        var paces = new List<double>();
        for (int step = 0; step < 4 * 3600 && paces.Count < 20; step += 2)
        {
            clock.Run(world, 1, 2000); // o Δ de 2 s do observador a 60×
            var state = LivingScopeProjector.Build(world, scope);
            foreach (var walker in state.Npcs)
            {
                if (walker.Route is not { Count: > 4 } route || world.FindNpc(walker.Id) is not { } npc || npc.TravelLegTo is null) continue;
                Assert.Equal(npc.ActionStartedAtMs, walker.RouteDepartedAtMs);
                Assert.Equal(npc.TravelLegEndMs, walker.RouteArrivalAtMs);
                double meters = 0;
                for (int i = 1; i < route.Count; i++)
                    meters += Math.Sqrt(Math.Pow(route[i].X - route[i - 1].X, 2) + Math.Pow(route[i].Y - route[i - 1].Y, 2)) * WorldScale.CellMeters;
                paces.Add(meters / ((walker.RouteArrivalAtMs!.Value - walker.RouteDepartedAtMs!.Value) / 1000.0));
            }
        }

        Assert.True(paces.Count >= 5, $"só {paces.Count} rotas no passo fino");
        // andando, não correndo (~3 m/s) nem parado: o passo de referência (1,4 m/s) com o chão, o corpo e a carga de cada um
        Assert.All(paces, pace => Assert.InRange(pace, 0.3, 2.5));
    }

    [Fact]
    public void Stone_paving_buys_the_stone_from_a_market_that_sells_it_and_hauls_it_by_road()
    {
        var (world, _) = ScenarioRunner.Create(5);
        var city = world.ActiveCities().First();
        var ground = world.Ground!;
        var stone = new ResourceType(world.StreetRules.StoneResourceId);
        var quarry = world.Workplaces.First();
        quarry.Deposit(stone, 500, world.EconomyRules);
        quarry.SetPrice(stone, 3);
        world.AddTechnology(new Technology(world.Npcs.First().Culture, PavingTechnique.Category, new TechnologyVector([3, 6, 3]), 0, city.Id, null, [city.Id]));
        int index = ground.IndexOf(city.Location);
        ground.SetSurface(index, GroundSurface.Dirt);
        ground.AddPasses(index, 50_000);
        city.CreditTreasury(new Money(1_000_000));
        long stockBefore = quarry.Stock[stone], cashBefore = quarry.Treasury.Amount;

        PavingDecision.Monthly(world, new TickContext(world, world.Rng, world.Scheduler));

        var work = Assert.Single(ground.Works);
        Assert.Equal(GroundSurface.Stone, work.Surface);
        Assert.True(quarry.Stock[stone] < stockBefore);
        Assert.True(quarry.Treasury.Amount > cashBefore);
    }
}
