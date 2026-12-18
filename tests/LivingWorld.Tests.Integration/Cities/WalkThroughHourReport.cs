using System.Text;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>#594 (AD-403): quantos andam na rua por minuto de mundo em 1× (passo fino). Mede quem está no meio de uma perna de
/// viagem (saiu, ainda não chegou, destino diferente da origem) a cada segundo do mundo e escreve, por minuto da hora, a média
/// de quem anda e as janelas de 30 s de dia (a luz do motor) sem ninguém andando. Rode com
/// <c>LW_WALK_OUT=arquivo bash scripts/test.sh --project integration --filter WalkThroughHourReport.Measure</c> (ou <c>.Cost</c>); opcionais
/// <c>LW_MEASURE_WORLDS</c> (mundo:semente,...), <c>LW_MEASURE_START</c>/<c>LW_MEASURE_HOURS</c> (a janela medida),
/// <c>LW_MEASURE_PREFINE</c> (horas de passo fino antes dela: a noite assentada no tempo real) e <c>LW_MEASURE_SKIPDAYS</c> (outra estação).</summary>
[Trait("Category", "Scenario")]
[Trait("Category", "Report")]
public class WalkThroughHourReport
{
    private static int Delta => int.TryParse(Environment.GetEnvironmentVariable("LW_MEASURE_DELTA"), out int d) && d > 0 ? d : 1000;
    private static int Hours => int.TryParse(Environment.GetEnvironmentVariable("LW_MEASURE_HOURS"), out int h) && h > 0 ? h : 6;
    private static int StartHour => int.TryParse(Environment.GetEnvironmentVariable("LW_MEASURE_START"), out int h) ? h : 8;
    private static string[] Worlds => (Environment.GetEnvironmentVariable("LW_MEASURE_WORLDS") ?? "cidade-media:4242,cidade-media:2,cidade-media:7").Split(',');

    public static int Walking(WorldState world)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        int n = 0;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.CurrentAction == ActionType.Travel && npc.TravelLegTo is { } to && to != npc.CurrentLocation
                && npc.ActionStartedAtMs < now && now < npc.TravelLegEndMs)
                n++;
        return n;
    }

    /// <summary>Quantos fazem o quê, por fase da vida (A adulto, C criança, E idoso + as duas letras da ação): o retrato de uma janela vazia.</summary>
    private static string Census(WorldState world) => string.Join(" ", world.AliveNpcIndex.Alive
        .GroupBy(n => world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)).ToString()[..1] + n.CurrentAction.ToString()![..2])
        .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}{g.Count()}"));

    [Fact]
    public void Measure()
    {
        if (Environment.GetEnvironmentVariable("LW_WALK_OUT") is not { Length: > 0 } path) return; // só quando pedida (o gate não mede)
        var sb = new StringBuilder();
        foreach (var spec in Worlds)
        {
            var parts = spec.Split(':');
            var (world, clock) = MenuWorlds.Load(parts[0], ulong.Parse(parts[1]));
            clock.Run(world, 24 * (1 + (int.TryParse(Environment.GetEnvironmentVariable("LW_MEASURE_SKIPDAYS"), out int sd) ? sd : 0))); // um dia de hora em hora: rotina assentada (mais dias: outra estação)
            int prefine = int.TryParse(Environment.GetEnvironmentVariable("LW_MEASURE_PREFINE"), out int pf) ? pf : 0;
            while ((world.CurrentDate.Hour + prefine) % 24 != StartHour) clock.Run(world, 1); // a manhã do segundo dia (a noite no passo fino com LW_MEASURE_PREFINE)
            clock.Run(world, prefine * 3600L, 1000);
            var perMinute = new long[60];
            var samples = new long[60];
            int windows = 0, empty = 0, inWindow = 0, windowSeconds = 0;
            long total = 0, seconds = 0;
            var starts = new SortedDictionary<string, int>();
            var acts = new SortedDictionary<string, int>();
            var emptyByHour = new int[24];
            int emptyDay = 0, dayWindows = 0;
            var emptyList = new List<string>();
            long wakes0 = world.WakeCounters.Wakes;
            int ticksPerSecond = 1000 / Math.Min(Delta, 1000);
            var cpu = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
            for (long s = 0; s < Hours * 3600L; s++)
            {
                clock.Run(world, Math.Max(1, ticksPerSecond), Math.Min(Delta, 1000));
                if (Delta > 1000 && s % (Delta / 1000) != 0) continue;
                int walking = Walking(world);
                foreach (var npc in world.AliveNpcIndex.Alive)
                    if (npc.CurrentAction == ActionType.Travel && npc.ActionStartedAtMs > world.CurrentDate.TotalMilliseconds - 1000)
                    {
                        string key = $"{npc.TravelPurpose}@{(npc.ActionStartedAtMs % WorldMillis.PerHour == 0 ? "h" : "in")}";
                        starts[key] = starts.GetValueOrDefault(key) + 1;
                    }
                if (s % 1800 == 900)
                    foreach (var npc in world.AliveNpcIndex.Alive)
                    {
                        string key = $"{npc.CurrentAction}/{world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate))}";
                        acts[key] = acts.GetValueOrDefault(key) + 1;
                    }
                int minute = (int)(world.CurrentDate.MillisecondOfHour / (60 * WorldMillis.PerSecond));
                perMinute[minute] += walking;
                samples[minute]++;
                total += walking; seconds++;
                inWindow = Math.Max(inWindow, walking);
                if (++windowSeconds == 30)
                {
                    windows++;
                    if (inWindow == 0) { empty++; emptyByHour[world.CurrentDate.Hour]++; }
                    bool day = !PersonalRhythm.IsDarkMs(world, world.ActionCatalog.Rhythm!, world.CurrentDate.TotalMilliseconds);
                    if (inWindow == 0 && day)
                    {
                        emptyDay++;
                        if (emptyList.Count < 40) emptyList.Add($"{world.CurrentDate.Hour}:{world.CurrentDate.MillisecondOfHour / 60000:D2}:{world.CurrentDate.MillisecondOfHour / 1000 % 60:D2}[" + Census(world) + "]");
                    }
                    if (day) dayWindows++;
                    inWindow = 0; windowSeconds = 0;
                }
            }
            double cpuMs = (System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds;
            sb.AppendLine($"{spec} pop={world.AliveNpcIndex.Alive.Count} deltaMs={Delta} hours={StartHour}..{StartHour + Hours} meanWalking={(double)total / seconds:F2} "
                + $"windows30s={windows} emptyWindows={empty} ({100.0 * empty / Math.Max(1, windows):F1}%) cpuMs={cpuMs:F0}");
            sb.AppendLine($"  wakes={world.WakeCounters.Wakes - wakes0} travel starts: " + string.Join(", ", starts.Select(kv => $"{kv.Key}={kv.Value}")));
            sb.AppendLine($"  daylight windows={dayWindows} empty={emptyDay} ({100.0 * emptyDay / Math.Max(1, dayWindows):F1}%); empty by hour: " + string.Join(" ", emptyByHour.Select((n, h) => $"{h}:{n}").Where((_, h) => emptyByHour[h] > 0)));
            sb.AppendLine("  empty daylight windows: " + string.Join(" ", emptyList));
            sb.AppendLine("  actions at :15/:45: " + string.Join(", ", acts.Select(kv => $"{kv.Key}={kv.Value}")));
            sb.Append("  per-minute mean walking:");
            for (int m = 0; m < 60; m++) sb.Append($" {m}:{(double)perMinute[m] / Math.Max(1, samples[m]):F1}");
            sb.AppendLine();
        }
        File.WriteAllText(path, sb.ToString());
    }

    /// <summary>O custo do passo fino a 1× (Δ 50 ms) no mundo do menu: 10 min de mundo para assentar o tempo real, depois
    /// <c>LW_WALK_COST_MIN</c> min medidos (padrão 120: o relógio de CPU do Windows anda de 15,6 ms);
    /// o melhor de três (CPU do processo) por NPC-tick. <c>LW_WALK_OUT</c> recebe a linha por mundo.</summary>
    [Fact]
    public void Cost()
    {
        if (Environment.GetEnvironmentVariable("LW_WALK_OUT") is not { Length: > 0 } path) return;
        const int delta = 50;
        int minutes = int.TryParse(Environment.GetEnvironmentVariable("LW_WALK_COST_MIN"), out int cm) && cm > 0 ? cm : 120;
        var sb = new StringBuilder();
        foreach (var spec in Worlds)
        {
            var parts = spec.Split(':');
            double best = double.MaxValue;
            long wakes = 0;
            int pop = 0;
            for (int run = 0; run < 3; run++)
            {
                var (world, clock) = MenuWorlds.Load(parts[0], ulong.Parse(parts[1]));
                clock.Run(world, 24);
                while (world.CurrentDate.Hour != StartHour) clock.Run(world, 1);
                clock.Run(world, 10 * 60 * 1000 / delta, delta);
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                long wakes0 = world.WakeCounters.Wakes;
                var cpu = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
                clock.Run(world, minutes * 60 * 1000 / delta, delta);
                best = Math.Min(best, (System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMicroseconds);
                wakes = world.WakeCounters.Wakes - wakes0;
                pop = world.AliveNpcIndex.Alive.Count;
            }
            long ticks = (long)minutes * 60 * 1000 / delta;
            sb.AppendLine($"{spec} pop={pop} ticks={ticks} cpuMs={best / 1000:F0} microsPerNpcTick={best / ticks / pop:F3} wakes={wakes}");
        }
        File.WriteAllText(path, sb.ToString());
    }
}
