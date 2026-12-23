using System.Globalization;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cultures;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cultures;

namespace LivingWorld.Tests.LongRunning.Cultures;

/// <summary>#785: as magnitudes da cultura em mundos inteiros (<see cref="CultureVillages"/>), com o preset. Medida sem asserção, de horas: sem <c>LW_CULTURE_ARM</c> não roda (a noite da CI não a paga).
/// Uso: <c>LW_CULTURE_ARM=near LW_CULTURE_OUT=/tmp/c.txt bash scripts/test.sh --project longrunning --filter "Category=Report&amp;FullyQualifiedName~CultureCenturyReport.Peoples"</c>.
/// Braços: <c>near</c> (vilas em contato), <c>far</c> (sem contato), <c>off</c> (sem deriva), <c>peoples</c> (cada vila começa a 15 pontos
/// das outras). <c>LW_CULTURE_SPLIT=off</c> não deixa ninguém se dividir: até a primeira divisão o mundo é o mesmo com qualquer
/// limiar, então uma rodada só diz quando cada limiar dividiria. <c>LW_CULTURE_STOP=1</c> para o mundo na primeira divisão. Também: <c>LW_CULTURE_FROM</c>, <c>_TO</c> (sementes, 1 a 20), <c>_YEARS</c> (100) e <c>_JOBS</c> (4).</summary>
[Trait("Category", "Report")]
public class CultureCenturyReport
{
    private const int PerVillage = 100;
    private static readonly Lock File = new();

    private static string Setting(string name, string fallback) => Environment.GetEnvironmentVariable($"LW_CULTURE_{name}") ?? fallback;
    private static string Arm => Setting("ARM", "");

    private static void Say(FormattableString line)
    {
        string text = line.ToString(CultureInfo.InvariantCulture);
        Console.WriteLine(text);
        if (Setting("OUT", "") is { Length: > 0 } path) lock (File) System.IO.File.AppendAllText(path, text + "\n");
    }

    private static void EachSeed(Action<int, WorldState, WorldClock, CultureVillages.Sink, int> live)
    {
        if (Arm.Length == 0) return;
        Parallel.For(int.Parse(Setting("FROM", "1")), int.Parse(Setting("TO", "20")) + 1,
            new ParallelOptions { MaxDegreeOfParallelism = int.Parse(Setting("JOBS", "4")) }, seed =>
            {
                var rules = Arm switch
                {
                    "far" => new CultureRules { ContactRangeHours = 0 },
                    "off" => new CultureRules { DriftPerYear = 0 },
                    _ => new CultureRules(),
                };
                if (Setting("SPLIT", "on") == "off") rules = rules with { SplitDistance = 1000 };
                var (world, clock, sink) = CultureVillages.Create((ulong)seed, PerVillage, rules);
                if (Arm == "peoples") MakeThreePeoples(world, clock);
                live(seed, world, clock, sink, int.Parse(Setting("YEARS", "100")));
            });
    }

    private static void MakeThreePeoples(WorldState world, WorldClock clock)
    {
        while (world.ActiveCities().Any(c => c.Culture.Values is null)) clock.Run(world, world.Calendar.HoursPerDay);
        int k = 0;
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value).ToList())
        {
            int by = (k++ % 3 - 1) * 1500;
            int[] Shift(int[] v) => [.. v.Select((x, i) => Math.Clamp(x + (i % 2 == 0 ? by : -by), 0, CultureModel.Scale))];
            city.SetCulture(city.Culture with { Values = Shift(city.Culture.Values!) });
            foreach (var npc in world.Npcs)
                if (npc.City == city.Id && npc.CultureValues is { } values) npc.SetCultureValues(Shift(values));
        }
    }

    /// <summary>Quantas culturas nascem, quando, e como cada cidade está a cada ano: <c>cidade:moradores:pontos até a referência:cultura:parte
    /// dos moradores mais perto do jeito da cidade do que do antigo</c>.</summary>
    [Fact]
    public void Peoples() => EachSeed((seed, world, clock, sink, years) =>
    {
        for (int year = 1; year <= years; year++)
        {
            clock.Run(world, world.Calendar.HoursPerYear);
            var alive = world.Npcs.Where(n => n.IsAlive).GroupBy(n => n.City).ToDictionary(g => g.Key, g => g.ToList());
            if (alive.Count == 0) { Say($"{Arm} s{seed} y{year} extinta"); break; }
            var cities = world.Cities.Select((city, index) => (city, index))
                .Where(c => c.city.Culture.Values is not null && alive.ContainsKey(c.city.Id)).Select(c =>
            {
                var (profile, people) = (c.city.Culture.Values!, alive[c.city.Id]);
                int culture = c.city.Culture.Dominant!.Value;
                int[] reference = world.Cultures!.Find(culture)!.Reference;
                double away = 100 * CultureModel.Distance(profile, reference);
                int turned = people.Count(n => n.Culture.Id == culture && n.CultureValues is { } v
                    && CultureModel.Distance(v, profile) < CultureModel.Distance(v, reference));
                return string.Create(CultureInfo.InvariantCulture, $"{c.index}:{people.Count}:{away:F2}:{culture}:{(double)turned / people.Count:F2}");
            });
            Say($"{Arm} s{seed} y{year} vivos={alive.Values.Sum(p => p.Count)} nascidas={sink.Emerged.Count} cidades={string.Join(" ", cities)}");
            if (sink.Emerged.Count > 0 && Setting("STOP", "0") == "1") break;
        }
        foreach (var e in sink.Emerged)
            Say($"{Arm} s{seed} CISAO ano={e.Tick / world.Calendar.HoursPerYear} causa={e.CauseEventId is not null} {e.Payload}");
        Say($"{Arm} s{seed} FIM nascidas={sink.Emerged.Count}");
    });

    /// <summary>Quantas casas mudam de cidade, e quantas no dia em que a dissonância as fez pensar em sair.</summary>
    [Fact]
    public void Movers() => EachSeed((seed, world, clock, _, years) =>
    {
        double houseYears = 0;
        int moves = 0, byCulture = 0;
        var pending = new HashSet<long>();
        var dissonance = new List<double>();
        int days = (int)(world.Calendar.HoursPerYear / world.Calendar.HoursPerDay);
        for (int day = 1; day <= years * days; day++)
        {
            clock.Run(world, world.Calendar.HoursPerDay);
            foreach (var house in world.Households)
            {
                if (world.FindNpc(house.Head) is not { IsAlive: true } head) continue;
                houseYears += 1.0 / days;
                if (day % days == 0) dissonance.Add(100 * CultureMechanic.Dissonance(world, house, head.City));
                if (house.PendingRelocationCity is null) { pending.Remove(house.Id.Value); continue; }
                if (!pending.Add(house.Id.Value)) continue;
                moves++;
                if (CultureMechanic.WantsOut(world, house, head.City)) byCulture++;
            }
        }
        dissonance.Sort();
        double At(double share) => dissonance[(int)(share * (dissonance.Count - 1))];
        Say($"{Arm} s{seed} casas-ano={houseYears:F0} mudancas={moves} por-cultura={byCulture} dissonancia: tipica {At(.5):F1}, 1 em 10 {At(.9):F1}, 1 em 100 {At(.99):F1}");
    });
}
