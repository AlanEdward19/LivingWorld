using System.Diagnostics;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cultures;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>Custo de um bloco opcional sem o ruído de comparar processos (#96): dois mundos da mesma seed no mesmo processo, um com o bloco, um sem,
/// avançam um dia cada, alternando quem vai primeiro. Cada dia dá uma razão; a mediana dos dias é a resposta e os pares do mesmo braço contra
/// ele mesmo (<c>controle</c>) dizem o quanto ela pode errar. Só roda com <c>LW_MEASURE_PAIR</c>=<c>trades</c>, <c>names</c>, <c>ideologies</c>, <c>rondas</c>, <c>ronda</c> ou <c>visita</c>; grava em <c>LW_MEASURE_OUT</c>.</summary>
[Trait("Category", "Scenario")]
[Trait("Category", "Measure")]
[Trait("Category", "Report")]
public class PairedMeasureHarness
{
    private const int Days = 60, WarmupDays = 10;

    private static readonly Dictionary<string, Action<WorldState>> Blocks = new()
    {
        ["trades"] = world => world.UseTrades(null, new EmergentTradeRules()),
        ["names"] = world => // #61: nomes por cultura, limiar de novidade e linhagens
        {
            world.UseEmergentNames(new LivingWorld.Domain.Naming.EmergentNameRules(), new LivingWorld.Domain.Invention.NoveltyRules());
            world.UseLineages(new LivingWorld.Domain.Population.Lineages.LineageRules());
        },
        ["ideologies"] = world => // #61: um terço dos adultos segue uma doutrina
        {
            Cultured(world, new IdeologyRules());
            var adults = world.AliveNpcIndex.Alive.Where(n => n is { IsAlive: true, CultureValues: not null } && !CultureSystem.IsChild(world, n)).ToList();
            var ideology = IdeologySystem.Preach(world, new TickContext(world, world.Rng, world.Scheduler), world.CultureRules!.Ideologies!, world.Cultures!,
                adults[0], new SortedDictionary<int, int> { [0] = 1_000, [1] = 9_000 }, null);
            for (int i = 3; i < adults.Count; i += 3) ideology.Add(new IdeologyFollower(adults[i].Id.Value, 0, ideology.Founder));
        },
        ["ronda"] = world => Guarded(world, new CourtRules { Patrol = new PatrolRules() }), // #1020
        ["visita"] = world => Guarded(world, new CourtRules { JailVisits = new VisitRules() }), // #1022
        ["rondas"] = world => Guarded(world, new CourtRules { JailVisits = new VisitRules(), Patrol = new PatrolRules() }), // #1022, #1020
    };

    /// <summary>O que os dois mundos do par têm, para a razão ser só do bloco medido.</summary>
    private static readonly Dictionary<string, Action<WorldState>> Bases = new()
    {
        ["ideologies"] = world => Cultured(world, null),
        ["rondas"] = world => Guarded(world, new CourtRules()),
        ["ronda"] = world => Guarded(world, new CourtRules()),
        ["visita"] = world => Guarded(world, new CourtRules()),
    };

    private static void Cultured(WorldState world, IdeologyRules? ideologies)
    {
        world.UseCultures(CultureRules.Medieval with { Ideologies = ideologies });
        new CultureSystem().Tick(world, new TickContext(world, world.Rng, world.Scheduler)); // dá os valores de cada um
    }

    /// <summary>A guarda contratada em toda cidade e um em cada cem moradores cumprindo pena: o que a ronda e a visita têm para fazer.</summary>
    private static void Guarded(WorldState world, CourtRules court)
    {
        world.UseCrime(CrimeRules.Default with { Court = court });
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        foreach (var city in world.Cities) city.CreditTreasury(new LivingWorld.Domain.Shared.Money(10_000_000));
        LivingWorld.Simulation.Crime.CityWatch.Review(world, ctx);
        var adults = world.AliveNpcIndex.Alive.Where(n => n.Household is not null && !CultureSystem.IsChild(world, n)).ToList();
        long now = world.CurrentDate.TotalHours;
        for (int i = 7; i < adults.Count; i += 100)
            LivingWorld.Simulation.Crime.CourtCustody.Put(world, adults[i], LivingWorld.Simulation.Crime.CustodyKind.Sentence, -1, adults[i].CurrentLocation, now + 100_000, now);
    }

    [Fact]
    public void Measure()
    {
        if (Environment.GetEnvironmentVariable("LW_MEASURE_PAIR") is not { Length: > 0 } name) return;
        int people = int.TryParse(Environment.GetEnvironmentVariable("LW_MEASURE_POP"), out int pop) ? pop : 1000;
        var lines = new List<string>();
        var basis = Bases.GetValueOrDefault(name) ?? (_ => { });
        for (int pair = 0; pair < 8; pair++)
        {
            lines.Add($"{name} {Ratio(basis, Blocks[name], people, (ulong)(42 + pair), flip: pair % 2 == 1)}");
            lines.Add($"controle {Ratio(basis, basis, people, (ulong)(42 + pair), flip: pair % 2 == 1)}");
        }
        File.WriteAllLines(Environment.GetEnvironmentVariable("LW_MEASURE_OUT") ?? "pair.txt", lines);
    }

    private static string Ratio(Action<WorldState> basis, Action<WorldState> block, int people, ulong seed, bool flip)
    {
        var plain = ScaleScenarioFixture.CreateWorld(seed, people);
        var with = ScaleScenarioFixture.CreateWorld(seed, people);
        basis(plain.World);
        block(with.World);
        var ratios = new List<double>();
        double timeOff = 0, timeOn = 0, bytesOff = 0, bytesOn = 0;
        for (int day = 0; day < WarmupDays + Days; day++)
        {
            bool onFirst = (day % 2 == 1) ^ flip;
            var a = Day(onFirst ? with : plain);
            var b = Day(onFirst ? plain : with);
            var (on, off) = onFirst ? (a, b) : (b, a);
            if (day < WarmupDays) continue;
            ratios.Add(on.Micros / off.Micros);
            (timeOn, timeOff, bytesOn, bytesOff) = (timeOn + on.Micros, timeOff + off.Micros, bytesOn + on.Bytes, bytesOff + off.Bytes);
        }
        ratios.Sort();
        return FormattableString.Invariant($"seed={seed} dias={Days} mediana={(ratios[Days / 2] + ratios[Days / 2 - 1]) / 2:F4} soma={timeOn / timeOff:F4} aloc={bytesOn / bytesOff:F4} us/npc-tick={timeOff / (Days * 24.0):F3}{Duty(with.World)}");
    }

    /// <summary>Prova de que o bloco teve o que fazer: guardas no posto, presos e quantos deles já tiveram visita.</summary>
    private static string Duty(WorldState world) => world.Crime?.Court is not { } court ? ""
        : $" guardas={court.Cities.Sum(c => c.Guards.Count)} presos={court.Custody.Count} visitados={court.Custody.Count(c => c.LastVisitTick is not null)}";

    /// <summary>Um dia do mundo: microssegundos e bytes por pessoa viva (os mundos podem divergir).</summary>
    private static (double Micros, double Bytes) Day((WorldState World, WorldClock Clock) arm)
    {
        int alive = Math.Max(1, arm.World.AliveNpcIndex.Alive.Count);
        long bytes = GC.GetTotalAllocatedBytes();
        long start = Stopwatch.GetTimestamp();
        arm.Clock.Run(arm.World, arm.World.Calendar.HoursPerDay);
        return (Stopwatch.GetElapsedTime(start).TotalMicroseconds / alive, (GC.GetTotalAllocatedBytes() - bytes) / (double)alive);
    }
}
