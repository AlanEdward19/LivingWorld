using System.Diagnostics;
using System.Globalization;
using System.Text;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Shared.Performance;

/// <summary>Perfil por sistema (#158): embrulha cada <see cref="ISimulationSystem"/> num cronômetro e diz onde o tick gasta
/// tempo e bytes. O embrulho só mede: nome, frequência, ordem e eventos passam direto, então o mundo é o mesmo com e sem ele.</summary>
public sealed class SystemProfiler
{
    private sealed class Timed(ISimulationSystem inner) : ISimulationSystem
    {
        public long Ticks, AllocatedBytes;
        public int Calls;

        public string Name => inner.Name;
        public TickFrequency Frequency => inner.Frequency;

        public void Tick(WorldState world, TickContext ctx)
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread(), started = Working();
            inner.Tick(world, ctx);
            Ticks += Working() - started;
            AllocatedBytes += GC.GetAllocatedBytesForCurrentThread() - bytes;
            Calls++;
        }

        public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread(), started = Working();
            inner.HandleEvent(world, ctx, evt);
            Ticks += Working() - started;
            AllocatedBytes += GC.GetAllocatedBytesForCurrentThread() - bytes;
        }
    }

    /// <summary>O relógio sem as pausas da coleta de lixo. Quem alocou foi o mês inteiro, mas a pausa inteira caía na conta de quem estava rodando, e
    /// no mesmo tick em toda rodada: na CI um sistema mensal saiu 17 vezes mais caro. A coleta tem linha própria e continua no total.</summary>
    private static long Working() => Stopwatch.GetTimestamp() - Paused();

    private static long Paused() => (long)(GC.GetTotalPauseDuration().TotalSeconds * Stopwatch.Frequency);

    /// <summary>Tempos sem a coleta de lixo. <c>MillisecondsByTick</c>: o de cada tick medido (a mesma hora faz o mesmo trabalho em toda rodada).</summary>
    public sealed record SystemCost(string Name, TickFrequency Frequency, double Milliseconds, long AllocatedBytes, int Calls, double[] MillisecondsByTick);

    /// <summary><c>TotalMilliseconds</c> = sistemas + coleta (<c>CollectionMilliseconds</c>) + fora dos sistemas; o <c>MillisecondsByTick</c> é sem a coleta.</summary>
    public sealed record Report(
        int Ticks, long AliveNpcTicks, double TotalMilliseconds, long TotalAllocatedBytes,
        IReadOnlyList<SystemCost> Systems, long Wakes, long WakesWithoutEffect,
        IReadOnlyDictionary<WakeCause, long> ScheduledBy, int Relationships, int Alive,
        IReadOnlyDictionary<(WakeCause Cause, ActionType? During), long> ScheduledByAction,
        IReadOnlyDictionary<(WakeCause? Cause, ActionType? Before, ActionType? After, bool WithoutEffect), long> Transitions,
        double[] MillisecondsByTick, double CollectionMilliseconds)
    {
        /// <summary>A tabela "ação antes → depois" (#152), as <paramref name="top"/> maiores de cada lado, em % de todos os despertares. <c>NoCause</c>: ninguém calculou o despertar (quase sempre quem saiu e chegou no mesmo tick, #353; também o recém-nascido e quem foi adiantado por outra pessoa).</summary>
        public string FormatTransitions(int top = 8)
        {
            var sb = new StringBuilder();
            foreach (bool withoutEffect in new[] { true, false })
            {
                sb.AppendLine(withoutEffect ? "sem efeito (causa: antes → depois):" : "com efeito (causa: antes → depois):");
                foreach (var (key, count) in Transitions.Where(t => t.Key.WithoutEffect == withoutEffect).OrderByDescending(t => t.Value).ThenBy(t => t.Key.ToString(), StringComparer.Ordinal).Take(top))
                    sb.AppendLine(CultureInfo.InvariantCulture, $"  {100.0 * count / Math.Max(1, Wakes),5:F2}%  {key.Cause?.ToString() ?? "NoCause"}: {key.Before?.ToString() ?? "-"} → {key.After?.ToString() ?? "-"}");
            }

            return sb.ToString();
        }

        public double MicrosPerAliveNpcTick => TotalMilliseconds * 1000.0 / Math.Max(1, AliveNpcTicks);
        public double BytesPerAliveNpcTick => (double)TotalAllocatedBytes / Math.Max(1, AliveNpcTicks);
        public double OutsideSystemsMilliseconds => TotalMilliseconds - CollectionMilliseconds - Systems.Sum(s => s.Milliseconds);
        public long OutsideSystemsBytes => TotalAllocatedBytes - Systems.Sum(s => s.AllocatedBytes);

        public string Format(int top = 12)
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.AppendLine(inv, $"ticks={Ticks} vivos~{AliveNpcTicks / Math.Max(1, Ticks)} total={TotalMilliseconds:F0} ms  us/npc-tick={MicrosPerAliveNpcTick:F3}  bytes/npc-tick={BytesPerAliveNpcTick:F0}");
            sb.AppendLine(inv, $"despertares/tick={(double)Wakes / Math.Max(1, Ticks):F1}  sem efeito={100.0 * WakesWithoutEffect / Math.Max(1, Wakes):F1}%  relações/vivo={(double)Relationships / Math.Max(1, Alive):F1}");
            sb.AppendLine("agendados por: " + string.Join("  ", ScheduledBy.OrderByDescending(k => k.Value).Select(k => string.Create(inv, $"{k.Key}={k.Value}"))));
            foreach (var group in ScheduledByAction.Where(k => k.Value > 0).GroupBy(k => k.Key.Cause).OrderByDescending(g => g.Sum(k => k.Value)))
                sb.Append("  ").Append(group.Key.ToString().PadRight(18)).AppendLine(string.Join(" ", group
                    .OrderByDescending(k => k.Value)
                    .Select(k => string.Create(inv, $"{k.Key.During?.ToString() ?? "-"}={k.Value}"))));
            // as parcelas fecham com o total: os primeiros um a um, a soma dos demais, e o que o relógio gasta fora deles
            var ranked = Systems.OrderByDescending(s => s.Milliseconds).ToList();
            foreach (var s in ranked.Take(top)) Line(s.Name, s.Frequency.ToString(), s.Milliseconds, s.AllocatedBytes, $"  chamadas={s.Calls}");
            if (ranked.Count > top) Line($"(outros {ranked.Count - top} sistemas)", "", ranked.Skip(top).Sum(s => s.Milliseconds), ranked.Skip(top).Sum(s => s.AllocatedBytes));
            Line("(coleta de lixo)", "", CollectionMilliseconds, 0);
            Line("(fora dos sistemas)", "", OutsideSystemsMilliseconds, OutsideSystemsBytes);
            Line("(total)", "", TotalMilliseconds, TotalAllocatedBytes);
            void Line(string name, string frequency, double ms, long bytes, string tail = "") =>
                sb.AppendLine(inv, $"  {name,-34} {frequency,-8} {ms,9:F1} ms {100 * ms / TotalMilliseconds,5:F1}%  {bytes / 1024,9} KB {100.0 * bytes / Math.Max(1, TotalAllocatedBytes),5:F1}%{tail}");
            return sb.ToString();
        }
    }

    /// <summary>Relógio com os mesmos sistemas de <paramref name="clock"/>, na mesma ordem, cada um embrulhado.</summary>
    public static WorldClock Wrap(WorldClock clock) =>
        new(clock.Systems.Select(s => (ISimulationSystem)new Timed(s)).ToList(), clock.MaxIterationsPerTick);

    /// <summary>Aquece, zera os contadores e mede <paramref name="ticks"/> ticks. <paramref name="transitions"/> liga a tabela "ação antes → depois"
    /// (#152): os dicionários dela entram na conta da decisão, então quem compara custo deixa desligada. <paramref name="beforeTick"/> roda fora da
    /// conta (a referência da máquina, medida entre os ticks: <see cref="SystemCostRatchet"/>).</summary>
    public static Report Measure(WorldState world, WorldClock clock, int warmupTicks, int ticks, bool transitions = false, Action<int>? beforeTick = null)
    {
        var profiled = Wrap(clock);
        if (transitions) world.WakeCounters.TrackTransitions(); // antes do aquecimento: o despertar já marcado no começo da medida tem causa
        profiled.Run(world, warmupTicks);
        foreach (Timed t in profiled.Systems.Cast<Timed>()) { t.Ticks = 0; t.AllocatedBytes = 0; t.Calls = 0; }
        world.WakeCounters.Reset();

        long alive = 0, allocated = 0, elapsed = 0, collected = 0;
        var timed = profiled.Systems.Cast<Timed>().ToArray();
        var totalByTick = new double[ticks];
        double[][] byTick = [.. timed.Select(_ => new double[ticks])];
        for (int i = 0; i < ticks; i++)
        {
            beforeTick?.Invoke(i);
            alive += world.AliveNpcIndex.Alive.Count();
            for (int k = 0; k < timed.Length; k++) byTick[k][i] = -timed[k].Ticks;
            long bytes = GC.GetAllocatedBytesForCurrentThread(), started = Stopwatch.GetTimestamp(), paused = Paused();
            profiled.Tick(world);
            long spent = Stopwatch.GetTimestamp() - started, pause = Paused() - paused;
            allocated += GC.GetAllocatedBytesForCurrentThread() - bytes;
            elapsed += spent;
            collected += pause;
            totalByTick[i] = (spent - pause) * 1000.0 / Stopwatch.Frequency;
            for (int k = 0; k < timed.Length; k++) byTick[k][i] = (byTick[k][i] + timed[k].Ticks) * 1000.0 / Stopwatch.Frequency;
        }

        var systems = timed
            .Select((t, k) => new SystemCost(t.Name, t.Frequency, t.Ticks * 1000.0 / Stopwatch.Frequency, t.AllocatedBytes, t.Calls, byTick[k]))
            .ToList();
        var counters = world.WakeCounters;
        return new Report(
            ticks, alive, elapsed * 1000.0 / Stopwatch.Frequency, allocated, systems, counters.Wakes, counters.WakesWithoutEffect,
            Enum.GetValues<WakeCause>().ToDictionary(c => c, counters.ScheduledBy),
            world.Relationships.Count, world.AliveNpcIndex.Alive.Count(),
            (from cause in Enum.GetValues<WakeCause>()
             from during in Enum.GetValues<ActionType>().Cast<ActionType?>().Append(null)
             select (cause, during)).ToDictionary(k => k, k => counters.ScheduledBy(k.cause, k.during)),
            counters.Transitions.ToDictionary(), totalByTick, collected * 1000.0 / Stopwatch.Frequency);
    }
}
