using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

// #1456: a supervelocidade mantida. Quem a segura tem o mundo sempre no mais devagar que o teto deste corpo dá, parado, no pulo ou correndo; o esforço muda só a velocidade dele (ADR-0089, adendo).
public static partial class HighSpeed
{
    private const double StopGreenS = 0.16, StopMasterS = 0.06, MostStopM = 6; // segundos da velocidade que ele vê que a parada desliza, de quem mal domina o poder a quem o domina; e o mais longe, no gelo ou na água
    private const double ReactS = 1.5; // s de quem joga até o que está à frente: é o que limita a velocidade que se vê
    internal const double Brisk = 1.3; // perto das casas ele se vê mais ligeiro que o próprio corpo correndo: dá para sentir, e ainda para virar na porta
    internal const double BriskMost = 0.97; // e nunca além desta parte da corrida mais rápida de uma pessoa: quanto mais depressa ele se vê, mais a meia-volta brusca solta o corpo da posição do motor
    private const double TownM = 12, FarM = 60; // de uma casa, a cidade acaba ali; e o mais longe que se olha
    private const double StopsSoftly = 1000; // no ritmo de uma pessoa, a parede em que ele para não o fere
    private const double Slick = 0.4; // gelo, neve funda, lama grossa: aí nem quem sente o pé fugir se segura
    private const double Firm = 0.7; // abaixo desta aderência é o chão que manda, por mais devagar que ele veja o mundo

    /// <summary>Segura a supervelocidade agora, e o corpo a dá?</summary>
    public static bool Keeps(WorldState world, Npc npc) => npc.Fine?.Hold is not null && Holds(world, npc);

    /// <summary>O corpo dá a supervelocidade a quem a pede agora? Caído, dirigindo, num salto, na parede ou usando um objeto, não; voando, sim.</summary>
    private static bool Holds(WorldState world, Npc npc) =>
        world.Players.Fast is { RampS: > 0 } && world.FineTime && npc.IsAlive && npc.Combat?.Thrown is not { How: not (ThrownHow.Step or ThrownHow.Stagger) } && !Objects.ObjectUsage.Active(npc) && !Drives(world, npc)
        && PowerMobility.AirOf(world, npc) is null or { Kind: PowerAir.Flight } && TimeScaleMechanic.Exists(world) && ScaleAt(world, npc, double.MaxValue) < 100 && PowerMobility.SprintOf(world, npc) is { } sprint && sprint.Mps > world.Players.RunMaxMps && PlayerWalk.CanExert(world, npc);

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

    /// <summary>A velocidade (m/s) que pesa na curva, no tropeço e no encosto: a de quem vai devagar entre as casas e, longe delas, um tanto mais, na medida do espaço livre em volta e à frente.</summary>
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

    /// <summary>Quantos por cento do tempo de todos o mundo anda para quem segura a supervelocidade: o que o poder pede no teto que este corpo tem agora, qualquer que seja o esforço e o lugar.</summary>
    internal static double KeptScale(WorldState world, Npc npc) =>
        PowerMobility.SprintOf(world, npc) is { } top ? Math.Clamp(ScaleAt(world, npc, top.Mps), 0.5, 100) : 100;

    /// <summary>O mesmo, sem perguntar pelo passo (o passo pergunta pelo pulo, e o pulo por isto): 100 para quem não a segura, e com outro jogador no mundo.</summary>
    internal static double KeptPercent(WorldState world, Npc npc) => npc.Fine?.Hold is not null && PlayerService.PlayersPresent(world) == 1 && Keeps(world, npc) ? KeptScale(world, npc) : 100;

    /// <summary>A velocidade (m/s) a que ele se vê ir, no relógio dele.</summary>
    internal static double SeenMps(WorldState world, Npc npc, double mps) => Keeps(world, npc) ? mps * KeptScale(world, npc) / 100 : mps;

    /// <summary>A freada (em g) de quem segura a supervelocidade: quem domina o poder para quase onde soltou; quem ainda não, no topo ou num chão que não agarra, escorrega mais, até um teto.</summary>
    private static double KeptBrake(WorldState world, Npc npc, double mps)
    {
        double slides = StopGreenS + (StopMasterS - StopGreenS) * Math.Clamp(PowerEnergy.MasteryShare(world.CarrierOf(npc.Id)), 0, 1);
        double stop = Math.Min(MostStopM, SeenMps(world, npc, mps) * slides / Math.Max(0.05, Grip(world, npc)));
        return Math.Max(world.Players.Fast!.BrakeG * Grip(world, npc), mps * mps / (2 * 9.81 * Math.Max(0.1, stop)));
    }

    /// <summary>Quantos metros o corpo desliza se soltar agora em chão livre: a tela freia pelo mesmo tanto, sem esperar a notícia. Nulo para quem não a segura correndo.</summary>
    public static double? StopMeters(WorldState world, Npc npc) =>
        Keeps(world, npc) && PowerMobility.AirOf(world, npc) is null && MpsOf(world, npc) is var mps && Fast(world, mps) ? mps * mps / (2 * 9.81 * BrakeOf(world, npc, mps)) : null;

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
