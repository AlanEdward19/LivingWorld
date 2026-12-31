using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Hearth;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hearth;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Economy;

/// <summary>#189: a casa aquecida na vila inteira, em pares da mesma seed. Cada corrida é simulada uma vez (ADR-0044) e só guarda valores.</summary>
[Trait("Category", "Scenario")]
public sealed class HearthVillageTests
{
    private const int Seeds = 10, Years = 2, DayHours = 24;
    private const double Hungry = 20; // fome crítica de docs/domain/meal-routine.md: déficit acima de 80
    private static readonly HearthRules Rules = HearthRules.Default;
    private static readonly HearthRules NoGarments = Rules with { Fibre = Rules.Fibre with { UnitsPerWorkerDay = 0 } };
    private static readonly HearthRules NoLamps = Rules with { Lamp = Rules.Lamp with { UnitsPerWorkerDay = 0 } };

    private sealed record Run(double WinterBurn, double SummerBurn, double WinterPrice, double SummerPrice,
        double FrostWork, double AwakeAfterDark, double Hunger, int Deaths);

    private static readonly Lazy<Run[]> Village = new(() => RunAll(Rules)), Bare = new(() => RunAll(NoGarments)), Dark = new(() => RunAll(NoLamps));
    private const int LampSeeds = 40;
    private static readonly Lazy<(Run With, Run Without)[]> Lamps = new(() =>
        [.. Village.Value.Concat(RunAll(Rules, Seeds + 1, LampSeeds)).Zip(Dark.Value.Concat(RunAll(NoLamps, Seeds + 1, LampSeeds)))]);

    private static Run[] RunAll(HearthRules rules, int first = 1, int last = Seeds) =>
        Enumerable.Range(first, last - first + 1).AsParallel().AsOrdered().WithDegreeOfParallelism(Environment.ProcessorCount).Select(s => Simulate((ulong)s, rules)).ToArray();

    private static Run Simulate(ulong seed, HearthRules rules)
    {
        var (world, clock) = ScenarioRunner.Create(seed, initialPopulation: 80, hearthRules: rules);
        var fuel = new ResourceType(rules.FuelResourceId);
        double[] burn = new double[2], price = new double[2];
        int[] days = new int[2];
        long frostHands = 0, frostWork = 0, eveningPeople = 0, awake = 0, people = 0, hungry = 0;
        for (int day = 0; day < Years * 360; day++)
        {
            bool frost = false;
            int month = day / 30 % 12;
            for (int hour = 1; hour <= DayHours; hour++)
            {
                clock.Run(world, 1);
                if (hour == 12) frost = world.Weather!.Regions.Any(r => r.MeanCenti < 0); // meio-dia: a gente está no trabalho
                foreach (var npc in world.Npcs)
                {
                    if (!npc.IsAlive) continue;
                    people++; // a fome conta hora a hora: a candeia muda a hora da ceia, e poucas horas do dia medem a hora, não a fome
                    if (npc.HungerAt(world.CurrentDate.TotalHours) < Hungry) hungry++;
                    if (hour == 12 && frost && npc.Employer is { } e && rules.OutdoorLocationTypeIds.Contains(world.FindWorkplace(e)!.LocationType.Id))
                    {
                        frostHands++;
                        if (npc.CurrentAction == ActionType.Work) frostWork++;
                    }
                    if (hour != 21 || month is not (0 or 1 or 10 or 11)) continue; // já escuro no inverno
                    eveningPeople++;
                    if (npc.CurrentAction != ActionType.Sleep) awake++;
                }
            }

            int season = month is 11 or 0 or 1 ? 0 : month is >= 5 and <= 7 ? 1 : -1;
            if (season < 0) continue;
            days[season]++;
            burn[season] += world.Hearth!.Houses.Sum(h => h.BurnedMilli);
            price[season] += world.Workplaces.Where(w => w.LocationType.Id == rules.Yard.LocationTypeId).Average(w => (double)w.Prices[fuel]);
        }

        return new Run(burn[0] / days[0], burn[1] / days[1], price[0] / days[0], price[1] / days[1], frostWork / Math.Max(1.0, frostHands),
            awake / Math.Max(1.0, eveningPeople), hungry / (double)people, world.Npcs.Count(n => !n.IsAlive));
    }

    [Fact]
    public void Houses_burn_more_wood_in_winter_and_pay_more_for_it()
    {
        Assert.All(Village.Value, r => Assert.True(r.WinterBurn > r.SummerBurn, $"inverno {r.WinterBurn:F0}, verão {r.SummerBurn:F0} milésimos/dia"));
        Assert.All(Village.Value, r => Assert.True(r.WinterPrice > r.SummerPrice, $"inverno {r.WinterPrice:F2}, verão {r.SummerPrice:F2}"));
    }

    [Fact]
    public void Without_winter_garments_the_village_works_fewer_outdoor_days_in_the_frost()
    {
        int fewer = Village.Value.Zip(Bare.Value).Count(p => p.Second.FrostWork < p.First.FrostWork);
        Assert.True(fewer >= 9, $"trabalho ao ar livre na geada menor sem roupa em {fewer} de {Seeds}: {Table(r => r.FrostWork, Bare.Value)}");
    }

    [Fact]
    public void Without_lamps_people_are_asleep_earlier_on_dark_evenings()
    {
        int earlier = Village.Value.Zip(Dark.Value).Count(p => p.Second.AwakeAfterDark < p.First.AwakeAfterDark);
        Assert.True(earlier >= 9, $"acordados às 21 h menos sem candeia em {earlier} de {Seeds}: {Table(r => r.AwakeAfterDark, Dark.Value)}");
    }

    /// <summary>Comprar sebo não pode tirar comida nem vida: a diferença pareada (com − sem candeia) não piora além do intervalo de 95%. #205: em 40 vilas, porque a fome
    /// crítica é rara (13 horas em cem mil) e dez delas decidem por sorte. Por milhão de horas, a candeia soma 17,5 ± 5,9 na main 57b0244e8 e 7,8 ± 5,7 aqui.</summary>
    [Fact]
    public void Buying_lamps_does_not_worsen_hunger_nor_deaths()
    {
        Assert.True(LowerBound(Lamps.Value.Select(p => p.With.Hunger - p.Without.Hunger)) <= 0,
            string.Join("; ", Lamps.Value.Select(p => $"{1e6 * p.With.Hunger:F0}/{1e6 * p.Without.Hunger:F0}")));
        Assert.True(LowerBound(Lamps.Value.Select(p => (double)p.With.Deaths - p.Without.Deaths)) <= 0,
            string.Join("; ", Lamps.Value.Select(p => $"{p.With.Deaths}/{p.Without.Deaths}")));
    }

    private const double T95 = 2.023; // t de Student, 39 graus de liberdade

    private static double LowerBound(IEnumerable<double> differences)
    {
        var d = differences.ToList();
        double mean = d.Average(), sd = Math.Sqrt(d.Sum(x => (x - mean) * (x - mean)) / (d.Count - 1));
        return mean - T95 * sd / Math.Sqrt(d.Count);
    }

    private static string Table(Func<Run, double> of, Run[] other) =>
        string.Join("; ", Village.Value.Zip(other).Select(p => $"{of(p.First):F4}/{of(p.Second):F4}"));

    // ---------- mortes no inverno: a mesma vila com lenha farta e sem nenhuma

    /// <summary>Só o tempo, a casa, a doença e a morte rodam: o que muda entre os braços é a lenha. 6.000 pessoas porque o efeito é de +11%:
    /// a 600 cada braço tem ~20 mortes no inverno; a 2.000, ~40, e o sorteio ainda empata o par em 1 de cada 11 vilas (73 de 80 seeds).</summary>
    [Fact]
    public void Houses_without_wood_lose_more_people_in_winter_than_the_same_houses_with_wood()
    {
        const int seeds = 20;
        var systems = new HashSet<string> { "climate-year", "weather", HearthSystem.SystemName, "population-mortality", "health-outbreak" };
        var pairs = Enumerable.Range(1, seeds).AsParallel().AsOrdered().WithDegreeOfParallelism(Environment.ProcessorCount).Select(s =>
        {
            var start = WorldSnapshot.Serialize(ScenarioRunner.Create((ulong)s, initialPopulation: 6_000, hearthRules: Rules with { WoodlandHaPerFounder = 0 }).World);
            int Deaths(bool wood)
            {
                var world = WorldSnapshot.Deserialize(start);
                if (wood) foreach (var household in world.Households) household.Deposit(new ResourceType(Rules.FuelResourceId), 500);
                int before = world.Npcs.Count(n => n.IsAlive);
                new WorldClock(ScenarioRunner.DefaultSystems().Where(x => systems.Contains(x.Name)).ToList()).Run(world, 4 * 30 * DayHours);
                return before - world.Npcs.Count(n => n.IsAlive);
            }

            return (With: Deaths(true), Without: Deaths(false));
        }).ToList();

        int more = pairs.Count(p => p.Without > p.With);
        Assert.True(more >= 18, $"mais mortes sem lenha em {more} de {seeds}: {string.Join("; ", pairs.Select(p => $"{p.With}/{p.Without}"))}");
    }
}
