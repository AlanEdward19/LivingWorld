using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#674 (AD-428): a cerca do quintal vale para as pessoas. O lavrador não trabalha no quintal dos outros nem no caminho da porta deles, quem
/// anda contorna o quintal (e nenhuma trilha nasce nele) e ninguém fica sem caminho. O controle é a mesma vila com <c>StreetRules.OpenYards</c>.</summary>
public class YardFence674Tests
{
    [Theory]
    [InlineData(1UL)]
    [InlineData(3UL)]
    public void A_farm_of_the_big_town_has_a_stand_for_the_whole_crew_and_none_in_a_yard_or_on_a_front_path(ulong seed)
    {
        var (world, _) = MenuWorlds.Load("grande-metropole", seed);
        var yards = YardStats.Of(world);
        int farms = 0;
        foreach (var farm in world.Workplaces.Where(w => WorkStands.IsField(w) && w.Building is not null))
        {
            var building = world.FindBuilding(farm.Building!.Value)!;
            const int Crew = 40; // mais que a turma de qualquer lavoura da Cidade
            var stands = WorkStands.Of(world, building, farm, WorkStands.BlockedCells(world), Crew);
            farms++;
            Assert.DoesNotContain(stands, yards.Yards.ContainsKey);
            Assert.DoesNotContain(stands, yards.FrontPaths.ContainsKey);
            Assert.True(stands.Distinct().Count() * WorkStands.LimitOf(world, farm) >= Crew, $"lavoura {farm.Id}: {stands.Length} postos para {Crew}"); // #638
        }
        Assert.True(farms > 0);

        var (open, _) = MenuWorlds.Load("grande-metropole", seed, streets: s => s with { OpenYards = true });
        var control = YardStats.Of(open);
        Assert.Contains(open.Workplaces.Where(w => WorkStands.IsField(w) && w.Building is not null),
            farm => WorkStands.Of(open, open.FindBuilding(farm.Building!.Value)!, farm, WorkStands.BlockedCells(open), 40).Any(control.Yards.ContainsKey));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Over_two_working_days_every_farmhand_of_the_big_town_is_in_the_field_and_nobody_idles_in_a_neighbours_yard()
    {
        var fenced = Run(open: false);
        Assert.True(fenced.FarmHands > 1000, fenced.Line("cercado"));
        Assert.True(fenced is { HandsInYards: 0, HandsOnFrontPaths: 0, StandingInYards: 0 }, fenced.Line("cercado"));
        var control = Run(open: true);
        Assert.True(control.YardsWorked.Count > 10 && control.HandsOnFrontPaths > 0, control.Line("aberto"));

        static YardStats Run(bool open)
        {
            var (world, clock) = MenuWorlds.Load("grande-metropole", 1, streets: s => s with { OpenYards = open });
            var stats = YardStats.Of(world);
            for (int hour = 0; hour < 48; hour++)
            {
                clock.Run(world, 1);
                stats.Sample(world);
            }
            return stats;
        }
    }

    [Theory]
    [InlineData("grande-metropole", 1UL)]
    [InlineData("cidade-media", 4242UL)]
    [InlineData("vila-pequena", 2UL)]
    public void No_trail_and_no_everyday_walk_crosses_a_fenced_yard_and_every_destination_keeps_a_path(string period, ulong seed)
    {
        var (world, _) = MenuWorlds.Load(period, seed);
        var stats = YardStats.Of(world).Sample(world);
        Assert.True(stats.Yards.Count > 50 && stats.TrailCells == 0, stats.Line(period));
        var walks = stats.DailyRoutes(world);
        Assert.True(walks.Routes > 0 && walks.Crossing == 0, $"{walks}");
        // ninguém preso: todo destino do dia a dia tem caminho, contíguo, e a ida mais longa segue curta (menos de um quarto de hora)
        Assert.True(double.IsFinite(walks.Cost) && walks.Longest < 0.25, $"{walks}");
        foreach (var home in world.Households.Where(h => !h.IsEmpty && !h.IsHomeless))
            foreach (var place in world.Workplaces.Where(p => !p.Closed && p.City == home.City))
            {
                var path = StreetRoutes.PathOf(world, home.Location, place.Location);
                Assert.True(path[0] == home.Location && path[^1] == place.Location);
                for (int i = 1; i < path.Count; i++)
                    Assert.True(Math.Max(Math.Abs(path[i].X - path[i - 1].X), Math.Abs(path[i].Y - path[i - 1].Y)) == 1, $"salto {path[i - 1]} → {path[i]}");
            }

        var (open, _) = MenuWorlds.Load(period, seed, streets: s => s with { OpenYards = true });
        var control = YardStats.Of(open).Sample(open);
        Assert.True(control.TrailCells > 0 && control.DailyRoutes(open).Crossing > 0, control.Line("aberto"));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Two_months_of_walking_leave_no_trail_inside_a_yard()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 4242);
        for (int month = 0; month < 2; month++)
        {
            clock.Run(world, 24 * world.Calendar.DaysPerMonth);
            var stats = YardStats.Of(world).Sample(world);
            Assert.True(stats.TrailCells == 0 && stats.DailyRoutes(world).Crossing == 0, stats.Line($"mês {month + 1}"));
        }
    }

    [Fact]
    public void The_first_routes_of_a_menu_town_already_go_around_the_houses_standing_since_the_start()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242);
        var state = StreetRoutes.StateOf(world);
        Assert.Equal(world.Buildings.Count(b => b.Position is not null), state.Owner.Where(o => o != 0).Distinct().Count());
    }

    [Fact]
    public void A_route_around_the_yards_is_the_same_with_and_without_the_cache_and_within_its_floor_and_ceiling()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242);
        var (fresh, _) = MenuWorlds.Load("cidade-media", 4242);
        fresh.RouteCacheOff = true;
        var points = world.Households.Where(h => !h.IsHomeless).Select(h => h.Location).Concat(world.Workplaces.Select(w => w.Location)).Distinct().Take(40).ToList();
        points.Add(YardStats.Of(world).Yards.Keys.First()); // quem está no quintal sai pelo portão (#684)
        var state = StreetRoutes.StateOf(world);
        foreach (var from in points)
            foreach (var to in points)
            {
                if (from == to) continue;
                double? floor = StreetRoutes.CostFloor(world, from, to), ceiling = StreetRoutes.CostCeiling(world, from, to);
                var route = StreetRoutes.Get(world, from, to);
                if (floor is { } low) Assert.True(low <= route.Cost, $"{from}→{to}: piso {low} > {route.Cost}");
                if (ceiling is { } high) Assert.True(high >= route.Cost + route.Water * state.FordPerCell, $"{from}→{to}: teto {high} < {route.Cost}");
                Assert.Equal(StreetRoutes.CostOf(fresh, from, to), (route.Cost, route.Water));
                Assert.Equal(StreetRoutes.PathOf(fresh, from, to), StreetRoutes.PathOf(world, from, to));
            }
    }

    [Fact]
    public void Someone_walking_step_by_step_skirts_a_neighbours_yard_and_may_use_their_own()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242);
        var yards = YardStats.Of(world);
        var homes = world.Households.Where(h => h.Dwelling is not null && !h.IsEmpty).ToDictionary(h => h.Dwelling!.Value.Value);
        int skirted = 0, own = 0;
        foreach (var (yard, owner) in yards.Yards.OrderBy(y => (y.Key.Y, y.Key.X)))
        {
            // de um lado ao outro do quintal, na horizontal
            CellCoord west = yard, east = yard;
            while (yards.Yards.GetValueOrDefault(west, -1) == owner) west = new CellCoord(west.X - 1, west.Y);
            while (yards.Yards.GetValueOrDefault(east, -1) == owner) east = new CellCoord(east.X + 1, east.Y);
            if (!Free(west) || !Free(east) || !homes.TryGetValue(owner, out var household)) continue;
            var resident = world.FindNpc(household.Members.OrderBy(m => m.Value).First())!;
            var stranger = world.Npcs.First(n => n.IsAlive && n.Household is not null && n.Household != household.Id);
            var around = PathOf(stranger, west, east);
            Assert.Equal(east, around[^1]); // contorna e chega
            Assert.DoesNotContain(around, c => yards.Yards.GetValueOrDefault(c, -1) == owner);
            skirted++;
            // #684: o morador também não corta por dentro da cerca; no próprio quintal ele entra, pelo portão
            Assert.DoesNotContain(PathOf(resident, west, east), c => yards.Yards.GetValueOrDefault(c, -1) == owner);
            if (PathOf(resident, west, yard).LastOrDefault() == yard) own++;
            if (skirted == 12) break;
        }
        Assert.True(skirted > 3 && own > 0, $"contornados {skirted}, pelo próprio {own}");

        bool Free(CellCoord c) => world.Map.TryGetCell(c, out _) && !yards.Yards.ContainsKey(c) && PlayerGround.BuildingIdAt(world, c) is null;
        List<CellCoord> PathOf(Npc npc, CellCoord from, CellCoord to) => PlayerWalk.Route(world, npc, 0, from, to, c => PlayerGround.At(world, c)) ?? [];
    }
}
