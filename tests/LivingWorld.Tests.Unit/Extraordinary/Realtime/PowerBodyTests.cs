using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerMobilityTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>ADR-0073: o corpo no ar não atravessa nem raspa parede, beiral ou telhado inclinado, e o fio prende na borda do prédio.</summary>
public class PowerBodyTests
{
    private const double RoofM = 2.1, FlyingM = 1.2, StandingM = 0.55, Slack = 0.01;
    private const double Swing = 0.1; // o arco é conferido a cada oitavo de célula (0,19 m): entre duas contas, até a metade disso
    private static readonly string Wings = Power("asas", "\"movement.flight:4\", \"movement.ascend:30:10:0\"");
    private static readonly string Spring = Power("mola", "\"movement.leap:60:30\"");
    private static readonly string Thread = Power("fio", "\"movement.tether:40:3:15\"");

    /// <summary>Metros do corpo à célula mais perto cujo prédio, com o telhado, chega à altura dele. Conta própria do teste, por força bruta.</summary>
    private static double Gap(PowerArena a, double x, double y, double height)
    {
        double nearest = 99;
        for (int cy = (int)Math.Floor(y) - 3; cy <= (int)Math.Floor(y) + 3; cy++)
            for (int cx = (int)Math.Floor(x) - 3; cx <= (int)Math.Floor(x) + 3; cx++)
            {
                double wall = PowerMobility.ObstacleM(a.World, new CellCoord(cx, cy));
                if (wall <= 0 || wall + RoofM < height) continue;
                double dx = Math.Max(0, Math.Max(cx - x, x - cx - 1)), dy = Math.Max(0, Math.Max(cy - y, y - cy - 1));
                nearest = Math.Min(nearest, Math.Sqrt(dx * dx + dy * dy) * a.World.Players.CellM);
            }
        return nearest;
    }

    private static double Gap(PowerArena a)
    {
        var (x, y) = PlayerCombat.Where(a.World, a.Hero);
        return Gap(a, x, y, PowerMobility.HeightM(a.World, a.Hero));
    }

    private static bool Up(PowerArena a, double height) => a.Service.UsePower(a.World, "alan", "asas", null, null, null, height).IsSuccess;

    /// <summary>Voa para leste e devolve a menor folga e se passou da célula.</summary>
    private static (double Least, bool Crossed) FlyEast(PowerArena a, CellCoord past)
    {
        double least = 99;
        for (int i = 0; i < 200 && a.Hero.CurrentLocation.X < past.X; i++)
        {
            Assert.True(a.Service.Walk(a.World, "alan", 1000, 0).IsSuccess);
            a.Fast(50);
            least = Math.Min(least, Gap(a));
        }
        a.Service.Walk(a.World, "alan", 0, 0);
        return (least, a.Hero.CurrentLocation.X >= past.X);
    }

    [Theory]
    [InlineData(-1, false)] // contra a parede
    [InlineData(1, false)] // acima da parede, contra o telhado inclinado
    [InlineData(2.2, true)] // controle: acima de tudo, passa
    public void A_flying_body_keeps_its_distance_from_wall_and_roof(double above, bool crosses)
    {
        var a = Of(3, Wings, "asas");
        var (_, before, after, height) = Crossing(a, margin: 4);
        Place(a.World, a.Hero, before);
        Assert.True(Up(a, height + above));
        a.Fast(2000);
        var (least, crossed) = FlyEast(a, after);
        Assert.Equal(crosses, crossed);
        Assert.True(least >= FlyingM - Slack, $"chegou a {least} m");
    }

    [Fact]
    public void Taking_off_beside_a_wall_steps_away_from_it_and_never_closer()
    {
        var a = Of(3, Wings, "asas");
        var (_, before, _, height) = Crossing(a, margin: 4);
        var beside = new CellCoord(before.X + 4, before.Y);
        Place(a.World, a.Hero, beside);
        a.Service.Walk(a.World, "alan", 0, 0);
        a.Hero.SetFine(new FinePose(beside.X * 1000 + 990, beside.Y * 1000 + 500, 0, 0, a.World.CurrentDate.TotalMilliseconds));
        Assert.True(Gap(a) < 0.1); // encostado na parede
        Assert.True(Up(a, height - 1));
        double closest = Gap(a);
        Assert.True(closest >= StandingM - Slack, $"subiu a {closest} m da parede");
        a.Fast(1500);
        for (int i = 0; i < 10; i++) { a.Service.Walk(a.World, "alan", 1000, 0); a.Fast(50); Assert.True(Gap(a) >= closest - Slack); }
        for (int i = 0; i < 40; i++) { a.Service.Walk(a.World, "alan", -1000, 0); a.Fast(50); }
        Assert.True(Gap(a) > FlyingM); // e sai dali
    }

    [Fact]
    public void Who_comes_down_does_not_drift_over_a_building()
    {
        var a = Of(3, Wings, "asas");
        var (building, before, after, height) = Crossing(a, margin: 4);
        Place(a.World, a.Hero, new CellCoord(before.X + 1, before.Y));
        Assert.True(Up(a, 30));
        a.Fast(3500);
        Assert.True(Up(a, 0)); // desce de 30 m: por mais de dois segundos ainda está acima do telhado
        for (int i = 0; i < 80; i++)
        {
            if (a.State.Runtime?.Air is null) break;
            a.Service.Walk(a.World, "alan", 1000, 0);
            a.Fast(50);
            Assert.NotEqual(building.Id.Value, PlayerGround.BuildingIdAt(a.World, a.Hero.CurrentLocation));
        }
        Assert.True(a.Hero.CurrentLocation.X < after.X);
    }

    [Fact]
    public void A_flight_that_fails_over_a_building_falls_in_an_arc_to_the_street()
    {
        var a = Of(3, Wings, "asas");
        var (building, before, after, height) = Crossing(a, margin: 4);
        Place(a.World, a.Hero, before);
        Assert.True(Up(a, height + 5));
        a.Fast(2500);
        while (PlayerGround.BuildingIdAt(a.World, a.Hero.CurrentLocation) != building.Id.Value) Assert.False(FlyEast(a, new CellCoord(a.Hero.CurrentLocation.X + 1, 0)).Least < FlyingM - Slack);
        PowerMobility.ForceDown(a.World, a.Ctx, a.Hero);

        var last = PlayerCombat.Where(a.World, a.Hero);
        for (int i = 0; i < 200 && a.State.Runtime?.Air is not null; i++)
        {
            a.Fast(50);
            var now = PlayerCombat.Where(a.World, a.Hero);
            Assert.True(Math.Abs(now.X - last.X) + Math.Abs(now.Y - last.Y) < 1, "o corpo saltou de lugar");
            Assert.True(Gap(a) >= StandingM - Swing, $"raspou a {Gap(a)} m");
            last = now;
        }
        Assert.Null(a.State.Runtime!.Air);
        Assert.Equal(0, PowerMobility.ObstacleM(a.World, a.Hero.CurrentLocation));
        Assert.True(a.Hero.CurrentLocation.X < after.X + 8);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(6)]
    [InlineData(12)]
    [InlineData(30)]
    public void No_leap_touches_a_building_on_the_way(int apex)
    {
        var a = Of(3, Spring.Replace(":60:30", $":60:{apex}"), "mola");
        var (building, before, _, _) = Crossing(a, margin: 4);
        var from = new CellCoord(before.X + 4, before.Y);
        Place(a.World, a.Hero, from);
        int left = 0, short_ = 0;
        for (int dy = -20; dy <= 20; dy += 2)
            for (int dx = -20; dx <= 20; dx += 2)
            {
                var target = new CellCoord(from.X + dx, from.Y + dy);
                if (!PowerMobility.PlanLeap(a.World, a.Hero, "mola", new(60, apex), target).IsSuccess) continue;
                var (air, landing) = PowerMobility.PlanLeap(a.World, a.Hero, "mola", new(60, apex), target).Value;
                left++;
                if (landing != target) short_++;
                Assert.Equal(0, PowerMobility.ObstacleM(a.World, landing!.Value));
                for (int k = 0; k <= 100; k++)
                {
                    double t = k / 100.0, x = (air.FromX + (air.ToX - air.FromX) * t) / 1000, y = (air.FromY + (air.ToY - air.FromY) * t) / 1000;
                    double gap = Gap(a, x, y, PowerMobility.HeightM(air, air.StartMs + (long)((air.EndMs - air.StartMs) * t)));
                    Assert.True(gap >= StandingM - Swing, $"a {gap} m do prédio em {t:0.00} do arco para {target}");
                }
            }
        Assert.True(left > 20, $"{left} saltos");
        Assert.True(short_ > 0); // o prédio encurtou algum: a conta foi exercida
        Assert.NotNull(building);
    }

    [Fact]
    public void The_thread_holds_at_the_edge_and_the_swing_goes_around_the_building_that_holds_it()
    {
        var a = Of(3, Thread, "fio");
        var (_, before, after, _) = Crossing(a, margin: 4);
        Place(a.World, a.Hero, before);
        Assert.True(a.Service.UsePower(a.World, "alan", "fio", null, after.X, after.Y).Value!.Applied);
        var air = a.State.Runtime!.Air!;
        var anchor = a.World.Buildings.Single(b => b.Id.Value == air.AnchorBuilding);
        double ax = air.AnchorX / 1000.0, ay = air.AnchorY / 1000.0;
        bool On(double dx, double dy) => PlayerGround.BuildingIdAt(a.World, new CellCoord((int)Math.Floor(ax + dx), (int)Math.Floor(ay + dy))) == anchor.Id.Value;
        Assert.Contains(true, new[] { On(0.01, 0.01), On(-0.01, 0.01), On(0.01, -0.01), On(-0.01, -0.01) }); // toca a planta
        Assert.Contains(false, new[] { On(0.01, 0.01), On(-0.01, 0.01), On(0.01, -0.01), On(-0.01, -0.01) }); // e é a beira dela
        Assert.InRange(air.AnchorCm / 100.0, 3, PowerMobility.HeightM(anchor));
        double stretched = Math.Sqrt(Math.Pow((ax - air.FromX / 1000.0) * 1.5, 2) + Math.Pow((ay - air.FromY / 1000.0) * 1.5, 2) + Math.Pow(air.AnchorCm / 100.0, 2));
        Assert.True(stretched <= 40.01, $"fio de {stretched} m");

        // o prédio no meio é mais alto que o balanço: pousa antes dele, sem tocar
        while (a.State.Runtime?.Air is not null) { Assert.True(Gap(a) >= StandingM - Swing); a.Fast(50); }
        Assert.True(a.Hero.CurrentLocation.X < after.X);

        // controle: sem nada no caminho chega ao alvo
        var clear = Of(3, Thread, "fio");
        Place(clear.World, clear.Hero, before);
        Assert.True(clear.Service.UsePower(clear.World, "alan", "fio", null, before.X + 3, before.Y).Value!.Applied);
        clear.Fast(1000);
        Assert.Equal(new CellCoord(before.X + 3, before.Y), clear.Hero.CurrentLocation);
    }

    [Theory]
    [InlineData(5, -1, 10, 4, true)] // entra pela frente e sai pelo lado em que prende
    [InlineData(5, -1, 5, 0, false)] // só toca a borda
    [InlineData(5, -1, 10, 0, false)] // só toca a quina
    [InlineData(12, -1, 10, 4, false)]
    [InlineData(5, -1, 5, 10, true)] // pela divisa de duas células da planta
    [InlineData(5, 0, 10, 0, false)] // rente à parede
    public void The_thread_only_touches_the_building_that_holds_it_at_the_anchor(double x, double y, double holdX, double holdY, bool pierces)
    {
        var plan = Enumerable.Range(0, 100).Select(i => new CellCoord(i % 10, i / 10)).ToHashSet();
        Assert.Equal(pierces, PowerMobility.Pierces(plan, (x, y), (holdX, holdY)));
    }

    [Fact]
    public void No_swing_drags_the_thread_through_the_building_that_holds_it()
    {
        var a = Of(3, Thread, "fio");
        int swings = 0;
        foreach (var building in a.World.Buildings.Where(b => b.Position is not null).ToList())
        {
            var door = PlayerGround.DoorOf(building)!.Value.Doorstep;
            foreach (var (fx, fy, tx, ty) in new[] { (-6, -3, 6, -3), (6, 3, -6, 3), (-4, 6, 7, -6), (8, -7, 8, 7), (-9, 0, 9, 1), (0, -8, 9, 6) })
            {
                CellCoord from = new(door.X + fx, door.Y + fy), to = new(door.X + tx, door.Y + ty);
                if (!a.World.Map.TryGetCell(from, out _) || !a.World.Map.TryGetCell(to, out _) || PowerMobility.ObstacleM(a.World, from) > 0) continue;
                Place(a.World, a.Hero, from);
                if (PowerMobility.PlanTether(a.World, a.Hero, "fio", new(40, 3, 15), to) is not { IsSuccess: true, Value.Air: var air }) continue;
                swings++;
                var held = a.World.FindBuilding(new LivingWorld.Domain.Shared.BuildingId(air.AnchorBuilding!.Value))!;
                var plan = LivingWorld.Simulation.Cities.BuildingLayoutCache.Of(held).GroundCells;
                double ox = held.Position!.Value.X, oy = held.Position.Value.Y;
                for (int k = 0; k <= 20; k++)
                    Assert.False(PowerMobility.Pierces(plan, ((air.FromX + (air.ToX - air.FromX) * k / 20.0) / 1000 - ox, (air.FromY + (air.ToY - air.FromY) * k / 20.0) / 1000 - oy),
                        (air.AnchorX / 1000.0 - ox, air.AnchorY / 1000.0 - oy)), $"prédio {held.Id.Value}, de {from} a {to}, em {k}/20");
            }
        }
        Assert.True(swings >= 10, $"{swings}");
    }

    [Fact]
    public void An_npc_trip_in_the_air_leaves_and_arrives_on_foot_and_passes_above_every_roof()
    {
        var a = Of(3, Wings, "asas", player: false);
        var doors = a.World.Buildings.Where(b => b.Position is not null).Select(b => PlayerGround.DoorOf(b)!.Value.Door).ToList();
        var (from, to) = doors.SelectMany(f => doors.Select(t => (f, t))).First(p => PowerMobility.FlightPlan(a.World, a.Hero, p.f, p.t) is { } plan
            && plan.Cells.Any(c => PowerMobility.ObstacleM(a.World, c) > 0 && c != p.f && c != p.t));
        Place(a.World, a.Hero, from);
        a.Fast(50);
        var (cells, heights) = PowerMobility.FlightPlan(a.World, a.Hero, from, to)!.Value;
        var ground = TravelPose.PathOf(a.World, from, to, stairs: true); // a conta da escolha (#660)
        Assert.Equal((from, to), (cells[0], cells[^1]));
        Assert.True(cells.Count < ground.Count);
        bool over = false;
        for (int i = 1; i < cells.Count; i++)
        {
            Assert.InRange(Math.Max(Math.Abs(cells[i].X - cells[i - 1].X), Math.Abs(cells[i].Y - cells[i - 1].Y)), 0, 1);
            if (heights[i] != heights[i - 1]) Assert.Equal(cells[i], cells[i - 1]); // sobe e desce parado
            if (heights[i] <= 0) Assert.Contains(cells[i], ground); // no chão, pelo caminho de todo mundo (a porta)
            else Assert.True(Gap(a, cells[i].X + 0.5, cells[i].Y + 0.5, heights[i]) >= StandingM);
            over |= heights[i] > 0 && PowerMobility.ObstacleM(a.World, cells[i]) > 0;
        }
        Assert.True(over); // passou mesmo por cima de um prédio

        // a pose, a altura e a projeção seguem o mesmo plano
        long start = a.World.CurrentDate.TotalMilliseconds, trip = 1000L * (cells.Count - 1);
        a.Hero.SetCurrentActionAtMs(ActionType.Travel, start);
        a.Hero.SetTravelLeg(to, start + trip);
        int top = heights.ToList().IndexOf(heights.Max());
        Assert.Equal(cells[top], TravelPose.CellAt(a.World, a.Hero, start + 1000L * top));
        var air = PowerVisual.Of(a.World, a.Hero.Id)!.Air!;
        Assert.Equal(cells, air.Route!);
        Assert.Equal(cells.Count, air.RouteHeights!.Count);

        // controle: quem não voa vai pelo chão
        var walker = Of(3, Power("forte"), "forte", player: false);
        Assert.Null(PowerMobility.FlightPlan(walker.World, walker.Hero, from, to));
        Assert.True(PowerMobility.TripMs(a.World, a.Hero, from, to) < PowerMobility.TripMs(walker.World, walker.Hero, from, to));
    }

    /// <summary>#660: a ida gravada de hora em hora foi contada a pé: quem ganha asas no meio dela a termina no chão, pela mesma rota, sem
    /// saltar para o caminho do voo. A ida nova, em ms, já vai pelo ar.</summary>
    [Fact]
    public void A_trip_recorded_hour_by_hour_is_finished_on_foot_even_by_someone_who_can_fly()
    {
        var a = Of(3, Wings, "asas", player: false);
        var doors = a.World.Buildings.Where(b => b.Position is not null).Select(b => PlayerGround.DoorOf(b)!.Value.Door).ToList();
        var (from, to) = doors.SelectMany(f => doors.Select(t => (f, t))).First(p => PowerMobility.FlightPlan(a.World, a.Hero, p.f, p.t) is not null);
        Place(a.World, a.Hero, from);
        long start = a.World.CurrentDate.TotalMilliseconds, hour = LivingWorld.Domain.Shared.WorldMillis.PerHour;
        long end = (start / hour + 3) * hour;
        a.Hero.SetCurrentActionAtMs(ActionType.Travel, start);
        a.Hero.SetTravelLeg(to, end);
        Assert.True(TravelPose.HourlyLeg(a.Hero));
        Assert.Null(PowerMobility.FlightOf(a.World, a.Hero));
        var walked = TravelPose.PathOf(a.World, from, to, stairs: true);
        for (int k = 1; k < 8; k++)
            Assert.Equal(walked[(int)((walked.Count - 1L) * ((end - start) * k / 8) / (end - start))], TravelPose.CellAt(a.World, a.Hero, start + (end - start) * k / 8));

        a.Hero.SetTravelLeg(to, start + 90_001);
        Assert.False(TravelPose.HourlyLeg(a.Hero));
        Assert.NotNull(PowerMobility.FlightOf(a.World, a.Hero));
    }

    /// <summary>#660: a ida gravada de hora em hora foi a pé, e quem pode voar também acerta a sobra dela a pé. Controle: acertando pelo
    /// tempo do voo, a pessoa ficava devendo os minutos que não voou.</summary>
    [Fact]
    public void The_hour_by_hour_trip_of_someone_who_can_fly_is_settled_on_foot()
    {
        const long hour = LivingWorld.Domain.Shared.WorldMillis.PerHour;
        const int minute = 60_000, fine = 2_000, carry = (int)(hour / 2) - 1; // com meia hora de crédito, a sobra de uma ida curta cabe no limite
        var a = Of(3, Wings, "asas", player: false);
        var (world, hero) = (a.World, a.Hero);
        long Now() => world.CurrentDate.TotalMilliseconds;
        var doors = world.Buildings.Where(b => b.Position is not null).Select(b => PlayerGround.DoorOf(b)!.Value.Door).Distinct().ToList();
        int settled = 0;
        foreach (var from in doors)
        {
            long end = (Now() / hour + 1) * hour;
            while (end - Now() > 2 * minute) a.Clock.Run(world, 1, minute);
            Place(world, hero, from);
            hero.SetCurrentActionAtMs(ActionType.Travel, end - hour - 1);
            hero.SetTravelPurpose(ActionType.Sleep);
            if (BehaviorDecisionSystem.TravelDestinationOf(world, hero, LivingWorld.Simulation.Economy.Market.MarketIndex.BuildForTick(world)) is not { } to || to == from
                || PowerMobility.FlightPlan(world, hero, from, to) is null) continue;
            hero.SetTravelLeg(to, end);
            hero.SetTravelCarryMs(carry);
            world.ReplaceNpcWakeAtMs(hero.Id.Value, end);
            Assert.True(TravelPose.HourlyLeg(hero));
            long walk = 0, flight = 0;
            while (Now() < end + 5 * fine && hero.CurrentLocation == from && hero.TravelLegTo == to)
            {
                walk = LivingWorld.Simulation.Emergence.Mobility.TravelMs(world, hero, from, to, LivingWorld.Simulation.Behavior.Needs.BodyMechanic.MovementCostMultiplier(world, hero), step: true);
                flight = PowerMobility.TripMs(world, hero, from, to);
                a.Clock.Run(world, 1, fine);
            }
            if (hero.CurrentLocation != to || walk < 3 * fine || walk - flight < 2 * fine) continue; // mudou de ideia no caminho, ou perto demais para distinguir
            long left = walk + carry - (Now() - (end - hour - 1));
            Assert.True(Math.Abs(hero.TravelCarryMs - left) < (walk - flight) / 2,
                $"{from} → {to}: sobra {hero.TravelCarryMs} ms; a pé seria {left}, voando {left - walk + flight}");
            if (++settled == 2) break;
        }
        Assert.True(settled > 0, "ninguém que voa chegou de uma ida gravada de hora em hora");
    }

    /// <summary>#660: a caminhada passou a ser desenhada em diagonal, e uma célula em diagonal é 1,41 vez mais longa: contar as células
    /// dela mudaria quem voa. A escolha compara a duração das duas idas e é, par a par de portas, a da conta de antes do #660 (escrita aqui),
    /// na ida quase reta e na diagonal. Controle: contando as células da caminhada desenhada, a ida em diagonal deixava de voar.</summary>
    [Fact]
    public void The_shape_the_walk_is_drawn_in_does_not_change_who_flies()
    {
        var a = Of(3, Wings, "asas", player: false);
        var world = a.World;
        const double ceiling = 30;
        bool Open(CellCoord cell) => world.Map.TryGetCell(cell, out _) && PowerMobility.ObstacleM(world, cell) <= 0;
        (bool Flies, int Cells) Before(IReadOnlyList<CellCoord> walk)
        {
            int first = 0, last = walk.Count - 1;
            while (first < last && !Open(walk[first])) first++;
            while (last > first && !Open(walk[last])) last--;
            if (first >= last) return (false, 0);
            int straight = Math.Max(Math.Abs(walk[first].X - walk[last].X), Math.Abs(walk[first].Y - walk[last].Y)) + 1;
            double tallest = LivingWorld.Simulation.Extraordinary.Mechanics.ExtraordinaryLocomotion.StraightLine(walk[first], walk[last])
                .SelectMany(c => Enumerable.Range(0, 9).Select(k => PowerMobility.TopM(world, new CellCoord(c.X + k % 3 - 1, c.Y + k / 3 - 1)))).Max();
            double cruise = Math.Min(ceiling, Math.Max(LivingWorld.Domain.Geography.WorldScale.FloorMeters, tallest + FlyingM));
            int cells = first + straight + 2 * (int)Math.Ceiling(cruise / world.Players.CellM) + walk.Count - 1 - last;
            return (ceiling > tallest && cells < walk.Count, cells);
        }

        var doors = world.Buildings.Where(b => b.Position is not null).Select(b => PlayerGround.DoorOf(b)!.Value.Door).Take(40).ToList();
        int[] pairs = new int[2], fly = new int[2];
        int kept = 0;
        foreach (var (from, to) in doors.SelectMany(f => doors.Select(t => (f, t))).Where(p => p.f != p.t))
        {
            int dx = Math.Abs(from.X - to.X), dy = Math.Abs(from.Y - to.Y), way = Math.Min(dx, dy) * 4 <= Math.Max(dx, dy) ? 0 : 1; // quase reta, diagonal
            var (flies, cells) = Before(TravelPose.PathOf(world, from, to, stairs: true));
            var plan = PowerMobility.FlightPlan(world, a.Hero, from, to);
            Assert.True(flies == plan is not null, $"{from} → {to}: antes {(flies ? "voava" : "ia a pé")}, agora {(plan is null ? "vai a pé" : "voa")}");
            pairs[way]++;
            if (plan is null) continue;
            Assert.Equal(cells, plan.Value.Cells.Count);
            fly[way]++;
            if (cells >= TravelPose.PathOf(world, from, to).Count) kept++;
            // a duração segue a mesma conta: menos que a pé, na proporção dos dois caminhos
            long walk = LivingWorld.Simulation.Emergence.Mobility.TravelMs(world, a.Hero, from, to, LivingWorld.Simulation.Behavior.Needs.BodyMechanic.MovementCostMultiplier(world, a.Hero));
            Assert.True(PowerMobility.TripMs(world, a.Hero, from, to) < walk, $"{from} → {to}: voando não chega antes");
        }
        Assert.True(pairs[0] > 0 && fly[1] > 0 && kept > 0, $"retas {fly[0]}/{pairs[0]}, diagonais {fly[1]}/{pairs[1]}, das quais {kept} deixariam de voar pela conta de células");
    }

    [Theory]
    [InlineData("combat.projectile:fogo:20:30:10", "any", 30.0, true)]
    [InlineData("combat.beam:fogo:25:10", "any", 25.0, true)]
    [InlineData("combat.burst:fogo:4:15:10", "any", 15.0, false)]
    [InlineData("combat.grab:6:2", "npc", 6.0, true)]
    [InlineData("movement.leap:60:30", "cell", 60.0, true)]
    [InlineData("movement.tether:40:3:15", "cell", 80.0, true)]
    [InlineData("movement.ascend:30:10:5", null, null, false)]
    [InlineData("npc.health:-10", "npc", 2.2, true)]
    [InlineData("attribute.strength:1", null, null, false)]
    public void The_aim_is_told_before_the_use(string effect, string? kind, double? range, bool needed)
    {
        var a = Of(3, Power("x", $"\"{effect}\""), "x");
        var view = Assert.Single(PowersView.Of(a.World, a.Ctx, a.Hero).Powers);
        Assert.Equal((kind, range, needed), (view.Aim, view.RangeM, view.NeedsTarget));
        if (range is null) return;
        // é o mesmo número da recusa: sem mira e longe demais
        var bare = a.Service.UsePower(a.World, "alan", "x", null, null, null);
        Assert.Equal(needed, !(bare is { IsSuccess: true, Value.Applied: true }));
    }
}
