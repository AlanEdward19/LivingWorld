using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

// #1456: a supervelocidade mantida. Quem a segura não se vê correr mais: é o mundo que fica mais lento, na proporção da velocidade. Vale parado, e só a rua aberta, longe das casas, a mostra.
public static partial class HighSpeed
{
    private const double KeptStopM = 2; // no tempo dele é a parada de quem corre, e não pode demorar: enquanto freia, o corpo não atende
    private const double ReactS = 1.5; // s de quem joga até o que está à frente: é o que limita a velocidade que se vê
    internal const double Brisk = 1.3; // perto das casas ele se vê mais ligeiro que o próprio corpo correndo: dá para sentir, e ainda para virar na porta
    internal const double BriskMost = 0.97; // e nunca além desta parte da corrida mais rápida de uma pessoa: quanto mais depressa ele se vê, mais a meia-volta brusca solta o corpo da posição do motor
    private const double TownM = 12, FarM = 60; // de uma casa, a cidade acaba ali; e o mais longe que se olha
    private const double StopsSoftly = 1000; // no ritmo de uma pessoa, a parede em que ele para não o fere
    private const double Slick = 0.4; // gelo, neve funda, lama grossa: aí nem quem sente o pé fugir se segura
    private const double Firm = 0.7; // abaixo desta aderência é o chão que manda, por mais devagar que ele veja o mundo

    /// <summary>Segura a supervelocidade agora, e o corpo a dá?</summary>
    public static bool Keeps(WorldState world, Npc npc) => npc.Fine?.Hold is not null && Holds(world, npc);

    /// <summary>O corpo dá a supervelocidade a quem a pede agora? Caído, dirigindo, no ar ou usando um objeto, não.</summary>
    private static bool Holds(WorldState world, Npc npc) =>
        world.Players.Fast is { RampS: > 0 } && world.FineTime && npc.IsAlive && npc.Combat?.Thrown is not { How: not (ThrownHow.Step or ThrownHow.Stagger) } && !Objects.ObjectUsage.Active(npc) && !Drives(world, npc)
        && PowerMobility.AirOf(world, npc) is null && TimeScaleMechanic.Exists(world) && ScaleAt(world, npc, double.MaxValue) < 100 && PowerMobility.SprintOf(world, npc) is { } sprint && sprint.Mps > world.Players.RunMaxMps && PlayerWalk.CanExert(world, npc);

    /// <summary>Quanto tempo de mundo sem notícia de quem joga solta a supervelocidade: uns 2 s da tela dele, que com o mundo devagar são poucos milésimos.</summary>
    internal static long KeptIdleMs(WorldState world, Npc npc) =>
        Math.Min(world.Players.WalkIdleStop, Math.Max(40L * world.TickDeltaMs, (long)Math.Ceiling(2 * world.Players.WalkIdleStop * (Keeps(world, npc) ? KeptScale(world, npc) / 100 : 1))));

    /// <summary>O que fica guardado na pose de quem pede este ritmo; nulo para quem não corre por poder.</summary>
    internal static int? HoldFor(WorldState world, Npc npc, bool run, int? pace) => run && pace > 0 && Holds(world, npc) ? pace : null;

    /// <summary>A velocidade (m/s) que ele segura: a que faz correndo ou, parado, a que fará ao dar o passo.</summary>
    public static double KeptMps(WorldState world, Npc npc)
    {
        var pose = npc.Fine!;
        double run = world.Players.RunMaxMps;
        if (pose.Run && (pose.HeadingX != 0 || pose.HeadingY != 0) && Going(world, npc, pose) is var going && going > run) return going;
        return PowerMobility.SprintOf(world, npc, pushes: Beyond(world, pose.Hold)) is { } sprint ? Math.Max(run, PowerMobility.Wanted(world, sprint.Mps, pose.Hold)) : run;
    }

    /// <summary>A velocidade (m/s) a que ele se vê ir: um pouco mais que a corrida comum do corpo dele e, longe das casas, um tanto mais, na medida do espaço livre em volta e à frente.</summary>
    internal static double SeemsMps(WorldState world, Npc npc, double mps)
    {
        var pose = npc.Fine!;
        double ordinary = Math.Min(world.Players.RunMaxMps, PlayerWalk.PersonMps(world, npc));
        ordinary = Math.Max(ordinary, Math.Min(ordinary * Brisk, world.Players.RunMaxMps * BriskMost));
        if (mps <= ordinary) return mps;
        double most = mps * ScaleAt(world, npc, mps) / 100;
        return most <= ordinary ? ordinary : Math.Clamp(RoomM(world, npc, pose, most * ReactS) / ReactS, ordinary, most);
    }

    /// <summary>Quantos metros livres há: até a casa mais perto, para qualquer lado, e até o que barra o passo no rumo dele.</summary>
    private static double RoomM(WorldState world, Npc npc, FinePose pose, double most)
    {
        if (PlayerGround.InsideBuilding(world, npc) is not null) return 0;
        most = Math.Min(most, FarM);
        double x = pose.X / (double)FinePose.PerCell, y = pose.Y / (double)FinePose.PerCell, cellM = world.Players.CellM, room = most;
        foreach (var building in world.Buildings)
            if (building.Position is { } at && (Math.Max(Math.Abs(at.X - x), Math.Abs(at.Y - y)) * cellM) - TownM is var away && away < room) room = away;
        if (room <= 0 || pose.HeadingX == 0 && pose.HeadingY == 0) return Math.Max(0, room);
        double ux = pose.HeadingX / 1000.0, uy = pose.HeadingY / 1000.0;
        room = Math.Min(room, OpenM(world, npc, x, y, ux, uy, room));
        foreach (var (_, ox, oy) in InTheWay(world, npc, PlayerGround.PoseOf(world, npc), room))
            if (((ox - x) * ux + (oy - y) * uy) * cellM is var along && along > 0 && Math.Abs((oy - y) * ux - (ox - x) * uy) * cellM < 3) room = Math.Min(room, along);
        return room;
    }

    /// <summary>Quantos por cento do tempo de todos o mundo anda para quem segura a supervelocidade.</summary>
    private static double KeptScale(WorldState world, Npc npc) => KeptMps(world, npc) is var mps && mps > 0 ? Math.Clamp(100 * SeemsMps(world, npc, mps) / mps, 0.5, 100) : 100;

    /// <summary>Segura a velocidade dentro do que o corpo aguenta: tem tempo de sentir o pé fugir, e na neve rasa ou na lama freia escorregando em vez de cair.</summary>
    private static bool Minds(WorldState world, Npc npc) => Keeps(world, npc) && !Beyond(world, npc.Fine!.Hold);

    /// <summary>A velocidade que conta para a curva e o tropeço: a que ele vê, se o chão é firme; no gelo e na lama, a de verdade.</summary>
    private static double Felt(WorldState world, Npc npc, double mps) => Minds(world, npc) && Grip(world, npc) >= Firm ? Math.Min(mps, SeemsMps(world, npc, mps)) : mps;

    /// <summary>Encostou numa parede no ritmo que se vê na cidade: para nela, não bate.</summary>
    internal static bool Rests(WorldState world, Npc npc, double mps) => Minds(world, npc) && SeemsMps(world, npc, mps) <= world.Players.RunMaxMps;

    /// <summary>Parado, segurar o mundo devagar cansa como correr: o fôlego (ou a energia) é o da velocidade que ele segura.</summary>
    internal static void PayKept(WorldState world, TickContext ctx, Npc npc, long elapsedMs)
    {
        if (elapsedMs <= 0) return;
        double mps = KeptMps(world, npc);
        PowerMobility.PaySprint(world, ctx, npc, elapsedMs, mps);
        if (Beyond(world, npc.Fine!.Hold)) Overexert(world, ctx, npc, mps, elapsedMs);
    }
}
