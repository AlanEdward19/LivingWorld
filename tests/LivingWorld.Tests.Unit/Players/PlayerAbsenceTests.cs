using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>AD-196 (Fase 25, #63): o sumiço do jogador é o sumiço de qualquer NPC, dói na medida do vínculo, e a vaga reaberta
/// é ocupada.</summary>
public class PlayerAbsenceTests
{
    internal sealed class AllEvents : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    internal sealed record Arm(WorldState World, WorldClock Clock, AllEvents Sink, TickContext Ctx);

    internal static Arm Village(ulong seed, PlayerRules? rules = null, int initialPopulation = ScenarioRunner.DefaultInitialPopulation,
        IReadOnlyList<ISimulationSystem>? systems = null, LivingWorld.Domain.Extraordinary.ExtraordinaryScenarioData? extraordinary = null)
    {
        var (world, _) = ScenarioRunner.Create(seed, initialPopulation: initialPopulation, extraordinary: extraordinary);
        world.UsePlayers(rules);
        var sink = new AllEvents();
        var clock = new WorldClock(systems ?? ScenarioRunner.DefaultSystems(extraordinary: extraordinary), sink: sink);
        clock.Run(world, 96); // contratações acontecem nos primeiros dias
        sink.Events.Clear();
        return new Arm(world, clock, sink, new TickContext(world, world.Rng, world.Scheduler, sink));
    }

    internal static Npc Pick(WorldState world) =>
        world.Npcs.First(n => n.IsAlive && n.Employer is not null && n.Household is not null
            && world.FindHousehold(n.Household!.Value)!.Members.Count >= 3
            && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Adult);

    /// <summary>Põe <paramref name="who"/> junto de <paramref name="to"/>: a mesma célula e, se o outro está dentro de um prédio, o mesmo
    /// cômodo (#214: com a casa em metros, o corpo que ficou no cômodo da própria casa fica a metros de quem está na outra).</summary>
    internal static void Beside(Npc who, Npc to, long tick)
    {
        who.MoveTo(to.CurrentLocation, tick);
        if (to.Interior is { } at) who.EnterBuilding(at.Building, at.Floor, at.LocalCell);
        else who.ExitBuilding(); // #722: junto de quem está na rua, sai do cômodo em que estava
        if (to.Fine is { } fine) who.SetFine(fine); // quem já tem o passo fino (o corpo do jogador): ao lado dele
    }

    /// <summary>Hash canônico ano a ano por <paramref name="years"/> anos.</summary>
    private static List<string> Yearly(Arm arm, int years)
    {
        var hashes = new List<string> { WorldSnapshot.CanonicalHash(arm.World) };
        for (int y = 0; y < years; y++)
        {
            arm.Clock.Run(arm.World, arm.World.Calendar.HoursPerYear);
            hashes.Add(WorldSnapshot.CanonicalHash(arm.World));
        }
        return hashes;
    }

    private static (List<string> Engine, List<string> Player) OfflinePair(ulong seed, PlayerRules? rules, int years)
    {
        var engine = Village(seed, rules);
        Disappearance.Apply(engine.World, engine.Ctx, Pick(engine.World)); // o motor conduz X e X some em T

        var player = Village(seed, rules);
        var npc = Pick(player.World);
        Assert.True(PlayerCommands.Incarnate(player.World, player.Ctx, npc.Id, "alan").IsSuccess);
        Assert.True(PlayerCommands.Logout(player.World, player.Ctx, "alan").IsSuccess); // o jogador encarna X e sai em T

        return (Yearly(engine, years), Yearly(player, years));
    }

    /// <summary>#63 (AD-366): o que os outros guardam de <paramref name="gone"/> no instante do sumiço: as lembranças (canônicas e
    /// voláteis) e a psique de cada um, os eventos e o que ficou agendado para a procura e o abandono.</summary>
    private static string Reaction(Arm arm, Npc gone)
    {
        var w = arm.World;
        var json = LivingWorld.Simulation.Core.WorldSnapshot.SnapshotJsonOptions;
        var others = w.Npcs.Where(n => n.Id != gone.Id).OrderBy(n => n.Id.Value)
            .Select(n => System.Text.Json.JsonSerializer.Serialize(n.Psyche, json));
        var memories = w.CanonicalMemories.Concat(w.VolatileMemories).Where(m => m.Participants.Contains(gone.Id))
            .Select(m => $"{m.OwnerId.Value}|{m.Content}|{m.Importance}");
        var events = arm.Sink.Events.Where(e => e.Kind is not WorldEventKind.Fired).Select(e => $"{e.Kind}|{e.Payload}");
        var scheduled = w.Scheduler.Snapshot().Where(e => e.SystemName == PlayerSearchSystem.SystemName)
            .Select(e => $"{e.TargetTick}|{e.Payload}");
        return string.Join('\n', others.Concat(memories).Concat(events).Concat(scheduled));
    }

    /// <summary>#63 (AD-366): o critério de antes ("o motor conduz X e X some" igual byte a byte a "o jogador sai") contradiz a
    /// decisão do dono (o personagem próprio sai do mundo, congelado, e a pessoa possuída retoma a vida). Reescrito: no instante em que
    /// o jogador sai do personagem próprio, a reação dos outros (lembranças, psique, eventos, procura e abandono agendados) é byte a
    /// byte a do sumiço do motor; o mundo dele não (ele não vive fora, o do motor vive).</summary>
    [Fact]
    public void Leaving_with_the_own_character_gives_the_others_the_reaction_of_a_disappearance_byte_for_byte()
    {
        var engine = Village(11);
        var x = Pick(engine.World);
        Disappearance.Apply(engine.World, engine.Ctx, x);

        var player = Village(11);
        var own = Pick(player.World);
        own.MarkPlayerCharacter("alan");
        Assert.True(PlayerCommands.Incarnate(player.World, player.Ctx, own.Id, "alan").IsSuccess);
        Assert.True(PlayerCommands.Logout(player.World, player.Ctx, "alan").IsSuccess);

        Assert.True(own.IsAway);
        Assert.False(x.IsAway);
        Assert.Equal(Reaction(engine, x), Reaction(player, own));
    }

    [Fact]
    public void With_AD196_off_the_incarnation_is_a_world_fact_and_the_two_arms_part()
    {
        var (engine, player) = OfflinePair(11, PlayerRules.Off, years: 0);
        Assert.NotEqual(engine[0], player[0]);
    }

    [Fact]
    public void With_AD196_off_the_disappearance_leaves_no_psyche_mark_and_the_return_no_reunion()
    {
        int Marks(PlayerRules? rules)
        {
            var arm = Village(4, rules);
            var npc = Pick(arm.World);
            if (rules is not { Enabled: false }) npc.MarkPlayerCharacter("alan"); // #63: o personagem próprio sai do mundo; o possuído só retoma a vida
            Assert.True(PlayerCommands.Incarnate(arm.World, arm.Ctx, npc.Id, "alan").IsSuccess);
            Assert.True(PlayerCommands.Logout(arm.World, arm.Ctx, "alan").IsSuccess);
            Assert.True(PlayerCommands.Incarnate(arm.World, arm.Ctx, npc.Id, "alan").IsSuccess); // volta logo
            return arm.World.Npcs.Sum(n => n.Psyche?.Memories.Count(m => m.Other == npc.Id.Value
                && m.Kind is LifeEventKind.KinDisappeared or LifeEventKind.Reunited) ?? 0)
                + arm.Sink.Events.Count(e => e.Kind == WorldEventKind.Returned);
        }

        Assert.Equal(0, Marks(PlayerRules.Off));
        Assert.True(Marks(null) > 0);
    }

    /// <summary>Reação de quem ficou: dias de procura do que mais procurou, saliência da lembrança do sumiço na psique e a
    /// retirada do trabalho pelo luto (a rotina), somadas sobre a família.</summary>
    private static (int SearchDays, int Salience, double Withdrawal) Reaction(ulong seed, double bond)
    {
        var arm = Village(seed);
        var w = arm.World;
        var npc = Pick(w);
        var family = w.FindHousehold(npc.Household!.Value)!.Members.Where(m => m != npc.Id).Select(m => w.FindNpc(m)!).ToList();
        long now = w.CurrentDate.TotalHours;
        foreach (var relative in family)
            w.GetOrCreateRelationship(new RelationshipKey(relative.Id, npc.Id), now).CopyAxesFrom(Relationship.FromAxes(bond, bond, 50, 0, now));
        npc.CreditWallet(new Money(5000));

        Disappearance.Apply(w, arm.Ctx, npc);
        var elsewhere = new LivingWorld.Domain.Cities.City(
            w.NextCityId(), new LivingWorld.Domain.Geography.CellCoord(7, 7), 0, null, LivingWorld.Domain.Cities.AggregatePopulationPool.Empty);
        w.AddCity(elsewhere);
        npc.JoinCity(elsewhere.Id); // foi embora: ninguém o acha, cada um procura até onde o vínculo o leva

        arm.Clock.Run(w, 7 * w.Calendar.HoursPerDay);
        long week = w.CurrentDate.TotalHours;
        double withdrawal = family.Where(f => f.IsAlive).Sum(f => PsycheMechanic.WorkWithdrawal(w, f, week));
        int salience = family.Sum(f => f.Psyche?.Memories.Where(m => m.Kind == LifeEventKind.KinDisappeared && m.Other == npc.Id.Value)
            .Sum(m => m.Salience) ?? 0);
        arm.Clock.Run(w, 40 * w.Calendar.HoursPerDay);
        int days = w.CanonicalMemories.Concat(w.VolatileMemories)
            .Where(m => m.Participants.Contains(npc.Id) && m.Content.Contains("deixou de procurar", StringComparison.Ordinal))
            .Select(m => int.Parse(m.Content[(m.Content.LastIndexOf("depois de ", StringComparison.Ordinal) + 10)..].Split(' ')[0]))
            .DefaultIfEmpty(0).Max();
        return (days, salience, withdrawal);
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void The_disappearance_hurts_in_the_measure_of_the_bond_in_at_least_18_of_20_seeds()
    {
        int wins = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var weak = Reaction(seed, bond: 30);
            var strong = Reaction(seed, bond: 95);
            if (strong.SearchDays > weak.SearchDays && strong.Salience > weak.Salience && strong.Withdrawal > weak.Withdrawal) wins++;
        }

        Assert.True(wins >= 18, $"vínculo forte reagiu mais em {wins}/20 seeds");
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void The_reopened_job_is_filled_by_someone_else()
    {
        int filled = 0, tried = 0;
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var arm = Village(seed);
            var npc = Pick(arm.World);
            var workplace = arm.World.FindWorkplace(npc.Employer!.Value)!;
            npc.MarkPlayerCharacter("alan"); // #63: quem sai do mundo larga a vaga
            Assert.True(PlayerCommands.Incarnate(arm.World, arm.Ctx, npc.Id, "alan").IsSuccess);
            Assert.True(PlayerCommands.Logout(arm.World, arm.Ctx, "alan").IsSuccess);
            tried++;
            arm.Clock.Run(arm.World, arm.World.Calendar.HoursPerYear);
            if (arm.Sink.Events.Any(e => e.Kind == WorldEventKind.Hired && e.Payload.EndsWith($"|{workplace.Id.Value}", StringComparison.Ordinal)
                    && !e.Payload.StartsWith($"{npc.Id.Value}|", StringComparison.Ordinal)))
                filled++;
        }

        Assert.True(filled * 10 >= tried * 8, $"vaga reaberta ocupada em {filled}/{tried} seeds");
    }
}
