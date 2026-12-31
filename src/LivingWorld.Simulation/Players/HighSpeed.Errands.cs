using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

// #1397: quem corre por poder e vive sozinho também corre à visita, à loja e ao turno, pela regra da viagem: fome, cansaço, chão, o próprio teto, quem olha e quem está no caminho.
public static partial class HighSpeed
{
    private const long HopSliceMs = 100; // de quanto em quanto tempo o corpo que corre anda um trecho
    private const long WorthMs = 5_000; // correr para poupar menos que isto não vale a fome nem o susto dos outros
    private const double DodgeS = 0.5; // o que uma pessoa leva para ver alguém no caminho e desviar
    private const double SlideM = 50; // passando do que o chão segura, a queda quase certa vem dentro destes metros

    /// <summary>Um trecho da ida a pé: se chegou, em quantos ms vem o próximo e a velocidade (cm/s) de quem foi correndo. <paramref name="Lost"/>: não há caminho, e ele não saiu do lugar.</summary>
    internal readonly record struct Hopped(bool Arrived, long NextMs, int? Cmps, bool Lost = false);

    /// <summary>Corre por poder num mundo em que a corrida tem arrancada, e ninguém o conduz?</summary>
    private static bool Runner(WorldState world, Npc npc) =>
        world.Players.Fast is { RampS: > 0 } && npc.ControllerId is null && world.CarrierOf(npc.Id) is { IsManifested: true } && WholeSprint(world, npc);

    private static bool WholeSprint(WorldState world, Npc npc) => PowerMobility.WholeSprint(world, npc) > world.Players.RunMaxMps;

    /// <summary>Quanto falta para o primeiro trecho de quem sai agora: uma célula de caminhada (<paramref name="footMs"/>) ou, para quem corre, um instante.</summary>
    internal static long FirstHopMs(WorldState world, Npc npc, long footMs) => world.Players.Fast is not null && Runner(world, npc) ? Math.Min(footMs, HopSliceMs) : footMs;

    /// <summary>Anda pela rota do chão até <paramref name="goal"/> o que cabe no tempo desde <paramref name="sinceMs"/>, uma célula a cada <paramref name="footMs"/>, ao menos uma. Com um carro parado no destino,
    /// chega ao lado dele; sem rota, fica onde está e quem chama larga a ida (<see cref="Hopped.Lost"/>). Quem corre por poder vai na velocidade dele quando vale a pena, e paga por isso.</summary>
    internal static Hopped Hop(WorldState world, TickContext ctx, Npc npc, CellCoord goal, long sinceMs, long footMs)
    {
        bool runner = world.Players.Fast is not null && Runner(world, npc);
        int? had = runner ? npc.BodyTask?.Cmps : null;
        if (had is not null) Loses(world, ctx, npc);
        long now = world.CurrentDate.TotalMilliseconds;
        if (runner && Impacts.Down(world, npc)) return new(false, Math.Max(footMs, npc.Combat!.Thrown!.UpMs - now + 1), null);
        var here = npc.CurrentLocation;
        if (here == goal) return new(true, footMs, null);
        var route = PlayerWalk.Route(world, npc, 0, here, goal, c => PlayerGround.At(world, c));
        if (route is null) return new(false, footMs, null, Lost: true);
        if (route.Count == 0) return new(true, footMs, null);
        double cellM = Math.Max(0.1, world.Players.CellM), mps = runner ? ErrandMps(world, npc, here, route, had is not null) : 0;
        if (mps <= world.Players.RunMaxMps)
        {
            long steps = Math.Clamp((now - sinceMs) / Math.Max(1, footMs), 1, route.Count);
            npc.MoveTo(route[(int)steps - 1], ctx.CurrentTick);
            return new(steps == route.Count, footMs, null);
        }

        mps = Eased(world, npc, Math.Max(world.Players.RunMaxMps, (had ?? 0) / 100.0), mps, now - sinceMs);
        if (Nearing(world, npc, here, (route[Math.Min(route.Count, 12) - 1].X - here.X, route[Math.Min(route.Count, 12) - 1].Y - here.Y), mps, Math.Max(HopSliceMs, now - sinceMs)) is { } holds) mps = Math.Min(mps, holds); // #1441
        int cells = (int)Math.Clamp((long)Math.Round((now - sinceMs) / 1000.0 * mps / cellM), 1, route.Count);
        double meters = cells * cellM;
        npc.MoveTo(route[cells - 1], ctx.CurrentTick);
        PowerMobility.PaySprint(world, ctx, npc, (long)Math.Ceiling(meters / mps * 1000), mps);
        Exert(world, ctx, npc, mps, meters);
        Passed(world, ctx, npc, route.GetRange(0, cells), mps);
        if (world.Snares is not null && Trips(world, ctx, npc, here.X * FinePose.PerCell + 500, here.Y * FinePose.PerCell + 500, route[cells - 1].X * FinePose.PerCell + 500, route[cells - 1].Y * FinePose.PerCell + 500, mps)) // #1361
            return new(false, Math.Max(footMs, (npc.Combat?.Thrown?.UpMs ?? now) - now + 1), null);
        bool arrived = cells == route.Count;
        double firm = world.Players.RunMaxMps + (mps - world.Players.RunMaxMps) * Grip(world, npc, here);
        if (!arrived && mps > firm * 1.001 && ctx.OneShot($"errand-slip-{npc.Id.Value}-{now}").NextDouble() < (1 - firm / mps) * meters / SlideM)
        {
            var next = route[cells];
            var at = route[cells - 1];
            Slip(world, ctx, npc, next.X - at.X, next.Y - at.Y, mps);
            return new(false, Math.Max(footMs, (npc.Combat?.Thrown?.UpMs ?? now) - now + 1), null);
        }
        double each = cellM / mps * 1000;
        return new(arrived, Math.Max(1, (long)Math.Round(Math.Max(1, Math.Floor(HopSliceMs / each)) * each)), (int)Math.Round(mps * 100));
    }

    /// <summary>A que velocidade (m/s) ele faz o que falta desta ida; 0 = no passo de qualquer pessoa.</summary>
    private static double ErrandMps(WorldState world, Npc npc, CellCoord here, IReadOnlyList<CellCoord> route, bool already)
    {
        if (npc.Arms is not null || Drives(world, npc) || !PlayerWalk.CanExert(world, npc)) return 0;
        double walk = Math.Max(0.3, world.Players.WalkMps), ms = route.Count * world.Players.CellM / walk * 1000;
        if (PowerMobility.RunFor(world, npc, ms, here, 1, route, errand: true) is not { } run || !already && ms - run.Ms < WorthMs) return 0;
        return run.Mps / HomeFreight.LoadFactor(world, npc);
    }

    /// <summary>Quanto (ms) dura para esta pessoa a caminhada de <paramref name="walkMs"/>, ida só, com a volta também paga: a mesma, ou a de quem corre.</summary>
    internal static long OnFootMs(WorldState world, Npc npc, long walkMs)
    {
        if (world.Players.Fast is null || !world.FineTime || !Runner(world, npc) || npc.Arms is not null || !PlayerWalk.CanExert(world, npc)
            || PowerMobility.RunFor(world, npc, 2.0 * walkMs, npc.CurrentLocation, 1, null, errand: true) is not { } run) return walkMs;
        long takes = Math.Max(WorldMillis.PerSecond, (long)Math.Ceiling(RampedMs(world, npc, run.Mps, walkMs * world.Players.WalkMps / 1000)));
        return walkMs - takes < WorthMs ? walkMs : takes;
    }

    /// <summary>Saiu correndo para fora da vista (a loja, o turno): paga a ida e a volta, e quem está na rua vê o rastro à porta.</summary>
    internal static void PayOnFoot(WorldState world, TickContext ctx, Npc npc, long walkMs, long takesMs)
    {
        if (world.Players.Fast is null || takesMs <= 0 || takesMs >= walkMs || !Runner(world, npc)) return;
        double meters = walkMs * world.Players.WalkMps / 1000, mps = meters * 1000 / takesMs;
        if (mps <= world.Players.RunMaxMps) return;
        PowerMobility.PaySprint(world, ctx, npc, 2 * takesMs, mps);
        Exert(world, ctx, npc, mps, 2 * meters);
        Passed(world, ctx, npc, [npc.CurrentLocation], mps);
    }

    /// <summary>#1338: a corrida por poder de quem foge ou acode (<paramref name="way"/>, de <paramref name="meters"/> metros), já paga; nula se ele vai no passo de qualquer pessoa
    /// (<paramref name="footMps"/>). Ao contrário da ida à loja, com pressa vale correr por qualquer tempo poupado, e ele gasta a fome que a prudência dele deixar.</summary>
    internal static (double Mps, long Ms)? Dash(WorldState world, TickContext ctx, Npc npc, IReadOnlyList<CellCoord> way, double meters, double footMps)
    {
        double walk = world.Players.WalkMps;
        if (world.Players.Fast is not { RampS: > 0 } || way.Count < 2 || walk <= 0 || npc.Arms is not null || world.CarrierOf(npc.Id) is not { IsManifested: true } || !WholeSprint(world, npc)
            || Drives(world, npc) || !PlayerWalk.CanExert(world, npc) || PowerMobility.RunFor(world, npc, meters / walk * 1000, way[0], footMps / walk, way) is not { } run) return null;
        double load = HomeFreight.LoadFactor(world, npc), mps = run.Mps / load;
        long takes = (long)Math.Ceiling(run.Ms * load);
        if (mps <= world.Players.RunMaxMps || takes >= meters / footMps * 1000) return null;
        PowerMobility.PaySprint(world, ctx, npc, takes, mps);
        Exert(world, ctx, npc, mps, meters);
        Passed(world, ctx, npc, way, mps);
        return (mps, takes);
    }

    /// <summary>Abaixo desta amabilidade, o estrondo que ele deixa na cidade não o segura.</summary>
    private const int RudeBelow = 30;

    /// <summary>Até que velocidade (m/s) ele vai com quem está por perto: quem esconde o que tem não corre à vista de ninguém, e quem está no caminho tem de caber no tempo que ele leva
    /// para ver e desviar. Quem reage rápido desvia de mais gente; quem não teme nada conta com a sorte.</summary>
    internal static double Considerate(WorldState world, Npc npc, double mps, CellCoord from, IReadOnlyList<CellCoord>? way)
    {
        double run = world.Players.RunMaxMps;
        if (world.Players.Fast is not { RampS: > 0 } || mps <= run) return mps;
        if (PowerConduct.Hides(world, npc) && PowerWitness.AnyoneAt(world, npc, from)) return 0;
        if (mps >= SurelyBelowMps && npc.Personality.Agreeableness >= RudeBelow) mps = Math.Min(mps, 0.95 * SoundMps(world, from)); // quem se importa com os outros não quebra os vidros da rua
        int met = 0;
        for (int i = 1; way is not null && i < way.Count - 1; i++) // quem está à porta de onde sai ou aonde vai não está no caminho
            foreach (var other in world.AliveNpcIndex.At(way[i]))
                if (other.Id != npc.Id && other.Interior is null && other.CurrentAction != ActionType.Travel) met++;
        if (met == 0) return mps;
        double apart = way!.Count * world.Players.CellM / (met + 1), dares = 1 + Math.Max(0, 40 - npc.Personality.RiskAversion) / 40.0;
        return Math.Min(mps, Math.Max(run, apart / DodgeS * Math.Max(1, AttributeMechanic.ReactionSpeedMultiplier(world, npc)) * dares));
    }
}
