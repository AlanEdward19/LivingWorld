using System.Text.Json.Nodes;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Cognition.Aspirations;
using LivingWorld.Simulation.Observation;
using LivingWorld.Tests.Shared.Cognition;
using LivingWorld.Tests.Shared.Statistics;

namespace LivingWorld.Tests.LongRunning.Cognition;

/// <summary>#148: a aspiração muda a vida de quem a tem: a mesma vila do menu, na mesma seed, com e sem ela. Uma meta que ninguém lê reprova o seu par.
/// <c>LW_ASPIRATION_FIRST_SEED=301 LW_ASPIRATION_SEEDS=80</c> confere em seeds que não serviram para acertar os pesos do catálogo (o limite segue 9 em 10);
/// <c>LW_ASPIRATION_OUT=arquivo</c> grava uma linha por seed dos dez anos.</summary>
[Trait("Category", "Scenario")]
public class AspirationPairsTests
{
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("LW_ASPIRATION_SEEDS"), out int seeds) && seeds >= 20 ? seeds : 20;
    /// <summary>#1338: os dez anos se medem em 40 vilas. O ganho varia de uma vila para outra (desvio 0,15 para um ganho de 0,10): com 20, uma vontade que muda
    /// a vida deixava de dar os 99% de certeza em quatro de dez corridas; com 40, em uma de vinte. A certeza cobrada é a mesma.</summary>
    private static readonly int DecadeSeeds = Math.Max(40, Seeds);
    private static readonly int Wins = (Seeds * 9 + 9) / 10; // 18 de 20, 72 de 80
    private const string Town = "cidade-media";
    private static readonly int First = int.TryParse(Environment.GetEnvironmentVariable("LW_ASPIRATION_FIRST_SEED"), out int first) && first > 0 ? first : 1;

    private static (AspirationProbe Off, AspirationProbe On)[] Pairs(int years, Action<JsonObject>? on, Action<JsonObject>? both = null, Action<int, bool, AspirationProbe>? atThree = null, int? villages = null)
    {
        int count = villages ?? Seeds;
        var worlds = new (AspirationProbe Off, AspirationProbe On)[count];
        Parallel.For(0, count * 2, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, i =>
        {
            var probe = AspirationProbe.Load(Town, (ulong)(i / 2 + First), root =>
            {
                both?.Invoke(root);
                if (i % 2 == 0) AspirationProbe.Without(root); else on?.Invoke(root);
            }).Years(3);
            atThree?.Invoke(i / 2, i % 2 != 0, probe);
            probe.Years(years - 3);
            if (i % 2 == 0) worlds[i / 2].Off = probe; else worlds[i / 2].On = probe;
        });
        return worlds;
    }

    private static void Rises(IEnumerable<(double Off, double On)> pairs)
    {
        var all = pairs.ToList();
        int hits = all.Count(p => p.On > p.Off);
        Assert.True(hits >= Wins, $"{hits}/{all.Count}: " + string.Join(" ", all.Select(p => $"{p.Off:F3}→{p.On:F3}")));
    }

    /// <summary>#1339: a diferença de cada vila contra ela mesma, na média, é maior que zero com 99% de certeza (t de Student). Contar 18 de 20 vilas era sorte: em
    /// 40 sementes sobem 35 na main (2a55fc0f9) e 34 aqui, com o mesmo ganho (+0,137 ± 0,017 e +0,136 ± 0,019), e a main reprovava nas sementes 21 a 40.</summary>
    private static void RisesOnAverage(IReadOnlyList<(double Off, double On)> pairs) => PairedRise.Holds(pairs);

    private static Action<JsonObject> Only(string id) => root =>
    {
        var block = root[DefaultAspirations.Block]!.AsObject();
        var only = block["Types"]!.AsArray().First(t => t!["Id"]!.ToString() == id)!.DeepClone();
        only["Base"] = 10;
        block["Types"] = new JsonArray(only);
    };

    private static double Entropy<T>(IEnumerable<T> values) where T : notnull
    {
        var groups = values.GroupBy(v => v).Select(g => (double)g.Count()).ToArray();
        double total = groups.Sum();
        return -groups.Sum(c => c / total * Math.Log2(c / total));
    }

    /// <summary>O que se sabe de cada um no terceiro ano: o ofício, quem segue querendo ser mestre (e em quê) e a perícia por ofício.</summary>
    private sealed record Known(Dictionary<long, (int Profession, int Craft, LivingWorld.Domain.Population.Skills.SkillSet Skills)> People, List<long> WantedMastery);

    private static Known Look(AspirationProbe probe) => new(
        probe.World.AliveNpcIndex.Alive.ToDictionary(n => n.Id.Value, n => (n.Profession.Id, n.Aspiration is { Id: "master", Craft: > 0 } wish ? wish.Craft : 0, n.Skills)),
        [.. probe.Of(WorldEventKind.AspirationFormed).Where(f => f[1] == "master").Select(f => long.Parse(f[0])).Distinct()]);

    /// <summary>A mesma corrida de dez anos serve aos dois testes: o do mestre lê o terceiro ano dela, em vez de simular de novo as mesmas vilas.</summary>
    private static readonly Lazy<((AspirationProbe Off, AspirationProbe On)[] Decade, (Known Off, Known On)[] AtThree)> Whole = new(() =>
    {
        var three = new (Known Off, Known On)[DecadeSeeds];
        return (Pairs(10, null, atThree: (i, on, probe) => { if (on) three[i].On = Look(probe); else three[i].Off = Look(probe); }, villages: DecadeSeeds), three);
    });

    /// <summary>As MESMAS pessoas nos dois braços: quem quis ser mestre nos três primeiros anos, contra o que elas sabem do mesmo ofício no mundo sem a meta.</summary>
    [Fact]
    public void Who_wants_to_be_a_master_knows_more_of_the_trade()
    {
        Rises(Whole.Value.AtThree.Take(Seeds).Select(pair =>
        {
            double off = 0, on = 0;
            int people = 0;
            foreach (long id in pair.On.WantedMastery)
            {
                if (!pair.On.People.TryGetValue(id, out var with) || with.Craft == 0 || !pair.Off.People.TryGetValue(id, out var without) || without.Profession != with.Profession) continue;
                var skill = LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultSkillsRules.SkillByProfession[with.Craft];
                on += with.Skills.Get(skill);
                off += without.Skills.Get(skill);
                people++;
            }
            return (off / Math.Max(1, people), on / Math.Max(1, people));
        }));
    }

    /// <summary>Vila de terra dura: a ferramenta gasta trezentas vezes mais e abrir custa pouco, nos dois braços. Há freguesia para mais de uma forja; o que
    /// muda é só a vontade de ter a sua. Com a moeda repartida (#168) falta freguesia antes de faltar capital: gastando trinta vezes mais, a vila enchia o mercado
    /// com ou sem a vontade, e a cena não media mais o que diz. Com cento e cinquenta ainda faltava (52 de 60 vilas: a margem sumia em 7 dos 36 meses para quem tinha a vontade).</summary>
    [Fact]
    public void Who_wants_a_shop_of_their_own_opens_one_more_often() =>
        Rises(Pairs(3, Only("own-shop"), root =>
        {
            root["Recipes"]!["1"]!["Tool"]!["WearPerWorkerYear"] = 600;
            var venture = root["Venture"]!;
            venture["MinSkill"] = 5;
            venture["PlotFeeWageMonths"] = 0.1;
            venture["BuildPersonDays"] = 5;
            venture["WorkingCapitalMonths"] = 1;
            venture["EquipmentUnits"] = 1;
            venture["MonthlyChance"] = 0.02;
        }).Select(p => ((double)p.Off.Count(WorldEventKind.VentureFounded), (double)p.On.Count(WorldEventKind.VentureFounded))));

    /// <summary>Dez anos da mesma vila: as vidas ficam mais diferentes entre si (ofício, cidade e estado civil), nem todo mundo consegue o que quer
    /// (fração por tipo na faixa gravada, reprovável dos dois lados) e ninguém passa fome por causa disso.</summary>
    [Fact]
    public void Ten_years_of_wishes_make_different_lives_and_not_everybody_gets_theirs()
    {
        var pairs = Whole.Value.Decade;
        if (Environment.GetEnvironmentVariable("LW_ASPIRATION_OUT") is { Length: > 0 } path)
            File.WriteAllLines(path, pairs.Select((p, i) => FormattableString.Invariant(
                $"{First + i} vidas {Lives(p.Off):F4} {Lives(p.On):F4} ficou {Lives(p.Off, false):F4} {Lives(p.On, false):F4} partiram {Left(p.Off)} {Left(p.On)} vivos {p.Off.World.AliveNpcIndex.Alive.Count} {p.On.World.AliveNpcIndex.Alive.Count}")));
        RisesOnAverage([.. pairs.Select(p => (Lives(p.Off), Lives(p.On)))]);

        // só gente: o bicho que morre de fome ou de sede escreve o mesmo tipo de evento
        int starvedOff = pairs.Sum(p => Starved(p.Off)), starvedOn = pairs.Sum(p => Starved(p.On));
        Assert.True(starvedOn <= starvedOff, $"mortes de fome e sede: {starvedOff} sem, {starvedOn} com");

        var missed = pairs.Select(p =>
        {
            var ends = p.On.Of(WorldEventKind.AspirationEnded).Where(f => f[2] != "changed").ToList();
            return ends.Count == 0 ? 0 : ends.Count(f => f[2] == "abandoned") / (double)ends.Count;
        }).ToArray();
        AspirationBaseline.Check("MissedShare", missed);
    }

    /// <summary>A trajetória de quem viveu até o fim: ofício, cidade e estado civil. Quem partiu conta, nos dois braços, com "fora" por cidade: ir embora também é onde a vida deu.</summary>
    private static double Lives(AspirationProbe p, bool withGone = true) => Entropy(p.World.Npcs.Where(n => (n.IsAlive || withGone && n.Emigrated) && n.AgeYears(p.World.CurrentDate) >= 16)
        .Select(n => (n.Profession.Id, n.Emigrated ? default : n.City, n.Spouse is not null)));

    private static int Starved(AspirationProbe p) =>
        p.Events.Count(e => e.Kind is WorldEventKind.Starvation or WorldEventKind.Dehydration && e.SourceSystem == YearEventTally.DeathSource);

    private static int Left(AspirationProbe p) => p.World.Npcs.Count(n => n.Emigrated);
}
