using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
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
    /// <summary>Uma vida de dez anos da vila padrão: por pessoa-ano, a moeda guardada e os dias de despensa; e o que ela fundou e emprestou.</summary>
    private sealed record Lived(double Savings, double Pantry, int Ventures, int Loans, int Alive, int Starved, double PersonYears, SeedRun Series, long Splurge, int Sales, double PeerLift, int Private);

    private sealed class Counter(IWorldEventSink inner, WorldState world) : IWorldEventSink
    {
        public int Ventures, Loans, Private, Starved, Sales;
        public double PeerLift;

        public void Record(WorldEvent e)
        {
            inner.Record(e);
            if (e.Kind == WorldEventKind.VentureFounded) Ventures++;
            else if (e.Kind == WorldEventKind.LoanGranted) { Loans++; if (e.Payload.Split('|')[2] != "cidade") Private++; }
            else if (e.SourceSystem == YearEventTally.DeathSource && e.Kind is (WorldEventKind.Starvation or WorldEventKind.Dehydration)) Starved++;
            else if (e.Kind == WorldEventKind.DesignSold) Bought(e);
        }

        /// <summary>Quem comprou a peça agora: que parte dos seus já a tinha em casa, menos a parte da vila (fora a casa dele) que a tinha.</summary>
        private void Bought(WorldEvent e)
        {
            var buyer = world.FindNpc(new NpcId(long.Parse(e.Payload.Split('|')[0])));
            if (buyer is null || world.Invention is not { } ledger) return;
            byte function = ledger.FunctionOf(int.Parse(e.Payload.Split('|')[2]));
            bool Has(Npc other) => InventionMarket.OwnsOne(world, other, function);
            var others = world.Npcs.Where(n => n.IsAlive && n.Household is not null && n.Household != buyer.Household).ToList();
            var bonds = world.Relationships.Where(r => r.Key.From == buyer.Id && r.Value.Affection >= BiasRules.Default.PeerAffection).Select(r => r.Key.To).ToHashSet();
            var close = others.Where(n => bonds.Contains(n.Id)).ToList();
            if (close.Count == 0) return;
            Sales++;
            PeerLift += (double)close.Count(Has) / close.Count - (double)others.Count(Has) / others.Count;
        }
    }

    private const int Years = 10;

    private static Lived Live(ulong seed, BiasRules biases)
    {
        var economy = ScenarioRunner.DefaultEconomyRules;
        if (Environment.GetEnvironmentVariable("LW_CHANCE") is { } c) economy = economy with { Venture = economy.Venture! with { MonthlyChance = double.Parse(c) } };
        var needs = ScenarioRunner.DefaultNeedsRules;
        Counter counter = null!;
        CivilizationObserver observer = null!;
        var years = new List<WorldYearSample>();
        double savings = 0, pantry = 0, people = 0;
        long splurge = 0;
        var result = DemographyReport.Run(seed, Years, warmupYears: 0,
            economyRules: economy, needsRules: needs with { Psyche = needs.Psyche with { Biases = biases } },
            observe: world =>
            {
                var tally = new YearEventTally(world, YearEventTally.DefaultAgeBandYears);
                observer = new CivilizationObserver(world, tally);
                return counter = new Counter(tally, world);
            },
            afterMonth: (world, month) =>
            {
                var alive = world.Npcs.Where(n => n.IsAlive).ToList();
                people += alive.Count / 12.0;
                savings += alive.Sum(n => (double)n.Wallet.Amount) / 12;
                pantry += world.Households.Where(h => h.Members.Count > 0).Sum(h => (double)h.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId))) / 12;
                splurge = world.PurchaseTally.PaydaySplurge;
                if ((month + 1) % world.Calendar.MonthsPerYear == 0) years.Add(observer.Sample(world));
            });
        return new Lived(savings / people, pantry / people, counter.Ventures, counter.Loans, result.FinalAlive, counter.Starved, people, new SeedRun(seed, years), splurge, counter.Sales, counter.Sales == 0 ? 0 : counter.PeerLift / counter.Sales, counter.Private);
    }

    [Fact]
    public void Probe()
    {
        var d = BiasRules.Default;
        var arms = new Dictionary<string, BiasRules>
        {
            ["default"] = d, ["off"] = BiasRules.Disabled, ["discount+"] = d with { FutureDiscountShift = 0.3 }, ["loss+"] = d with { LossAversion = 4.5 },
            ["brave"] = d with { LossAversion = 1 },
            ["alone"] = d with { PeerWeight = 0, PeerPoints = 0 },
        };
        var names = (Environment.GetEnvironmentVariable("LW_ARMS") ?? "default,off,discount+,loss+").Split(',');
        int seeds = int.Parse(Environment.GetEnvironmentVariable("LW_SEEDS") ?? "4");
        var lines = new List<string>();
        foreach (var name in names)
        {
            var runs = ParallelSeeds.Map([.. Enumerable.Range(1, seeds).Select(i => (ulong)i)], s => Live(s, arms[name]));
            lines.Add($"{name}: diversity {TrajectoryDiversity.Compute(runs.Select(r => r.Series).ToList()).Index:F4} alive {runs.Average(r => r.Alive):F1} starved/1000py {1000 * runs.Sum(r => r.Starved) / runs.Sum(r => r.PersonYears):F2}");
            lines.AddRange(runs.Select((r, i) => $"  {i + 1}: savings {r.Savings:F1} pantry {r.Pantry:F2} ventures {r.Ventures} loans {r.Loans} private {r.Private} alive {r.Alive} starved {r.Starved} splurge {r.Splurge} sales {r.Sales} lift {r.PeerLift:F3}"));
        }
        File.WriteAllLines(Environment.GetEnvironmentVariable("LW_OUT") ?? "/tmp/bias.txt", lines);
        output.WriteLine(string.Join("\n", lines));
    }
}
