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
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>#163: o que cada viés faz com a vila em dez anos, contra a mesma semente sem ele (ou com ele mais forte).</summary>
public class BiasPairsTests(ITestOutputHelper output)
{
    /// <summary>Uma vida de dez anos da vila padrão: a moeda guardada pelo adulto do meio (a média é de uma ou duas fortunas) e a comida em casa por
    /// pessoa, médias dos meses; e quantos empréstimos houve.</summary>
    private sealed record Lived(double Savings, double Pantry, int Loans);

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
        Counter counter = null!;
        double savings = 0, pantry = 0, people = 0;
        DemographyReport.Run(seed, Years, warmupYears: 0,
            needsRules: needs with { Psyche = needs.Psyche with { Biases = biases } },
            observe: world => counter = new Counter(new YearEventTally(world, YearEventTally.DefaultAgeBandYears)),
            afterMonth: (world, _) =>
            {
                var alive = world.Npcs.Where(n => n.IsAlive).ToList();
                people += alive.Count / 12.0;
                var purses = alive.Where(n => n.AgeYears(world.CurrentDate) >= 18).Select(n => n.Wallet.Amount).Order().ToList();
                savings += purses[purses.Count / 2] / 12.0;
                pantry += world.Households.Where(h => h.Members.Count > 0).Sum(h => (double)h.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId))) / 12;
            });
        return new Lived(savings / Years, pantry / people, counter.Loans);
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
    private static double LivesApart(ulong seed, BiasRules biases)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        var (world, clock) = ScenarioRunner.Create(seed, needsRules: needs with { Psyche = needs.Psyche with { Biases = biases } });
        clock.Run(world, world.Calendar.HoursPerYear);
        var lives = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 18 and < 50)
            .Select(n => (Npc: n, Years: new List<WorldYearSample>())).ToList();
        for (int y = 0; y < Years - 1; y++)
        {
            clock.Run(world, world.Calendar.HoursPerYear);
            var children = world.Npcs.SelectMany(n => new[] { n.MotherId, n.FatherId }).OfType<NpcId>().CountBy(x => x).ToDictionary();
            var ties = world.Relationships.Where(r => r.Value.Affection >= 40).CountBy(r => r.Key.From).ToDictionary();
            foreach (var (n, years) in lives.Where(l => l.Npc.IsAlive))
            {
                var home = n.Household is { } h ? world.FindHousehold(h) : null;
                years.Add(new WorldYearSample(y, 0, new Dictionary<string, double>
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
        var whole = lives.Where(l => l.Years.Count == Years - 1).Select(l => new SeedRun((ulong)l.Npc.Id.Value, l.Years)).ToList();
        return TrajectoryDiversity.Compute(whole, [.. whole[0].Years[0].World.Keys.Select(k => new DiversityMetric(k, x => x.World[k]))]).Index;
    }

    private const int Seeds = 20;
    private static readonly BiasRules Default = BiasRules.Default;

    private void AtLeast18(string what, int[] ok, IEnumerable<string> numbers)
    {
        string line = $"{what}: {ok.Sum()}/{Seeds} — {string.Join(" ", numbers)}";
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("LW_PAIRS_OUT") is { Length: > 0 } file) lock (Gate) File.AppendAllText(file, line + "\n"); // os números para o PR
        Assert.True(ok.Sum() >= 18, line);
    }

    private static readonly Lock Gate = new();

    /// <summary>A moeda gira dentro da vila, e a carteira do adulto do meio balança com o ano de cada uma: cada par é a média de quatro vilas.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    public void Who_discounts_the_future_more_saves_less_and_keeps_a_smaller_pantry()
    {
        const int Group = 4;
        (double Savings, double Pantry)[] Kept(BiasRules biases) =>
            [.. ParallelSeeds.Map(1, Seeds * Group, s => Live(s, biases)).Chunk(Group).Select(g => (g.Average(l => l.Savings), g.Average(l => l.Pantry)))];
        var pairs = Kept(Default with { FutureDiscountShift = 0.3 }).Zip(Kept(Default), (hasty, usual) => (Hasty: hasty, Usual: usual)).ToList();
        AtLeast18("moeda guardada pelo adulto do meio, desconto maior x padrão", [.. pairs.Select(p => p.Hasty.Savings < p.Usual.Savings ? 1 : 0)], pairs.Select(p => $"{p.Hasty.Savings:F0}<{p.Usual.Savings:F0}"));
        AtLeast18("comida em casa por pessoa, desconto maior x padrão", [.. pairs.Select(p => p.Hasty.Pantry < p.Usual.Pantry ? 1 : 0)], pairs.Select(p => $"{p.Hasty.Pantry:F2}<{p.Usual.Pantry:F2}"));
    }

    /// <summary>Quem não teme perder (1: perder pesa o mesmo que ganhar) contra quem teme o dobro da mediana medida (4,5).</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    public void Who_fears_loss_more_opens_fewer_shops()
    {
        var pairs = ParallelSeeds.Map(1, Seeds, s => (Bold: Opened(s, 1), Wary: Opened(s, 4.5)));
        AtLeast18($"negócios abertos em {4 * Villages} vilas, aversão maior x menor", [.. pairs.Select(p => p.Wary < p.Bold ? 1 : 0)], pairs.Select(p => $"{p.Wary}<{p.Bold}"));
    }

    /// <summary>Empréstimo é raro: cada par soma dez vilas de dez anos.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    public void Who_fears_loss_more_lends_less()
    {
        const int Group = 10;
        int[] Loans(double aversion) => [.. ParallelSeeds.Map(1, Seeds * Group, s => Live(s, Default with { LossAversion = aversion }).Loans).Chunk(Group).Select(g => g.Sum())];
        int[] bold = Loans(1), wary = Loans(4.5);
        AtLeast18("empréstimos em dez vilas, aversão maior x menor", [.. wary.Zip(bold, (a, b) => a < b ? 1 : 0)], wary.Zip(bold, (a, b) => $"{a}<{b}"));
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void Imitation_concentrates_adoption_among_people_close_to_each_other()
    {
        var pairs = ParallelSeeds.Map(1, Seeds, s => (On: Adoption(s, Default.PeerWeight), Off: Adoption(s, 0)));
        AtLeast18("próximos que já tinham a peça, a mais que a vila (pontos), com e sem imitação", [.. pairs.Select(p => p.On.Lift > p.Off.Lift ? 1 : 0)],
            pairs.Select(p => $"{100 * p.On.Lift:F1}>{100 * p.Off.Lift:F1}"));
    }

    /// <summary>A diferença entre as vidas balança muito de uma vila para outra: cada par é a média de quatro vilas, as mesmas nos dois braços.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    public void Biases_make_the_lives_of_a_village_more_varied()
    {
        const int Group = 4;
        double[] Apart(BiasRules biases) => [.. ParallelSeeds.Map(1, Seeds * Group, s => LivesApart(s, biases)).Chunk(Group).Select(g => g.Average())];
        var pairs = Apart(Default).Zip(Apart(BiasRules.Disabled), (on, off) => (On: on, Off: off)).ToList();
        AtLeast18("diferença entre as vidas de uma vila (média de quatro), com e sem vieses", [.. pairs.Select(p => p.On > p.Off ? 1 : 0)], pairs.Select(p => $"{p.On:F3}>{p.Off:F3}"));
    }
}
