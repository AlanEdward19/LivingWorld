using LivingWorld.Domain.Ecology;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Ecology;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Wildlife;

/// <summary>#167: a mata, a caça, o celeiro e o relento na vila inteira, em pares da mesma seed. Cada corrida é simulada uma vez (ADR-0044) e só
/// guarda valores.</summary>
[Trait("Category", "Scenario")]
public sealed class WildlifeVillageTests
{
    private const int Seeds = 10, Years = 8, MonthHours = 720;

    /// <summary>A sobra antes da ceifa nas fontes de época: de quase nada a meio ano de comida (docs/domain/granary.md).</summary>
    private const double EraReserveMonths = 6;

    private sealed record Run(double Rabbits, double LateRabbits, double MeatPerPersonYear, double ReserveMonths, long Starved, int Alive);

    private static readonly Lazy<Run[]> Village = new(() => RunAll(WildlifeRules.Default, AgricultureRules.Default with { Granary = new() })),
        NoHunt = new(() => RunAll(WildlifeRules.Default with { Hunting = WildlifeRules.Default.Hunting with { Enabled = false } }, AgricultureRules.Default with { Granary = new() })),
        Hoard = new(() => RunAll(WildlifeRules.Default, AgricultureRules.Default));

    private static Run[] RunAll(WildlifeRules wild, AgricultureRules land) =>
        Enumerable.Range(1, Seeds).AsParallel().AsOrdered().WithDegreeOfParallelism(Environment.ProcessorCount).Select(s => Simulate((ulong)s, wild, land)).ToArray();

    private static Run Simulate(ulong seed, WildlifeRules wild, AgricultureRules land)
    {
        var (world, clock) = ScenarioRunner.Create(seed, wildlifeRules: wild, agricultureRules: land);
        var tally = new FoodTally(world);
        var run = new WorldClock(clock.Systems.ToList(), sink: tally);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        double rabbits = 0, late = 0, personMonths = 0, perMonth = land.HandKeepPerYear / 12.0;
        var bottoms = new List<double>();
        double bottom = double.MaxValue;
        for (int month = 0; month < Years * 12; month++)
        {
            for (int tenth = 0; tenth < 10; tenth++)
            {
                run.Run(world, MonthHours / 10);
                if (month % 12 is < 4 or > 8) continue;
                // o fundo do ano, de maio a setembro: o grão velho que restava quando o novo entrou (sem a semente), em meses do que cada um come
                long grain = world.CropBatches.Sum(b => b.Barn) + world.Workplaces.Sum(w => w.Stock.GetValueOrDefault(food)) + world.Households.Sum(h => h.Stock.GetValueOrDefault(food));
                bottom = Math.Min(bottom, grain / (world.Npcs.Count(n => n.IsAlive) * perMonth));
            }
            if (month % 12 == 11) { bottoms.Add(bottom); bottom = double.MaxValue; }
            tally.SampleMonth();
            int seen = world.Fauna.Count(a => a.IsAlive && a.Species == "rabbit");
            rabbits += seen;
            if (month >= Years * 6) late += seen;
            personMonths += tally.AliveByMonth[^1];
        }
        double reserve = bottoms.Skip(2).Average(); // os dois primeiros anos são da fundação
        return new Run(rabbits / (Years * 12), late / (Years * 6), (world.Wildlife?.EatenUnits ?? 0) * 12 / personMonths, reserve, tally.StarvationByMonth.Sum(), tally.AliveByMonth[^1]);
    }

    /// <summary>A diferença pareada (a − b) é maior que zero com 95% de confiança (um lado).</summary>
    private static void AssertMore(IEnumerable<double> a, IEnumerable<double> b, string what)
    {
        var d = a.Zip(b, (x, y) => x - y).ToArray();
        double mean = d.Average(), sd = Math.Sqrt(d.Sum(x => (x - mean) * (x - mean)) / (d.Length - 1));
        Assert.True(mean - 1.83 * sd / Math.Sqrt(d.Length) > 0, $"{what}: {string.Join(" ", d.Select(x => x.ToString("F2")))}");
    }

    [Fact]
    public void Hunting_puts_meat_on_the_table_and_thins_the_rabbits()
    {
        Assert.All(Village.Value, r => Assert.True(r.MeatPerPersonYear > 0));
        Assert.All(NoHunt.Value, r => Assert.Equal(0, r.MeatPerPersonYear));
        AssertMore(NoHunt.Value.Select(r => r.Rabbits), Village.Value.Select(r => r.Rabbits), "coelhos a mais sem caça");
        // e a mata não esvazia: na segunda metade ainda há coelho em pelo menos 8 de 10 vilas. Sumir de um lugar continua possível (poucos e
        // espalhados não se encontram, até chegar bando de fora); sem as tocas e o desânimo a mata ficava vazia em quase todas.
        Assert.True(Village.Value.Count(r => r.LateRabbits > 3) >= 8, "coelhos na segunda metade: " + string.Join(" ", Village.Value.Select(v => v.LateRabbits.ToString("F1"))));
    }

    [Fact]
    public void The_barn_carries_what_the_era_carried_and_nobody_starves_for_it()
    {
        double kept = Village.Value.Average(r => r.ReserveMonths), hoarded = Hoard.Value.Average(r => r.ReserveMonths);
        string all = $"decidindo {kept:F1}: {string.Join(" ", Village.Value.Select(r => r.ReserveMonths.ToString("F1")))}; acumulando {hoarded:F1}";

        Assert.True(kept is > 0 and <= EraReserveMonths, all);
        Assert.True(hoarded > 2 * EraReserveMonths, all);
        Assert.True(Village.Value.Sum(r => r.Starved) <= Hoard.Value.Sum(r => r.Starved), $"fome {Village.Value.Sum(r => r.Starved)} contra {Hoard.Value.Sum(r => r.Starved)}");
        Assert.All(Village.Value, r => Assert.True(r.Alive > 0));
    }

    // ---------- o relento

    private sealed record Winter(double ColdDeaths, double WarmDeaths, double ColdSick, double WarmSick);

    private static readonly Lazy<Winter[]> Roof = new(() => RunWinters(false)), Rough = new(() => RunWinters(true));

    private static Winter[] RunWinters(bool rough) => Enumerable.Range(1, 2 * Seeds).AsParallel().AsOrdered()
        .WithDegreeOfParallelism(Environment.ProcessorCount).Select(s => SimulateWinter((ulong)s, rough)).ToArray();

    /// <summary>Um ano; o mesmo terço das casas é observado nos dois braços, e no do relento fica sem teto o ano todo.</summary>
    private static Winter SimulateWinter(ulong seed, bool rough)
    {
        var (world, clock) = ScenarioRunner.Create(seed, initialPopulation: 150);
        var homes = world.Households.Where(h => h.Id.Value % 3 == 0).Select(h => h.Id).ToHashSet();
        var watched = world.Npcs.Where(n => n.Household is { } h && homes.Contains(h)).ToList();
        double[] deaths = new double[2], sick = new double[2];
        for (int day = 0; day < 360; day++)
        {
            if (rough)
                foreach (var home in world.Households)
                    if (homes.Contains(home.Id) && !home.IsHomeless) home.Evict(world.CurrentDate.TotalHours);
            var before = watched.Where(n => n.IsAlive).ToList();
            clock.Run(world, 24);
            int month = day / 30, season = month is 11 or 0 or 1 ? 0 : month is >= 5 and <= 7 ? 1 : -1;
            if (season < 0) continue;
            deaths[season] += before.Count(n => !n.IsAlive);
            // o que o frio favorece (o perfil da doença diz); a diarreia de verão é outra história
            var ill = world.Infections.Where(i => i.Symptomatic && world.DiseaseRules.Diseases.Any(d => d.Id == i.Disease && d.ColdSensitivityPerC > 0)).Select(i => i.Npc).ToHashSet();
            sick[season] += before.Count(n => n.IsAlive && ill.Contains(n.Id)) / (double)Math.Max(1, before.Count);
        }
        return new Winter(deaths[0], deaths[1], sick[0], sick[1]);
    }

    [Fact]
    public void Winter_kills_and_sickens_more_than_summer_and_most_of_all_without_a_roof()
    {
        double N(Func<Winter, double> f, Winter[] arm) => arm.Sum(f);
        string all = $"teto: mortes {N(w => w.ColdDeaths, Roof.Value)}/{N(w => w.WarmDeaths, Roof.Value)} dias doentes {N(w => w.ColdSick, Roof.Value):F1}/{N(w => w.WarmSick, Roof.Value):F1}; "
            + $"relento: mortes {N(w => w.ColdDeaths, Rough.Value)}/{N(w => w.WarmDeaths, Rough.Value)} dias doentes {N(w => w.ColdSick, Rough.Value):F1}/{N(w => w.WarmSick, Rough.Value):F1}";

        AssertMore(Rough.Value.Select(w => w.ColdDeaths), Roof.Value.Select(w => w.ColdDeaths), "mortes de inverno, relento − teto. " + all);
        AssertMore(Rough.Value.Select(w => w.ColdSick), Roof.Value.Select(w => w.ColdSick), "dias doentes de inverno, relento − teto. " + all);
        AssertMore(Rough.Value.Select(w => w.ColdDeaths), Rough.Value.Select(w => w.WarmDeaths), "mortes ao relento, inverno − verão. " + all);
        AssertMore(Rough.Value.Concat(Roof.Value).Select(w => w.ColdSick), Rough.Value.Concat(Roof.Value).Select(w => w.WarmSick), "dias doentes, inverno − verão. " + all);
    }
}

/// <summary>#167: lobo e coelho por cem anos, só com o tempo e a mata (a vila parada não muda a conta deles).</summary>
public sealed class PredatorPreyCenturyTests
{
    private const int Seeds = 20, Years = 100;

    [Fact]
    [Trait("Category", "Century")]
    public void The_wolf_comes_and_goes_and_the_rabbit_swings_with_it()
    {
        string[] nature = ["climate-year", "weather", "temperature-season", FaunaLifecycleSystem.SystemName, FloraLifecycleSystem.SystemName];
        var runs = Enumerable.Range(1, Seeds).AsParallel().AsOrdered().WithDegreeOfParallelism(Environment.ProcessorCount).Select(seed =>
        {
            var world = ScenarioRunner.Create((ulong)seed).World;
            var clock = new WorldClock(ScenarioRunner.DefaultSystems().Where(s => nature.Contains(s.Name)).ToList());
            var counts = new (int Prey, int Wolves)[Years];
            for (int year = 0; year < Years; year++)
            {
                clock.Run(world, 360 * 24);
                counts[year] = (world.Fauna.Count(a => a.IsAlive && a.Species == "rabbit"), world.Fauna.Count(a => a.IsAlive && a.Species == "wolf"));
            }
            return counts;
        }).ToArray();

        int alive = runs.Count(r => r[^1].Wolves > 0);
        string all = $"lobo vivo no ano {Years} em {alive} de {Seeds}; anos com lobo {runs.Average(r => r.Count(c => c.Wolves > 0)):F0}%; "
            + string.Join(" | ", runs.Take(3).Select(r => string.Join(" ", r.Where((_, y) => y % 5 == 4).Select(c => $"{c.Prey}/{c.Wolves}"))));
        Assert.True(alive is > 0 and < Seeds, all);
        // oscila: em cada seed o lobo falta e volta, e o coelho dobra e cai pela metade em torno da própria média
        Assert.All(runs, r =>
        {
            double mean = r.Average(c => (double)c.Prey);
            Assert.True(r.Any(c => c.Prey > 1.5 * mean) && r.Any(c => c.Prey < 0.5 * mean), all);
            Assert.True(r.Zip(r.Skip(1), (a, b) => (a.Wolves == 0) != (b.Wolves == 0)).Count(changed => changed) >= 4, all);
        });
    }
}
