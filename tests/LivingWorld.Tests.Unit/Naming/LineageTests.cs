using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Lineages;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Naming;
using LivingWorld.Simulation.Population.Lineages;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Naming;

/// <summary>#61, fase 24: um povo isolado se separa numa linhagem própria, e isso muda quem nasce.</summary>
public class LineageTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Scenario")]
    [Trait("Speed", "Slow")]
    public void Cutting_the_route_between_two_villages_makes_a_lineage_split_more_often()
    {
        const int years = 600; // ~25 gerações: em aldeias de ~150 pessoas é o que a deriva leva
        const ulong firstSeed = 41; // o limiar da sonda (110: a meio caminho entre as duas rotas) saiu das sementes 1 a 40; o critério é medido noutras
        var arms = new (int Splits, int Distance, int Smallest)[40];
        Parallel.For(0, arms.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, i =>
        {
            var world = LineageProbe.Run(firstSeed + (ulong)(i / 2), years, routeOpen: i % 2 == 1, LineageProbe.Fast);
            var towns = world.AliveNpcIndex.Alive.GroupBy(n => n.City).Select(g => g.ToList()).ToList();
            // aldeia isolada às vezes some em 600 anos (todos viram primos): sem duas aldeias não há distância, e o par conta contra
            arms[i] = towns.Count < 2 ? default : (world.LineageBook!.Lineages.Count,
                LineageSystem.Distance(LineageSystem.Frequencies(world, towns[0]), LineageSystem.Frequencies(world, towns[1])), towns.Min(t => t.Count));
        });
        var pairs = Enumerable.Range(0, 20).Select(i => (Cut: arms[2 * i], Open: arms[2 * i + 1])).ToList();
        string seen = string.Join(" / ", pairs);
        output.WriteLine(seen);
        Assert.True(pairs.Count(p => p.Cut.Splits > p.Open.Splits) >= 18, seen);
        Assert.True(pairs.Count(p => p.Cut.Distance > p.Open.Distance) >= 18, seen); // e pela genética, não só pela conta de anos sem visita
    }

    [Fact]
    public void Without_the_block_nobody_carries_the_genes()
    {
        var world = LineageProbe.Run(1, 4, routeOpen: false, rules: null);
        Assert.All(world.Npcs, n => Assert.Equal((0UL, 0), (n.LineageGenome, n.Lineage)));
        Assert.DoesNotContain("LineageRules", WorldSnapshot.Serialize(world), StringComparison.Ordinal);
        Assert.DoesNotContain("LineageGenome", WorldSnapshot.Serialize(world), StringComparison.Ordinal);
    }

    [Fact]
    public void The_block_changes_the_world_and_two_runs_agree_even_through_a_save()
    {
        string With(LineageRules? rules) => WorldSnapshot.CanonicalHash(LineageProbe.Run(3, 6, routeOpen: false, rules));
        string on = With(LineageProbe.Fast);
        Assert.Equal(on, With(LineageProbe.Fast));
        Assert.NotEqual(on, With(null));
        var world = LineageProbe.Run(3, 6, routeOpen: false, LineageProbe.Fast);
        Assert.Equal(on, WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world))));
    }

    private static (WorldState World, Npc Woman, Npc Man) Couple(LineageRules rules)
    {
        var (world, _) = ScenarioRunner.Create(5, initialPopulation: 40);
        world.UseLineages(rules);
        var woman = world.Npcs.First(n => n.Sex == Sex.Female);
        return (world, woman, world.Npcs.First(n => n.Sex == Sex.Male));
    }

    [Theory]
    [InlineData(0, 0.0)]
    [InlineData(400, 0.4)]
    [InlineData(1000, 1.0)]
    public void A_couple_of_two_lineages_conceives_less_by_what_the_scenario_says(int crossPm, double expected)
    {
        var (world, woman, man) = Couple(new() { CrossFertilityPm = crossPm, ClimateLossPm = 0 });
        Assert.Equal(1.0, LineageGenes.FertilityMultiplier(world, woman, man));
        man.SetLineage(man.LineageGenome, 1_000_001);
        Assert.Equal(expected, LineageGenes.FertilityMultiplier(world, woman, man));
    }

    [Fact]
    public void The_climate_of_the_place_favours_who_carries_its_genes()
    {
        var (world, woman, man) = Couple(new() { ColdC = 59, HotC = 60, ClimateLossPm = 500 }); // para esta regra todo lugar é frio
        woman.SetGestationAtBirth(270);
        man.SetGestationAtBirth(270);
        woman.SetLineage(0, 0);
        man.SetLineage(0, 0);
        double fit = LineageGenes.FertilityMultiplier(world, woman, man);
        man.SetLineage(0x5555555500000000UL, 0);
        double half = LineageGenes.FertilityMultiplier(world, woman, man);
        man.SetLineage(0xAAAAAAAA00000000UL, 0);
        Assert.Equal((1.0, 0.75, 0.5), (fit, half, LineageGenes.FertilityMultiplier(world, woman, man)));
    }

    [Fact]
    public void A_child_of_two_lineages_belongs_to_the_one_its_genes_look_like()
    {
        var (world, woman, man) = Couple(new() { MutationPerMillion = 0 });
        woman.SetGestationAtBirth(270);
        man.SetGestationAtBirth(270);
        woman.SetLineage(0, 0);
        man.SetLineage(0xAAAAAAAAAAAAAAAAUL, 1_000_001);
        var child = world.Npcs.First(n => n != woman && n != man);
        int[] all = [.. Enumerable.Repeat(1000, 32)], some = [.. Enumerable.Repeat(400, 32)], none = [.. Enumerable.Repeat(0, 32)];

        world.UseLineages(world.LineageRules, new() { Lineages = [new(1_000_001, 0, world.Cities[0].Id, 1, 20, 1000, all, none)] });
        LineageGenes.OnBirth(world, child, woman, man);
        Assert.Equal(0x5555555555555555UL, child.LineageGenome); // um alelo de cada um
        Assert.Equal(0, child.Lineage); // no meio exato, fica com a mãe

        world.UseLineages(world.LineageRules, new() { Lineages = [new(1_000_001, 0, world.Cities[0].Id, 1, 20, 1000, some, none)] });
        LineageGenes.OnBirth(world, child, woman, man);
        Assert.Equal(1_000_001, child.Lineage);
    }

    [Fact]
    public void A_lineage_gets_a_name_like_everything_that_was_born_in_the_world()
    {
        var (world, woman, _) = Couple(new());
        world.UseEmergentNames(new(), null);
        world.UseLineages(world.LineageRules, new() { LastCountTick = 0, Lineages = [new(1_000_001, 0, world.Cities[0].Id, 1, 20, 300, [], [])] });
        woman.SetLineage(1, 1_000_001);
        new WorldClock([new EmergentNamingSystem()]).Run(world, world.Calendar.HoursPerMonth);
        var name = Assert.Single(world.Denominations!.Items, d => d.Entity == "lineage:1000001");
        Assert.Equal(woman.Culture.Id, name.Culture);
        Assert.StartsWith("o povo que se separou", EmergentNames.Describe(world, PresentationNames.None, name.Entity));
    }

    /// <summary>Quem atravessa leva os genes do seu povo; a linhagem de lá, que o livro daqui não tem, conta como a de todos.</summary>
    [Fact]
    public void Who_crosses_to_another_universe_keeps_the_genes_and_the_lineage_only_where_it_exists()
    {
        static (WorldState World, TickContext Ctx) Universe(ulong seed)
        {
            var (world, _) = ScenarioRunner.Create(seed, initialPopulation: 40);
            world.UseMultiverse(new LivingWorld.Domain.Multiverse.MultiverseRules());
            world.UseLineages(new());
            return (world, new TickContext(world, world.Rng, world.Scheduler));
        }
        var (home, homeCtx) = Universe(5);
        var (other, otherCtx) = Universe(6);
        home.UseLineages(home.LineageRules, new() { Lineages = [new(1_000_001, 0, home.Cities[0].Id, 1, 20, 300, [], [])] });
        var founder = home.Npcs.First(n => n.IsAlive && n.AgeYears(home.CurrentDate) is >= 20 and < 40);
        founder.SetLineage(0, 1_000_001); // os genes do fundador são lidos da semente do mundo dele
        ulong genes = LineageGenes.Of(home, founder);

        var abroad = LivingWorld.Simulation.Multiverse.Crossing.Arrive(other, otherCtx, LivingWorld.Simulation.Multiverse.Crossing.Leave(home, homeCtx, founder, other.Seed));
        Assert.Equal((genes, 0), (LineageGenes.Of(other, abroad), abroad.Lineage));

        var back = LivingWorld.Simulation.Multiverse.Crossing.Arrive(home, homeCtx, LivingWorld.Simulation.Multiverse.Crossing.Leave(other, otherCtx, abroad, home.Seed));
        Assert.Equal((genes, 1_000_001), (LineageGenes.Of(home, back), back.Lineage));
    }

    [Fact]
    public void A_lineage_is_named_in_the_hour_it_splits()
    {
        // limiar e prazo no mínimo: a separação sai em poucos anos; a sonda não tem a passada mensal de nomes
        var world = LineageProbe.Run(1, 4, routeOpen: false, new() { MinDistancePm = 1, IsolationYears = 1, MinMembers = 2 }, new());
        var split = world.LineageBook!.Lineages[0];
        Assert.Equal(split.SplitTick, world.Denominations!.First($"lineage:{split.Id}")?.Tick);
    }

    [Theory]
    [InlineData("""{"Lineages":{"MinMembers":1}}""", "Lineages.MinMembers")]
    [InlineData("""{"Lineages":{"HotC":-5}}""", "Lineages.HotC")]
    [InlineData("""{"Lineages":{"Raca":"x"}}""", "Lineages")]
    public void A_wrong_block_is_refused_by_field(string scenario, string path) => Assert.StartsWith(path, NamingBlocks.LoadLineages(scenario).Error);
}
