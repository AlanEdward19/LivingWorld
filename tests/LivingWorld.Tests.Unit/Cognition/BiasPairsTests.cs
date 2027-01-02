using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using LivingWorld.Tests.Shared.Statistics;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>#163: o que cada viés faz com a vila em dez anos, contra a mesma semente sem ele (ou com ele mais forte). Uma classe por par, para a noite as dividir entre
/// runners; os que leem as mesmas vilas ficam juntos e as simulam uma vez só.</summary>
public abstract class BiasPairsTests(ITestOutputHelper output)
{
    /// <summary>Dez anos da vila padrão: a moeda guardada pelo adulto do meio (a média é de uma ou duas fortunas) e a comida em casa por pessoa, médias dos meses; quantos empréstimos
    /// houve; e quanto as vidas diferem (<see cref="LivesApart"/>).</summary>
    private sealed record Lived(double Savings, double Pantry, int Loans, double Apart);

    private sealed class Counter(IWorldEventSink inner) : IWorldEventSink
    {
        public int Ventures, Loans;

        public void Record(WorldEvent e)
        {
            inner.Record(e);
            if (e.Kind == WorldEventKind.VentureFounded) Ventures++;
            else if (e.Kind == WorldEventKind.LoanGranted) Loans++;
        }
    }

    private const int Years = 10;

    private static Lived Live(ulong seed, BiasRules biases)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        var (world, standard) = ScenarioRunner.Create(seed, needsRules: needs with { Psyche = needs.Psyche with { Biases = biases } });
        var counter = new Counter(new YearEventTally(world, YearEventTally.DefaultAgeBandYears));
        var clock = new WorldClock(standard.Systems, standard.MaxIterationsPerTick, counter);
        double savings = 0, pantry = 0, people = 0;
        var lives = new LivesApart();
        for (int month = 1; month <= Years * world.Calendar.MonthsPerYear; month++)
        {
            clock.Run(world, world.Calendar.HoursPerMonth);
            var alive = world.Npcs.Where(n => n.IsAlive).ToList();
            people += alive.Count / 12.0;
            var purses = alive.Where(n => n.AgeYears(world.CurrentDate) >= 18).Select(n => n.Wallet.Amount).Order().ToList();
            savings += purses[purses.Count / 2] / 12.0;
            pantry += world.Households.Where(h => h.Members.Count > 0).Sum(h => (double)h.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId))) / 12;
            if (month % world.Calendar.MonthsPerYear == 0) lives.EndOfYear(world, month / world.Calendar.MonthsPerYear);
        }

        return new Lived(savings / Years, pantry / people, counter.Loans, lives.Index());
    }

    /// <summary>Vilas pequenas em que alguém sabe forjar e tem o dinheiro: quantas forjas novas em três anos (no primeiro quase nenhuma obra acaba).</summary>
    private static int Opened(ulong seed, double lossAversion)
    {
        int opened = 0;
        for (ulong k = 0; k < 4 * Villages; k++)
        {
            var needs = ScenarioRunner.DefaultNeedsRules;
            var (world, standard) = ScenarioRunner.Create(seed * 100 + k, initialPopulation: 30,
                needsRules: needs with { Psyche = needs.Psyche with { Biases = BiasRules.Default with { LossAversion = lossAversion } } });
            var counter = new Counter(new YearEventTally(world, YearEventTally.DefaultAgeBandYears));
            var smith = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 25 and < 50 && !world.Workplaces.Any(w => w.Owner == n.Id)).OrderBy(n => n.Id.Value).First();
            smith.GainSkill(ScenarioRunner.DefaultSkillsRules.SkillByProfession[2], 80, 100);
            smith.CreditWallet(new Money(50_000));
            new WorldClock(standard.Systems, standard.MaxIterationsPerTick, counter).Run(world, 3 * world.Calendar.HoursPerYear);
            opened += counter.Ventures;
        }
        return opened;
    }

    private const ulong Villages = 10;

    /// <summary>Vilas em que um adulto por casa sabe fazer um recipiente, a roda de quem o inventou (um quarto das casas) já o tem e todas precisam dele: só falta decidir fazê-lo.
    /// De quem o fez em três meses, que parte dos próximos (os até oito que ela olha) já o tinha a mais que o resto da vila; a mesma régua nos dois braços.</summary>
    private static (int Adopted, double Lift) Adoption(ulong seed, double weight)
    {
        int adopted = 0;
        double lift = 0;
        for (ulong k = 0; k < 4 * Villages; k++)
        {
            var needs = ScenarioRunner.DefaultNeedsRules;
            var (world, clock) = ScenarioRunner.Create(seed * 100 + k, needsRules: needs with { Psyche = needs.Psyche with { Biases = BiasRules.Default with { PeerWeight = weight } } });
            clock.Run(world, 30 * world.Calendar.HoursPerDay);
            var ledger = world.Invention!;
            var material = world.InventionRules!.Materials.First(x => x.Formable && !x.CoatingOnly);
            var design = Design.Create([CarryInvention.NeedSized(material, 8000)!.Value], 1, 1, 0, 0, DesignOrigin.Invented);
            ledger.AddDesign(design);
            ledger.MarkCarryDesign(design.Id);
            // a roda de quem inventou já tem a peça: a casa dele, as de quem ele quer bem, as de quem estes querem bem, até um quarto da vila
            var circle = new List<Npc> { world.Npcs.Where(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 30).OrderBy(n => n.Id.Value).First() };
            var owners = new List<HouseholdId> { circle[0].Household!.Value };
            int quarter = world.Households.Count(h => h.Members.Count > 0) / 4;
            for (int i = 0; i < circle.Count && owners.Count < quarter; i++)
                foreach (var friend in world.RelationshipTargetsOf(circle[i].Id).Select(t => (Who: world.FindNpc(t), Tie: world.Relationships[new RelationshipKey(circle[i].Id, t)]))
                    .Where(f => f.Who is { IsAlive: true, Household: not null } && f.Tie.Affection >= BiasRules.Default.PeerAffection && !circle.Contains(f.Who)).OrderByDescending(f => f.Tie.Affection).ThenBy(f => f.Who!.Id.Value))
                {
                    circle.Add(friend.Who!);
                    if (owners.Count < quarter && !owners.Contains(friend.Who!.Household!.Value)) owners.Add(friend.Who.Household.Value);
                }
            foreach (var home in owners)
                ledger.Items.Add(new CraftedItem(ledger.NextItemId++, design.Id, home.Value, world.FindHousehold(home)!.City, 1, long.MaxValue, 1000));
            var makers = world.Npcs.Where(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 18).OrderBy(n => n.Id.Value).DistinctBy(n => n.Household).ToList();
            foreach (var npc in makers)
            {
                ledger.Learn(new KnownDesign(npc.Id.Value, design.Id, 1000, DesignOrigin.Taught, 0));
                ledger.PutCarryMind(new InventionMind(npc.Id.Value, 100_000, 0, 0, 0, FailureMode.None, null, 0));
            }
            ledger.Touch();
            HashSet<HouseholdId> Owners() => world.Npcs.Where(n => n.IsAlive && n.Household is not null && InventionMarket.OwnsOne(world, n, CarryInvention.Function)).Select(n => n.Household!.Value).ToHashSet();
            var before = Owners();
            for (int m = 0; m < 3; m++)
            {
                clock.Run(world, world.Calendar.HoursPerMonth);
                var now = Owners();
                var people = world.Npcs.Where(n => n.IsAlive && n.Household is not null).ToList();
                foreach (var maker in makers.Where(n => n is { IsAlive: true, Household: { } h } && now.Contains(h) && !before.Contains(h)))
                {
                    var others = people.Where(n => n.Household != maker.Household).ToList();
                    double close = BiasMechanic.ShareOfPeers(world, maker, other => other.Household is { } h && before.Contains(h), outside: true);
                    if (close < 0) continue; // ninguém próximo fora de casa
                    adopted++;
                    lift += close - (double)others.Count(n => before.Contains(n.Household!.Value)) / others.Count;
                }
                before = now;
            }
        }
        return (adopted, adopted == 0 ? 0 : lift / adopted);
    }

    /// <summary>Quanto a vida de dois adultos da mesma vila difere em nove anos: <see cref="TrajectoryDiversity"/> com cada pessoa como uma série
    /// (moeda, vínculos, filhos, melhor habilidade e despensa da casa).</summary>
    private sealed class LivesApart
    {
        private List<(Npc Npc, List<WorldYearSample> Years)> _lives = [];

        public void EndOfYear(WorldState world, int year)
        {
            if (year == 1)
            {
                _lives = [.. world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 18 and < 50).Select(n => (n, new List<WorldYearSample>()))];
                return;
            }

            var children = world.Npcs.SelectMany(n => new[] { n.MotherId, n.FatherId }).OfType<NpcId>().CountBy(x => x).ToDictionary();
            var ties = world.Relationships.Where(r => r.Value.Affection >= 40).CountBy(r => r.Key.From).ToDictionary();
            foreach (var (n, years) in _lives.Where(l => l.Npc.IsAlive))
            {
                var home = n.Household is { } h ? world.FindHousehold(h) : null;
                years.Add(new WorldYearSample(year - 2, 0, new Dictionary<string, double>
                {
                    ["moeda"] = n.Wallet.Amount,
                    ["vinculos"] = ties.GetValueOrDefault(n.Id),
                    ["filhos"] = children.GetValueOrDefault(n.Id),
                    ["habilidade"] = n.Skills.Values.Values.DefaultIfEmpty(0).Max(),
                    ["despensa"] = home is null ? 0
                        : (double)home.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId)) / Math.Max(1, home.Members.Count),
                }, []));
            }
        }

        public double Index()
        {
            var whole = _lives.Where(l => l.Years.Count == Years - 1).Select(l => new SeedRun((ulong)l.Npc.Id.Value, l.Years)).ToList();
            return TrajectoryDiversity.Compute(whole, [.. whole[0].Years[0].World.Keys.Select(k => new DiversityMetric(k, x => x.World[k]))]).Index;
        }
    }

    private const int Seeds = 20;
    private static readonly BiasRules Default = BiasRules.Default;

    private void AtLeastNineInTen(string what, int[] ok, IEnumerable<string> numbers)
    {
        string line = $"{what}: {ok.Sum()}/{ok.Length} — {string.Join(" ", numbers)}";
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("LW_PAIRS_OUT") is { Length: > 0 } file) lock (Gate) File.AppendAllText(file, line + "\n"); // os números para o PR
        Assert.True(10 * ok.Sum() >= 9 * ok.Length, line);
    }

    private static readonly Lock Gate = new();

    /// <summary>Os dois pares que se medem contra as mesmas oitenta vilas de dez anos com os vieses padrão.</summary>
    public class Decade(ITestOutputHelper output) : BiasPairsTests(output)
    {
        private const int Group = 4;

        private static Lived[][] Decades(BiasRules biases) => [.. ParallelSeeds.Map(1, Seeds * Group, s => Live(s, biases)).Chunk(Group)];

        private static readonly Lazy<Lived[][]> Usual = new(() => Decades(Default));

        /// <summary>A moeda gira dentro da vila, e a carteira do adulto do meio balança com o ano de cada uma: cada par é a média de quatro vilas.</summary>
        [Fact]
        [Trait("Category", "Scenario")]
        public void Who_discounts_the_future_more_saves_less_and_keeps_a_smaller_pantry()
        {
            static IEnumerable<(double Savings, double Pantry)> Kept(IEnumerable<Lived[]> groups) => groups.Select(g => (g.Average(l => l.Savings), g.Average(l => l.Pantry)));
            var pairs = Kept(Decades(Default with { FutureDiscountShift = 0.3 })).Zip(Kept(Usual.Value), (hasty, usual) => (Hasty: hasty, Usual: usual)).ToList();
            // #1338: pelo tamanho da queda, e não pela conta de vilas. A venda da sobra do celeiro (#167) e a lenha (#189) mexem mais na carteira de cada vila, e na mesma amostra
            // 17 dos 20 pares caíam com a queda maior que antes (−854 moedas contra −777).
            PairedRise.Holds([.. pairs.Select(p => (p.Hasty.Savings, p.Usual.Savings))]);
            AtLeastNineInTen("comida em casa por pessoa, desconto maior x padrão", [.. pairs.Select(p => p.Hasty.Pantry < p.Usual.Pantry ? 1 : 0)], pairs.Select(p => $"{p.Hasty.Pantry:F2}<{p.Usual.Pantry:F2}"));
        }

        /// <summary>A diferença entre as vidas balança muito de uma vila para outra: cada par é a média de quatro vilas, as mesmas nos dois braços.</summary>
        [Fact]
        [Trait("Category", "Scenario")]
        public void Biases_make_the_lives_of_a_village_more_varied()
        {
            static IEnumerable<double> Apart(IEnumerable<Lived[]> groups) => groups.Select(g => g.Average(l => l.Apart));
            var pairs = Apart(Usual.Value).Zip(Apart(Decades(BiasRules.Disabled)), (on, off) => (On: on, Off: off)).ToList();
            AtLeastNineInTen("diferença entre as vidas de uma vila (média de quatro), com e sem vieses", [.. pairs.Select(p => p.On > p.Off ? 1 : 0)], pairs.Select(p => $"{p.On:F3}>{p.Off:F3}"));
        }
    }

    /// <summary>Quem abre negócio.</summary>
    public class Shops(ITestOutputHelper output) : BiasPairsTests(output)
    {
        /// <summary>Quem não teme perder (1: perder pesa o mesmo que ganhar) contra quem teme o dobro da mediana medida (4,5).</summary>
        [Fact]
        [Trait("Category", "Scenario")]
        public void Who_fears_loss_more_opens_fewer_shops()
        {
            var pairs = ParallelSeeds.Map(1, Seeds, s => (Bold: Opened(s, 1), Wary: Opened(s, 4.5)));
            AtLeastNineInTen($"negócios abertos em {4 * Villages} vilas, aversão maior x menor", [.. pairs.Select(p => p.Wary < p.Bold ? 1 : 0)], pairs.Select(p => $"{p.Wary}<{p.Bold}"));
        }
    }

    /// <summary>Quem empresta. Empréstimo é raro: cada par soma dez vilas de dez anos, e os vinte pares passavam de 50 min num runner. São duas metades, cada uma com nove
    /// de dez: mais duro que dezoito de vinte.</summary>
    public abstract class Lending(ITestOutputHelper output, int half) : BiasPairsTests(output)
    {
        [Fact]
        [Trait("Category", "Scenario")]
        public void Who_fears_loss_more_lends_less()
        {
            const int Group = 10, Half = Seeds / 2 * Group;
            int[] Loans(double aversion) =>
                [.. ParallelSeeds.Map((ulong)(half * Half + 1), (ulong)((half + 1) * Half), s => Live(s, Default with { LossAversion = aversion }).Loans).Chunk(Group).Select(g => g.Sum())];
            int[] bold = Loans(1), wary = Loans(4.5);
            AtLeastNineInTen("empréstimos em dez vilas, aversão maior x menor", [.. wary.Zip(bold, (a, b) => a < b ? 1 : 0)], wary.Zip(bold, (a, b) => $"{a}<{b}"));
        }
    }

    public class LendingFirstHalf(ITestOutputHelper output) : Lending(output, 0);

    public class LendingLastHalf(ITestOutputHelper output) : Lending(output, 1);

    /// <summary>Quem imita quem.</summary>
    public class Imitation(ITestOutputHelper output) : BiasPairsTests(output)
    {
        [Fact]
        [Trait("Category", "Scenario")]
        public void Imitation_concentrates_adoption_among_people_close_to_each_other()
        {
            // #1444: sessenta grupos de vilas, com a mesma certeza de 99%. O efeito é igual com e sem os pedidos (0,63 e 0,61), mas em vinte a sorte decide: na main, um dos três
            // blocos de vinte sementes (41 a 60) também reprovaria
            var pairs = ParallelSeeds.Map(1, 3 * Seeds, s => (On: Adoption(s, Default.PeerWeight), Off: Adoption(s, 0)));
            // #1338: pelo tamanho do efeito. A conta de vilas ficava no limite por sorte da amostra: nas sementes 21 a 60, 34 de 40 na main e 35 de 40 aqui
            // #205, medido com 40 sementes e a mesma certeza de 99%. Com 20, a main 57b0244e8 reprovava nas 41 a 60 (t de 2,85) e esta mudança nas 1 a 20 (1,64); em
            // 40 dá 6,8 lá e 3,3 aqui, e nas 40 seguintes as duas não se separam; hoje são 60, pela #1444
            PairedRise.Holds([.. pairs.Select(p => (100 * p.Off.Lift, 100 * p.On.Lift))]);
        }
    }
}
