using LivingWorld.Domain.Population.Trades;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Workers;

/// <summary>Ofícios que nascem (#96): <c>trade-probe &lt;seed-inicial&gt; &lt;seeds&gt; &lt;anos&gt; [off]</c>. Uma linha por seed com o hash, os vivos e cada
/// ofício nascido (ano, chave, quantos o exercem, habilidade média). <c>off</c> é o controle: o mesmo mundo sem o bloco. O teste de dois
/// processos e a medida de quantos mundos veem um ofício nascer usam este mesmo mundo.</summary>
public static class TradeProbeCommand
{
    public static int Run(ulong firstSeed, int seeds, int years, bool on, TextWriter output)
    {
        var lines = new string[seeds];
        Parallel.For(0, seeds, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) },
            i => lines[i] = Digest(firstSeed + (ulong)i, years, on ? new EmergentTradeRules() : null));
        foreach (var line in lines) output.WriteLine(line);
        return 0;
    }

    public static string Digest(ulong seed, int years, EmergentTradeRules? rules)
    {
        var (world, clock) = ScenarioRunner.Create(seed);
        world.UseTrades(null, rules);
        clock.Run(world, (long)years * world.Calendar.HoursPerYear);
        var skills = world.AliveNpcIndex.Alive;
        var trades = (world.TradeBook?.Trades ?? []).Select(t =>
        {
            var who = skills.Where(n => n.Profession.Id == t.ProfessionId).ToList();
            double level = who.Count == 0 ? 0 : who.Average(n => n.Skills.Get(new(t.SkillId)));
            return FormattableString.Invariant($"{t.ProfessionId}/{t.SkillId}@{t.FoundedTick / world.Calendar.HoursPerYear}:{t.Key}={who.Count}~{level:F0}{(t.Forgotten ? "!" : "")}");
        });
        return $"{seed};{WorldSnapshot.CanonicalHash(world)};{skills.Count};{Practiced(world)};{string.Join(' ', trades)}";
    }

    /// <summary>Quantas pessoas praticam cada chave e o mês mais longo, para ver o que está a caminho.</summary>
    private static string Practiced(WorldState world) => string.Join(' ', (world.TradeBook?.Practices ?? []).GroupBy(p => p.Key)
        .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}:{g.Count()}x{g.Max(p => p.Months)}"));
}
