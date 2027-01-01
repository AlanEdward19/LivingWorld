using System.Text.Json.Nodes;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Afterlife;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Snapshot;
using PlayerArm = LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;
using PlayerLife = LivingWorld.Tests.Unit.Players.PlayerLifeTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Afterlife;

// Os casos de fronteira da #217: quem é dado por morto sem morrer, o que ficou marcado da vida de antes, quem fez mal ao morto e o mundo
// salvo antes de tudo isto existir.
public sealed partial class Afterlife217Tests
{
    // --- dado por morto, mas vivo ---

    /// <summary>A partilha de quem foi dado por morto corre num mundo em que um poder traz mortos de volta: ele não morreu, então não entra
    /// no livro dos que podem voltar. O personagem próprio fora do jogo, e o sumido que o cenário deixa voltar.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_is_only_declared_dead_leaves_the_estate_and_is_not_a_dead_to_bring_back(bool own)
    {
        const int window = 40;
        var arm = PlayerArm.Village(3, PlayerRules.Default with
        {
            Abandonment = AbandonmentPolicy.DeclareDead,
            DeclareDeadAfterDays = window,
            PresumedDeadMayReturn = !own,
        }, extraordinary: Data());
        var world = arm.World;
        var gone = own ? PlayerLife.Married(arm).Me : Family(world).Dead;
        gone.CreditWallet(new Money(3_000));
        if (own) Assert.True(PlayerCommands.Logout(world, arm.Ctx, "alan").IsSuccess);
        else
        {
            Disappearance.Apply(world, arm.Ctx, gone);
            var elsewhere = new LivingWorld.Domain.Cities.City(world.NextCityId(), new LivingWorld.Domain.Geography.CellCoord(7, 7), 0, null,
                LivingWorld.Domain.Cities.AggregatePopulationPool.Empty);
            world.AddCity(elsewhere);
            gone.JoinCity(elsewhere.Id); // longe: a procura não o acha
        }

        arm.Clock.Run(world, (window + 1L) * world.Calendar.HoursPerDay);

        Assert.NotNull(gone.PresumedDeadAtTick);
        Assert.Null(gone.DeathDate);
        Assert.Contains(arm.Sink.Events, e => e.Kind == WorldEventKind.EstateSettled && e.Payload.StartsWith($"{gone.Id.Value}|", StringComparison.Ordinal));
        Assert.Null(world.Afterlife?.FallenOf(gone.Id.Value));
    }

    // --- o que a vida de antes deixou marcado ---

    [Fact]
    public void The_death_drawn_and_the_birth_due_in_the_old_life_do_not_reach_who_came_back()
    {
        var arm = Village();
        var (dead, spouse, _) = Family(arm.World);
        var healer = Stranger(arm, dead);
        Give(arm, healer, Raise);
        arm.Ctx.ScheduleEvent(arm.Now + 30, MortalitySystem.SystemName, $"{MortalitySystem.DeathPayloadPrefix}{dead.Id.Value}|O");
        arm.Ctx.ScheduleEvent(arm.Now + 40, NatalitySystem.SystemName, $"{dead.Id.Value}|{spouse.Id.Value}|{dead.Household!.Value.Value}|0");
        var other = arm.Ctx.ScheduleEvent(arm.Now + 9_000, MortalitySystem.SystemName, $"{MortalitySystem.DeathPayloadPrefix}{dead.Id.Value}1|O");
        Kill(arm, dead);
        arm.Days(1);
        Assert.True(Use(arm, healer, Raise, dead).IsSuccess);

        Assert.DoesNotContain(arm.World.PendingEvents, e => NatalitySystem.IsPregnancyOf(e, dead.Id));
        Assert.Contains(arm.World.PendingEvents, e => e.Id == other.Id); // a de outra pessoa, de id parecido, segue marcada
        arm.Days(2);
        Assert.True(dead.IsAlive);
        Assert.DoesNotContain(arm.Sink.Events, e => e.Kind is WorldEventKind.Birth or WorldEventKind.StillBirth
            && e.SourceSystem == nameof(NatalitySystem) && e.Payload.Split('|').Contains(dead.Id.Value.ToString()));
    }

    /// <summary>#144: quem não estava junto só saberia da morte dias depois. Se ele volta antes disso, ninguém começa um luto por quem está
    /// vivo, e o recado da primeira morte não adianta o da segunda.</summary>
    [Fact]
    public void The_news_still_on_its_way_dies_with_the_death_that_was_undone()
    {
        var arm = Village();
        var (dead, spouse, _) = Family(arm.World);
        var healer = Stranger(arm, dead);
        Give(arm, healer, Raise);
        dead.MoveTo(new LivingWorld.Domain.Geography.CellCoord(spouse.CurrentLocation.X + 25, spouse.CurrentLocation.Y), arm.Now);
        Kill(arm, dead);
        Assert.Contains(arm.World.DeathNews!.Of(dead.Id.Value)!.Waiting, w => w.Id == spouse.Id.Value);
        Assert.Contains(arm.World.PendingEvents, e => DeathNews.IsNewsOf(e, dead.Id));

        Assert.True(Use(arm, healer, Raise, dead).IsSuccess);

        Assert.Null(arm.World.DeathNews?.Of(dead.Id.Value));
        Assert.DoesNotContain(arm.World.PendingEvents, e => DeathNews.IsNewsOf(e, dead.Id));
        arm.Days(8);
        Assert.DoesNotContain(arm.Of(WorldEventKind.DeathNewsHeard), e => e.Payload.Split('|')[1] == dead.Id.Value.ToString());
        Assert.DoesNotContain(spouse.Psyche?.Memories ?? [], m => m.Kind == LifeEventKind.SpouseDied);
    }

    /// <summary>Voltou e morreu de novo antes da próxima aparição: a primeira assombração não segue aparecendo ao lado da segunda.</summary>
    [Fact]
    public void Who_dies_again_haunts_once_per_interval()
    {
        var arm = Village();
        var (dead, _, _) = Family(arm.World);
        var healer = Stranger(arm, dead);
        Give(arm, healer, Raise);
        Give(arm, dead, Lingers);
        Kill(arm, dead);
        arm.Clock.Run(arm.World, 2);
        Assert.True(Use(arm, healer, Raise, dead).IsSuccess);
        arm.Clock.Run(arm.World, 1);
        Kill(arm, dead);
        Assert.Equal(2, Appearances(arm, dead).Count());

        arm.Days(2);

        var next = Assert.Single(Appearances(arm, dead));
        Assert.Equal(arm.World.Afterlife!.HauntingOf(dead.Id.Value)!.NextEvent, next.Id);
    }

    private static IEnumerable<LivingWorld.Simulation.Scheduling.ScheduledEvent> Appearances(Arm arm, Npc ghost) => arm.World.PendingEvents
        .Where(e => e.SystemName == AfterlifeSystem.SystemName && e.Payload == AfterlifeSystem.Payload(AfterlifeSystem.Haunt, ghost.Id.Value));

    // --- o corpo que o jogador conduzia ---

    /// <summary>O corpo conduzido morre, o jogador assume outro e alguém traz o primeiro de volta: um jogador conduz um corpo só, o de agora.
    /// Vale para a pessoa possuída (também na posse plena, que ela vive ao voltar a si) e para o personagem próprio.</summary>
    [Theory]
    [InlineData(false, PossessionMode.Common)]
    [InlineData(false, PossessionMode.Full)]
    [InlineData(true, PossessionMode.Common)]
    public void Who_comes_back_is_not_a_second_body_of_the_player(bool own, PossessionMode mode)
    {
        var arm = PlayerArm.Village(3, PlayerRules.Default, extraordinary: Data());
        var world = arm.World;
        var first = own ? PlayerLife.Married(arm).Me : Family(world).Dead;
        if (!own) Assert.True(PlayerCommands.Incarnate(world, arm.Ctx, first.Id, "alan", mode).IsSuccess);
        arm.Clock.Run(world, 2);
        NpcDeath.Apply(world, arm.Ctx, first, WorldEventKind.Accident);
        var second = world.Npcs.First(n => n.IsAlive && Adult(world, n) && n.Household != first.Household);
        Assert.True(PlayerCommands.Incarnate(world, arm.Ctx, second.Id, "alan", PossessionMode.Full).IsSuccess);

        Resurrection.Return(world, arm.Ctx, first, 40, second);

        Assert.True(first.IsAlive);
        Assert.Same(second, Assert.Single(world.Npcs, n => n.IsAlive && n.ControllerId == "alan"));
        Assert.Same(second, PlayerCommands.ControlledBy(world, "alan"));
        Assert.True(first is { ControlledAction: null, ControlMode: null, Captive: null });
        Assert.NotEqual(true, first.Will?.Controlled);
        Assert.Equal(mode == PossessionMode.Full, first.Psyche?.Memories.Any(m => m.Kind == LifeEventKind.Possessed) == true);
        Assert.Equal(own ? "alan" : null, first.PlayerCharacterOf); // segue sendo o personagem dele, só não o corpo de agora
        arm.Clock.Run(world, 24);
        Assert.True(PlayerCommands.Switch(world, arm.Ctx, first.Id, "alan").IsSuccess); // e pode voltar a ele
        Assert.Same(first, Assert.Single(world.Npcs, n => n.IsAlive && n.ControllerId == "alan"));
    }

    /// <summary>Sem outro corpo, o jogador retoma o que voltou.</summary>
    [Fact]
    public void Without_another_body_the_player_gets_the_one_that_came_back()
    {
        var arm = PlayerArm.Village(3, PlayerRules.Default, extraordinary: Data());
        var world = arm.World;
        var me = PlayerLife.Married(arm).Me;
        NpcDeath.Apply(world, arm.Ctx, me, WorldEventKind.Accident);
        Assert.Null(PlayerCommands.ControlledBy(world, "alan"));

        Resurrection.Return(world, arm.Ctx, me, 40, world.Npcs.First(n => n.IsAlive && Adult(world, n) && n.Id != me.Id));

        Assert.Same(me, PlayerCommands.ControlledBy(world, "alan"));
    }

    // --- quem fez mal ao morto ---

    /// <summary>Quem lhe fez mal não passa, nem no vínculo nem como o rosto da mãe, onde quer que o morto o guardasse: na lembrança, na
    /// crença em que as agressões repetidas se fundem (#145), na mágoa; e também não quem o matou, que ele não teve tempo de lembrar.</summary>
    [Theory]
    [InlineData("nada", true)]
    [InlineData("outra-crenca", true)]
    [InlineData("lembranca", false)]
    [InlineData("aos-seus", false)]
    [InlineData("crenca", false)]
    [InlineData("crenca-sem-nome", false)]
    [InlineData("magoa", false)]
    [InlineData("matou", false)]
    public void Who_harmed_the_dead_is_neither_the_loved_nor_the_mother_of_the_child(string how, bool passes)
    {
        var arm = Village(crime: CrimeRules.Default);
        var (donor, spouse, _) = Family(arm.World);
        var mother = arm.World.Npcs.First(n => n.IsAlive && n.Sex == Sex.Female && Adult(arm.World, n) && n.Id != spouse.Id && n.Id != donor.Id
            && n.MotherId != donor.Id && n.FatherId != donor.Id && n.Household != donor.Household);
        SetParent(donor, mother);
        Give(arm, donor, Reborn);
        Tie(arm, donor, mother, 90, 90);
        long id = mother.Id.Value;
        EpisodicMemory Lived(LifeEventKind kind) => new(kind, id, arm.Now, 90, arm.Now);
        PersonalBelief Believed(KnowledgeKind kind, long person) => new(kind, person, null, -1, 60, 3, arm.Now);
        donor.SetPsyche((donor.Psyche ?? PsycheState.Empty) with
        {
            Memories = how switch { "lembranca" => [Lived(LifeEventKind.Violence)], "aos-seus" => [Lived(LifeEventKind.KinMurdered)], _ => [] },
            Beliefs = how switch
            {
                "crenca" => [Believed(KnowledgeKind.Danger, id)],
                "crenca-sem-nome" => [Believed(KnowledgeKind.Danger, Knowledge.Nobody)],
                "outra-crenca" => [Believed(KnowledgeKind.Danger, spouse.Id.Value), Believed(KnowledgeKind.Aid, id)],
                _ => null,
            },
        });
        if (how == "magoa") Violence.AddGrudge(arm.World, donor.Id.Value, id, "agressao", 40, arm.Now);

        var kept = PastLives.Keep(arm.World, donor, how == "matou" ? mother.Id : null)!;

        Assert.Equal(passes, kept.Bonds.Any(b => b.Person == id));
        Assert.Equal(passes, kept.Memories.Any(m => m.Trace == PastLifeTrace.Mother && m.Person == id));
        Assert.Equal(passes, kept.Memories.Any(m => m.Person == id));
    }

    /// <summary>O golpe mortal de verdade: o filho que mata o pai não é o filho amado da criança em que o pai renasce.</summary>
    [Fact]
    public void Who_struck_the_killing_blow_is_not_loved_by_the_child()
    {
        var arm = Village(crime: CrimeRules.Default);
        var (donor, spouse, _) = Family(arm.World);
        var son = arm.World.Npcs.First(n => n.IsAlive && Adult(arm.World, n) && n.Id != donor.Id && n.Id != spouse.Id && n.Household != donor.Household);
        SetParent(son, donor);
        Give(arm, donor, Reborn);
        Tie(arm, donor, son, 90, 90);
        donor.SetPsyche(PsycheState.Empty);

        Violence.Wound(arm.World, arm.Ctx, son, donor, "briga", 200, lethal: true, arm.Ctx.OneShot("teste"), defense: true);

        Assert.False(donor.IsAlive);
        Assert.DoesNotContain(arm.World.CarrierOf(donor.Id)!.PendingReincarnation!.Kept!.Bonds, b => b.Person == son.Id.Value);
    }

    // --- a classificação ---

    /// <summary>Todo tipo de vivência, com o que ele pode ser para uma criança (nulo = fica com o morto). Tipo novo no enum reprova até alguém
    /// decidir aqui.</summary>
    private static readonly Dictionary<LifeEventKind, PastLifeTrace?> MayPass = new()
    {
        [LifeEventKind.Hired] = PastLifeTrace.Trade,
        [LifeEventKind.InventionWorked] = PastLifeTrace.Trade,
        [LifeEventKind.SkySign] = PastLifeTrace.Sky,
        [LifeEventKind.SkyStruck] = PastLifeTrace.Sky,
        [LifeEventKind.None] = null,
        [LifeEventKind.ChildBorn] = null,
        [LifeEventKind.ChildDied] = null,
        [LifeEventKind.SpouseDied] = null,
        [LifeEventKind.ParentDied] = null,
        [LifeEventKind.SiblingDied] = null,
        [LifeEventKind.FriendDied] = null,
        [LifeEventKind.StillBirth] = null,
        [LifeEventKind.Famine] = null,
        [LifeEventKind.Betrayed] = null,
        [LifeEventKind.BetrayedSpouse] = null,
        [LifeEventKind.Robbed] = null,
        [LifeEventKind.CaughtStealing] = null,
        [LifeEventKind.AidReceived] = null,
        [LifeEventKind.AidGiven] = null,
        [LifeEventKind.Married] = null,
        [LifeEventKind.Separated] = null,
        [LifeEventKind.Abandoned] = null,
        [LifeEventKind.Fired] = null,
        [LifeEventKind.Evicted] = null,
        [LifeEventKind.TakenIn] = null,
        [LifeEventKind.Violence] = null,
        [LifeEventKind.FellIll] = null,
        [LifeEventKind.HouseholdMemberIll] = null,
        [LifeEventKind.InventionFailed] = null,
        [LifeEventKind.UnwedPregnancy] = null,
        [LifeEventKind.ChildUnwedPregnancy] = null,
        [LifeEventKind.Punished] = null,
        [LifeEventKind.KinMurdered] = null,
        [LifeEventKind.WronglyPunished] = null,
        [LifeEventKind.SexualAssault] = null,
        [LifeEventKind.Kidnapped] = null,
        [LifeEventKind.KinAssaulted] = null,
        [LifeEventKind.KinDisappeared] = null,
        [LifeEventKind.Reunited] = null,
        [LifeEventKind.AspirationAchieved] = null, // #148: o que o morto quis da vida fica com ele
        [LifeEventKind.AspirationAbandoned] = null,
        [LifeEventKind.Possessed] = null,
        [LifeEventKind.Social] = null,
        [LifeEventKind.SawPower] = null,
        [LifeEventKind.HouseFire] = null, // #210: o susto fica com o morto, como as outras dores
        [LifeEventKind.SawViolence] = null, // #1460
        [LifeEventKind.SawDeath] = null, // #1461
        [LifeEventKind.GainedPower] = null,
        [LifeEventKind.LostPower] = null,
        [LifeEventKind.PowerSlipped] = null, // #1444
        [LifeEventKind.RefusedBirth] = null,
        [LifeEventKind.SawDesign] = null,
        [LifeEventKind.DeadReturned] = null,
        [LifeEventKind.SawGhost] = null,
        [LifeEventKind.PastLifeMet] = null,
        [LifeEventKind.RiftSeen] = null,
        [LifeEventKind.RiftStruck] = null,
    };

    [Fact]
    public void Every_kind_of_lived_memory_is_classified_as_passing_or_not()
    {
        Assert.Equal([], Enum.GetValues<LifeEventKind>().Where(k => !MayPass.ContainsKey(k)));
        foreach (var (kind, trace) in MayPass) Assert.Equal((kind, trace), (kind, PastLives.TraceOf(kind)));
        Assert.Null(PastLives.TraceOf((LifeEventKind)250));
    }

    // --- o mundo salvo antes ---

    /// <summary>Os campos novos tirados do que foi gravado: o mundo é o de quem nunca os teve, no JSON e no posicional.</summary>
    [Fact]
    public void Without_the_new_fields_a_saved_world_is_the_one_that_never_had_them()
    {
        static WorldState Lived(bool after)
        {
            var arm = Village(data: Data(after ? "\"Afterlife\": { \"KeepBond\": 50 }," : ""));
            var (dead, spouse, child) = Family(arm.World);
            long d = dead.Id.Value, s = spouse.Id.Value, c = child.Id.Value;
            var kept = new PastLifeKept([new(s, 1, 2, 3)], [new(PastLifeTrace.Mother, 40, s)], [new(LifeEventKind.Hired, 0, 2, 30, 4)]);
            arm.World.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(dead.Id, [Reborn], true, "active", new ExtraordinaryAppearanceState(1, "", ""),
                null, 1, PendingReincarnation: new PendingReincarnationPayload(new Dictionary<int, double>(), dead.Personality, 60, arm.Now, after ? kept : null)));
            arm.World.RestoreReturnNews(new ReturnNewsLedger { Entries = [new() { Npc = d, BackTick = 2, Days = 3, Dead = after, Knowers = [s] }] });
            if (after)
                arm.World.RestoreAfterlife(new AfterlifeLedger
                {
                    Fallen = [new() { Npc = d, Tick = 2, Shares = [new(s, 5)] }],
                    Hauntings = [new() { Ghost = d, EveryHours = 6, Strength = 50 }],
                    PastLives = [new() { Child = c, Donor = d, Kept = kept }],
                });
            return arm.World;
        }

        string hash = WorldSnapshot.CanonicalHash(Lived(after: false));
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(Lived(after: true)))!.AsObject();
        Assert.NotEqual(hash, WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(saved.ToJsonString())));

        Assert.True(saved.Remove("Afterlife"));
        Assert.True(saved["Extraordinary"]!.AsObject().Remove("Afterlife"));
        Assert.True(saved["ReturnNews"]!["Entries"]![0]!.AsObject().Remove("Dead"));
        Assert.True(saved["ExtraordinaryCarriers"]!.AsArray().Single(n => n!["PendingReincarnation"] is not null)!["PendingReincarnation"]!.AsObject().Remove("Kept"));

        var opened = WorldSnapshot.Deserialize(saved.ToJsonString());
        Assert.Null(opened.Afterlife);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(opened));
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(opened, out _))));
    }
}
