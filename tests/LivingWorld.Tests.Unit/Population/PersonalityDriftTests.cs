using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.Population;

/// <summary>#150: a personalidade nasce centrada, amadurece com a idade e muda com a vida; os filhos herdam a de nascimento.</summary>
public class PersonalityDriftTests
{
    private static readonly PersonalityRules Rules = PersonalityRules.Default;

    private static (WorldState World, WorldClock Clock) Village(ulong seed, PersonalityRules rules)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        return ScenarioRunner.Create(seed, needsRules: needs with { Psyche = needs.Psyche with { Personality = rules } });
    }

    private static int[] Traits(Personality p) => [.. Enumerable.Range(0, 10).Select(i => TraitDrift.TraitOf(p, i))];

    private static readonly PersonalityRules NoDrift = Rules with { Maturation = [], LifeShifts = new Dictionary<LifeEventKind, TraitShift>(), ViolentHome = new() };

    [Fact]
    public void Traits_are_born_around_the_middle_with_the_declared_spread_and_inheritance_keeps_it()
    {
        var people = Enumerable.Range(0, 4000).Select(i => Personality.RollFrom(new WorldRngRegistry(1).StreamFor("p", i), Rules.BirthSpread)).ToList();
        for (int generation = 0; generation < 6; generation++)
        {
            var all = people.SelectMany(Traits).ToList();
            double mean = all.Average(), spread = Math.Sqrt(all.Average(t => (t - mean) * (t - mean)));
            Assert.InRange(mean, 49, 51);
            Assert.InRange(spread, Rules.BirthSpread - 1.5, Rules.BirthSpread + 1.5);
            var parents = people;
            int g = generation;
            people = [.. Enumerable.Range(0, parents.Count).Select(i => Personality.Inherit(parents[i], parents[(i * 7 + 1) % parents.Count],
                new WorldRngRegistry((ulong)g + 2).StreamFor("p", i), 0.7, Rules.BirthSpread))];
        }
    }

    [Fact]
    public void The_drift_round_trips_every_trait_and_gives_back_the_birth_personality()
    {
        var born = Personality.Create(50, 40, 60, 95, 3, 50, 70, 20, 10, 88).Value!;
        var (now, drift) = TraitDrift.Shift(born, 0, i => i % 2 == 0 ? 7 + i : -7 - i, 30);
        Assert.Equal(born, TraitDrift.NatureOf(now, drift));
        for (int i = 0; i < 10; i++) Assert.Equal(TraitDrift.TraitOf(now, i) - TraitDrift.TraitOf(born, i), TraitDrift.Of(drift, i));
        var (far, _) = TraitDrift.Shift(now, drift, _ => 100, 30);
        for (int i = 0; i < 10; i++) Assert.InRange(TraitDrift.TraitOf(far, i) - TraitDrift.TraitOf(born, i), 0, 30);
    }

    /// <summary>Cinco anos de vinte vilas: a mudança média de quem tem cada idade segue a curva declarada.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_mean_change_by_age_follows_the_declared_curve()
    {
        var ageing = Rules with { LifeShifts = new Dictionary<LifeEventKind, TraitShift>(), ViolentHome = new(), VentureOpened = new(), VentureFailed = new() };
        var people = ParallelSeeds.Map(1, 20, seed =>
        {
            var needs = ScenarioRunner.DefaultNeedsRules;
            var (world, clock) = ScenarioRunner.Create(seed, needsRules: needs with { Psyche = needs.Psyche with { Personality = ageing, ImprintPoints = 0 } });
            clock.Run(world, 5 * world.Calendar.HoursPerYear);
            return world.Npcs.Where(n => n.IsAlive).Select(n => (Age: n.AgeYears(world.CurrentDate), n.TraitDrift, n.Nature)).ToList();
        }).SelectMany(x => x).ToList();
        foreach (var (from, to) in new[] { (12, 17), (20, 29), (30, 39), (40, 54), (55, 75) })
        {
            // quem nasceu na ponta da escala não tem para onde ir: fica fora da média
            for (int trait = 0; trait < 10; trait++)
            {
                var band = people.Where(p => p.Age >= from && p.Age <= to && TraitDrift.TraitOf(p.Nature, trait) is > 30 and < 70).ToList();
                Assert.True(band.Count > 100, $"{from}–{to}: só {band.Count}");
                double expected = band.Average(p => ageing.MeanShiftAt(trait, p.Age)), actual = band.Average(p => TraitDrift.Of(p.TraitDrift, trait));
                Assert.True(Math.Abs(expected - actual) <= 1.25, $"traço {trait}, {from}–{to} anos: {actual:F2} contra {expected:F2}");
            }
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void With_the_drift_off_every_trait_stays_as_born_except_the_stability_mark()
    {
        var (world, clock) = Village(4, NoDrift with { VentureOpened = new(), VentureFailed = new() });
        var born = world.Npcs.ToDictionary(n => n.Id, n => n.Personality);
        clock.Run(world, 3 * world.Calendar.HoursPerYear);
        foreach (var npc in world.Npcs.Where(n => born.ContainsKey(n.Id) && n.AgeYears(world.CurrentDate) >= 25))
        {
            Assert.Equal(0UL, npc.TraitDrift);
            Assert.Equal(born[npc.Id] with { EmotionalStability = 0 }, npc.Personality with { EmotionalStability = 0 });
        }
    }

    /// <summary>As mesmas pessoas da mesma vila, com e sem apanhar, passar fome, ser punidas e falir: os traços terminam na direção prevista.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void A_hard_life_ends_with_different_traits_than_a_quiet_one()
    {
        (int Trait, int Direction)[] expected = [(0, -1), (1, -1), (3, -1), (4, -1), (5, -1), (6, -1), (7, -1), (9, 1)];
        var lives = ParallelSeeds.Map(1, 20, seed => (Hard: Live(seed, true), Quiet: Live(seed, false)));
        foreach (var (trait, direction) in expected)
        {
            int ok = lives.Count(l => direction * (l.Hard[trait] - l.Quiet[trait]) > 0);
            Assert.True(ok >= 18, $"traço {trait}: {ok}/20 — {string.Join(" ", lives.Select(l => $"{l.Hard[trait] - l.Quiet[trait]:F1}"))}");
        }

        static double[] Live(ulong seed, bool hard)
        {
            var (world, clock) = Village(seed, Rules);
            clock.Run(world, 30 * world.Calendar.HoursPerDay);
            var chosen = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 20 and < 50).OrderBy(n => n.Id.Value).Take(10).ToList();
            var ctx = new TickContext(world, world.Rng, world.Scheduler);
            for (int month = 0; month < 12; month++)
            {
                if (hard)
                    foreach (var npc in chosen.Where(n => n.IsAlive))
                    {
                        long now = world.CurrentDate.TotalHours;
                        if (month % 4 == 0) PsycheMechanic.Experience(world, npc, LifeEventKind.Violence, 0, now);
                        if (month % 4 == 1) PsycheMechanic.Experience(world, npc, LifeEventKind.Famine, 0, now);
                        if (month % 4 == 2) PsycheMechanic.Experience(world, npc, LifeEventKind.Punished, 0, now);
                        if (month == 3) ctx.LogEvent(WorldEventKind.WorkplaceBankrupt, $"0|{npc.Id.Value}|0|0|0|0|0", sourceSystem: "test");
                    }
                clock.Run(world, world.Calendar.HoursPerMonth);
            }
            return [.. Enumerable.Range(0, 10).Select(i => chosen.Average(n => (double)TraitDrift.TraitOf(n.Personality, i)))];
        }
    }

    [Fact]
    public void Children_inherit_the_birth_personality_and_not_what_life_did()
    {
        var (world, _) = Village(2, Rules);
        var parent = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 60 && n.TraitDrift != 0);
        var born = parent.Nature;
        Assert.NotEqual(born, parent.Personality);
        PsycheMechanic.Experience(world, parent, LifeEventKind.Violence, 0, world.CurrentDate.TotalHours);
        for (int i = 0; i < 10; i++)
            if (TraitDrift.TraitOf(parent.Personality, i) is > 0 and < 100) Assert.Equal(TraitDrift.TraitOf(born, i), TraitDrift.TraitOf(parent.Nature, i));
    }

    /// <summary>Quem nasce em cinco anos de vinte vilas tem os mesmos traços, em média e em desvio, com a mudança pela vida ligada e desligada.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Newborns_are_drawn_alike_with_the_drift_on_and_off()
    {
        var (on, off) = (Newborns(Rules), Newborns(NoDrift));
        Assert.True(on.Count > 1000 && off.Count > 1000, $"poucos nascidos: {on.Count / 10} e {off.Count / 10}");
        double Mean(List<int> x) => x.Average();
        double Spread(List<int> x) => Math.Sqrt(x.Average(v => (v - Mean(x)) * (v - Mean(x))));
        double error = Rules.BirthSpread * Math.Sqrt(1.0 / on.Count + 1.0 / off.Count);
        Assert.True(Math.Abs(Mean(on) - Mean(off)) <= 3 * error, $"média {Mean(on):F2} contra {Mean(off):F2} (erro {error:F2})");
        Assert.True(Math.Abs(Spread(on) - Spread(off)) <= 3 * error, $"desvio {Spread(on):F2} contra {Spread(off):F2} (erro {error:F2})");

        static List<int> Newborns(PersonalityRules rules) => ParallelSeeds.Map(1, 20, seed =>
        {
            var (world, clock) = Village(seed, rules);
            var founders = world.Npcs.Select(n => n.Id).ToHashSet();
            clock.Run(world, 5 * world.Calendar.HoursPerYear);
            return world.Npcs.Where(n => n.IsAlive && !founders.Contains(n.Id) && n.AgeYears(world.CurrentDate) < 5).SelectMany(n => Traits(n.Nature)).ToList();
        }).SelectMany(x => x).ToList();
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Turning_each_part_off_changes_the_world()
    {
        var arms = new Dictionary<string, PersonalityRules>
        {
            ["padrão"] = Rules,
            ["nascimento"] = Rules with { BirthSpread = 0 },
            ["maturação"] = Rules with { Maturation = [] },
            ["vida"] = Rules with { LifeShifts = new Dictionary<LifeEventKind, TraitShift>() },
            ["aprender"] = Rules with { ConscientiousLearning = 0 },
            ["vínculo"] = Rules with { LoyalBonds = 0 },
            ["treino"] = Rules with { AmbitiousTraining = 0 },
            ["passeio"] = Rules with { OpenStrolls = 0 },
            ["despensa"] = Rules with { CautiousPantry = 0 },
            ["farra"] = Rules with { ImpulsiveSplurge = false },
        };
        var worlds = ParallelSeeds.Map([.. Enumerable.Range(0, arms.Count).Select(i => (ulong)i)], i =>
        {
            var (world, clock) = Village(3, arms.ElementAt((int)i).Value);
            clock.Run(world, 200 * world.Calendar.HoursPerDay);
            var node = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
            node.Remove("NeedsRules"); // a própria regra está no snapshot: compara-se só o mundo
            return node.ToJsonString();
        });
        for (int i = 1; i < worlds.Length; i++) Assert.True(worlds[i] != worlds[0], $"desligar '{arms.ElementAt(i).Key}' não mudou o mundo");
    }

    /// <summary>Desligada, a vila é a de antes da #150.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void With_the_rule_off_the_world_has_the_hash_it_had_before_the_rule() =>
        Cognition.WorldWithout.MatchesBefore("personality", p => p with { Personality = PersonalityRules.Disabled }, p => p with { Personality = null });

    [Fact]
    public void Record_world_without_personality_when_explicitly_requested() =>
        Cognition.WorldWithout.RecordIfRequested("personality", p => p with { Personality = PersonalityRules.Disabled }, p => p with { Personality = null });

    /// <summary>Quem já vivia num mundo salvo antes da deriva guarda a personalidade que tinha.</summary>
    [Fact]
    public void A_world_saved_without_drift_opens_with_the_same_hash() =>
        Cognition.SavedWorld.OpensWithout((world, npc) =>
        {
            world.NeedsRules = world.NeedsRules with { Psyche = world.NeedsRules.Psyche with { Personality = PersonalityRules.Default } };
            npc.DriftPersonality(npc.Personality, 77);
        }, "NeedsRules.Psyche.Personality", "Npcs.0.TraitDrift");
}
