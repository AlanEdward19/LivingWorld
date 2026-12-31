using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Integration.Visual;

/// <summary>AD-189: o que o cliente desenhava sem o motor dizer vem da projeção, lido do estado do motor: a direção do vento e a
/// folhagem no tempo do escopo, a curva do dia por hora (o clima não volta a cada tick), a luz do prédio e o alvo da intenção.</summary>
public sealed class EngineTruthProjectionTests
{
    private static (WorldState World, WorldClock Clock, VisualScope Scope) Running(ulong seed, int population, int days)
    {
        var (world, clock) = ScenarioRunner.Create(seed, initialPopulation: population);
        clock.Run(world, days * 24L);
        var scope = new VisualScope(VisualScopeKind.City, world.ActiveCities().First().Id.ToString());
        return (world, clock, scope);
    }

    [Fact]
    public void Scope_weather_carries_the_wind_direction_and_the_foliage_of_the_engine()
    {
        var (world, _, scope) = Running(5, 10, 140);
        var weather = LivingScopeProjector.Build(world, scope).Climate!.Weather!;
        var row = LivingWorld.Simulation.Climate.WeatherNow.RowAt(world, world.ActiveCities().First().Location)!;

        Assert.Equal(row.WindFromDeg, weather.WindFromDeg);
        Assert.NotNull(weather.Foliage);
        Assert.Equal(Math.Round(row.LeafPm / 1000.0, 2), weather.Foliage!.Fraction);
        Assert.Contains(weather.Foliage.Phase, new[] { "bare", "budding", "full", "falling" });
    }

    [Fact]
    public void The_climate_is_not_resent_when_only_the_hour_changed_and_the_client_reads_the_hour_from_the_curve()
    {
        var (world, clock, scope) = Running(6, 10, 30);
        clock.Run(world, 3); // longe da virada do dia
        var before = LivingScopeProjector.Build(world, scope);
        clock.Run(world, 1);
        var after = LivingScopeProjector.Build(world, scope);
        var delta = ScopeDeltaBuilder.Diff(world.CurrentDate.TotalHours, before, after);
        var weather = after.Climate!.Weather!;
        int hour = (int)(world.CurrentDate.TotalHours % world.Calendar.HoursPerDay);

        Assert.Null(delta.Climate);
        Assert.Equal(world.Calendar.HoursPerDay, weather.HourlyC!.Count);
        Assert.Equal(weather.TemperatureNowC, weather.HourlyC[hour]);
        Assert.Equal(weather.FeelsLikeC, weather.HourlyFeelsLikeC![hour]);
        Assert.Equal(after.Climate, LivingDeltaReducer.Apply(before, delta).Climate);
    }

    [Fact]
    public void The_climate_comes_back_when_the_weather_day_turns()
    {
        var (world, clock, scope) = Running(6, 10, 30);
        clock.Run(world, world.Calendar.HoursPerDay - 1 - world.CurrentDate.TotalHours % world.Calendar.HoursPerDay); // última hora
        var before = LivingScopeProjector.Build(world, scope);
        clock.Run(world, 1);

        Assert.NotNull(ScopeDeltaBuilder.Diff(1, before, LivingScopeProjector.Build(world, scope)).Climate);
    }

    [Fact]
    public void A_house_is_lit_after_sunset_only_while_someone_inside_is_awake()
    {
        var (world, clock, scope) = Running(7, 20, 20);
        // vai até as 22 h: noite em qualquer estação de Oxford
        clock.Run(world, (22 - world.CurrentDate.TotalHours % 24 + 24) % 24);
        var household = world.Households.Where(h => h.Dwelling is not null && h.Members.Count > 0).OrderBy(h => h.Id.Value).First();
        var members = household.Members.Select(m => world.FindNpc(m)!).Where(n => n.IsAlive).ToList();
        long tick = world.CurrentDate.TotalHours;
        foreach (var npc in members) { npc.ExitBuilding(); npc.MoveTo(household.Location, tick); npc.SetCurrentAction(ActionType.Sleep, tick); } // o corpo sai de onde estava
        bool Lit() => LivingScopeProjector.Build(world, scope).BuildingStates.Single(b => b.BuildingId == household.Dwelling!.Value.Value).Lit;

        Assert.True(ObservableProjector.IsNight(world));
        Assert.False(Lit());
        members[0].SetCurrentAction(ActionType.Idle, tick);
        Assert.True(Lit());
        members[0].MoveTo(new CellCoord(household.Location.X + 3, household.Location.Y), tick);
        Assert.False(Lit());
    }

    /// <summary>#189: o cliente recebe o fogo, a lenha e o sebo da casa; a janela só acende com o que queimar, e a despensa não conta lenha.</summary>
    [Fact]
    public void A_house_shows_its_fire_and_its_fuel_and_stays_dark_without_any()
    {
        var (world, clock, scope) = Running(7, 20, 19);
        var rules = world.HearthRules!;
        ResourceType fuel = new(rules.FuelResourceId), lamp = new(rules.LampResourceId);
        var household = world.Households.Where(h => h.Dwelling is not null && h.Members.Count > 0).OrderBy(h => h.Id.Value).First();
        void Stock(ResourceType resource, long units)
        {
            household.Withdraw(resource, household.Stock.GetValueOrDefault(resource));
            household.Deposit(resource, units);
        }
        BuildingStateVisual AtNight()
        {
            clock.Run(world, 24 + (22 - world.CurrentDate.TotalHours % 24 + 24) % 24); // passa por uma virada do dia: o fogo é do dia
            long tick = world.CurrentDate.TotalHours;
            foreach (var npc in household.Members.Select(m => world.FindNpc(m)!).Where(n => n.IsAlive))
            {
                npc.MoveTo(household.Location, tick);
                npc.SetCurrentAction(ActionType.Idle, tick);
            }
            return LivingScopeProjector.Build(world, scope).BuildingStates.Single(b => b.BuildingId == household.Dwelling!.Value.Value);
        }

        Stock(fuel, 400);
        Stock(lamp, 50);
        var warm = AtNight();
        Assert.True(warm.Heated);
        Assert.True(warm.Lit);
        Assert.Equal(household.Stock[fuel], warm.FirewoodUnits);
        Assert.Equal(household.Stock[lamp], warm.LampUnits);
        Assert.Equal(household.Stock.Where(s => s.Key != fuel && s.Key != lamp && s.Key.Id != rules.FibreResourceId).Sum(s => s.Value), warm.PantryUnits);

        // sem mata nem estoque na cidade: não há o que comprar, cortar ou catar
        world.UseHearth(rules with { Lamp = rules.Lamp with { UnitsPerWorkerDay = 0 } }, world.Hearth);
        foreach (var woods in world.Hearth!.Cities) (woods.Hectares, woods.StandingMilli) = (0, 0);
        foreach (var shop in world.Workplaces)
            foreach (var resource in new[] { fuel, lamp }) shop.Withdraw(resource, shop.Stock.GetValueOrDefault(resource));
        Stock(fuel, 0);
        Stock(lamp, 0);
        var house = world.Hearth.House(household.Id.Value)!; // nem o resto do feixe e da candeia já começados
        (house.EmberMilli, house.LampMilli) = (0, 0);
        var cold = AtNight();
        Assert.False(cold.Heated);
        Assert.False(cold.Lit);
        Assert.Equal(0, cold.FirewoodUnits);
    }

    [Fact]
    public void Without_the_rule_a_house_carries_no_fire_nor_fuel_fields()
    {
        var (world, _) = ScenarioRunner.Create(7, initialPopulation: 20, hearthRules: LivingWorld.Domain.Hearth.HearthRules.Disabled);
        var scope = new VisualScope(VisualScopeKind.City, world.ActiveCities().First().Id.ToString());
        Assert.All(LivingScopeProjector.Build(world, scope).BuildingStates, b => Assert.True(b.Heated is null && b.FirewoodUnits is null && b.LampUnits is null));
    }

    /// <summary>#540: a visita acordada também acende a casa de quem dorme; antes só o morador e o empregado contavam.</summary>
    [Fact]
    public void A_visitor_awake_lights_the_house_of_people_who_sleep()
    {
        var (world, clock, scope) = Running(7, 20, 20);
        clock.Run(world, (22 - world.CurrentDate.TotalHours % 24 + 24) % 24);
        var household = world.Households.Where(h => h.Dwelling is not null && h.Members.Count > 0).OrderBy(h => h.Id.Value).First();
        long tick = world.CurrentDate.TotalHours;
        foreach (var npc in world.AliveNpcIndex.Alive.ToList()) npc.SetCurrentAction(ActionType.Sleep, tick);
        bool Lit() => LivingScopeProjector.Build(world, scope).BuildingStates.Single(b => b.BuildingId == household.Dwelling!.Value.Value).Lit;
        Assert.False(Lit());

        var visitor = world.AliveNpcIndex.Alive.First(n => !household.Members.Contains(n.Id));
        visitor.ExitBuilding(); // o corpo sai da casa dele
        visitor.MoveTo(household.Location, tick);
        visitor.SetCurrentAction(ActionType.Idle, tick);
        Assert.True(Lit());
    }

    /// <summary>#540: a janela acende pelo minuto do pôr do sol, não pela hora cheia: ao escurecer às 17 h e pouco a rua ficava até 59 min com todas pretas.</summary>
    [Fact]
    public void Windows_light_up_at_the_minute_it_gets_dark()
    {
        var (world, clock, _) = Running(7, 20, 20);
        double sunset = 12 + world.Weather!.DaylightMinutes / 120.0;
        clock.Run(world, ((int)sunset - world.CurrentDate.TotalHours % 24 + 24) % 24);
        sunset = 12 + world.Weather!.DaylightMinutes / 120.0;
        Assert.InRange(sunset % 1, 0.05, 0.9); // o pôr cai no meio da hora (senão o teste não prova nada)
        Assert.False(LivingWorld.Simulation.Objects.HomeTending.IsDark(world), "a hora cheia ainda é dia");

        const int step = 60_000;
        clock.Run(world, (long)Math.Ceiling(sunset % 1 * 60) + 1, step);

        Assert.False(LivingWorld.Simulation.Objects.HomeTending.IsDark(world), "e segue dia pela hora cheia");
        Assert.True(ObservableProjector.IsNight(world));
    }

    [Fact]
    public void No_building_is_lit_at_noon()
    {
        var (world, clock, scope) = Running(7, 20, 20);
        clock.Run(world, (12 - world.CurrentDate.TotalHours % 24 + 24) % 24);

        Assert.False(ObservableProjector.IsNight(world));
        Assert.DoesNotContain(LivingScopeProjector.Build(world, scope).BuildingStates, b => b.Lit);
    }

    /// <summary>#515: desde a viagem de hora em hora (#353, AD-323) a ida de segundos ocupa 0 h e quase ninguém está na estrada na hora
    /// cheia (a vila de 40 não tinha nenhum viajante em 72 h e o teste passava a conferir 0). A amostra vem do passo fino (Δ de um
    /// minuto, o do jogo com jogador, AD-197c), onde a ida de segundos se vê na estrada; a mesma projeção serve os dois passos.</summary>
    [Fact]
    public void Every_traveller_carries_an_intent_target_that_is_where_its_route_ends()
    {
        var (world, clock, scope) = Running(8, 40, 3);
        int checkedTravellers = 0;
        var kinds = new HashSet<string>();
        for (int minute = 0; minute < 24 * 60; minute++)
        {
            clock.Tick(world, 60_000);
            var state = LivingScopeProjector.Build(world, scope);
            var markets = MarketIndex.BuildForTick(world);
            foreach (var visual in state.Npcs.Where(n => n.Route is { Count: > 0 }))
            {
                var npc = world.FindNpc(visual.Id)!;
                npc = LivingWorld.Simulation.Population.Family.ChildCare.OnTheWayWith(world, npc) ?? npc; // #201: a pequena no colo faz o caminho de quem a leva
                Assert.NotNull(visual.IntentTarget);
                Assert.Matches("^(workplace|household|building|npc|city|water|site|leaving):.+$", visual.IntentTarget!);
                Assert.Equal(BehaviorDecisionSystem.TravelIntentTargetFor(world, npc, markets), visual.IntentTarget);
                Assert.Contains(BehaviorDecisionSystem.TravelDestinationFor(world, npc, markets), CellsOf(world, visual.IntentTarget!, npc));
                kinds.Add(visual.IntentTarget!.Split(':')[0]);
                checkedTravellers++;
            }
        }

        Assert.True(checkedTravellers > 20, $"viajantes conferidos: {checkedTravellers}");
        Assert.True(kinds.Count >= 2, "tipos de alvo vistos: " + string.Join(",", kinds));
    }

    /// <summary>As células do alvo "tipo:id", lidas do mundo (a casa vale na porta e na cama dela), para conferir contra o destino.</summary>
    private static List<CellCoord?> CellsOf(WorldState world, string target, LivingWorld.Domain.Population.Npc npc)
    {
        var (kind, id) = (target.Split(':')[0], target[(target.IndexOf(':') + 1)..]);
        var rest = LivingWorld.Simulation.Behavior.Resolvers.RestPlaceResolver.Resolve(world, npc).Location;
        switch (kind)
        {
            case "workplace": return [world.FindWorkplace(new LivingWorld.Domain.Shared.WorkplaceId(long.Parse(id)))?.Location];
            case "household":
                var h = world.FindHousehold(new LivingWorld.Domain.Shared.HouseholdId(long.Parse(id)));
                return [h?.Location, rest];
            case "building": return [rest];
            case "city": return [world.Cities.FirstOrDefault(c => c.Id.Value.ToString() == id)?.Location];
            case "leaving":
                return [world.Invention?.Leavings?.FirstOrDefault(l => l.Id == long.Parse(id)) is { } l ? new CellCoord(l.X, l.Y) : null];
            default:
                var xy = id.Split(',');
                return [new CellCoord(int.Parse(xy[0]), int.Parse(xy[1]))];
        }
    }
}
