using System.Text.Json.Nodes;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Behavior;
using LivingWorld.Tests.Shared.Cities;
using LivingWorld.Tests.Shared.Statistics;

namespace LivingWorld.Tests.LongRunning.Behavior;

/// <summary>#147: cada necessidade nova muda o que a pessoa faz: a mesma vila do menu, na mesma seed, com e sem ela (120 dias depois de 20 de aquecimento).
/// Uma necessidade que ninguém lê reprova o seu par.</summary>
[Trait("Category", "Scenario")]
public class NeedPairsTests
{
    private const int Seeds = 20, Wins = 18, Days = 120;

    /// <summary>A primeira das 20 seeds: 1 no gate; <c>LW_NEEDS_FIRST_SEED=21</c> confere os pares em seeds que não serviram para acertar os pesos do catálogo.</summary>
    private static readonly int First = int.TryParse(Environment.GetEnvironmentVariable("LW_NEEDS_FIRST_SEED"), out int first) && first > 0 ? first : 1;
    private const string Town = "cidade-media";

    /// <summary>Cada braço é simulado uma vez e serve a todos os pares: a vila inteira entra em sete deles, e simulá-la de novo em cada um custava quase metade da suíte.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<NeedsProbe[]>> Arms = new();

    private sealed record Arm(string Name, Action<JsonObject>? Edit, Func<WorldState, Npc, bool>? Only = null, int? FirstSeed = null);

    private static readonly Arm Whole = new("inteira", null);

    private static Arm Without(params string[] needs) => new("sem " + string.Join(" ", needs), NeedsProbe.Without(needs));

    private static NeedsProbe[] Lives(Arm arm)
    {
        int first = arm.FirstSeed ?? First;
        return Arms.GetOrAdd($"{arm.Name} {first}", _ => new(() =>
        {
            var probes = new NeedsProbe[Seeds];
            Parallel.For(0, Seeds, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, i => probes[i] = NeedsProbe.Run(Town, (ulong)(i + first), Days, arm.Edit, only: arm.Only));
            return probes;
        })).Value;
    }

    private static void Pair(Arm off, Arm on, Func<NeedsProbe, double> metric, bool rises)
    {
        var results = Lives(off).Zip(Lives(on), (a, b) => (Off: metric(a), On: metric(b))).ToArray();
        int hits = results.Count(r => rises ? r.On > r.Off : r.On < r.Off);
        Assert.True(hits >= Wins, $"{hits}/{Seeds}: " + string.Join(" ", results.Select(r => $"{r.Off:F3}→{r.On:F3}")));
    }

    [Fact]
    public void The_day_is_more_varied_with_the_catalog() => Pair(Without(), Whole, p => p.Entropy, rises: true);

    [Fact]
    public void Less_of_the_free_time_is_idle_at_home_without_a_reason() => Pair(Without(), Whole, p => p.IdleWithoutReason / p.FreeHours, rises: false);

    [Fact]
    public void Who_misses_their_own_talks_more() => Pair(Without("belonging"), Whole, p => p.PerDay(p.SocialHours), rises: true);

    [Fact]
    public void Who_lacks_esteem_shows_up_at_the_square() => Pair(Without("esteem"), Whole, p => p.PerDay(p.SquareHours), rises: true);

    /// <summary>O trabalho do dia enche o propósito de quem tem emprego; a falta é de quem não tem, e é nele que o par se mede. Quem parou porque o corpo não dá mais
    /// guarda o que já tinha (<see cref="LivingWorld.Domain.Behavior.Needs.NeedState.Retired"/>) e não entra.
    /// <para>#1338: o par se mede pelo tamanho da queda, e não pela conta de vilas. Ela caiu de 0,28 para 0,21 hora por dia (60 vilas) por causa da casa aquecida (#189): a janela é de
    /// janeiro a maio, e quem está parado fica perto do fogo mesmo com falta de propósito. Sem a casa aquecida, nestas 20 vilas, a queda é de 0,35 hora, e em todas.</para></summary>
    [Fact]
    public void Who_has_no_job_lacks_purpose_and_leaves_the_house()
    {
        var without = Lives(new("poucos postos, sem propósito", FewJobs(NeedsProbe.Without("purpose")), Jobless));
        var with = Lives(new("poucos postos", FewJobs(null), Jobless));
        PairedRise.Holds([.. with.Zip(without, (on, off) => (on.PerDay(on.HomeFreeHours), off.PerDay(off.HomeFreeHours)))]); // com a falta de propósito, menos horas em casa
    }

    private static bool Jobless(WorldState world, Npc npc) => npc.Employer is null && !LivingWorld.Simulation.Population.Family.HouseholdCare.IsRetired(world, npc.Id);

    [Fact]
    public void A_tired_body_rests_after_the_shift() => Pair(Without("rest"), Whole, p => p.AfterWorkIdle / p.AfterWork, rises: true);

    /// <summary>O entediado procura gente. Numa vila sem folga nem festa: com elas (#149) o domingo no largo já enche o lazer da semana, e a falta quase some.</summary>
    [Fact]
    public void Who_lacks_leisure_looks_for_people() =>
        Pair(new("semana lisa, sem lazer", PlainWeeks(NeedsProbe.Without("leisure"))), new("semana lisa", PlainWeeks(null)), p => p.PerDay(p.SocialHours), rises: true);

    private static Action<JsonObject> PlainWeeks(Action<JsonObject>? more) => root =>
    {
        RoutineProbe.WithoutCalendar(root);
        RoutineProbe.WithoutSeason(root);
        more?.Invoke(root);
    };

    /// <summary>O exemplo da issue: a mesma vila sem o largo como lugar de lazer (nada mais muda) é mais sozinha.</summary>
    [Fact]
    public void A_village_with_a_square_is_less_lonely() => Pair(new("sem o largo", WithoutSquare), Whole, p => p.Loneliness, rises: false);

    private static void WithoutSquare(JsonObject root)
    {
        foreach (var need in root[DefaultNeeds.Block]!["Needs"]!.AsArray())
        {
            var sources = need!["SatisfiedBy"]!.AsArray();
            for (int i = sources.Count - 1; i >= 0; i--)
                if (sources[i]!["Place"]?.ToString() == "Square") sources.RemoveAt(i);
            if (need["Places"] is JsonObject places) places.Remove("Square");
        }
    }

    /// <summary>Um adulto em cada três da vila é furtado por um vizinho: com a necessidade de segurança, as vítimas passam mais do tempo livre em casa.</summary>
    [Fact]
    public void Who_was_robbed_stays_closer_to_home()
    {
        var results = new (double Off, double On)[Seeds];
        Parallel.For(0, Seeds * 2, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, i =>
        {
            double value = HomeShareOfVictims((ulong)(i / 2 + First), i % 2 == 0 ? NeedsProbe.Without("safety") : null);
            if (i % 2 == 0) results[i / 2].Off = value; else results[i / 2].On = value;
        });
        int hits = results.Count(r => r.On > r.Off);
        Assert.True(hits >= Wins, $"{hits}/{Seeds}: " + string.Join(" ", results.Select(r => $"{r.Off:F3}→{r.On:F3}")));
    }

    private static double HomeShareOfVictims(ulong seed, Action<JsonObject>? edit)
    {
        var (world, clock) = MenuWorlds.Load(Town, seed, edit);
        clock.Run(world, 20 * world.Calendar.HoursPerDay);
        var adults = world.AliveNpcIndex.Alive.Where(n => n.AgeYears(world.CurrentDate) >= 16).OrderBy(n => n.Id.Value).ToList();
        var victims = new HashSet<long>();
        for (int i = 0; i + 1 < adults.Count; i += 3)
        {
            PsycheMechanic.Experience(world, adults[i], LifeEventKind.Robbed, adults[i + 1].Id.Value, world.CurrentDate.TotalHours);
            victims.Add(adults[i].Id.Value);
        }
        return NeedsProbe.Measure(world, clock, 20, (_, npc) => victims.Contains(npc.Id.Value)) is var probe ? probe.HomeFreeHours / probe.FreeHours : 0;
    }

    /// <summary>O mundo segue de pé: trabalho, refeição e despensa por pessoa-dia, na média de 20 seeds, dentro da faixa gravada (<c>needs-day.json</c>: a média ± três erros-padrão entre seeds).
    /// Regravar move só o centro da que não cabe, com a largura que já tinha, e pede a causa (#1338):
    /// <c>LW_RECORD_NEEDS_DAY=1 LW_RECORD_WHY_NEEDS_DAY="…" bash scripts/test.sh --project longrunning --filter Work_and_food_stay</c>.</summary>
    [Fact]
    public void Work_and_food_stay_inside_the_recorded_range()
    {
        var probes = Lives(Whole with { FirstSeed = 1 }); // a faixa é das seeds 1 a 20
        var measured = new (string Name, double[] BySeed)[]
        {
            ("WorkHoursPerDay", probes.Select(p => p.PerDay(p.WorkHours)).ToArray()),
            ("EatHoursPerDay", probes.Select(p => p.PerDay(p.ByAction[(int)LivingWorld.Domain.Behavior.ActionType.Eat])).ToArray()),
            ("PantryPerPerson", probes.Select(p => p.PantryDays).ToArray()),
        };
        string path = Path.Combine(RepoRoot(), "tests", "baselines", "needs-day.json");
        if (Environment.GetEnvironmentVariable("LW_RECORD_NEEDS_DAY") == "1")
        {
            string? why = Environment.GetEnvironmentVariable("LW_RECORD_WHY_NEEDS_DAY");
            if (string.IsNullOrWhiteSpace(why)) throw new InvalidOperationException("faixa movida sem a causa: preencha LW_RECORD_WHY_NEEDS_DAY");
            var before = JsonNode.Parse(File.ReadAllText(path))!;
            var record = new JsonObject { ["Why"] = why };
            foreach (var (name, values) in measured)
            {
                double mean = values.Average(), min = (double)before[name]!["Min"]!, max = (double)before[name]!["Max"]!, half = (max - min) / 2;
                record[name] = mean >= min && mean <= max ? before[name]!.DeepClone() : new JsonObject { ["Min"] = Math.Round(mean - half, 3), ["Max"] = Math.Round(mean + half, 3) };
            }
            File.WriteAllText(path, record.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n");
        }
        var range = JsonNode.Parse(File.ReadAllText(path))!;
        foreach (var (name, values) in measured)
            Assert.True(values.Average() >= (double)range[name]!["Min"]! && values.Average() <= (double)range[name]!["Max"]!, $"{name} {values.Average():F3} fora de {range[name]!.ToJsonString()}");
    }

    /// <summary>A vila do menu com um oitavo dos postos: na cheia sobram postos, e sem emprego ficam só uns quinze velhos e doentes, poucos para medir.</summary>
    private static Action<JsonObject> FewJobs(Action<JsonObject>? edit) => root =>
    {
        foreach (var work in root["Workplaces"]!.AsArray()) work!["MaxVacancies"] = ((int)work["MaxVacancies"]! + 3) / 8;
        edit?.Invoke(root);
    };

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "tests", "baselines"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("tests/baselines não encontrado");
    }
}
