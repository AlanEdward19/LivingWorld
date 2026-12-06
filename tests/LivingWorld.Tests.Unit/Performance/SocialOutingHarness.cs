using System.Globalization;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Performance;

/// <summary>#279 (15c): medição (sem asserção) das saídas atrás de companhia no mundo grande, por seed: saídas, conversas com e sem gente, solidão e convívio médios, intenções largadas e completas. Só roda com <c>LW_SOCIAL_REPORT=1</c>
/// (saída em <c>LW_SOCIAL_OUT</c>, anos em <c>LW_SOCIAL_YEARS</c>, seeds em <c>LW_SOCIAL_SEEDS</c>, ex.: "42,43"). Comparar a mesma seed antes e depois de uma mudança.</summary>
[Trait("Category", "Perf")]
public class SocialOutingHarness
{
    [Fact]
    public void Measure_the_company_outings_of_the_default_village()
    {
        if (Environment.GetEnvironmentVariable("LW_SOCIAL_REPORT") != "1") return;
        int years = int.TryParse(Environment.GetEnvironmentVariable("LW_SOCIAL_YEARS"), out var y) ? y : 2;
        var seeds = (Environment.GetEnvironmentVariable("LW_SOCIAL_SEEDS") ?? "42,43,44").Split(',').Select(ulong.Parse).ToList();
        var lines = new List<string>();
        foreach (var seed in seeds)
        {
            var (world, clock) = ScenarioRunner.Create(seed);
            double lonely = 0, social = 0;
            long samples = 0;
            int step = 24 * 30;
            for (long h = 0; h < years * world.Calendar.HoursPerYear; h += step)
            {
                clock.Run(world, step);
                foreach (var n in world.Npcs.Where(n => n.IsAlive)) { lonely += n.Psyche?.Loneliness ?? 0; social += n.Social; samples++; }
            }

            var t = world.InventionTally;
            lines.Add(string.Create(CultureInfo.InvariantCulture,
                $"seed={seed} anos={years} saidas={t.CompanyTrips} conversa_com_gente={t.SocializedWithCompany} conversa_so={t.SocializedAlone} solidao_media={lonely / Math.Max(1, samples):F2} convivio_medio={social / Math.Max(1, samples):F2} intencoes_largadas={t.IntentsDropped} intencoes_completas={t.IntentsCompleted}"));
        }

        var text = string.Join('\n', lines) + '\n';
        if (Environment.GetEnvironmentVariable("LW_SOCIAL_OUT") is { Length: > 0 } path) File.AppendAllText(path, text);
        else Console.WriteLine(text);
    }
}
