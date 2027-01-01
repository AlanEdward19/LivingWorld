using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Multiverse;

/// <summary>#690: o poder que abre caminho só pede a travessia; o mundo não enxerga os outros e quem a leva adiante é o hospedeiro.</summary>
public class MultiverseMechanicTests
{
    private const string Power = "power.caminho";
    private const long DayMs = 24 * WorldMillis.PerHour;

    private static (WorldState World, Npc Carrier) World(string effect, bool on = true)
    {
        var (world, clock) = ScenarioRunner.Create(9, initialPopulation: 8, extraordinary: new ExtraordinaryScenarioData(true,
            [new PowerDescriptor(Power, "test", [effect], "Active", [], "Guaranteed", [], [], [], [])]));
        if (on) world.UseMultiverse(new MultiverseRules());
        clock.Run(world, 24 * 5);
        var carrier = world.Npcs.First(n => n.IsAlive);
        world.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(carrier.Id, [Power], true, "active", new ExtraordinaryAppearanceState(1, "", ""), null, 1));
        return (world, carrier);
    }

    private static Result<ExtraordinaryInvocationResult> Use(WorldState world, Npc carrier) => ExtraordinaryInvocationEngine.InvokeAuthored(
        world, new TickContext(world, world.Rng, world.Scheduler), carrier.Id, Power, carrier.Id);

    [Theory]
    [InlineData("multiverse.jump:2", 3L)]
    [InlineData("multiverse.jump:3600", 0L)] // não há história antes do começo
    [InlineData("multiverse.cross", null)]
    public void Power_queues_one_crossing_and_changes_nobody(string effect, long? toDay)
    {
        var (world, carrier) = World(effect);
        int health = carrier.Health;
        var used = Use(world, carrier);
        Assert.True(used.IsSuccess, used.Error);
        var request = Assert.Single(world.Multiverse!.Requests);
        Assert.Equal((carrier.Id, Power, toDay * DayMs), (request.Npc, request.Source, request.ToMs));
        Assert.Equal((health, true), (carrier.Health, carrier.IsAlive));

        Assert.False(Use(world, carrier).IsSuccess); // uma travessia por vez
        Assert.Single(world.Multiverse!.Requests);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world))));
    }

    [Fact]
    public void Without_the_block_the_power_is_refused_and_nothing_is_queued()
    {
        var (world, carrier) = World("multiverse.cross", on: false);
        int health = carrier.Health;
        var used = Use(world, carrier);
        Assert.False(used.IsSuccess);
        Assert.StartsWith("Multiverse:", used.Error, StringComparison.Ordinal);
        Assert.Equal(health, carrier.Health);
        Assert.Null(world.Multiverse);
    }

    /// <summary>A inércia, um fator por vez: distância no tempo, peso do que aconteceu depois e o que ficou escrito em livro.</summary>
    [Fact]
    public void History_resists_more_with_distance_weight_and_written_record()
    {
        var (world, _) = World("multiverse.cross");
        world.UseMultiverse(new MultiverseRules { Travel = new TravelRules { BaseDifficulty = 5, PerDecade = 3600, FactWeight = 10, WrittenBonus = 3, MaxDifficulty = 1000 } });
        long tick = world.CurrentDate.TotalHours;
        int near = CrossingRoll.Difficulty(world, 4 * DayMs), far = CrossingRoll.Difficulty(world, DayMs);
        Assert.True(far > near, $"{far} > {near}");

        var fact = new Fact(new FactId(9001), tick, WorldEventKind.Marriage, [], null, 1, "x");
        world.AddFact(fact);
        int heavier = CrossingRoll.Difficulty(world, 4 * DayMs);
        Assert.True(heavier > near, $"{heavier} > {near}");

        var report = new ReportState(world.NextReportIdAndAdvance(), fact.Id, world.Cities[0].Id, TransmissionMediumType.OralTradition, 0, 1, tick, tick);
        world.RegisterReport(report);
        Assert.Equal(heavier, CrossingRoll.Difficulty(world, 4 * DayMs)); // o boca a boca não pesa como o livro
        world.AddBook(new Book(new BookId(9001), report.Id, null, false, null, null));
        Assert.True(CrossingRoll.Difficulty(world, 4 * DayMs) > heavier);
        Assert.Equal(5, CrossingRoll.Difficulty(world, null)); // ir a outro universo não mexe no passado
    }

    /// <summary>#1070: um fator por vez, no mesmo mundo, em dez sementes: o peso do fato, quem o viu e o livro. Em todas, a volta dá menos certo no braço tratado.</summary>
    [Fact]
    public void Each_factor_of_the_inertia_lowers_the_chance_in_ten_of_ten_seeds()
    {
        for (ulong seed = 1; seed <= 10; seed++)
        {
            double With(double significance, int witnesses, bool written, double? bonus = null)
            {
                var (world, clock) = ScenarioRunner.Create(seed, initialPopulation: 12);
                world.UseMultiverse(new MultiverseRules { Travel = new TravelRules { BaseDifficulty = 5, PerDecade = 0, FactWeight = 6, WrittenBonus = 1, WitnessBonus = bonus } });
                clock.Run(world, 24);
                long tick = world.CurrentDate.TotalHours;
                var alive = world.Npcs.Where(n => n.IsAlive).ToList();
                var fact = new Fact(new FactId(9001), tick, WorldEventKind.Marriage, [alive[0].Id, alive[1].Id], null, significance, "x");
                world.AddFact(fact);
                var saw = new HeardFact(9001, fact.Kind, KnowledgeKind.None, alive[0].Id.Value, alive[1].Id.Value, tick, 50, 0, -1, tick);
                foreach (var npc in alive.Take(2)) npc.SetPsyche((npc.Psyche ?? new PsycheState([])) with { Heard = [saw] }); // os próprios noivos não são testemunhas
                foreach (var npc in alive.Skip(2)) npc.SetPsyche((npc.Psyche ?? new PsycheState([])) with { Heard = [saw with { Hops = alive.IndexOf(npc) < 2 + witnesses ? 0 : 1 }] });
                if (written)
                {
                    var report = new ReportState(world.NextReportIdAndAdvance(), fact.Id, world.Cities[0].Id, TransmissionMediumType.OralTradition, 0, 1, tick, tick);
                    world.RegisterReport(report);
                    world.AddBook(new Book(new BookId(9001), report.Id, null, false, null, null));
                }
                int difficulty = CrossingRoll.Difficulty(world, 0);
                return CrossingRoll.Chance(ResolutionResult.Success, difficulty) + CrossingRoll.Chance(ResolutionResult.CriticalSuccess, difficulty);
            }
            double plain = With(0.4, 0, written: false);
            Assert.True(With(0.9, 0, written: false) < plain, $"significância, semente {seed}");
            Assert.True(With(0.4, 8, written: false) < plain, $"testemunhas, semente {seed}");
            Assert.True(With(0.4, 0, written: true) < plain, $"livro, semente {seed}");
            Assert.Equal(plain, With(0.4, 8, written: false, bonus: 0));
        }
    }

    [Fact]
    public void Weight_of_the_witnesses_is_checked_at_the_edge_and_absent_from_old_worlds()
    {
        Assert.Contains("Multiverse.Travel.WitnessBonus", new TravelRules { WitnessBonus = -1 }.Validate(), StringComparison.Ordinal);
        Assert.DoesNotContain("WitnessBonus", System.Text.Json.JsonSerializer.Serialize(new TravelRules()), StringComparison.Ordinal);
    }
}
