using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#208: a crença em possessão sai dos valores de cada um, quem trata tem um ofício que se aprende, e o ritual custa, falha e
/// ajuda a pessoa a expulsar quem a possui.</summary>
public class PossessionTreatment208Tests(ITestOutputHelper output)
{
    private const int Healing = 3, Rites = 9;
    private static readonly PossessionRite Rite = new() { Profession = Healing, Skill = Rites };

    private sealed record Town(WorldState World, WorldClock Clock, PlayerAbsenceTests.AllEvents Sink, List<Npc> Bodies, Npc Healer)
    {
        public TickContext Ctx => new(World, World.Rng, World.Scheduler, Sink);
        public int Count(WorldEventKind kind) => Sink.Events.Count(e => e.Kind == kind);
        public IEnumerable<string[]> Of(WorldEventKind kind) => Sink.Events.Where(e => e.Kind == kind).Select(e => e.Payload.Split('|'));
    }

    /// <summary>A cultura do lugar com todo mundo no mesmo ponto do eixo que pesa na crença (0 = descrente, 100 = crente).</summary>
    private static CultureRules Faith(double value) => new()
    {
        Axes = [new CultureAxis("fe")],
        Cultures = [new CultureProfile(1, new Dictionary<string, double> { ["fe"] = value })],
        Effects = [new CultureEffect(CultureTargets.PossessionBelief, "fe", 1.0)],
        Experiences = [],
        TemperamentShift = 0,
        PersonalSpread = 0,
    };

    /// <summary>Vila com <paramref name="bodies"/> possuídos de vontade média, uma casa cada, e quem conclui se importa com eles.</summary>
    private static Town Build(ulong seed, PossessionRite? rite, double faith = 100, double skill = 90, int bodies = 1, int will = 30, CultureRules? culture = null, bool noCulture = false)
    {
        var (world, _) = ScenarioRunner.Create(seed, cultureRules: noCulture ? null : culture ?? Faith(faith));
        world.UsePlayers(PlayerRules.Default with { Possession = PossessionRules.Default with { Rite = rite } });
        var sink = new PlayerAbsenceTests.AllEvents();
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink);
        clock.Run(world, 104); // um dia de semana, de manhã
        var adults = world.Npcs.Where(n => n.IsAlive && n.Household is { } h && world.FindHousehold(h)!.Members.Count >= 3
            && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Adult).ToList();
        var chosen = adults.DistinctBy(n => n.Household).Take(bodies + 1).ToList();
        var healer = chosen[^1];
        chosen.Remove(healer);
        healer.SwitchProfession(new ProfessionType(Healing));
        healer.GainSkill(new SkillType(Rites), skill, 100);
        foreach (var body in chosen)
        {
            body.ImprintPersonality(body.Personality with { EmotionalStability = will, Conscientiousness = will, Impulsivity = 100 - will });
            body.SetHealth(100);
            foreach (var kin in world.FindHousehold(body.Household!.Value)!.Members.Where(m => m != body.Id).Select(m => world.FindNpc(m)!))
            {
                kin.ImprintPersonality(kin.Personality with { Loyalty = 100 });
                kin.CreditWallet(new Money(500));
            }
        }
        sink.Events.Clear();
        return new Town(world, clock, sink, chosen, healer);
    }

    /// <summary>Possui cada corpo e faz com ele algo que ninguém reconhece: a casa conclui na hora.</summary>
    private static void Possess(Town t)
    {
        foreach (var body in t.Bodies)
        {
            Assert.True(PlayerCommands.Incarnate(t.World, t.Ctx, body.Id, $"p{body.Id.Value}").IsSuccess);
            ActStrange(t, body);
        }
    }

    /// <summary>Diante da casa toda, acordada e ao lado dele (#1085: só repara quem vê).</summary>
    private static void ActStrange(Town t, Npc body)
    {
        var kin = t.World.FindHousehold(body.Household!.Value)!.Members.Where(m => m != body.Id).Select(m => t.World.FindNpc(m)!).Where(n => n.IsAlive).ToList();
        foreach (var one in kin)
        {
            if (one.CurrentAction is LivingWorld.Domain.Behavior.ActionType.Sleep) one.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Idle, t.World.CurrentDate.TotalHours);
            PlayerAbsenceTests.Beside(one, body, t.World.CurrentDate.TotalHours);
        }
        for (int i = 0; i < 3; i++) PossessionWitness.OnOrder(t.World, t.Ctx, body, 100);
    }

    /// <summary>Anda de hora em hora até <paramref name="done"/> (quem chama ou quem trata pode estar dormindo ou longe agora).</summary>
    private static void Until(Town t, Func<bool> done)
    {
        for (int h = 0; h < 48 && !done(); h++) t.Clock.Run(t.World, 1);
        Assert.True(done(), "não aconteceu em 48 h");
    }

    private static bool Holding(Town t) => t.World.Possession?.Rites?.Any(r => r.Stage == RiteStage.Holding) == true;

    [Trait("Speed", "Slow")]
    [Fact]
    public void Treatment_raises_the_rate_of_expulsion_in_at_least_18_of_20_seeds()
    {
        int wins = 0, treatedAll = 0, aloneAll = 0;
        var gate = new object();
        Parallel.For(1, 21, new ParallelOptions { MaxDegreeOfParallelism = 2 }, seed =>
        {
            int Freed(PossessionRite? rite)
            {
                var t = Build((ulong)seed, rite, bodies: 5);
                Possess(t);
                t.Clock.Run(t.World, 24 * 7);
                return t.Count(WorldEventKind.PossessionExpelled);
            }
            int treated = Freed(Rite), alone = Freed(null);
            lock (gate)
            {
                treatedAll += treated;
                aloneAll += alone;
                if (treated > alone) wins++;
            }
        });
        output.WriteLine($"expulsões com tratamento {treatedAll}/100, sem {aloneAll}/100; mais em {wins}/20 seeds");
        Assert.True(wins >= 18, $"{wins}/20 (com {treatedAll}, sem {aloneAll})");
    }

    [Fact]
    public void Who_concludes_and_cares_fetches_the_healer_pays_and_both_spend_the_hours_of_the_rite()
    {
        var t = Build(2, Rite with { SuccessBase = 1, Fee = 300 }); // paga alta: o que ele come e compra nessas horas não a esconde
        long healerCoins = t.Healer.Wallet.Amount;
        double skill = t.Healer.Skills.Get(new SkillType(Rites));
        Possess(t);
        Until(t, () => Holding(t));
        Assert.Equal(t.Healer.Id.Value.ToString(), Assert.Single(t.Of(WorldEventKind.RiteSought))[2]);
        Assert.Equal(PossessionTreatment.Action, t.Healer.BodyTask?.Action);
        Assert.Equal($"Num ritual por {t.Bodies[0].GivenName}", PlayerTasks.ThoughtOf(t.World, t.Healer));

        double before = PossessionContest.Control(t.World, t.Bodies[0], t.World.CurrentDate.TotalHours);
        t.Clock.Run(t.World, Rite.Hours + 1);

        Assert.Equal(PossessionTreatment.Strengthened, t.Of(WorldEventKind.RiteHeld).First()[3]);
        Assert.Null(t.Healer.BodyTask);
        Assert.InRange(t.Healer.Wallet.Amount, healerCoins + 250, healerCoins + 350);
        Assert.True(t.Healer.Skills.Get(new SkillType(Rites)) > skill, "tratar é praticar o ofício");
        Assert.True(PossessionContest.Control(t.World, t.Bodies[0], t.World.CurrentDate.TotalHours) < 0.75 * before, "quem possui perdeu força");
    }

    /// <summary>#149: a festa e o velório na mesma hora não tiram ninguém do ritual: quem trata e quem chamou ficam até o fim, e o convite espera por eles.</summary>
    [Fact]
    public void A_wake_at_the_same_hour_does_not_take_anyone_out_of_the_rite()
    {
        var t = Build(2, Rite with { SuccessBase = 1 });
        Possess(t);
        Until(t, () => Holding(t));
        long now = t.World.CurrentDate.TotalHours;
        var square = t.World.FindCity(t.Healer.City)!.Location;
        var there = t.World.AliveNpcIndex.Alive.Where(n => n.BodyTask?.Action == PossessionTreatment.Action).ToList();
        Assert.Contains(t.Healer, there);
        foreach (var n in there) n.Invite(new LivingWorld.Domain.Behavior.Invitation(LivingWorld.Domain.Behavior.CustomKind.Wedding, square.X, square.Y, now, now + 48, 0));
        Assert.All(there, n => Assert.Equal(square, LivingWorld.Simulation.Behavior.Needs.Customs.PlaceNow(t.World, n))); // chamados agora
        t.Clock.Run(t.World, Rite.Hours + 1);
        Assert.Equal(PossessionTreatment.Strengthened, t.Of(WorldEventKind.RiteHeld).First()[3]);
        Assert.All(there, n => Assert.NotNull(n.Invitation));
    }

    [Fact]
    public void A_failed_rite_costs_the_person_health_and_will()
    {
        var t = Build(2, Rite with { SuccessBase = 0, SuccessPerSkill = 0 });
        Possess(t);
        var body = t.Bodies[0];
        Until(t, () => Holding(t));
        int health = body.Health;
        double resistance = PossessionContest.Resistance(t.World, body, t.World.CurrentDate.TotalHours);
        t.Clock.Run(t.World, Rite.Hours + 2);
        Assert.Equal(PossessionTreatment.Failed, t.Of(WorldEventKind.RiteHeld).First()[3]);
        Assert.True(body.Health <= health - Rite.FailHealth + 1, $"{health} → {body.Health}");
        Assert.True(PossessionContest.Resistance(t.World, body, t.World.CurrentDate.TotalHours) < resistance - Rite.FailResistance);
    }

    [Fact]
    public void Without_the_belief_nobody_looks_for_a_healer_and_without_culture_there_is_no_rite()
    {
        for (ulong seed = 1; seed <= 3; seed++)
        {
            var doubters = Build(seed, Rite, faith: 0);
            Possess(doubters);
            doubters.Clock.Run(doubters.World, 48);
            Assert.Equal(0, doubters.Count(WorldEventKind.PossessionConcluded));
            Assert.Equal(0, doubters.Count(WorldEventKind.RiteSought));

            var believers = Build(seed, Rite);
            Possess(believers);
            believers.Clock.Run(believers.World, 24); // quem trata ou quem chama pode estar dormindo ou longe agora
            Assert.True(believers.Count(WorldEventKind.RiteSought) > 0);

            var cultureless = Build(seed, Rite, noCulture: true);
            Possess(cultureless);
            cultureless.Clock.Run(cultureless.World, 48);
            Assert.True(cultureless.Count(WorldEventKind.PossessionConcluded) > 0);
            Assert.Equal(0, cultureless.Count(WorldEventKind.RiteSought));
        }
    }

    [Fact]
    public void The_strength_of_the_belief_is_the_persons_own_and_decides_how_soon_they_conclude()
    {
        var t = Build(1, null, faith: 50);
        double mid = PossessionWitness.Belief(t.World, t.Healer);
        t.Healer.SetCultureValues([CultureModel.Scale]);
        Assert.True(PossessionWitness.Belief(t.World, t.Healer) > mid);
        t.Healer.SetCultureValues([0]);
        Assert.Equal(0, PossessionWitness.Belief(t.World, t.Healer));
        Assert.Equal(0.5, mid);
    }

    [Fact]
    public void A_town_without_anyone_who_knows_keeps_looking_until_someone_learns()
    {
        var t = Build(3, Rite, skill: Rite.MinSkill - 5);
        Possess(t);
        t.Clock.Run(t.World, 30);
        Assert.Equal("-1", Assert.Single(t.Of(WorldEventKind.RiteSought))[2]);
        Assert.Equal(0, t.Count(WorldEventKind.RiteHeld));
        t.Healer.GainSkill(new SkillType(Rites), 60, 100);
        t.Clock.Run(t.World, 48);
        Assert.Contains(t.Of(WorldEventKind.RiteSought), p => p[2] == t.Healer.Id.Value.ToString());
        Assert.True(t.Count(WorldEventKind.RiteHeld) > 0);
    }

    [Fact]
    public void The_rite_needs_the_material_and_the_fee_and_the_possessor_can_walk_away_from_it()
    {
        var material = new ResourceType(77); // só do ritual: ninguém produz nem compra
        var t = Build(2, Rite with { Material = material.Id, MaterialUnits = 3 });
        Possess(t);
        Until(t, () => t.Count(WorldEventKind.RiteHeld) > 0);
        Assert.Equal(PossessionTreatment.NoMaterial, Assert.Single(t.Of(WorldEventKind.RiteHeld))[3]);

        t = Build(2, Rite with { Material = material.Id, MaterialUnits = 3 });
        var pantry = t.World.FindHousehold(t.Bodies[0].Household!.Value)!;
        pantry.Deposit(material, 10);
        Possess(t);
        Until(t, () => Holding(t));
        Assert.Equal(7, pantry.Stock[material]);
        t.Bodies[0].ExitBuilding();
        t.Bodies[0].SetFine(null);
        t.Bodies[0].MoveTo(new CellCoord(0, 0), t.World.CurrentDate.TotalHours);
        t.Clock.Run(t.World, Rite.Hours + 1);
        Assert.Equal(PossessionTreatment.Escaped, t.Of(WorldEventKind.RiteHeld).First()[3]);

        t = Build(2, Rite with { Fee = 1_000_000 });
        Possess(t);
        Until(t, () => t.Count(WorldEventKind.RiteHeld) > 0);
        Assert.Equal(PossessionTreatment.NoPay, Assert.Single(t.Of(WorldEventKind.RiteHeld))[3]);
    }

    private static void Jail(WorldState world, Npc npc) =>
        CourtCustody.Put(world, npc, CustodyKind.Sentence, 0, npc.CurrentLocation, null, world.CurrentDate.TotalHours);

    private static void Free(WorldState world, Npc npc) => world.Crime!.Court!.Custody.RemoveAll(c => c.Npc == npc.Id.Value);

    [Fact]
    public void Nobody_leaves_a_cell_to_treat()
    {
        var t = Build(2, Rite);
        Jail(t.World, t.Healer);
        Possess(t);
        t.Clock.Run(t.World, 48);
        Assert.Equal(0, t.Count(WorldEventKind.RiteHeld));
        Assert.NotEqual(PossessionTreatment.Action, t.Healer.BodyTask?.Action);
        Free(t.World, t.Healer);
        Until(t, () => Holding(t));

        // preso no meio do ritual: não acaba, e ninguém volta a tratar enquanto ele estiver lá
        Jail(t.World, t.Healer);
        t.Clock.Run(t.World, 48);
        Assert.Equal(PossessionTreatment.Stopped, Assert.Single(t.Of(WorldEventKind.RiteHeld))[3]);

    }

    /// <summary>#1279: a guarda deixa quem trata entrar na cela de dia; o preso não sai dela nem durante nem depois.</summary>
    [Fact]
    public void A_jailed_body_is_treated_inside_the_cell_by_day_and_stays_jailed()
    {
        var t = Build(2, Rite);
        Possess(t);
        var body = t.Bodies[0];
        var cell = body.CurrentLocation;
        t.World.Possession!.Rites?.ForEach(r => Assert.NotEqual(RiteStage.Holding, r.Stage));
        Jail(t.World, body);
        var hours = new List<int>();
        for (int h = 0; h < 72 && t.Count(WorldEventKind.RiteHeld) == 0; h++)
        {
            t.Clock.Run(t.World, 1);
            Assert.True(PossessionTreatment.Jailed(t.World, body));
            Assert.Equal(cell, body.CurrentLocation);
            if (Holding(t)) hours.Add(t.World.CurrentDate.Hour);
        }
        Assert.NotEmpty(hours);
        Assert.InRange(hours[0], 7, 21);
        Assert.Contains(t.Of(WorldEventKind.RiteHeld).First()[3], new[] { PossessionTreatment.Strengthened, PossessionTreatment.Failed });
        Assert.True(PossessionTreatment.Jailed(t.World, body));
        Assert.False(PossessionTreatment.Jailed(t.World, t.Healer));
    }

    /// <summary>#1279: o corpo conduzido que sabe tratar recebe o pedido e, com o sim do jogador, faz o ritual pela regra de todos.</summary>
    [Fact]
    public void A_led_healer_is_asked_and_by_the_players_yes_treats_and_earns()
    {
        var t = Build(2, Rite with { Fee = 300 });
        Assert.True(PlayerCommands.Incarnate(t.World, t.Ctx, t.Healer.Id, "medica", PossessionMode.Full).IsSuccess);
        Possess(t);
        Until(t, () => Asked(t) is not null);
        Assert.Equal(0, t.Count(WorldEventKind.RiteHeld));
        long coins = t.Healer.Wallet.Amount;
        double skill = t.Healer.Skills.Get(new SkillType(Rites));
        Assert.True(LifeOffers.Answer(t.World, t.Ctx, t.Healer, Asked(t)!.Id, LifeOffers.AcceptVerb).IsSuccess);
        Until(t, () => Holding(t));
        Until(t, () => t.Count(WorldEventKind.RiteHeld) > 0);
        Assert.Equal(t.Healer.Id.Value.ToString(), t.Of(WorldEventKind.RiteHeld).First()[0]);
        Assert.Contains(t.Of(WorldEventKind.RiteHeld).First()[3], new[] { PossessionTreatment.Strengthened, PossessionTreatment.Failed });
        Assert.True(t.Healer.Wallet.Amount >= coins + 250);
        Assert.True(t.Healer.Skills.Get(new SkillType(Rites)) > skill);
        Assert.Equal("medica", t.Healer.ControllerId);
    }

    [Fact]
    public void When_the_player_says_no_who_asked_goes_to_someone_else()
    {
        var t = Build(2, Rite);
        var second = t.World.Npcs.First(n => n.IsAlive && n.Id != t.Healer.Id && n.City == t.Healer.City && n.Household != t.Bodies[0].Household && n.Household != t.Healer.Household
            && t.World.LifeStageRules.LifeStageOf(n.AgeYears(t.World.CurrentDate)) == LifeStage.Adult);
        second.GainSkill(new SkillType(Rites), 40, 100);
        Assert.True(PlayerCommands.Incarnate(t.World, t.Ctx, t.Healer.Id, "medica", PossessionMode.Full).IsSuccess);
        Possess(t);
        Until(t, () => Asked(t) is not null || t.Count(WorldEventKind.RiteHeld) > 0);
        if (Asked(t) is { } offer) Assert.True(LifeOffers.Answer(t.World, t.Ctx, t.Healer, offer.Id, LifeOffers.DeclineVerb).IsSuccess);
        Until(t, () => t.Count(WorldEventKind.RiteHeld) > 0);
        Assert.Equal(second.Id.Value.ToString(), t.Of(WorldEventKind.RiteHeld).First()[0]);
        Assert.Null(Asked(t));
    }

    private static LifeOffer? Asked(Town t) => LifeOffers.OpenOf(t.World, t.Healer, RiteVisits.Offer);

    [Fact]
    public void Who_treats_and_falls_does_not_finish_the_rite_and_whoever_falls_on_the_way_does_not_arrive()
    {
        var t = Build(2, Rite);
        Possess(t);
        Until(t, () => Holding(t));
        Faint(t, t.Healer, 1);
        t.Clock.Run(t.World, 24);
        Assert.Equal(PossessionTreatment.Stopped, t.Of(WorldEventKind.RiteHeld).First()[3]);

        foreach (bool healer in new[] { true, false }) // a caminho: quem trata ou quem chamou desmaia por um dia
        {
            t = Build(2, Rite);
            Possess(t);
            Until(t, () => t.Healer.BodyTask is { Action: PossessionTreatment.Action, Doing: false });
            var who = healer ? t.Healer : t.World.FindNpc(new NpcId(t.World.Possession!.Rites!.Single().Seeker))!;
            Faint(t, who, 24);
            t.Clock.Run(t.World, 12);
            Assert.Equal(Fainting.FaintAction, who.BodyTask?.Action); // ninguém o pôs de pé
            Assert.Equal(0, t.Count(WorldEventKind.RiteHeld));
        }
    }

    private static void Faint(Town t, Npc npc, int hours)
    {
        long now = t.World.CurrentDate.TotalMilliseconds;
        npc.SetBodyTask(new BodyTask(Fainting.FaintAction, now, now + hours * WorldMillis.PerHour));
    }

    [Fact]
    public void Who_called_and_was_jailed_calls_again_when_out()
    {
        var t = Build(2, Rite, skill: Rite.MinSkill - 5); // ninguém sabe ainda: o caso espera
        Possess(t);
        t.Clock.Run(t.World, 2);
        var kin = t.World.FindHousehold(t.Bodies[0].Household!.Value)!.Members.Where(m => m != t.Bodies[0].Id).Select(m => t.World.FindNpc(m)!).ToList();
        foreach (var one in kin) Jail(t.World, one);
        t.Healer.GainSkill(new SkillType(Rites), 60, 100);
        t.Clock.Run(t.World, 72);
        Assert.Equal(0, t.Count(WorldEventKind.RiteHeld));
        foreach (var one in kin) Free(t.World, one);
        Until(t, () => Holding(t));
    }

    /// <summary>Um mundo salvo sem o bloco de cultura, com a possessão em curso, segue como antes: a crença é a de sempre (metade sem o
    /// extraordinário), nada do ritual entra no save, a disputa continua e a vontade que volta a crescer acaba com a posse.</summary>
    [Fact]
    public void A_saved_world_without_culture_keeps_its_possession_going_and_it_ends()
    {
        var t = Build(2, null, noCulture: true);
        Possess(t);
        t.Clock.Run(t.World, 2);
        Assert.NotNull(t.Bodies[0].ControllerId);
        string json = WorldSnapshot.Serialize(t.World);
        Assert.DoesNotContain("\"Rite", json);
        var world = WorldSnapshot.Deserialize(json);
        Assert.Equal(WorldSnapshot.CanonicalHash(t.World), WorldSnapshot.CanonicalHash(world));
        Assert.Equal(world.Extraordinary.Enabled ? 1 : 0.5, PossessionWitness.Belief(world, world.FindNpc(t.Healer.Id)!));
        var clock = new WorldClock(ScenarioRunner.DefaultSystems());
        clock.Run(world, 24);
        var body = world.FindNpc(t.Bodies[0].Id)!;
        Assert.NotNull(body.ControllerId);
        PossessionContest.Shift(world, body, world.CurrentDate.TotalHours, 100);
        clock.Run(world, 48);
        Assert.Null(body.ControllerId);
    }

    [Fact]
    public void A_rite_saved_in_the_middle_lets_everyone_go_when_the_world_no_longer_has_culture()
    {
        var t = Build(5, Rite);
        Possess(t);
        Until(t, () => Holding(t));
        var world = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(t.World));
        world.UseCultures(null);
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(world, Rite.Hours + 1);
        Assert.Null(world.Possession?.Rites);
        Assert.DoesNotContain(world.Npcs, n => n.BodyTask?.Action == PossessionTreatment.Action);
    }

    /// <summary>Quem chama e quem trata estão a caminho do corpo agora.</summary>
    private static RiteCase OnTheWay(Town t)
    {
        Possess(t);
        for (int h = 0; h < 48; h++)
        {
            if (t.World.Possession?.Rites?.SingleOrDefault() is { } rite)
            {
                if (rite.Stage == RiteStage.Waiting && rite.How is null)
                    PossessionTreatment.Call(t.World, t.Ctx, t.World.Players.Possession.Rite!, rite, t.World.FindNpc(new NpcId(rite.Seeker))!, t.Bodies[0], t.World.CurrentDate.TotalMilliseconds);
                if (rite.Stage == RiteStage.Going) return rite;
            }

            t.Clock.Run(t.World, 1);
        }

        throw new Xunit.Sdk.XunitException("ninguém saiu para tratar em 48 h");
    }

    private const string ByPlayer = "um jogador tomou o corpo", ByPower = "seguro por um poder", OnShift = "saiu para o turno", Fainted = "desmaiou", Thrown = "arremessado";

    private static void Stop(Town t, Npc npc, string how)
    {
        var (world, now) = (t.World, t.World.CurrentDate.TotalMilliseconds);
        long until = now + 6 * WorldMillis.PerHour;
        switch (how)
        {
            case ByPlayer: Assert.True(PlayerCommands.Incarnate(world, t.Ctx, npc.Id, "outro").IsSuccess); break;
            case ByPower: npc.SetCombat((npc.Combat ?? new CombatState()) with { HeldUntilMs = until, HeldBy = t.Bodies[0].Id.Value }); break;
            case OnShift: world.CareersLedger().AddJob(new LivingWorld.Simulation.Careers.CareerJob { Npc = npc.Id.Value, Career = "x", ReturnMs = until }); break;
            case Fainted: npc.SetBodyTask(new BodyTask(LivingWorld.Simulation.Objects.Fainting.FaintAction, now, until)); break;
            default: npc.SetCombat((npc.Combat ?? new CombatState()) with { Thrown = new ThrownBody(ThrownHow.Fall, Impacts.Body, now, now + 1000, until, 0, 0, []) }); break;
        }
    }

    /// <summary>Quem trata ou quem chamou deixou de poder no caminho: o ritual não começa, ninguém fica preso nele e nada é cobrado.</summary>
    [Theory]
    [InlineData(ByPlayer, true)]
    [InlineData(ByPlayer, false)]
    [InlineData(ByPower, true)]
    [InlineData(ByPower, false)]
    [InlineData(OnShift, true)]
    [InlineData(OnShift, false)]
    [InlineData(Fainted, true)]
    [InlineData(Fainted, false)]
    [InlineData(Thrown, true)]
    [InlineData(Thrown, false)]
    public void The_rite_does_not_begin_nor_charge_when_who_treats_or_who_called_no_longer_can(string how, bool healer)
    {
        var t = Build(2, Rite with { Fee = 300 });
        var rite = OnTheWay(t);
        var seeker = t.World.FindNpc(new NpcId(rite.Seeker))!;
        Assert.NotEqual(t.Healer.Id, seeker.Id);
        var stopped = healer ? t.Healer : seeker;
        Stop(t, stopped, how);
        Assert.Equal(how != ByPlayer, PossessionTreatment.Held(t.World, stopped));
        long paid = seeker.Wallet.Amount, got = t.Healer.Wallet.Amount;

        PossessionTreatment.OnEvent(t.World, t.Ctx, $"{rite.Body}|{rite.AtMs}");

        Assert.Equal(RiteStage.Waiting, rite.Stage);
        Assert.Equal((paid, got), (seeker.Wallet.Amount, t.Healer.Wallet.Amount));
        Assert.DoesNotContain(t.World.Npcs, n => n.BodyTask?.Action == PossessionTreatment.Action);
        Assert.Equal(0, t.Count(WorldEventKind.RiteHeld));
    }

    /// <summary>Quem trata é tirado do ritual já pago: ele não vale como feito, e a tarefa que o tirou segue.</summary>
    [Theory]
    [InlineData(ByPlayer)]
    [InlineData(ByPower)]
    [InlineData(Fainted)]
    public void A_healer_taken_from_the_rite_in_the_middle_does_not_finish_it(string how)
    {
        var t = Build(2, Rite with { SuccessBase = 1 });
        OnTheWay(t);
        Until(t, () => Holding(t));
        Stop(t, t.Healer, how);
        var rite = t.World.Possession!.Rites!.Single();
        PossessionTreatment.OnEvent(t.World, t.Ctx, $"{rite.Body}|{rite.AtMs}");
        Assert.Equal(PossessionTreatment.Stopped, Assert.Single(t.Of(WorldEventKind.RiteHeld))[3]);
    }

    /// <summary>Quem aprendeu o ofício e vive de outro também trata.</summary>
    [Fact]
    public void Who_knows_the_trade_treats_even_living_from_another_one()
    {
        var t = Build(2, Rite);
        t.Healer.SwitchProfession(new ProfessionType(1));
        Possess(t);
        Until(t, () => Holding(t));
        Assert.Equal(t.Healer.Id.Value, t.World.Possession!.Rites!.Single().Healer);
    }

    private static InteractionResult Say(Town t, Npc npc, long id, string verb)
    {
        var said = PlayerInteractions.Interact(t.World, t.Ctx, npc, PlayerRite.Kind, id, verb);
        Assert.True(said.IsSuccess, said.Error);
        return said.Value!;
    }

    [Fact]
    public void The_player_refuses_the_rite_over_the_body_reads_it_and_that_is_found_strange()
    {
        var t = Build(2, Rite with { SuccessBase = 1 });
        var body = t.Bodies[0];
        // sem ritual não há o que recusar, com a pessoa já possuída; estranhada, quem trata pode sair na mesma hora (os vizinhos passam mais tempo juntos)
        Assert.True(PlayerCommands.Incarnate(t.World, t.Ctx, body.Id, "p").IsSuccess);
        Assert.False(PlayerInteractions.Interact(t.World, t.Ctx, body, PlayerRite.Kind, body.Id.Value, PlayerRite.RefuseVerb).IsSuccess);
        ActStrange(t, body);
        Assert.Equal(t.World.Possession?.Rites is { Count: > 0 }, PlayerInteractions.Offers(t.World, body).Any(o => o.Kind == PlayerRite.Kind && o.Verbs.Contains(PlayerRite.RefuseVerb)));
        Until(t, () => Holding(t));
        Assert.Contains(PlayerInteractions.Offers(t.World, body), o => o.Kind == PlayerRite.Kind && o.Verbs.Contains(PlayerRite.RefuseVerb));
        Assert.Contains("começou o ritual", PlayerRite.NoteFor(t.World, body)!.Text);
        double before = t.World.Possession!.Suspicions.Where(s => s.Body == body.Id.Value).Sum(s => s.Value);

        Assert.Contains("recusou", Say(t, body, body.Id.Value, PlayerRite.RefuseVerb).Note);

        Assert.Equal(PossessionTreatment.Declined, Assert.Single(t.Of(WorldEventKind.RiteHeld))[3]);
        Assert.Equal(PossessionTreatment.Declined, PlayerRite.NoteFor(t.World, body)!.Outcome);
        Assert.Null(t.Healer.BodyTask);
        Assert.True(t.World.Possession.Suspicions.Where(s => s.Body == body.Id.Value).Sum(s => s.Value) > before);
        Assert.DoesNotContain(PlayerInteractions.Offers(t.World, body), o => o.Kind == PlayerRite.Kind);
    }

    [Fact]
    public void Who_the_player_conducts_only_calls_a_healer_when_asked_and_reads_why_not()
    {
        var t = Build(2, Rite with { SuccessBase = 0, SuccessPerSkill = 0 });
        var body = t.Bodies[0];
        var home = t.World.FindHousehold(body.Household!.Value)!;
        var kin = home.Members.Where(m => m != body.Id).Select(m => t.World.FindNpc(m)!)
            .First(n => t.World.LifeStageRules.LifeStageOf(n.AgeYears(t.World.CurrentDate)) != LifeStage.Child);
        foreach (var other in home.Members.Where(m => m != body.Id && m != kin.Id).ToList()) t.World.FindNpc(other)!.SetCultureValues([0]); // só ele crê
        Assert.True(PlayerCommands.Incarnate(t.World, t.Ctx, kin.Id, "pkin").IsSuccess);
        Possess(t);
        t.Clock.Run(t.World, 24);
        Assert.Equal(0, t.Count(WorldEventKind.RiteSought));
        Assert.Contains(PlayerInteractions.Offers(t.World, kin), o => o.Kind == PlayerRite.Kind && o.Id == body.Id.Value && o.Verbs.Contains(PlayerRite.SeekVerb));

        long coins = kin.Wallet.Amount;
        kin.TryDebitWallet(new Money(coins));
        Until(t, () => PossessionTreatment.FindHealer(t.World, Rite, body).Healer is not null);
        Assert.Contains("Faltam", Say(t, kin, body.Id.Value, PlayerRite.SeekVerb) is { Outcome: "refused" } poor ? poor.Note : "");
        Assert.Null(t.World.Possession!.Rites);
        kin.CreditWallet(new Money(500));

        Assert.Equal("going", Say(t, kin, body.Id.Value, PlayerRite.SeekVerb).Outcome);
        Assert.NotEqual(PossessionTreatment.Action, kin.BodyTask?.Action);
        Until(t, () => t.Count(WorldEventKind.RiteHeld) > 0);
        Assert.Contains("falhou: a prática não bastou", PlayerRite.NoteFor(t.World, kin)!.Text);
        Assert.Contains("há pouco", Say(t, kin, body.Id.Value, PlayerRite.SeekVerb).Note);
        t.Clock.Run(t.World, Rite.EveryHours * 2); // a próxima vez é outra escolha
        Assert.Single(t.Of(WorldEventKind.RiteHeld));
    }

    [Fact]
    public void The_trade_is_learned_at_home_like_the_others()
    {
        double Child(PossessionRite? rite)
        {
            var t = Build(4, rite);
            var home = t.World.Households.First(h => h.Members.Any(m => t.World.FindNpc(m) is { IsAlive: true } n && n.AgeYears(t.World.CurrentDate) is >= 7 and <= 10));
            var child = home.Members.Select(m => t.World.FindNpc(m)!).First(n => n.IsAlive && n.AgeYears(t.World.CurrentDate) is >= 7 and <= 10);
            t.Healer.JoinHousehold(home.Id);
            home.AddMember(t.Healer.Id);
            t.Clock.Run(t.World, 24 * 30);
            return child.Skills.Get(new SkillType(Rites));
        }
        Assert.True(Child(Rite) > 0);
        Assert.Equal(0, Child(null));
    }

    [Fact]
    public void The_same_seed_repeats_and_a_world_saved_in_the_middle_of_a_rite_goes_on_the_same()
    {
        string Run(bool reopen)
        {
            var t = Build(5, Rite, bodies: 2);
            Possess(t);
            Until(t, () => Holding(t));
            var world = reopen ? WorldSnapshot.Deserialize(WorldSnapshot.Serialize(t.World)) : t.World;
            new WorldClock(ScenarioRunner.DefaultSystems()).Run(world, 72);
            return WorldSnapshot.CanonicalHash(world);
        }
        Assert.Equal(Run(false), Run(false));
        Assert.Equal(Run(false), Run(true));
    }

    [Fact]
    public void A_declared_rite_without_anyone_possessed_changes_only_the_rules_and_never_schedules()
    {
        var t = Build(6, Rite);
        t.Clock.Run(t.World, 72);
        Assert.Null(t.World.Possession);
        Assert.Equal(0, t.Count(WorldEventKind.RiteSought));
    }

    [Theory]
    [InlineData("\"Belief\": 0.8", "Players.Possession.Belief")]
    [InlineData("\"Rite\": {\"Profession\": 99, \"Skill\": 9}", "Players.Possession.Rite.Profession")]
    [InlineData("\"Rite\": {\"Profession\": 1, \"Skill\": 9, \"SuccessBase\": 2}", "Players.Possession.Rite.SuccessBase")]
    [InlineData("\"Rite\": {\"Profession\": 1, \"Skill\": 9, \"EveryHours\": 1}", "Players.Possession.Rite.EveryHours")]
    public void A_bad_scenario_is_refused_naming_the_field(string possession, string field)
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "default.json")))!;
        json["Players"] = System.Text.Json.Nodes.JsonNode.Parse($"{{\"Possession\": {{{possession}}}}}");
        var loaded = ScenarioLoaderV2.LoadWorld(json.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.StartsWith(field, loaded.Error);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.slnx")) && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md"))) dir = dir.Parent;
        return dir!.FullName;
    }

    /// <summary>#96: num mundo com ofício próprio, a prática, o ensino e a escolha do ofício conhecem o dele e o de quem trata.</summary>
    [Fact]
    public void The_healers_trade_and_the_trades_born_in_the_world_are_learned_side_by_side()
    {
        var world = Build(1, Rite).World;
        var basis = ScenarioRunner.DefaultSkillsRules;
        world.UseTrades(new([new(91, 92)], [new(92, LearnRate: 2, Parts: [0, 7])]), null);
        var both = world.TradesOf(basis);
        Assert.Equal((new SkillType(92), new SkillType(Rites)), (both.SkillByProfession[91], both.SkillByProfession[Healing]));
        Assert.Equal((2.0, true), (both.LearnRateOf(new SkillType(92)), both.Keeps(new SkillType(92), new SkillType(7))));
        Assert.Same(both, world.TradesOf(basis));

        var plain = Build(1, rite: null).World;
        Assert.Same(basis, plain.TradesOf(basis));
        plain.UseTrades(new([new(91, 92)], [new(92)]), null);
        Assert.Equal(new SkillType(92), plain.TradesOf(basis).SkillByProfession[91]);
    }
}
