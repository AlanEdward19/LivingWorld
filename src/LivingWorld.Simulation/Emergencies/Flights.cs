using LivingWorld.Domain.Emergencies;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Emergencies;

/// <summary>#1369: os aviões das linhas do cenário. Cada voo gasta; a revisão custa e a cidade paga a um mecânico, se tem dinheiro e se há mecânico. Gasto demais, um dia o motor para no meio do
/// caminho: o piloto procura o lugar mais vazio que alcança e tenta descer ali. Quem voa e tem força pode segurar o avião e pousá-lo.</summary>
internal static class Flights
{
    /// <summary>Quantos metros o avião plana por metro de altura, de quão perto se segura, que parte do peso é preciso aguentar para guiar a descida e quanto tempo se leva até o chão.</summary>
    private const double Glide = 6, HoldM = 45, Bears = 0.15;
    private const long LeastFallMs = 70_000;
    private const int Tries = 40;

    /// <summary>De um avião no fim da vida (mil milésimos acima do limite), a chance de parar num voo.</summary>
    private const double Risk = 0.4;

    internal static void Daily(WorldState world, TickContext ctx, EmergencyRules rules)
    {
        if (rules.Flights is not { } lines) return;
        int hpd = world.Calendar.HoursPerDay;
        long now = ctx.CurrentTick, day = now / hpd;
        foreach (var line in lines)
        {
            var plane = world.Emergencies!.Planes.FirstOrDefault(p => p.Line == line.Id) ?? new PlaneWear(line.Id, 0, day);
            if (day - plane.ServicedDay >= line.ServiceDays && Service(world, line)) plane = plane with { WearPm = 0, ServicedDay = day };
            world.SetEmergencies(world.Emergencies.Put(plane));
            foreach (int hour in line.Hours)
                ctx.ScheduleEvent(now - now % hpd + (hour * hpd / 24 <= now % hpd ? hpd : 0) + hour * hpd / 24, EmergencySystem.SystemName, $"{EmergencySystem.Plane}|{line.Id}");
        }
    }

    /// <summary>A revisão: o dinheiro sai do cofre da cidade da oficina e entra no caixa dela. Sem oficina com gente ou sem dinheiro, não há revisão.</summary>
    private static bool Service(WorldState world, FlightLine line)
    {
        foreach (var shop in world.Workplaces)
            if (shop.LocationType.Id == line.Workshop && shop.Employees.Count > 0 && shop.City is { } home && world.FindCity(home) is { } city && city.TryDebitTreasury(new Money(line.ServicePrice)).IsSuccess)
            {
                shop.CreditTreasury(new Money(line.ServicePrice));
                return true;
            }
        return false;
    }

    internal static void TakeOff(WorldState world, TickContext ctx, EmergencyRules rules, string id, long now)
    {
        if (rules.Flights?.FirstOrDefault(l => l.Id == id) is not { } line || world.Emergencies!.Scenes.Any(s => s.Line == id)) return;
        var plane = world.Emergencies.Planes.FirstOrDefault(p => p.Line == id) ?? new PlaneWear(id, 0, 0);
        int wear = Math.Min(1000, plane.WearPm + line.WearPm);
        world.SetEmergencies(world.Emergencies.Put(plane with { WearPm = wear }));
        double cells = Scenes.Cells(new CellCoord(line.From[0], line.From[1]), new CellCoord(line.To[0], line.To[1]));
        long whole = (long)(cells * WorldScale.CellMeters / line.Mps * 1000);
        var scene = new EmergencyScene(world.Emergencies.NextId, EmergencyScene.Flight, -1, line.To[0], line.To[1], now, now + whole, "") { Stage = EmergencyScene.On, Line = id, FromX = line.From[0], FromY = line.From[1], HeightM = line.HeightM };
        world.SetEmergencies(world.Emergencies.Put(scene));
        var rng = ctx.OneShot($"emergency-flight-{id}-{now}");
        bool fails = wear >= line.FailsFromPm && rng.NextDouble() < (wear - line.FailsFromPm + 20) / 1000.0 * Risk;
        Scenes.Next(ctx, scene, fails ? now + (long)(whole * (0.15 + 0.6 * rng.NextDouble())) : scene.EndMs);
    }

    internal static void Step(WorldState world, TickContext ctx, EmergencyRules rules, EmergencyScene scene, long now)
    {
        if (rules.Flights?.FirstOrDefault(l => l.Id == scene.Line) is not { } line) { world.SetEmergencies(world.Emergencies!.Close(scene, null)); return; }
        if (scene.Kind == EmergencyScene.Flight)
        {
            if (now >= scene.EndMs) world.SetEmergencies(world.Emergencies!.Close(scene, null));
            else Fail(world, ctx, line, scene, now);
            return;
        }
        if (scene.Helper >= 0) { Lowered(world, ctx, line, scene, now); return; }
        if (now < scene.EndMs) { Scenes.Next(ctx, scene, scene.EndMs); return; }
        Crash(world, ctx, line, scene, now);
    }

    /// <summary>O motor parou: dos lugares que alcança planando, o piloto escolhe o mais vazio.</summary>
    private static void Fail(WorldState world, TickContext ctx, FlightLine line, EmergencyScene scene, long now)
    {
        var (x, y, _) = scene.At(now);
        double reach = line.HeightM * Glide / WorldScale.CellMeters, length = Math.Max(1, Scenes.Cells(new(scene.FromX, scene.FromY), new(scene.X, scene.Y)));
        double wx = (scene.X - scene.FromX) / length, wy = (scene.Y - scene.FromY) / length;
        var rng = ctx.OneShot($"emergency-glide-{scene.Id}");
        var best = new CellCoord((int)(x + wx * reach / 2), (int)(y + wy * reach / 2));
        double worst = double.MaxValue;
        for (int i = 0; i < Tries; i++)
        {
            double ahead = (0.3 + 0.7 * rng.NextDouble()) * reach, aside = (rng.NextDouble() - 0.5) * reach * 0.8;
            var spot = new CellCoord((int)(x + wx * ahead - wy * aside), (int)(y + wy * ahead + wx * aside));
            if (!world.Map.TryGetCell(spot, out var ground)) continue;
            double danger = (ground.HasWater ? 3 : 0) + rng.NextDouble();
            foreach (var building in world.Buildings) if (building.Position is { } lot && Scenes.Cells(spot, lot) < 20) danger += 4;
            if (danger < worst) (best, worst) = (spot, danger);
        }
        var from = new CellCoord((int)x, (int)y);
        long fall = Math.Max(LeastFallMs, (long)(Scenes.Cells(from, best) * WorldScale.CellMeters / line.Mps * 1000));
        var plane = world.Emergencies!.Planes.First(p => p.Line == line.Id);
        long late = ctx.CurrentTick / world.Calendar.HoursPerDay - plane.ServicedDay;
        var failing = scene with { Kind = EmergencyScene.Plane, FromX = from.X, FromY = from.Y, X = best.X, Y = best.Y, StartMs = now, EndMs = now + fall, Cause = $"o motor gasto, {late} dias sem revisão" };
        world.SetEmergencies(world.Emergencies.Put(failing));
        Scenes.Next(ctx, failing, failing.EndMs);
    }

    private static void Crash(WorldState world, TickContext ctx, FlightLine line, EmergencyScene scene, long now)
    {
        var at = new CellCoord(scene.X, scene.Y);
        var hit = world.Buildings.Where(b => b.Position is { } lot && Scenes.Cells(at, lot) < 8).OrderBy(b => Scenes.Cells(at, b.Position!.Value)).ThenBy(b => b.Id.Value).FirstOrDefault();
        Impacts.Burst(world, ctx, null, new ShotPoint(at.X + 0.5, at.Y + 0.5, 1), 14, 60, []);
        if (hit is not null) LivingWorld.Simulation.Fire.Fires.IgniteBuilding(world, ctx, "impacto", hit);
        world.SetEmergencies(world.Emergencies!.Put(world.Emergencies.Planes.First(p => p.Line == line.Id) with { WearPm = 0, ServicedDay = ctx.CurrentTick / world.Calendar.HoursPerDay })); // outro avião entra na linha
        Scenes.End(world, ctx, scene, hit is null ? $"{line.Name} fez um pouso forçado no descampado: {scene.Cause}. Os {line.Aboard} a bordo saíram feridos" : $"{line.Name} caiu na cidade: {scene.Cause}", false, now, Seers(world, at));
    }

    private static Npc?[] Seers(WorldState world, CellCoord at) =>
        [.. world.AliveNpcIndex.Alive.Where(n => PlayerGround.InsideBuilding(world, n) is null && Scenes.Cells(at, PlayerGround.PoseOf(world, n)) < 150).OrderBy(n => n.Id.Value).Take(20)];

    // --- quem segura ---

    internal static bool Holds(WorldState world, Npc npc, EmergencyScene scene, FlightLine line, long now)
    {
        if (PowerMobility.HeightM(world, npc) is not (> 0 and var high) || CarLift.MostKg(world, npc) < line.MassKg * Bears) return false;
        var (x, y, h) = scene.At(now);
        double dx = (PlayerCombat.Where(world, npc).X - x) * WorldScale.CellMeters, dy = (PlayerCombat.Where(world, npc).Y - y) * WorldScale.CellMeters, dz = high - h;
        return dx * dx + dy * dy + dz * dz <= HoldM * HoldM;
    }

    /// <summary>Segurou: daqui em diante o avião vai com quem o segura, e pousa quando ele pousar.</summary>
    internal static void Hold(WorldState world, TickContext ctx, EmergencyScene scene, Npc hero, long now)
    {
        var held = scene with { HelperPlus = hero.Id.Value + 1 };
        world.SetEmergencies(world.Emergencies!.Put(Follow(world, held, hero, now)));
        Scenes.Next(ctx, held, now + WorldMillis.PerSecond);
    }

    private static EmergencyScene Follow(WorldState world, EmergencyScene scene, Npc hero, long now)
    {
        var (x, y) = PlayerCombat.Where(world, hero);
        return scene with { FromX = scene.X, FromY = scene.Y, X = (int)x, Y = (int)y, StartMs = now, EndMs = now, HeightM = PowerMobility.HeightM(world, hero) };
    }

    private static void Lowered(WorldState world, TickContext ctx, FlightLine line, EmergencyScene scene, long now)
    {
        if (world.FindNpc(new NpcId(scene.Helper)) is not { IsAlive: true } hero || Impacts.Down(world, hero) || CarLift.MostKg(world, hero) < line.MassKg * Bears)
        {
            Crash(world, ctx, line, scene with { HelperPlus = 0 }, now); // a força faltou no meio do caminho
            return;
        }
        if (PowerMobility.HeightM(world, hero) > 3)
        {
            world.SetEmergencies(world.Emergencies!.Put(Follow(world, scene, hero, now)));
            Scenes.Next(ctx, scene, now + WorldMillis.PerSecond);
            return;
        }
        world.SetEmergencies(world.Emergencies!.Put(world.Emergencies.Planes.First(p => p.Line == line.Id) with { WearPm = 0, ServicedDay = ctx.CurrentTick / world.Calendar.HoursPerDay }));
        DoubleLife.Deed(world, hero, good: true);
        Scenes.End(world, ctx, scene, $"{Scenes.Called(world, hero)} segurou {line.Name} no ar e pousou os {line.Aboard} a bordo em segurança", true, now, [hero, .. Seers(world, new CellCoord(scene.X, scene.Y))]);
    }
}
