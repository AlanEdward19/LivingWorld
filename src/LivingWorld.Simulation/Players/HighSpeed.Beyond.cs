using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

// #1361: forçar além do próprio limite. O corpo dá mais do que aguenta, e cobra na hora: fere, apaga em plena corrida e, a quem insiste, mata.
public static partial class HighSpeed
{
    /// <summary>O maior ritmo que se pede: 100 é tudo o que o poder dá; dali para cima é o corpo que paga.</summary>
    public const int MostPace = 130;

    private const double LearnsPerPoint = 0.1; // pontos de domínio (de 100) por ponto de saúde que o esforço tira
    private const double WoundPerSecond = 8; // de saúde, a quem corre ao dobro do que aguenta agora
    private const double FaintPerSecond = 0.25; // a chance de apagar, quase sem saúde e ao dobro do que aguenta
    private const double CaresFrom = 60; // por quem vale forçar o corpo
    private const int SoundHealth = 50; // já ferido, ninguém se força sem ser mandado

    /// <summary>Força o corpo além do limite neste passo?</summary>
    internal static bool Beyond(WorldState world, int? pace) => pace > 100 && world.Players.Fast is { RampS: > 0 };

    /// <summary>Correu tanto tempo a esta velocidade forçando o corpo: quanto passa do que ele aguenta agora (o fôlego conta: sem ele, aguenta pouco) é quanto se fere, e a chance de
    /// apagar cresce com o que já perdeu.</summary>
    internal static void Overexert(WorldState world, TickContext ctx, Npc npc, double mps, long elapsedMs)
    {
        if (elapsedMs <= 0 || PowerMobility.SprintOf(world, npc) is not { } able) return;
        double over = Math.Min(1, mps / Math.Max(world.Players.RunMaxMps, able.Mps) - 1);
        if (over <= 0.001) return;
        double seconds = elapsedMs / 1000.0, harm = WoundPerSecond * over * seconds;
        var rng = ctx.OneShot($"beyond-{npc.Id.Value}-{world.CurrentDate.TotalMilliseconds}");
        int points = (int)harm + (rng.NextDouble() < harm - Math.Floor(harm) ? 1 : 0);
        bool faints = rng.NextDouble() < FaintPerSecond * over * (1 - npc.Health / 100.0) * seconds;
        if (points > 0) PowerWeakness.Hurt(world, ctx, npc, points, PowerToll.UseCause);
        if (points > 0 && npc.IsAlive && world.CarrierOf(npc.Id) is { } carrier) // #1456: quem se força e sobrevive passa a aguentar mais: o domínio soma ao teto (`CeilingGain`)
        {
            var runtime = PowerEnergy.Settled(world, carrier);
            PowerEnergy.Commit(world, npc, carrier with { Runtime = runtime with { MasteryMilli = PowerEnergy.Practice(runtime.MasteryMilli, points * LearnsPerPoint) } });
        }
        if (faints && npc.IsAlive) Fainting.Faints(ctx, npc, world.CurrentDate.TotalMilliseconds + 1);
    }

    /// <summary>Quem corre por poder acode correndo, no que o corpo dá; por quem ele ama, além disso. Nulo: vai como qualquer pessoa.</summary>
    /// <returns>Quantos ms leva cada célula e a velocidade média.</returns>
    internal static (long EachMs, double Mps, bool Beyond)? Rescue(WorldState world, Npc npc, Npc fallen)
    {
        if (!Runner(world, npc) || npc.Arms is not null || !PlayerWalk.CanExert(world, npc) || PowerConduct.Hides(world, npc)) return null;
        bool forces = npc.Health >= SoundHealth && PossessionWill.CareFor(world, npc, fallen) is var cares && cares >= CaresFrom && cares > npc.Personality.RiskAversion;
        double meters = PlayerCombat.MetersBetween(world, npc, fallen);
        if (PowerMobility.SprintOf(world, npc, pushes: forces) is not { } sprint) return null;
        double top = Careful(world, npc, forces ? PowerMobility.Wanted(world, sprint.Mps, MostPace) : sprint.Mps);
        if (top <= world.Players.RunMaxMps || meters <= 0) return null;
        double mps = meters / RampedMs(world, npc, top, meters) * 1000;
        return mps <= world.Players.RunMaxMps ? null : (Math.Max(1, (long)Math.Round(world.Players.CellM / mps * 1000)), mps, forces);
    }

    /// <summary>Um passo de quem acode correndo: paga a corrida e, se se força, o que ela tira do corpo.</summary>
    internal static void PayRescue(WorldState world, TickContext ctx, Npc npc, (long EachMs, double Mps, bool Beyond) run)
    {
        PowerMobility.PaySprint(world, ctx, npc, run.EachMs, run.Mps);
        Exert(world, ctx, npc, run.Mps, world.Players.CellM);
        if (run.Beyond) Overexert(world, ctx, npc, run.Mps, run.EachMs);
    }
}
