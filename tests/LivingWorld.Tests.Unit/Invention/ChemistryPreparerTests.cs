using System.Text.Json.Nodes;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Population.Body;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#936, #937, #1120: preparar custa horas e substância, o doente só chega a quem conhece, a prova pede bancada, o veneno pesa na
/// gestação e o corpo conduzido não usa nada sozinho.</summary>
public class ChemistryPreparerTests(ITestOutputHelper output)
{
    private const int Flux = 1;
    private static readonly Ingredient[] Dry = [new(5, 3), new(1, 1)]; // nenhuma precisa de água por perto
    private static readonly Ingredient[] Poison = [new(8, 1), new(10, 1)]; // tóxica, mas tolerada

    private static WorldState World(ChemistryRules? rules = null, ulong seed = 7)
    {
        var world = ChemistryTests.World(rules ?? new ChemistryRules(), seed);
        return world;
    }

    private static Npc Alone(WorldState world, double age = 30)
    {
        var npc = HormonesTests.Person(world, Sex.Female, age);
        HormonesTests.Home(world, npc);
        return npc;
    }

    private static void Tie(WorldState world, Npc from, Npc to, double affection)
    {
        foreach (var (a, b) in new[] { (from, to), (to, from) })
            world.GetOrCreateRelationship(new RelationshipKey(a.Id, b.Id), 0).CopyAxesFrom(Relationship.FromAxes(affection, affection, 0, 0, 0));
    }

    private static (Preparation Preparation, double Care, long From)? Treat(WorldState world, Npc sick) =>
        ChemistryInvention.Treat(world, HormonesTests.Ctx(world), sick, Flux);

    [Fact]
    public void Who_prepares_for_others_runs_out_of_free_hours_and_recovers_them_the_next_week()
    {
        var world = World();
        var healer = Alone(world);
        var p = ChemistryTests.Give(world, Flux, Dry, healer);
        int served = 0;
        for (int i = 0; i < 60; i++)
        {
            var sick = Alone(world);
            Tie(world, healer, sick, 90);
            if (Treat(world, sick) is not null) served++;
        }
        var ledger = world.Invention!.Chemistry!;
        long free = 7 * 60L * InventionSystem.FreeHours(world, healer, world.InventionRules!);
        output.WriteLine($"atendidos {served} de 60, {ledger.Preparers![healer.Id.Value].Minutes} de {free} minutos");
        Assert.InRange(served, 1, 59);
        Assert.InRange(ledger.Preparers[healer.Id.Value].Minutes, 1, free);
        Assert.True(world.InventionTally.Chemistry.NoHandsFree > 0);

        world.CurrentDate = world.CurrentDate.AddHours(8 * 24);
        var late = Alone(world);
        Tie(world, healer, late, 90);
        Assert.Equal(p.Id, Treat(world, late)!.Value.Preparation.Id);
    }

    [Fact]
    public void A_preparation_spends_the_doses_gathered_and_without_the_substance_nearby_there_is_none()
    {
        var world = World();
        var healer = Alone(world);
        ChemistryTests.Give(world, Flux, [new Ingredient(5, 2)], healer);
        var ledger = world.Invention!.Chemistry!;
        int Doses() => ledger.Preparers![healer.Id.Value].Stock.Sum(s => s.Doses);
        var seen = new List<int>();
        for (int i = 0; i < 3; i++)
        {
            var sick = Alone(world);
            Tie(world, healer, sick, 90);
            Assert.NotNull(Treat(world, sick));
            seen.Add(Doses());
        }
        Assert.Equal([1, 2, 0], seen); // colhe 3 e gasta 2; colhe 3 (tem 4) e gasta 2; gasta as 2 guardadas

        var dry = ChemistryTests.World(new ChemistryRules { Substances = [.. new ChemistryRules().Substances.Select(s => s with { NeedsWaterNearby = true })] }, keepWater: true);
        var far = Alone(dry);
        Assert.False(InventionSystem.NearWater(dry, far));
        ChemistryTests.Give(dry, Flux, Dry, far);
        Assert.Null(Treat(dry, far));
    }

    /// <summary>A curandeira desconhecida da mesma cidade não é procurada; a conhecida, e a que um amigo indica, sim.</summary>
    [Theory]
    [InlineData("desconhecida", false)]
    [InlineData("conhecida", true)]
    [InlineData("indicada", true)]
    [InlineData("indicada por quem mal conhece", false)]
    public void The_sick_reach_only_healers_they_know_or_are_sent_to(string how, bool reached)
    {
        var world = World();
        var (sick, healer, friend) = (Alone(world), Alone(world), Alone(world));
        ChemistryTests.Give(world, Flux, Dry, healer);
        sick.CreditWallet(new Money(100_000));
        if (how == "conhecida") Tie(world, sick, healer, 10);
        if (how.StartsWith("indicada", StringComparison.Ordinal)) { Tie(world, friend, healer, 10); Tie(world, sick, friend, how == "indicada" ? 90 : 5); }
        Assert.Equal(reached, Treat(world, sick) is not null);
        Assert.Equal(reached, healer.Wallet.Amount > 0);
    }

    [Fact]
    public void The_proof_opens_a_bench_with_a_place_for_each_harvest_and_only_ends_with_the_work_done()
    {
        var world = World(new ChemistryRules { BaseAttemptChancePm = 1000, JudgmentNoisePm = 0, IllusionPm = 0, VariantsPerAttempt = 60, FrustrationKeepPm = 1000 });
        world.UseInvention(world.InventionRules! with { PrototypeNeedsPresence = true });
        var seeker = Alone(world);
        (world.Invention!.Chemistry ??= new ChemistryLedger()).PutMind(new ChemistryMind(seeker.Id.Value, Flux, 5000));
        new WorldClock([new InventionSystem()]).Run(world, 3 * ScenarioRunner.DefaultCalendar.HoursPerMonth);

        var work = PrototypeBench.Of(world, seeker);
        Assert.NotNull(work);
        Assert.Equal("montar", work!.Steps[^1].Task);
        Assert.Contains(work.Steps, s => s is { Task: "colher", Indoors: false });
        Assert.Empty(world.Invention.Chemistry.Known); // sem ninguém na bancada, três meses não provam nada
        Assert.NotEqual(0, InventionSystem.Conclude(world, HormonesTests.Ctx(world), seeker, work.Payload));
        Assert.Single(world.Invention.Chemistry.Known);
    }

    // --- a gestação ---

    private static Npc Pregnant(WorldState world, Npc? healer = null)
    {
        var mother = HormonesTests.Person(world, Sex.Female, 27);
        var father = HormonesTests.Person(world, Sex.Male, 30);
        if (healer is null) HormonesTests.Home(world, mother, father); else HormonesTests.Home(world, mother, father, healer);
        HormonesTests.Wed(mother, father);
        var natality = new NatalitySystem();
        for (int i = 0; i < 60 && mother.Reproduction?.Pregnancy is null; i++)
        {
            natality.Tick(world, HormonesTests.Ctx(world));
            world.CurrentDate = world.CurrentDate.AddHours(ScenarioRunner.DefaultCalendar.HoursPerMonth);
        }
        Assert.NotNull(mother.Reproduction?.Pregnancy);
        return mother;
    }

    [Fact]
    public void Poison_costs_pregnancies_and_newborn_health_and_the_same_dose_without_poison_costs_none()
    {
        int worse = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            (int Lost, int Harm) Run(Ingredient[] mix)
            {
                var world = World(new ChemistryRules { PoisonDeathPpm = 0 }, seed);
                var mothers = Enumerable.Range(0, 30).Select(_ => Pregnant(world)).ToList();
                var p = Preparation.Create(Flux, mix, 1, 0, 0);
                foreach (var mother in mothers)
                    if (mother.Reproduction!.Pregnancy is not null) ChemistryInvention.SideEffects(world, HormonesTests.Ctx(world), mother, p);
                return ((int)world.InventionTally.Chemistry.GestationsLost, mothers.Sum(m => m.Reproduction!.Pregnancy?.PoisonHarm ?? 0));
            }
            var (toxic, safe) = (Run(Poison), Run(Dry));
            Assert.Equal((0, 0), safe);
            if (toxic.Lost > safe.Lost && toxic.Harm > safe.Harm) worse++;
        }
        output.WriteLine($"pares com mais perda e mais mal: {worse} de 20");
        Assert.True(worse >= 18);
    }

    [Fact]
    public void A_pregnancy_lost_to_poison_never_gives_birth_later_and_weighs_against_the_preparation()
    {
        var world = World(new ChemistryRules { PoisonDeathPpm = 0, HealthLossMilliPerPm = 0, GestationLossPpmPerPm = 1_000_000 });
        var healer = HormonesTests.Person(world, Sex.Female, 50);
        var mother = Pregnant(world, healer);
        var p = ChemistryTests.Give(world, Flux, Poison, healer);
        var sink = new HormonesTests.Sink();
        ChemistryInvention.SideEffects(world, HormonesTests.Ctx(world, sink), mother, p);

        Assert.Null(mother.Reproduction!.Pregnancy);
        Assert.Null(mother.PregnantUntil);
        Assert.Single(sink.Events, e => e.Kind == WorldEventKind.StillBirth);
        Assert.DoesNotContain(world.PendingEvents, e => NatalitySystem.IsPregnancyOf(e, mother.Id)); // nem para fazer nascer a gestação seguinte antes da hora
        Assert.True(Assert.Single(world.Invention!.Chemistry!.Known).HarmPm > 0);
        int people = world.Npcs.Count;
        mother.SetReproduction(mother.Reproduction with { InfecundUntilTick = long.MaxValue });
        new WorldClock([new NatalitySystem()], sink: sink).Run(world, 400 * 24);
        Assert.Equal(people, world.Npcs.Count); // o aviso do parto que já não existe não faz nascer ninguém
    }

    [Fact]
    public void The_newborn_of_a_poisoned_pregnancy_is_born_weaker()
    {
        int Born(Ingredient[] mix)
        {
            var world = World(new ChemistryRules { PoisonDeathPpm = 0, GestationLossPpmPerPm = 0 });
            var mother = Pregnant(world);
            ChemistryInvention.SideEffects(world, HormonesTests.Ctx(world), mother, Preparation.Create(Flux, mix, 1, 0, 0));
            for (int day = 0; day < 400; day++)
            {
                new WorldClock([new NatalitySystem()]).Run(world, 24);
                if (world.Npcs.FirstOrDefault(n => n.MotherId == mother.Id) is { } child) return child.Health;
            }
            return -1;
        }
        int safe = Born(Dry), harmed = Born(Poison);
        Assert.True(harmed > 0 && harmed < safe, $"{harmed} contra {safe}");
    }

    // --- o corpo conduzido e a borda ---

    [Fact]
    public void Someone_who_starts_being_conducted_stops_using_and_paying_on_their_own()
    {
        var world = World(new ChemistryRules { DropChancePm = 0 });
        var woman = Alone(world);
        var p = ChemistryTests.Give(world, ChemistryRules.Fertility, [new Ingredient(3, 3)], woman);
        world.Invention!.Chemistry!.PutUser(new PreparationUse(woman.Id.Value, p.Id, 0, 1000));
        Assert.True(woman.Incarnate("jogador").IsSuccess);
        new WorldClock([new InventionSystem()]).Run(world, ScenarioRunner.DefaultCalendar.HoursPerMonth);
        Assert.Empty(world.Invention.Chemistry.Users);
    }

    [Fact]
    public void Default_targets_follow_the_disease_and_never_treat_another_one_with_its_number()
    {
        var other = DiseasePresets.PreIndustrial with { Diseases = [new DiseaseProfile(1, 0.1, 0.1, 5, 5) { Name = "tremor", Route = DiseaseRoute.Contact }] };
        var elsewhere = ChemistryScenarioBlock.ReadBlock(new JsonObject(), other).Value!;
        Assert.Equal([ChemistryRules.Fertility], elsewhere.Targets.Select(t => t.Id)); // nem o tremor, nem a doença que nascer com um número livre, ganha o remédio de outra

        var swapped = DiseasePresets.PreIndustrial with
        {
            Diseases = [other.Diseases[0], new DiseaseProfile(9, 0.1, 0.1, 5, 5) { Name = "diarreia", Route = DiseaseRoute.WaterFood }],
        };
        var moved = ChemistryScenarioBlock.ReadBlock(new JsonObject(), swapped).Value!;
        Assert.Null(moved.Target(1));
        Assert.Equal(new ChemistryRules().Target(1)!.WeightsPm, moved.Target(9)!.WeightsPm); // o alvo vai com a doença

        var usual = ChemistryScenarioBlock.ReadBlock(new JsonObject(), DiseasePresets.PreIndustrial).Value!;
        Assert.Equal(new ChemistryRules().Targets.Select(t => t.Id), usual.Targets.Select(t => t.Id));
        var written = JsonNode.Parse("""{"Targets":[{"Id":1,"WeightsPm":[0,1000,0,0,0],"MaxEfficacyPm":300}]}""");
        Assert.True(ChemistryScenarioBlock.ReadBlock(written, other).IsSuccess);
    }
}
