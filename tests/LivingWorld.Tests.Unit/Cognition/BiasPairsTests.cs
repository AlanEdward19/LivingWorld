using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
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
    /// <summary>Uma vida de dez anos da vila padrão: por pessoa, a moeda guardada e a comida em casa (médias dos meses); e quantos empréstimos houve.</summary>
    private sealed record Lived(double Savings, double Pantry, int Loans, SeedRun Series);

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
        CivilizationObserver observer = null!;
        var years = new List<WorldYearSample>();
        double savings = 0, pantry = 0, people = 0;
        DemographyReport.Run(seed, Years, warmupYears: 0,
            needsRules: needs with { Psyche = needs.Psyche with { Biases = biases } },
            observe: world =>
            {
                var tally = new YearEventTally(world, YearEventTally.DefaultAgeBandYears);
                observer = new CivilizationObserver(world, tally);
                return counter = new Counter(tally);
            },
            afterMonth: (world, month) =>
            {
                var alive = world.Npcs.Where(n => n.IsAlive).ToList();
                people += alive.Count / 12.0;
                savings += alive.Sum(n => (double)n.Wallet.Amount) / 12;
                pantry += world.Households.Where(h => h.Members.Count > 0).Sum(h => (double)h.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId))) / 12;
                if ((month + 1) % world.Calendar.MonthsPerYear == 0) years.Add(observer.Sample(world));
            });
        return new Lived(savings / people, pantry / people, counter.Loans, new SeedRun(seed, years));
    }

    /// <summary>Vilas pequenas em que alguém sabe forjar e tem o dinheiro: quantas viram uma forja nova em um ano.</summary>
    private static int Opened(ulong seed, double lossAversion)
    {
        int opened = 0;
        for (ulong k = 0; k < 2 * Villages; k++)
        {
            var needs = ScenarioRunner.DefaultNeedsRules;
            var (world, standard) = ScenarioRunner.Create(seed * 100 + k, initialPopulation: 30,
                needsRules: needs with { Psyche = needs.Psyche with { Biases = BiasRules.Default with { LossAversion = lossAversion } } });
            var counter = new Counter(new YearEventTally(world, YearEventTally.DefaultAgeBandYears));
            var smith = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 25 and < 50 && !world.Workplaces.Any(w => w.Owner == n.Id)).OrderBy(n => n.Id.Value).First();
            smith.GainSkill(ScenarioRunner.DefaultSkillsRules.SkillByProfession[2], 80, 100);
            smith.CreditWallet(new Money(50_000));
            new WorldClock(standard.Systems, standard.MaxIterationsPerTick, counter).Run(world, world.Calendar.HoursPerYear);
            opened += counter.Ventures;
        }
        return opened;
    }

    private const ulong Villages = 10;

    /// <summary>Vilas em que um adulto por casa sabe fazer um recipiente, um quarto das casas já o tem e todas precisam dele: só falta decidir fazê-lo.
    /// De quem o fez em três meses, que parte dos próximos já o tinha a mais que o resto da vila.</summary>
    private static (int Adopted, double Lift) Adoption(ulong seed, double weight)
    {
        int adopted = 0;
        double lift = 0;
        for (ulong k = 0; k < 2 * Villages; k++)
        {
            var needs = ScenarioRunner.DefaultNeedsRules;
            var (world, clock) = ScenarioRunner.Create(seed * 100 + k, needsRules: needs with { Psyche = needs.Psyche with { Biases = BiasRules.Default with { PeerWeight = weight } } });
            clock.Run(world, 30 * world.Calendar.HoursPerDay);
            var ledger = world.Invention!;
            var material = world.InventionRules!.Materials.First(x => x.Formable && !x.CoatingOnly);
            var design = Design.Create([CarryInvention.NeedSized(material, 8000)!.Value], 1, 1, 0, 0, DesignOrigin.Invented);
            ledger.AddDesign(design);
            ledger.MarkCarryDesign(design.Id);
            foreach (var (home, i) in world.Households.Where(h => h.Members.Count > 0).OrderBy(h => h.Id.Value).Select((h, i) => (h, i)).Where(x => x.i % 4 == 0).ToList())
                ledger.Items.Add(new CraftedItem(ledger.NextItemId++, design.Id, home.Id.Value, home.City, 1, long.MaxValue, 1000));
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
                    var peers = others.Where(n => world.Relationships.TryGetValue(new RelationshipKey(maker.Id, n.Id), out var tie) && tie.Affection >= BiasRules.Default.PeerAffection).ToList();
                    if (peers.Count == 0) continue;
                    adopted++;
                    lift += (double)peers.Count(n => before.Contains(n.Household!.Value)) / peers.Count - (double)others.Count(n => before.Contains(n.Household!.Value)) / others.Count;
                }
                before = now;
            }
        }
        return (adopted, adopted == 0 ? 0 : lift / adopted);
    }

    /// <summary>Um ano da vila e, no último mês, quanto os dias de dois adultos do mesmo ofício diferem (distância entre os perfis de hora × ação, a régua de
    /// <c>BrainExperimentHarness</c>).</summary>
    private static double DayDiversity(ulong seed, BiasRules biases)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        var (world, clock) = ScenarioRunner.Create(seed, needsRules: needs with { Psyche = needs.Psyche with { Biases = biases } });
        clock.Run(world, world.Calendar.HoursPerYear - world.Calendar.HoursPerMonth);
        var workers = world.Npcs.Where(n => n.IsAlive && n.Profession != ProfessionType.None && n.AgeYears(world.CurrentDate) >= 16)
            .Select(n => (Npc: n, Trade: n.Profession, Hours: new int[world.Calendar.HoursPerDay * 32])).ToList();
        for (int h = 0; h < world.Calendar.HoursPerMonth; h++)
        {
            int hour = (int)(world.CurrentDate.TotalHours % world.Calendar.HoursPerDay);
            foreach (var (npc, _, hours) in workers)
                if (npc is { IsAlive: true, CurrentAction: { } doing }) hours[hour * 32 + (int)doing]++;
            clock.Run(world, 1);
        }
        double sum = 0;
        int pairs = 0;
        foreach (var trade in workers.GroupBy(w => w.Trade))
            foreach (var (a, i) in trade.Select((w, i) => (w, i)))
                foreach (var b in trade.Skip(i + 1))
                {
                    sum += a.Hours.Zip(b.Hours, (x, y) => Math.Abs(x - y)).Sum() / (double)world.Calendar.HoursPerMonth;
                    pairs++;
                }
        return sum / pairs;
    }

    private const int Seeds = 20;
    private static readonly BiasRules Default = BiasRules.Default;

    private static readonly Lazy<Lived[]> Usual = new(() => ParallelSeeds.Map(1, Seeds, s => Live(s, Default)));

    private void AtLeast18(string what, int[] ok, IEnumerable<string> numbers)
    {
        string line = $"{what}: {ok.Sum()}/{Seeds} — {string.Join(" ", numbers)}";
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("LW_PAIRS_OUT") is { Length: > 0 } file) lock (Gate) File.AppendAllText(file, line + "\n"); // os números para o PR
        Assert.True(ok.Sum() >= 18, line);
    }

    private static readonly Lock Gate = new();

    [Fact]
    [Trait("Category", "Scenario")]
    public void Who_discounts_the_future_more_saves_less_and_keeps_a_smaller_pantry()
    {
        var hasty = ParallelSeeds.Map(1, Seeds, s => Live(s, Default with { FutureDiscountShift = 0.3 }));
        AtLeast18("moeda guardada por pessoa, desconto maior x padrão", [.. hasty.Zip(Usual.Value, (a, b) => a.Savings < b.Savings ? 1 : 0)], hasty.Zip(Usual.Value, (a, b) => $"{a.Savings:F0}<{b.Savings:F0}"));
        AtLeast18("comida em casa por pessoa, desconto maior x padrão", [.. hasty.Zip(Usual.Value, (a, b) => a.Pantry < b.Pantry ? 1 : 0)], hasty.Zip(Usual.Value, (a, b) => $"{a.Pantry:F2}<{b.Pantry:F2}"));
    }

    /// <summary>Quem não teme perder (1: perder pesa o mesmo que ganhar) contra quem teme o dobro da mediana medida (4,5).</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    public void Who_fears_loss_more_opens_fewer_shops()
    {
        var pairs = ParallelSeeds.Map(1, Seeds, s => (Bold: Opened(s, 1), Wary: Opened(s, 4.5)));
        AtLeast18($"negócios abertos em {2 * Villages} vilas, aversão maior x menor", [.. pairs.Select(p => p.Wary < p.Bold ? 1 : 0)], pairs.Select(p => $"{p.Wary}<{p.Bold}"));
    }

    /// <summary>Empréstimo é raro: cada par soma quatro vilas de dez anos.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    public void Who_fears_loss_more_lends_less()
    {
        const int Group = 4;
        int[] Loans(double aversion) => [.. ParallelSeeds.Map(1, Seeds * Group, s => Live(s, Default with { LossAversion = aversion }).Loans).Chunk(Group).Select(g => g.Sum())];
        int[] bold = Loans(1), wary = Loans(4.5);
        AtLeast18("empréstimos em quatro vilas, aversão maior x menor", [.. wary.Zip(bold, (a, b) => a < b ? 1 : 0)], wary.Zip(bold, (a, b) => $"{a}<{b}"));
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void Imitation_concentrates_adoption_among_people_close_to_each_other()
    {
        var pairs = ParallelSeeds.Map(1, Seeds, s => (On: Adoption(s, Default.PeerWeight), Off: Adoption(s, 0)));
        AtLeast18("próximos que já tinham a peça, a mais que a vila (pontos), com e sem imitação", [.. pairs.Select(p => p.On.Lift > p.Off.Lift ? 1 : 0)],
            pairs.Select(p => $"{100 * p.On.Lift:F1}>{100 * p.Off.Lift:F1}"));
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void Biases_make_days_and_histories_more_varied()
    {
        var days = ParallelSeeds.Map(1, Seeds, s => (On: DayDiversity(s, Default), Off: DayDiversity(s, BiasRules.Disabled)));
        AtLeast18("diferença entre os dias de dois do mesmo ofício, com e sem vieses", [.. days.Select(p => p.On > p.Off ? 1 : 0)], days.Select(p => $"{p.On:F3}>{p.Off:F3}"));
        double on = Index(Usual.Value), off = Index(ParallelSeeds.Map(1, Seeds, s => Live(s, BiasRules.Disabled)));
        string line = $"diversidade de trajetória em {Years} anos: {on:F4} com vieses, {off:F4} sem";
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("LW_PAIRS_OUT") is { Length: > 0 } file) lock (Gate) File.AppendAllText(file, line + "\n");
        Assert.True(on > off, line);

        static double Index(Lived[] runs) => TrajectoryDiversity.Compute([.. runs.Select(r => r.Series)]).Index;
    }
}
