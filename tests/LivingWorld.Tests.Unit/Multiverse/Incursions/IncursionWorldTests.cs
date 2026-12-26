using System.Text.Json.Nodes;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Mining;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Multiverse.Incursions;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Unit.Economy.Mining;

namespace LivingWorld.Tests.Unit.Multiverse.Incursions;

/// <summary>#691: a incursão vista de um mundo só: quem a causa, o que o povo sente e faz, o que cai, e o que não muda sem ela.</summary>
public class IncursionWorldTests
{
    private const long DayMs = 24L * WorldMillis.PerHour;
    private const string Power = "power.fronteira";
    private const int Key = 90, Seal = 91, Beacon = 90;

    private sealed class Log : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    /// <summary>As causas do exemplo do repositório, com quem as tem usando-as no primeiro dia, ou nunca.</summary>
    private static IncursionRules Rules(bool eager = false) => IncursionRules.Default with
    {
        Causes = [.. IncursionRules.Default.Causes.Select(c => c.Kind == IncursionCauseKind.Being ? c with { UsePerYear = eager ? 360 : 0 } : c),
            new() { Id = "chave", Name = "A chave", Kind = IncursionCauseKind.Artifact, ResourceId = Key, Force = 0.5, WearPerDay = 0.002, UsePerYear = eager ? 360 : 0 },
            new() { Id = "farol", Name = "O farol", Kind = IncursionCauseKind.Machine, BuildingTypeId = Beacon, Force = 0.8, WearPerDay = 0.004, UsePerYear = eager ? 360 : 0 }],
        Relief = new() { Remedies = [new(Seal, 0.35)] },
    };

    private static (WorldState World, WorldClock Clock, Log Log) Village(IncursionRules? rules, int people = 40, ulong seed = 7, string? effect = null, bool multiverse = true, bool cargo = false)
    {
        var log = new Log();
        var powers = effect is null ? null : new ExtraordinaryScenarioData(true, [new PowerDescriptor(Power, "test", [effect], "Active", [], "Guaranteed", [], [], [], [])]);
        var (world, _) = ScenarioRunner.Create(seed, initialPopulation: people, historyRules: HistoryRules.Default, extraordinary: powers,
            inventionRules: cargo ? new LivingWorld.Domain.Invention.CargoRules().ApplyTo(ScenarioRunner.DefaultInventionRules) : null);
        if (multiverse) world.UseMultiverse(new MultiverseRules { Incursions = rules });
        return (world, new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: powers), sink: log), log);
    }

    private static void Days(WorldState world, WorldClock clock, int days)
    {
        for (int h = 0; h < days * 24; h++) clock.Tick(world);
    }

    private static TickContext Context(WorldState world, IWorldEventSink? sink = null) => new(world, world.Rng, world.Scheduler, sink);

    private static Npc Adult(WorldState world, int skip = 0) => world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is > 20 and < 60).Skip(skip).First();

    private static void Give(WorldState world, Npc npc) =>
        world.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(npc.Id, [Power], true, "active", new ExtraordinaryAppearanceState(1, "", ""), null, 1));

    /// <summary>O que o hospedeiro faz quando a incursão começa.</summary>
    private static WorldIncursion Collide(WorldState world, IncursionRules rules, string cause = "ordem", Npc? by = null)
    {
        var rift = new WorldIncursion("incursion-1", cause, rules.CauseOf(cause)!.Name, 4242, "O outro mundo", world.CurrentDate.TotalMilliseconds,
            IncursionReaction.SpotFor(world, "incursion-1"), rules.Stages, CauseHere: by is not null, CauseNpc: by?.Id);
        world.TouchMultiverse().Reflect(rift);
        return rift;
    }

    private static List<IncursionDeed> Deeds(WorldState world, IncursionDeedKind kind) => [.. (world.Multiverse!.Deeds ?? []).Where(d => d.Kind == kind)];

    // --- causas e gatilhos ---

    [Fact]
    public void Being_with_the_power_tears_the_boundary_on_their_own_and_the_deed_names_them()
    {
        var (world, clock, _) = Village(Rules(eager: true), effect: "multiverse.tear:60");
        var being = Adult(world);
        Give(world, being);
        Days(world, clock, 8);
        var deed = Deeds(world, IncursionDeedKind.Tear).First();
        Assert.Equal((being.Id, "rasgador", 0.6), (deed.Npc!.Value, deed.CauseId, deed.Amount));
    }

    [Fact]
    public void Power_used_by_order_or_by_the_player_tears_and_closes_the_boundary()
    {
        var (world, _, _) = Village(Rules(), effect: "multiverse.tear:60");
        var npc = Adult(world);
        Assert.False(IncursionActs.Tear(world, Context(world), npc).IsSuccess); // sem poder nem artefato
        Give(world, npc);
        Assert.True(IncursionActs.Tear(world, Context(world), npc).Value);
        Assert.Equal((0.6, "rasgador"), (Deeds(world, IncursionDeedKind.Tear).Single().Amount, Deeds(world, IncursionDeedKind.Tear).Single().CauseId));

        var (healer, _, _) = Village(Rules(), effect: "multiverse.mend:25");
        var hand = Adult(healer);
        Give(healer, hand);
        Assert.False(ExtraordinaryInvocationEngine.InvokeAuthored(healer, Context(healer), hand.Id, Power, hand.Id).IsSuccess); // sem fenda, nada a fechar
        Collide(healer, Rules());
        Assert.True(IncursionActs.Mend(healer, Context(healer), hand).IsSuccess);
        Assert.Equal((0.25, "incursion-1"), (Deeds(healer, IncursionDeedKind.Mend).Single().Amount, Deeds(healer, IncursionDeedKind.Mend).Single().IncursionId));
    }

    /// <summary>#695: quem joga rasga e costura no mundo: o que leva nas mãos aparece no que o corpo pode fazer, só quando serve, e fazer é o ato de qualquer pessoa.</summary>
    [Fact]
    public void What_is_in_the_hands_is_offered_to_tear_and_then_to_mend()
    {
        var (world, _, _) = Village(Rules());
        var me = Adult(world);
        InteractionOffer? Rift() => PlayerInteractions.Offers(world, me).SingleOrDefault(o => o.Kind == PlayerInteractions.RiftKind);
        Hands.Take(world, me);
        Assert.Null(Rift());
        Assert.True(Hands.PickUp(world, me, new ResourceType(Seal), 1, 1).IsSuccess);
        Assert.Null(Rift()); // sem fenda, o remédio não tem o que fechar
        Hands.Take(world, me);
        Assert.True(Hands.PickUp(world, me, new ResourceType(Key), 1, 1).IsSuccess);
        Assert.Equal((Key, "tear"), ((int)Rift()!.Id, Rift()!.Verbs.Single()));
        Assert.True(PlayerInteractions.Interact(world, Context(world), me, PlayerInteractions.RiftKind, Key, "tear").IsSuccess);
        Assert.Equal((0.5, me.Id), (Deeds(world, IncursionDeedKind.Tear).Single().Amount, Deeds(world, IncursionDeedKind.Tear).Single().Npc!.Value));

        Collide(world, Rules(), "chave", me);
        Assert.Null(Rift()); // já há uma fenda: a chave não rasga outra
        Hands.Take(world, me);
        Assert.True(Hands.PickUp(world, me, new ResourceType(Seal), 1, 1).IsSuccess);
        Assert.Equal((Seal, "mend"), ((int)Rift()!.Id, Rift()!.Verbs.Single()));
        Assert.True(PlayerInteractions.Interact(world, Context(world), me, PlayerInteractions.RiftKind, Seal, "mend").IsSuccess);
        Assert.Equal((0.35, 0L), (Deeds(world, IncursionDeedKind.Mend).Single().Amount, Hands.Of(world, me).Quantity));
        Assert.False(PlayerInteractions.Interact(world, Context(world), me, PlayerInteractions.RiftKind, Seal, "mend").IsSuccess);
    }

    /// <summary>O que está nas mãos vale igual com a carga no corpo (<paramref name="cargo"/> desligado) e com ela no inventário (#176).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Artifact_wears_the_boundary_while_carried_and_the_remedy_is_spent_on_it(bool cargo)
    {
        var (world, _, _) = Village(Rules(), cargo: cargo);
        var bearer = Adult(world);
        Hands.Take(world, bearer);
        Assert.True(Hands.PickUp(world, bearer, new ResourceType(Key), 1, 1).IsSuccess);
        Assert.Equal(!cargo, bearer.IsCarrying);
        new IncursionSystem().Tick(world, Context(world));
        Assert.Equal((0.002, "chave"), (Deeds(world, IncursionDeedKind.Wear).Single().Amount, Deeds(world, IncursionDeedKind.Wear).Single().CauseId));
        Assert.True(IncursionActs.Tear(world, Context(world), bearer).Value);
        Assert.Equal((Key, 1L), Hands.Of(world, bearer)); // a chave continua na mão: é ela que sustenta a fenda

        var rift = Collide(world, Rules(), "chave", bearer);
        new IncursionSystem().Tick(world, Context(world));
        Assert.Empty(Deeds(world, IncursionDeedKind.CauseGone));
        Hands.Take(world, bearer); // largou a chave
        new IncursionSystem().Tick(world, Context(world));
        Assert.Equal(rift.Id, Deeds(world, IncursionDeedKind.CauseGone).Single().IncursionId);

        var healer = Adult(world, 1);
        Hands.Take(world, healer);
        Assert.True(Hands.PickUp(world, healer, new ResourceType(Seal), 2, 2).IsSuccess);
        long consumed = world.ResourceConsumed.GetValueOrDefault(new ResourceType(Seal));
        Assert.True(IncursionActs.Mend(world, Context(world), healer).IsSuccess);
        Assert.Equal((1L, consumed + 1), (Hands.Of(world, healer).Quantity, world.ResourceConsumed.GetValueOrDefault(new ResourceType(Seal))));
        Assert.Equal(0.35, Deeds(world, IncursionDeedKind.Mend).Single().Amount);
    }

    [Fact]
    public void Machine_wears_the_boundary_and_its_ruin_removes_the_cause()
    {
        var (world, _, _) = Village(Rules(eager: true));
        var beacon = new LivingWorld.Domain.Cities.Buildings.Building(new BuildingId(900_001), world.Cities[0].Id, buildingTypeId: Beacon, completedAtTick: 0);
        world.AddBuilding(beacon);
        for (int day = 0; day < 8 && Deeds(world, IncursionDeedKind.Tear).Count == 0; day++)
        {
            new IncursionSystem().Tick(world, Context(world));
            world.CurrentDate = world.CurrentDate.AddMilliseconds(DayMs);
        }
        Assert.Equal("farol", Deeds(world, IncursionDeedKind.Tear)[0].CauseId);
        Assert.All(Deeds(world, IncursionDeedKind.Wear), d => Assert.Equal((0.004, "farol"), (d.Amount, d.CauseId)));

        world.TouchMultiverse().Reflect(Collide(world, Rules(), "farol") with { CauseHere = true });
        world.RemoveBuilding(beacon);
        new IncursionSystem().Tick(world, Context(world));
        Assert.Single(Deeds(world, IncursionDeedKind.CauseGone));
    }

    [Fact]
    public void Traveler_beside_their_other_self_wears_the_boundary_and_their_death_breaks_the_link()
    {
        var (world, _, _) = Village(Rules());
        var (body, same) = (Adult(world), Adult(world, 1));
        world.TouchMultiverse().Arrived(new TravelerLink(body.Id, "c-1", 4242, same.Id, 0, same.Id));
        new IncursionSystem().Tick(world, Context(world));
        Assert.Equal((0.0005, "travessias"), (Deeds(world, IncursionDeedKind.Wear).Single().Amount, Deeds(world, IncursionDeedKind.Wear).Single().CauseId));

        LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(world, Context(world), body, WorldEventKind.Death, "teste");
        new IncursionSystem().Tick(world, Context(world));
        var broken = Deeds(world, IncursionDeedKind.Wear)[^1];
        Assert.Equal((0.25, "elo-partido", 4242UL), (broken.Amount, broken.CauseId, broken.AlsoSeed!.Value));
    }

    [Fact]
    public void Death_of_who_opened_it_removes_the_cause()
    {
        var (world, _, _) = Village(Rules(), effect: "multiverse.tear:60");
        var being = Adult(world);
        Give(world, being);
        Collide(world, Rules(), "rasgador", being);
        new IncursionSystem().Tick(world, Context(world));
        Assert.Empty(Deeds(world, IncursionDeedKind.CauseGone));
        LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(world, Context(world), being, WorldEventKind.Death, "teste");
        new IncursionSystem().Tick(world, Context(world));
        Assert.Single(Deeds(world, IncursionDeedKind.CauseGone));
        new IncursionSystem().Tick(world, Context(world));
        Assert.Single(Deeds(world, IncursionDeedKind.CauseGone)); // dito uma vez
    }

    // --- etapas e efeitos ---

    [Fact]
    [Trait("Speed", "Slow")]
    public void Stages_turn_on_their_dates_people_fear_remember_and_the_ground_breaks()
    {
        var rules = Rules();
        var (world, clock, log) = Village(rules, people: 60);
        Days(world, clock, 3);
        var rift = Collide(world, rules);
        long start = world.CurrentDate.TotalHours;
        Days(world, clock, 2);
        var grown = Adult(world);
        Assert.True(LivingWorld.Simulation.Cognition.PsycheMechanic.EmotionOf(world, grown, Emotion.Fear, world.CurrentDate.TotalHours) > 0);
        Assert.Contains(world.CanonicalMemories, m => m.Content.Contains("Outro mundo", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Events, e => e.Kind == WorldEventKind.HouseDestroyed && e.Payload.Contains("incursion", StringComparison.Ordinal)); // só o céu mudou

        Days(world, clock, 28);
        var told = log.Events.Where(e => e.Kind == WorldEventKind.IncursionStage).ToList();
        Assert.Equal(rules.Stages.Select(s => s.Id), told.Select(e => e.Payload.Split('|')[2]));
        Assert.Equal([0, 10, 20], told.Select(e => (e.Tick - start) / 24)); // o povo vê o céu mudar no mesmo dia em que ele muda
        Assert.All(told, e => Assert.Equal((rift.Id, "ordem"), (e.Payload.Split('|')[1], e.Payload.Split('|')[3])));
        Assert.Contains(log.Events, e => e.Kind == WorldEventKind.HouseDestroyed && e.SourceSystem == IncursionSystem.SystemName && e.CauseEventId is not null);
        Assert.NotEmpty(world.Multiverse!.Requests); // alguém foi levado pela fenda, com destino
        Assert.All(world.Multiverse.Requests, r => Assert.Equal((4242UL, rift.Id), (r.RiftTo!.Value, r.Source)));
    }

    /// <summary>Uma incursão começada às 10h vira de etapa às 10h: quem mora aqui reage nessa hora, não na meia-noite seguinte, e uma vez só.</summary>
    [Fact]
    public void Stage_that_turns_in_the_middle_of_the_day_is_felt_at_that_hour()
    {
        var rules = Rules() with { Stages = [.. IncursionRules.Default.Stages.Select(s => s with { Days = 1, Fall = 0, Burn = 0, CrossPerDay = 0 })] };
        var (world, clock, log) = Village(rules, people: 20);
        for (int h = 0; h < 34; h++) clock.Tick(world);
        Collide(world, rules);
        long start = world.CurrentDate.TotalHours;
        Assert.Equal(10, start % 24);
        for (int h = 0; h < 60; h++) clock.Tick(world);
        var told = log.Events.Where(e => e.Kind == WorldEventKind.IncursionStage).Select(e => e.Tick - start).ToList();
        Assert.Equal(3, told.Count);
        Assert.All(told.Select((at, i) => at - i * 24), late => Assert.InRange(late, 0, 1));
    }

    /// <summary>A colisão que espera o outro universo não derruba, queima nem leva mais do que a que acaba no prazo: só o céu e o raio ficam.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Waiting_past_the_deadline_ruins_nothing_more()
    {
        var rules = Rules() with { Stages = [.. IncursionRules.Default.Stages.Select(s => s with { Days = 2 })] };
        rules = rules with { Stages = [.. rules.Stages.SkipLast(1), rules.Stages[^1] with { Fall = 0.1, Burn = 0.05, CrossPerDay = 1 }] };
        var (world, clock, log) = Village(rules, people: 60);
        var rift = Collide(world, rules);
        Days(world, clock, 6);
        (int Houses, int Taken) Harm() => (log.Events.Count(e => e.Kind == WorldEventKind.HouseDestroyed && e.SourceSystem == IncursionSystem.SystemName), world.Multiverse!.Requests.Count);
        var onTime = Harm();
        Assert.True(onTime.Houses > 0 && onTime.Taken > 0, $"{onTime}");
        Days(world, clock, 30);
        Assert.Equal(onTime, Harm());
        Assert.Equal(rules.Stages[^1].Radius, IncursionActs.Ongoing(world)!.RadiusAt(world.CurrentDate.TotalMilliseconds, DayMs));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Fearful_people_leave_the_region_and_curious_ones_go_to_look()
    {
        var rules = Rules() with { Stages = [.. IncursionRules.Default.Stages.Select(s => s with { Fall = 0, Burn = 0, CrossPerDay = 0, Radius = 16 })] };
        HashSet<(int, NpcId)> afraid = []; // quem, e em que hora: a mesma gente nas mesmas horas é procurada no mundo sem a fenda (lá quase ninguém tem medo, e contar só os de lá compararia grupos de tamanhos diferentes)
        (int Inside, int Studied, string Doing) Tell(bool collide)
        {
            var (world, clock, _) = Village(rules, people: 60);
            Days(world, clock, 3);
            var rift = Collide(world, rules);
            if (!collide) world.TouchMultiverse().Reflect(rift with { EndMs = 0 });
            int inside = 0;
            var doing = new SortedDictionary<string, int>(StringComparer.Ordinal);
            for (int h = 0; h < 20 * 24; h++)
            {
                clock.Tick(world);
                if (world.CurrentDate.Hour is < 18 or > 21) continue;
                foreach (var n in world.Npcs.Where(n => n.IsAlive))
                {
                    if (collide && IncursionReaction.Courage(world, n, world.CurrentDate.TotalHours) < rules.Harm.FleeBelow) afraid.Add((h, n.Id));
                    if (!afraid.Contains((h, n.Id)) || !rift.Covers(n.CurrentLocation, 16)) continue;
                    inside++;
                    string what = $"{n.CurrentAction}{(n.Household is { } hh && world.FindHousehold(hh)?.Location == n.CurrentLocation ? " em casa" : "")}";
                    doing[what] = doing.GetValueOrDefault(what) + 1;
                }
            }
            return (inside, world.CanonicalMemories.Count(m => m.Content.StartsWith("Fui ver de perto", StringComparison.Ordinal)), string.Join(", ", doing));
        }
        var (with, without) = (Tell(true), Tell(false));
        Assert.True(with.Studied > 0 && without.Studied == 0, $"foram ver: {with.Studied} contra {without.Studied}");
        Assert.True(with.Inside < without.Inside, $"com medo, na região, de {afraid.Count} horas de gente: {with.Inside} ({with.Doing}) contra {without.Inside} ({without.Doing})");
    }

    /// <summary>O save do dia falhou com dois atos já contados, e quem abre o universo vive o dia com um só. Gravado esse dia, o segundo ato nunca existiu: o próximo ato real recebe o número dele, e conta.</summary>
    [Fact]
    public void An_act_only_the_lost_day_had_never_hides_the_next_real_one()
    {
        var (book, universe) = (new IncursionBook(), Guid.NewGuid());
        IncursionDeed Mend(long number, long atMs) => new(IncursionDeedKind.Mend, 0.01, atMs, IncursionId: "incursion-1", Npc: new NpcId(3), Number: number);
        var (fifth, lost, real) = (Mend(5, DayMs + 9 * WorldMillis.PerHour), Mend(6, DayMs + 15 * WorldMillis.PerHour), Mend(6, 2 * DayMs + 9 * WorldMillis.PerHour));
        book.Count(universe, fifth);
        book.Count(universe, lost);
        Assert.True(book.Counted(universe, fifth) && book.Counted(universe, lost)); // o mesmo dia, vivido igual
        Assert.False(book.Counted(universe, lost with { AtMs = lost.AtMs + 1 })); // vivido de outro jeito, já antes de gravar
        book.Saved(universe, new MultiverseState(new(), acts: 5), 2 * DayMs, DayMs);
        Assert.Null(book.Unsaved);
        Assert.False(book.Counted(universe, real));
    }

    /// <summary>Um ato revivido que o save leva ainda por entregar já estava na conta: o save não o esquece, e quem o entrega depois, aqui ou ao reabrir, não o conta de novo. O save da meia-noite o solta.</summary>
    [Theory]
    [InlineData(9, true)] // gravado de manhã, por entregar
    [InlineData(9, false)] // o save corre ao lado, e o mundo já o entregou
    [InlineData(0, true)] // feito na própria meia-noite, depois da entrega do dia
    public void An_act_saved_before_its_delivery_is_still_the_one_already_counted(int hour, bool pending)
    {
        var (book, universe) = (new IncursionBook(), Guid.NewGuid());
        long at = DayMs + hour * WorldMillis.PerHour;
        var deed = new IncursionDeed(IncursionDeedKind.Wear, 0.3, at, "travessias", Number: 7);
        book.Count(universe, deed);
        book.Saved(universe, new MultiverseState(new(), deeds: pending ? [deed with { }] : null, acts: 7), at, DayMs);
        Assert.True(book.Counted(universe, deed));
        book.Saved(universe, new MultiverseState(new(), acts: 7), 2 * DayMs, DayMs);
        Assert.Null(book.Unsaved);
    }

    /// <summary>O curioso que é o único adulto com uma criança não vai ver a fenda, nem quem está recolhido pelo luto; mas do perigo quem está de luto foge.</summary>
    [Fact]
    public void Curiosity_waits_for_who_minds_a_child_or_mourns_and_fear_does_not()
    {
        var rules = Rules() with { Harm = new() { FleeBelow = 0.35, InvestigateFrom = 0 }, Stages = [.. IncursionRules.Default.Stages.Select(s => s with { Fall = 0, Burn = 0, CrossPerDay = 0, Radius = 30 })] };
        var (world, clock, _) = Village(rules, people: 60);
        Days(world, clock, 3);
        while (world.CurrentDate.Hour != 12) clock.Tick(world);
        Collide(world, rules);
        long now = world.CurrentDate.TotalHours;
        bool Leaves(Npc n) => IncursionReaction.Decides(world, n, out var to) && to is not null;
        bool Grown(Npc n) => world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) != LifeStage.Child;
        var curious = world.Npcs.Where(n => n.IsAlive && Leaves(n)).ToList();
        Assert.True(curious.Count > 1, $"{curious.Count}");

        var mourner = curious.First(n => (n.Personality.Openness + 100 - n.Personality.RiskAversion) / 200.0 is > 0.4 and < 0.7);
        var calm = mourner.Psyche;
        mourner.SetPsyche(new PsycheState([], now, now + 240, Grief: 1000));
        Assert.True(PsycheMechanic.SocialWithdrawal(world, mourner, now) > 0);
        Assert.False(Leaves(mourner));
        mourner.SetPsyche(new PsycheState([], now, now + 240, Grief: 1000, Fear: 1000));
        Assert.True(Leaves(mourner));
        mourner.SetPsyche(calm);

        // adulto e sem medo: o que o leva é a curiosidade, e não a fuga, que tem a própria trava
        bool Child(NpcId m) => world.FindNpc(m) is { IsAlive: true } c && !Grown(c);
        var parent = curious.First(n => IncursionReaction.Investigates(world, rules, n, now) && IncursionReaction.Courage(world, n, now) >= rules.Harm.FleeBelow
            && n.Household is { } hh && world.FindHousehold(hh)!.Members.Any(Child));
        var family = world.FindHousehold(parent.Household!.Value)!.Members.Where(m => m != parent.Id && world.FindNpc(m)!.IsAlive).ToList();
        Bury(family.Where(m => !Child(m)));
        Assert.True(IncursionSystem.AloneWithChild(world, parent));
        Assert.False(Leaves(parent));
        Bury(family.Where(Child)); // o par: a mesma pessoa, na mesma hora, sem a criança
        Assert.True(Leaves(parent), "outra coisa o segurava, e não a criança");

        void Bury(IEnumerable<NpcId> gone)
        {
            foreach (var id in gone.ToList()) LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(world, Context(world), world.FindNpc(id)!, WorldEventKind.Death, "teste");
            parent.SetPsyche(null); // sem o luto que a morte lhe deu
        }
    }

    /// <summary>Com medo de sobra em todos, só foge na folga quem é livre: não a criança, nem quem cuida de alguém, nem quem está no turno.</summary>
    [Fact]
    public void Flight_is_for_the_free_hours_of_who_has_nobody_in_their_care()
    {
        var rules = Rules() with { Harm = new() { FleeBelow = 1, InvestigateFrom = 2 }, Stages = [.. IncursionRules.Default.Stages.Select(s => s with { Fall = 0, Burn = 0, CrossPerDay = 0, Radius = 30 })] };
        var (world, clock, _) = Village(rules, people: 60);
        Days(world, clock, 3);
        Collide(world, rules);
        bool Leaves(Npc n) => IncursionReaction.Decides(world, n, out var to) && to is not null;
        var free = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) is > 20 and < 50 && Leaves(n));
        var children = world.Npcs.Where(n => n.IsAlive && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Child).ToList();
        Assert.NotEmpty(children);
        Assert.DoesNotContain(children, Leaves);

        var market = LivingWorld.Simulation.Economy.Market.MarketIndex.BuildForTick(world);
        var refuge = BehaviorDecisionSystem.LeisureDestinationOf(world, free, market);
        Assert.True(IncursionReaction.Decides(world, free, out var chosen));
        Assert.Equal(chosen, refuge);
        BehaviorDecisionSystem._onDuty = true;
        try { Assert.Null(BehaviorDecisionSystem.LeisureDestinationOf(world, free, market)); }
        finally { BehaviorDecisionSystem._onDuty = false; }

        // sozinho com a criança da casa, ele fica com ela
        var child = children.First(c => c.Household is { } hh && world.FindHousehold(hh)!.Members.Count(m => m != c.Id && world.FindNpc(m) is { IsAlive: true } a && world.LifeStageRules.LifeStageOf(a.AgeYears(world.CurrentDate)) != LifeStage.Child) >= 2);
        var adults = world.FindHousehold(child.Household!.Value)!.Members.Select(m => world.FindNpc(m)!).Where(a => a.IsAlive && world.LifeStageRules.LifeStageOf(a.AgeYears(world.CurrentDate)) != LifeStage.Child).ToList();
        var parent = adults.First(Leaves);
        foreach (var other in adults.Where(a => a != parent)) LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(world, Context(world), other, WorldEventKind.Death, "teste");
        Assert.False(Leaves(parent));

        // quem tem um doente de cama a seu cargo também fica
        var carer = world.Npcs.First(n => n.IsAlive && Leaves(n));
        var sick = world.Npcs.First(n => n.IsAlive && n != carer);
        world.AddInfection(new LivingWorld.Domain.Health.Infection(sick.Id, 0, world.CurrentDate.TotalHours + 240) { Symptomatic = true, Bedridden = true, Caregiver = carer.Id });
        Assert.True(world.IsCaregiver(carer.Id));
        Assert.False(Leaves(carer));
    }

    /// <summary>A fenda leva quem entra nela andando: não tira o preso da cela nem o doente da cama.</summary>
    [Theory]
    [InlineData("solto", true)]
    [InlineData("preso", false)]
    [InlineData("cativo", false)]
    [InlineData("caído", false)]
    [InlineData("desmaiado", false)]
    [InlineData("acamado", false)]
    public void Rift_takes_who_walks_and_not_who_is_held_down_or_sick(string how, bool taken)
    {
        var (world, clock, _) = Village(Rules());
        Days(world, clock, 1);
        var npc = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) > 20 && IncursionSystem.Drifts(world, n));
        long now = world.CurrentDate.TotalMilliseconds;
        switch (how)
        {
            case "preso": (world.Crime!.Court ??= new LivingWorld.Simulation.Crime.CourtLedger()).Custody.Add(new LivingWorld.Simulation.Crime.Custody { Npc = npc.Id.Value }); break;
            case "cativo": world.Crime!.AddCaptivity(new LivingWorld.Simulation.Crime.Captivity { Victim = npc.Id.Value, Offender = Adult(world, 5).Id.Value }); break;
            case "caído": npc.SetCombat((npc.Combat ?? new CombatState()) with { Thrown = new ThrownBody(ThrownHow.Fall, Impacts.Body, now, now + 1000, now + 5000, 0, 0, []) }); break;
            case "desmaiado": npc.SetBodyTask(new BodyTask(LivingWorld.Simulation.Objects.Fainting.FaintAction, now, now + 60_000)); break;
            case "acamado": world.AddInfection(new LivingWorld.Domain.Health.Infection(npc.Id, 0, world.CurrentDate.TotalHours + 240) { Symptomatic = true, Bedridden = true }); break;
        }
        Assert.Equal((taken, taken), (IncursionSystem.Walks(world, npc), IncursionSystem.Drifts(world, npc)));
    }

    /// <summary>O ponto de contato fica onde gente pisa: nunca na água, mesmo com um rio passando pelo centro.</summary>
    [Fact]
    public void Worlds_touch_on_firm_ground()
    {
        int wet = 0;
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var (world, _, _) = Village(Rules(), people: 5, seed: seed);
            var center = world.Cities.OrderByDescending(c => world.Npcs.Count(n => n.City == c.Id)).ThenBy(c => c.Id.Value).First().Location;
            wet += world.Map.Cells.Count(c => c.HasWater && Math.Abs(c.Coord.X - center.X) <= 6 && Math.Abs(c.Coord.Y - center.Y) <= 6);
            for (int id = 0; id < 100; id++)
                Assert.True(world.Map.TryGetCell(IncursionReaction.SpotFor(world, $"incursion-{id}"), out var cell) && !cell.HasWater, $"semente {seed}, incursion-{id}: na água");
        }
        Assert.True(wet > 0, "nenhuma água perto do centro: o teste não prova nada");
    }

    /// <summary>Na vila de serra (#308) eles se tocam em chão de viver: nem encosta, nem boca de mina ou monte de rejeito.</summary>
    [Fact]
    public void Worlds_do_not_touch_on_a_cliff_or_in_a_mine()
    {
        var (world, _) = MountainVillage.Load();
        var center = world.Cities.OrderByDescending(c => world.Npcs.Count(n => n.City == c.Id)).ThenBy(c => c.Id.Value).First().Location;
        var open = IncursionReaction.SpotFor(world, "incursion-0");
        var ledger = world.MineBook();
        ledger.Add(ledger.Open(MountainVillage.MineOf(world).Id.Value), new MineCut { X = open.X, Y = open.Y, Shaft = true }); // onde seria, abriu-se um poço
        Assert.True(world.Mines!.Keeps(open));
        int steep = world.Map.Cells.Count(c => !world.Map.IsBuildable(c) && Math.Abs(c.Coord.X - center.X) <= 6 && Math.Abs(c.Coord.Y - center.Y) <= 6);
        for (int id = 0; id < 100; id++)
        {
            var spot = IncursionReaction.SpotFor(world, $"incursion-{id}");
            Assert.True(world.Map.IsBuildable(world.Map.CellAt(spot)) && !world.Mines.Keeps(spot), $"incursion-{id}: {spot} é encosta ou mina ({steep} células de encosta perto do centro)");
        }
    }

    [Theory]
    [InlineData(IncursionOutcomeKind.Averted, false)]
    [InlineData(IncursionOutcomeKind.Scarred, true)]
    public void End_is_a_fact_the_people_feel_and_only_a_scar_stays(IncursionOutcomeKind kind, bool scar)
    {
        var rules = Rules();
        var (world, clock, log) = Village(rules, people: 20);
        Collide(world, rules);
        Days(world, clock, 2);
        IncursionSystem.Finish(world, Context(world, log), rules, IncursionActs.Ongoing(world)!, rules.Outcomes.First(o => o.Kind == kind));
        Assert.Null(IncursionActs.Ongoing(world));
        Assert.Equal(scar, world.Multiverse!.Incursions![0].RadiusAt(world.CurrentDate.TotalMilliseconds, DayMs) > 0);
        Assert.Contains(log.Events, e => e.Kind == WorldEventKind.IncursionEnded && e.Payload.Contains(kind.ToString(), StringComparison.Ordinal));
        Days(world, clock, 1); // o mundo segue
    }

    // --- o que não muda ---

    /// <summary>Um save da <c>main</c> não tem os campos novos: aberto agora, é o mesmo mundo, e vive igual. Um mundo com o bloco desligado custa e pesa o de antes.</summary>
    [Fact]
    public void World_saved_before_the_incursions_reopens_with_the_same_hash_and_lives_the_same()
    {
        var (old, oldClock, _) = Village(null);
        Days(old, oldClock, 5);
        string saved = WorldSnapshot.Serialize(old);
        foreach (string field in new[] { nameof(MultiverseRules.Incursions), nameof(MultiverseState.Deeds), nameof(MultiverseState.Acts), nameof(MultiverseState.Stays), nameof(AbsentPerson.Bound), nameof(CrossingRequest.RiftTo), nameof(CrossingRequest.ToSeed), nameof(UniverseRecord.Ended) })
            Assert.DoesNotContain($"\"{field}\"", JsonNode.Parse(saved)!["Multiverse"]!.ToJsonString(), StringComparison.Ordinal);
        string hash = WorldSnapshot.CanonicalHash(old);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(saved)));
        // o mesmo no formato em que os saves são gravados: o bloco inteiro e o diff do dia seguinte
        byte[] full = PositionalSnapshot.EncodeFull(old, out var day);
        var reopened = PositionalSnapshot.DecodeFull(full);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(reopened));
        Days(old, oldClock, 1);
        byte[] delta = PositionalSnapshot.EncodeDelta(old, day);
        Assert.Equal(WorldSnapshot.CanonicalHash(old), WorldSnapshot.CanonicalHash(PositionalSnapshot.DecodeDelta(delta, full)));
        foreach (string field in new[] { nameof(MultiverseRules.Incursions), nameof(MultiverseState.Deeds), nameof(MultiverseState.Stays) })
            Assert.DoesNotContain(field, PositionalSnapshot.ReadProperty(full, null, _ => null, nameof(WorldState.Multiverse))!.ToJsonString(), StringComparison.Ordinal);
        Days(reopened, new WorldClock(ScenarioRunner.DefaultSystems()), 1); // reaberto, vive igual
        Assert.Equal(WorldSnapshot.CanonicalHash(old), WorldSnapshot.CanonicalHash(reopened));

        var (bare, bareClock, _) = Village(null, multiverse: false);
        var (on, onClock, _) = Village(Rules());
        Days(bare, bareClock, 10);
        Days(on, onClock, 10);
        Assert.Null(on.Multiverse!.Incursions);
        Assert.Null(on.Multiverse.Deeds);
        Assert.Equal(People(bare), People(on)); // ligado e sem incursão: ninguém vive outra vida
    }

    private static string People(WorldState world) => string.Join('\n', world.Npcs.Select(n => $"{n.Id.Value} {n.IsAlive} {n.Health} {n.Wallet.Amount} {n.CurrentLocation} {n.CurrentAction}"));

    [Fact]
    [Trait("Speed", "Slow")]
    public void World_saved_in_the_middle_of_an_incursion_continues_the_same()
    {
        var rules = Rules();
        var (world, clock, _) = Village(rules, people: 40);
        Collide(world, rules);
        Days(world, clock, 13); // no contato, com casa caída e gente a caminho
        var again = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(again));
        Days(world, clock, 9);
        Days(again, new WorldClock(ScenarioRunner.DefaultSystems()), 9);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(again));
    }

    [Fact]
    public void Line_opened_during_an_incursion_does_not_inherit_the_collision_of_the_mother()
    {
        var rules = Rules();
        var (world, _, _) = Village(rules, people: 12);
        Collide(world, rules);
        var tree = JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
        WorldFork.Rewrite(tree, new BranchId(1), "teste");
        Assert.Null(IncursionActs.Ongoing(WorldSnapshot.Deserialize(tree.ToJsonString())));
    }
}
