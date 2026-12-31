using LivingWorld.Api.Multiverse;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>#690: a pessoa que atravessa: o que ela leva, quem ela encontra, o que fica para trás e a volta para casa.</summary>
public partial class TravelerTests
{
    private const long DayMs = MultiverseHost.DayMs;
    private const string Player = "viajante";
    private const string JumpPower = "power.volta";

    /// <summary>Um meio que nunca falha por si, contra uma história que não resiste: o resultado depende só do que o teste mede.</summary>
    private static MultiverseRules Easy => new() { Travel = new TravelRules { BaseDifficulty = 0, PerDecade = 0, FactWeight = 0, DriftDays = 0, Injury = 0 } };

    private static ExtraordinaryScenarioData Powers(params string[] effects) => new(true,
        [new PowerDescriptor(JumpPower, "test", effects, "Active", [], "Guaranteed", [], [], [], [])]);

    private static void Give(WorldState world, Npc npc) => world.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(
        npc.Id, [JumpPower], true, "active", new ExtraordinaryAppearanceState(1, "", ""), null, 1));

    private static TickContext Context(WorldState world) => new(world, world.Rng, world.Scheduler);

    private static Npc Adult(WorldState world) => world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) is > 20 and < 45);

    private static Npc Body(MultiverseHost host) => PlayerCommands.ControlledBy(host.World, Player)!;

    private static Npc Embodied(MultiverseHost host)
    {
        var npc = Adult(host.World);
        npc.MarkPlayerCharacter(Player);
        Assert.True(host.Gateway.Embody(Player, npc.Id, PossessionMode.Common));
        npc.SetCurrentActionAtMs(ActionType.Idle, host.World.CurrentDate.TotalMilliseconds); // quem dorme não abre passagem
        return npc;
    }

    private static long Money(WorldState world) => world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount)
        + world.Cities.Sum(c => c.Treasury.Amount) + (world.Ground?.Builds.Sum(b => b.Escrow) ?? 0);

    private static long Supply(WorldState world) => world.MoneyMinted.Amount - world.MoneyDestroyed.Amount;

    [Fact]
    public void Traveler_meets_their_other_self_and_both_exist_with_a_link()
    {
        using var host = new MultiverseHost(rules: Easy);
        host.Live(6);
        var me = Adult(host.World);
        var friend = host.World.Npcs.First(n => n.IsAlive && n.Id != me.Id);
        me.CreditWallet(new Money(70));
        host.World.Mint(Context(host.World), new Money(70), "teste");
        host.World.AddNpcMemory(me.Id, MemoryCategory.Episodic, "o dia da partida", 90, 100, [friend.Id], me.CurrentLocation, 50);
        host.World.GetOrCreateRelationship(new RelationshipKey(me.Id, friend.Id), 0).Shift(RelationshipAxis.Trust, 40);
        double skill = me.Skills.Values.Values.DefaultIfEmpty().Max();
        var (mother, coin, wealth, supply, age) = (host.World, me.Wallet.Amount, Money(host.World), Supply(host.World), me.AgeYears(host.World.CurrentDate));

        var jump = host.Service.Jump(3 * DayMs, true, null, "admin", new Voyager(me.Id, ByOrder: true)).Value!;

        var there = host.World;
        var body = there.FindNpc(new NpcId(jump.NpcId!.Value))!;
        var other = there.FindNpc(me.Id)!;
        Assert.NotEqual(me.Id, body.Id);
        Assert.True(body.IsAlive && other.IsAlive);
        Assert.Equal(me.Name, body.Name);
        var link = Assert.Single(there.Multiverse!.Travelers);
        Assert.Equal((body.Id, mother.Seed, me.Id, (NpcId?)me.Id), (link.Body, link.HomeSeed, link.Home, link.Counterpart));
        Assert.Null(body.Household);
        Assert.Null(body.Employer);
        Assert.Null(body.Spouse);
        // corpo, memória, laço e moeda
        Assert.Equal(age, body.AgeYears(there.CurrentDate));
        Assert.Equal(skill, body.Skills.Values.Values.DefaultIfEmpty().Max());
        Assert.Contains(there.CanonicalMemories, m => m.OwnerId == body.Id && m.Content == "o dia da partida" && m.Participants.Contains(friend.Id));
        Assert.True(there.GetOrCreateRelationship(new RelationshipKey(body.Id, friend.Id), 0).Trust > 30);
        Assert.Equal(coin, body.Wallet.Amount);
        // quem fica dá pela falta; a moeda saiu de um lado e entrou no outro
        Assert.True(mother.FindNpc(me.Id)!.IsAway);
        Assert.Equal(-coin, Supply(mother) - supply);
        Assert.Equal(-coin, Money(mother) - wealth);
        var before = host.Library.LoadDormant(jump.Universe!.ParentId!.Value);
        Assert.True(before.FindNpc(me.Id)!.IsAway);
        Assert.Null(Assert.Single(before.Multiverse!.Absent).InTransit);
    }

    /// <summary>Aceite da #690: o jogador vai, volta e a casa dele envelheceu o tempo certo.</summary>
    [Fact]
    public void Player_goes_and_returns_to_a_home_aged_by_the_time_away()
    {
        using var host = new MultiverseHost(rules: Easy, powers: Powers("multiverse.jump:3600", "multiverse.cross"));
        host.Live(10);
        var me = Embodied(host);
        Give(host.World, me);
        var home = host.Library.CurrentId;
        var house = host.World.FindHousehold(me.Household!.Value)!.Id;
        var relative = host.World.Npcs.First(n => n.IsAlive && n.Id != me.Id);
        long bornMs = me.BirthDate.TotalMilliseconds;

        var jump = host.Service.Jump(4 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Value!;
        Assert.Equal(MultiverseService.Preparing, jump.Outcome); // #1167: nem sem passagem declarada quem joga atravessa na hora
        host.Through(Player);
        var child = host.Library.CurrentId;
        Assert.NotEqual(home, child);
        Assert.Equal(["traveler"], host.View(child).AnchorKinds.Except(["active"]));
        Assert.Contains("homeOfTraveler", host.View(home).AnchorKinds);
        for (int day = 0; day < 30; day++) // quem joga come e dorme: um corpo conduzido e parado morreria de fome
        {
            var mine = Body(host);
            foreach (string need in new[] { "hunger", "thirst", "sleep" }) mine.SetBuiltinNeedAtMs(need, 100, host.World.CurrentDate.TotalMilliseconds);
            mine.SetHealth(100);
            host.Live(1);
        }
        var abroad = Body(host);
        long livedMs = host.World.CurrentDate.TotalMilliseconds - abroad.BirthDate.TotalMilliseconds;

        var entered = host.Service.Enter(home, host.Service.VoyagerOf(Player));
        Assert.True(entered.Ok, entered.Error);
        host.Through(Player);
        var job = host.Service.CurrentJob!;
        Assert.False(job.Failed, job.Error);
        Assert.Equal((true, home, me.Id.Value), (job.Entered, host.Library.CurrentId, job.NpcId!.Value));

        // a casa andou 30 dias, como quem viajou: nem antes, nem depois (fora os segundos das passagens; a dívida se paga em horas cheias)
        Assert.InRange(host.World.CurrentDate.TotalMilliseconds, 40 * DayMs, 40 * DayMs + WorldMillis.PerHour);
        var back = Body(host);
        Assert.Equal((me.Id, house), (back.Id, back.Household!.Value));
        Assert.InRange(host.World.CurrentDate.TotalMilliseconds - back.BirthDate.TotalMilliseconds - livedMs, 0, WorldMillis.PerHour);
        Assert.InRange(Math.Abs(bornMs - back.BirthDate.TotalMilliseconds), 0, WorldMillis.PerHour);
        Assert.Null(back.DisappearedAtTick);
        Assert.NotNull(host.World.FindNpc(relative.Id));
        Assert.Empty(host.World.Multiverse!.Absent);
        Assert.DoesNotContain("homeOfTraveler", host.View(home).AnchorKinds);
        host.Live(5); // e o mundo segue com ele
        Assert.InRange(host.World.CurrentDate.TotalMilliseconds, 45 * DayMs, 45 * DayMs + WorldMillis.PerHour);
    }

    [Fact]
    public void Crossing_without_power_or_artifact_is_refused_and_costs_nothing()
    {
        using var host = new MultiverseHost(rules: Easy with { Artifacts = [new TravelArtifact(7, Consumed: true)] });
        host.Live(3);
        var me = Embodied(host);
        string hash = WorldSnapshot.CanonicalHash(host.World);
        Assert.Equal(403, host.Service.Jump(DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Status);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(host.World));

        me.TakeCarried();
        Assert.True(me.PickUp(new ResourceType(7), 2, 10).IsSuccess);
        var jump = host.Service.Jump(DayMs, true, null, Player, host.Service.VoyagerOf(Player));
        Assert.True(jump.Ok, jump.Error);
        host.Through(Player);
        Assert.Equal((7, 1L), (Body(host).CarriedResourceId, Body(host).CarriedQuantity)); // um se gastou na travessia
    }

    [Fact]
    public void Player_cannot_drag_another_player_to_a_different_universe()
    {
        using var host = new MultiverseHost(rules: Easy, powers: Powers("multiverse.jump:3600"));
        host.Live(3);
        var me = Embodied(host);
        Give(host.World, me);
        var other = host.World.Npcs.First(n => n.IsAlive && n.ControllerId is null && n.AgeYears(host.World.CurrentDate) > 20);
        Assert.True(host.Gateway.Embody("outro", other.Id, PossessionMode.Common));
        Assert.Equal(409, host.Service.Jump(DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Status);
        Assert.Single(host.Service.Universes());
        Assert.True(host.Service.Jump(DayMs, true, null, "admin", host.Service.VoyagerOf(Player)! with { ByOrder = true }).Ok); // o admin pode
    }

    /// <summary>Outro jogador entrou enquanto o destino era vivido: quem ia não leva ninguém junto, e o mundo aberto segue sendo o dele.</summary>
    [Fact]
    public void Visit_fails_with_the_reason_if_another_player_joins_before_the_arrival()
    {
        using var host = new MultiverseHost(rules: Easy, powers: Powers("multiverse.jump:3600", "multiverse.cross"));
        host.Live(3);
        var me = Embodied(host);
        Give(host.World, me);
        var line = host.Service.Jump(DayMs, false, null, "admin").Value!.Universe!.Id;
        host.Live(1);
        var home = host.Library.CurrentId;
        var entered = host.Service.Enter(line, host.Service.VoyagerOf(Player));
        Assert.True(entered.Ok, entered.Error);
        host.Through(Player, until: () => host.World.Multiverse!.OngoingOf(me.Id)!.Step == PassageStep.Pass);
        lock (host.Library.Gate) // ele passa, e o destino ainda vai viver o que falta
        {
            host.Host.Clock.Tick(host.World, 2000);
            Assert.True(host.Service.Passages(Player)!.Leaving);
            var other = host.World.Npcs.First(n => n.IsAlive && n.ControllerId is null && n.AgeYears(host.World.CurrentDate) > 20);
            Assert.True(host.Gateway.Embody("outro", other.Id, PossessionMode.Common));
        }
        host.Through(Player);
        var job = host.Service.CurrentJob!;
        Assert.Equal((true, true, false), (job.Done, job.Failed, job.Entered));
        Assert.Contains("outro jogador", job.Error, StringComparison.Ordinal);
        Assert.Equal(home, host.Library.CurrentId);
        Assert.False(Body(host).IsAway);
        Assert.False(host.Library.Waits!());
    }

    [Fact]
    public void Power_reaches_only_as_far_as_it_declares()
    {
        using var host = new MultiverseHost(rules: Easy, powers: Powers("multiverse.jump:2"));
        host.Live(6);
        Give(host.World, Embodied(host));
        Assert.Equal(409, host.Service.Jump(DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Status);
        Assert.True(host.Service.Jump(5 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Ok);
    }

    [Fact]
    public void History_resists_failure_hurts_critical_hurts_twice_and_nobody_dies_of_it()
    {
        var rules = new MultiverseRules { Travel = new TravelRules { BaseDifficulty = 14, MaxDifficulty = 40, Injury = 30, DriftDays = 5 } };
        using var host = new MultiverseHost(rules: rules);
        host.Live(12);
        var npc = Adult(host.World);
        var ctx = Context(host.World);
        var seen = new Dictionary<ResolutionResult, CrossingAttempt>();
        for (int i = 0; i < 200; i++)
        {
            npc.SetHealth(100);
            var attempt = CrossingRoll.Attempt(host.World, ctx, npc, 6 * DayMs);
            Assert.Equal(100 - attempt.Injury, npc.Health);
            seen.TryAdd(attempt.Result, attempt);
        }
        Assert.Equal(5, seen.Count);
        Assert.Equal((0, 30, 30, 60), (seen[ResolutionResult.Success].Injury, seen[ResolutionResult.PartialSuccess].Injury,
            seen[ResolutionResult.Failure].Injury, seen[ResolutionResult.CriticalFailure].Injury));
        Assert.Equal(6 * DayMs, seen[ResolutionResult.Success].ToMs);
        Assert.NotEqual(6 * DayMs, seen[ResolutionResult.PartialSuccess].ToMs);
        Assert.False(seen[ResolutionResult.Failure].Opened);

        npc.SetHealth(10);
        for (int i = 0; i < 40; i++) CrossingRoll.Attempt(host.World, ctx, npc, 6 * DayMs);
        Assert.Equal((1, true), (npc.Health, npc.IsAlive));
    }

    [Fact]
    public void Failed_jump_opens_no_line_and_leaves_the_traveler_hurt_at_home()
    {
        var rules = new MultiverseRules { Travel = new TravelRules { BaseDifficulty = 40, MaxDifficulty = 40, Injury = 20 } };
        using var host = new MultiverseHost(rules: rules, powers: Powers("multiverse.jump:3600"));
        host.Live(4);
        var me = Embodied(host);
        Give(host.World, me);
        me.SetHealth(90);
        Assert.True(host.Service.Jump(DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Ok);
        host.Through(Player);
        var end = host.Service.Passages(Player)!;
        Assert.Equal(("open", null, false, false), (end.Last!.Step, end.Last.Cause, end.Last.Refund, end.Leaving)); // a tela sabe que a história não cedeu
        Assert.Equal(90 - me.Health, end.Last.Injury);
        Assert.Single(host.Service.Universes());
        Assert.True(me.Health < 90 && me.ControllerId == Player);
    }

    /// <summary>O poder usado dentro do mundo por quem ninguém conduz: ele parte sozinho e só chega quando a história de lá é vivida.</summary>
    [Fact]
    public void Person_who_opens_the_way_leaves_alone_and_arrives_when_the_line_is_lived()
    {
        using var host = new MultiverseHost(rules: Easy, powers: Powers("multiverse.jump:2"));
        host.Live(5);
        var npc = Adult(host.World);
        var mother = host.Library.CurrentId;
        host.World.TouchMultiverse().Request(new CrossingRequest(npc.Id, host.World.CurrentDate.TotalMilliseconds, JumpPower, 3 * DayMs));
        host.Library.Save(host.World);
        Assert.Single(host.World.Multiverse!.Requests); // gravar não é hora de partir: a hora é a virada do dia
        host.Live(1);

        Assert.True(host.World.FindNpc(npc.Id)!.IsAway);
        Assert.Empty(host.World.Multiverse!.Requests);
        Assert.Equal(mother, host.Library.CurrentId);
        var child = host.Service.Universes().Single(u => u.Id != mother);
        Assert.Equal(["traveler"], child.AnchorKinds);
        Assert.Equal(0, child.DivergeMs); // quem não escolhe a hora volta à virada de mês
        host.Live(10);

        Assert.True(host.Enter(child.Id).Entered);
        var link = Assert.Single(host.World.Multiverse!.Travelers);
        Assert.Equal((DayMs, npc.Id), (link.ArrivedAtMs, link.Home)); // chegou na primeira virada de dia da linha e viveu nela
        Assert.Equal(10 * DayMs, host.World.CurrentDate.TotalMilliseconds);
        Assert.True(host.Enter(mother).Entered);
        Assert.True(host.Enter(child.Id).Entered);
        Assert.Single(host.World.Multiverse!.Travelers); // não chega duas vezes
    }

    /// <summary>O mesmo mundo, com alguém que abriu a passagem no meio do dia: aberto, gravado a cada hora ou parado e vivido depois, ele parte
    /// no mesmo dia e a história da mãe é a mesma.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Departure_does_not_depend_on_when_the_world_is_saved_or_who_is_watching(bool jump)
    {
        (string Hash, Guid[] Lines, long GoneAt) Tell(bool hourly, bool dormant)
        {
            using var host = new MultiverseHost(rules: Easy, powers: Powers("multiverse.jump:2", "multiverse.cross"));
            var home = host.Library.CurrentId;
            var far = host.Service.CreateForeign(new(File.ReadAllText(Path.Combine(MultiverseServiceTests.RepoRoot(), "scenarios", "default.json")), "Longe")).Value!;
            host.Live(4);
            for (int h = 0; h < 5; h++) host.Host.Clock.Tick(host.World);
            var npc = Adult(host.World);
            host.World.TouchMultiverse().Request(new CrossingRequest(npc.Id, host.World.CurrentDate.TotalMilliseconds, JumpPower, jump ? 3 * DayMs : null));
            host.Library.Save(host.World);
            if (dormant)
            {
                Assert.True(host.Enter(far.Id).Entered);
                for (int h = 0; h < 19 + 20 * 24; h++) host.Host.Clock.Tick(host.World);
                host.Library.Save(host.World);
                Assert.True(host.Enter(home).Entered);
            }
            else
                for (int h = 0; h < 19 + 20 * 24; h++)
                {
                    host.Host.Clock.Tick(host.World);
                    if (hourly) host.Library.Save(host.World);
                }
            Assert.Equal(25 * DayMs, host.World.CurrentDate.TotalMilliseconds);
            var gone = Assert.Single(host.World.Multiverse!.Absent);
            Assert.Equal(npc.Id, gone.Home);
            return (WorldSnapshot.CanonicalHash(host.World), [.. host.Service.Universes().Select(u => u.Id).Order()], host.World.FindNpc(npc.Id)!.DisappearedAtTick!.Value);
        }

        var open = Tell(hourly: false, dormant: false);
        Assert.Equal(5 * 24, open.GoneAt);
        foreach (var other in new[] { Tell(hourly: true, dormant: false), Tell(hourly: false, dormant: true) })
        {
            Assert.Equal((open.Hash, open.GoneAt), (other.Hash, other.GoneAt));
            Assert.Equal(open.Lines, other.Lines);
        }
    }

    /// <summary>Sem lugar para mais uma linha, a passagem de quem mora no mundo falha nele: ninguém é apagado, ele se fere e a história conta.</summary>
    [Fact]
    public void Person_who_opens_the_way_in_a_full_multiverse_is_hurt_and_stays()
    {
        using var host = new MultiverseHost(rules: Easy with { MaxUniverses = 1, Travel = Easy.Travel with { Injury = 20 } }, powers: Powers("multiverse.jump:2"));
        host.Live(3);
        var npc = Adult(host.World);
        npc.SetHealth(90);
        host.World.TouchMultiverse().Request(new CrossingRequest(npc.Id, host.World.CurrentDate.TotalMilliseconds, JumpPower, DayMs));
        host.Live(1);
        Assert.False(host.World.FindNpc(npc.Id)!.IsAway);
        Assert.InRange(host.World.FindNpc(npc.Id)!.Health, 1, 75);
        Assert.Single(host.Service.Universes());
        Assert.Contains(host.Library.Repository.LoadEvents(BranchId.Root), e => e.Kind == nameof(WorldEventKind.CrossingWentWrong) && e.Payload.Contains($"{npc.Id.Value}", StringComparison.Ordinal));
    }

    [Fact]
    public void Crossing_cut_in_the_middle_gives_the_person_back()
    {
        using var host = new MultiverseHost(rules: Easy);
        host.Live(4);
        var npc = Adult(host.World);
        npc.CreditWallet(new Money(5));
        var (coin, supply, health) = (npc.Wallet.Amount, Supply(host.World), npc.Health);
        Crossing.Leave(host.World, Context(host.World), npc, 123); // o processo caiu antes de o registro saber
        Assert.True(host.World.FindNpc(npc.Id)!.IsAway);
        host.Live(1);

        var back = host.World.FindNpc(npc.Id)!;
        Assert.Equal((true, coin, health, supply), (back.IsAlive, back.Wallet.Amount, back.Health, Supply(host.World)));
        Assert.Empty(host.World.Multiverse!.Absent);
    }

    [Fact]
    public void Pregnant_traveler_keeps_the_pregnancy_and_its_time()
    {
        using var host = new MultiverseHost(rules: Easy, population: 30);
        host.Live(20);
        var world = host.World;
        var father = world.Npcs.First(n => n.IsAlive && n.Sex == Sex.Male);
        var mother = world.Npcs.First(n => n.IsAlive && n.Sex == Sex.Female && n.PregnantUntil is null && n.AgeYears(world.CurrentDate) is > 18 and < 45);
        long tick = world.CurrentDate.TotalHours;
        mother.BecomePregnant(world.CurrentDate.AddDays(30));
        mother.SetReproduction((mother.Reproduction ?? new ReproductiveState()) with { Pregnancy = new PregnancyState(tick - 24 * 240, tick + 24 * 30, father.Id.Value, "F", 270, false) });

        var jump = host.Service.Jump(5 * DayMs, true, null, "admin", new Voyager(mother.Id, ByOrder: true)).Value!;
        var body = host.World.FindNpc(new NpcId(jump.NpcId!.Value))!;
        Assert.Equal(35 * MultiverseHost.Day, body.Reproduction!.Pregnancy!.EndTick);
        Assert.Equal(35 * DayMs, body.PregnantUntil!.Value.TotalMilliseconds);
        Assert.Equal(father.Id.Value, body.Reproduction.Pregnancy.FatherId);
        Assert.Contains(host.World.PendingEvents, e => e.SystemName == NatalitySystem.SystemName && e.Payload!.StartsWith($"{body.Id.Value}|", StringComparison.Ordinal));
        Assert.Null(world.FindNpc(mother.Id)!.PregnantUntil);
    }

    [Fact]
    public void Foreign_universe_receives_a_stranger_without_other_self()
    {
        using var host = new MultiverseHost(rules: Easy);
        using var elsewhere = new MultiverseHost(seed: 77);
        host.Live(4);
        var npc = Adult(host.World);
        var capsule = Crossing.Leave(host.World, Context(host.World), npc, elsewhere.World.Seed);
        elsewhere.Live(1);
        var body = Crossing.Arrive(elsewhere.World, Context(elsewhere.World), capsule);
        Assert.Null(Assert.Single(elsewhere.World.Multiverse!.Travelers).Counterpart);
        Assert.Null(body.MotherId);
        Assert.Empty(elsewhere.World.RelationshipTargetsOf(body.Id));
        elsewhere.Live(10);
        Assert.Equal(WorldSnapshot.CanonicalHash(elsewhere.World), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(elsewhere.World))));
    }

    /// <summary>Um visitante com moeda numa linha, e a cópia dele que nasce quando essa linha se ramifica: os dois têm a mesma casa.</summary>
    private static (Guid Home, Guid Line, Guid Copy, NpcId Body, NpcId AtHome, long Coin) Twins(MultiverseHost host)
    {
        host.Live(4);
        var home = host.Library.CurrentId;
        var me = Adult(host.World);
        me.CreditWallet(new Money(70));
        host.World.Mint(Context(host.World), new Money(70), "teste");
        host.Library.Save(host.World);
        var jump = host.Service.Jump(2 * DayMs, true, null, "admin", new Voyager(me.Id, ByOrder: true)).Value!;
        var body = new NpcId(jump.NpcId!.Value);
        long coin = host.World.FindNpc(body)!.Wallet.Amount;
        var line = host.Library.CurrentId;
        var copy = host.Service.Jump(host.World.CurrentDate.TotalMilliseconds, false, null, "admin").Value!.Universe!.Id;
        return (home, line, copy, body, me.Id, coin);
    }

    private static long Send(MultiverseHost host, Guid from, NpcId body, Guid to)
    {
        if (host.Library.CurrentId != from) Assert.True(host.Enter(from).Entered);
        var sent = host.Service.Enter(to, new Voyager(body, ByOrder: true));
        Assert.True(sent.Ok, sent.Error);
        host.Wait();
        var job = host.Service.Job(sent.Value!.JobId)!;
        Assert.True(job.Entered, job.Error);
        return job.NpcId!.Value;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Both_the_visitor_and_the_copy_a_fork_made_of_them_get_home_with_what_they_carry(bool copyFirst)
    {
        using var host = new MultiverseHost(rules: Easy);
        var t = Twins(host);
        Assert.True(t.Coin >= 70);
        long before = Supply(host.Library.LoadDormant(t.Home));

        long first = Send(host, copyFirst ? t.Copy : t.Line, t.Body, t.Home);
        Assert.Equal(!copyFirst, first == t.AtHome.Value); // a casa e o corpo de casa esperam o original
        Assert.Equal(copyFirst, host.World.FindNpc(t.AtHome)!.IsAway);
        long second = Send(host, copyFirst ? t.Line : t.Copy, t.Body, t.Home);

        var (original, copy) = copyFirst ? (second, first) : (first, second);
        Assert.Equal(t.AtHome.Value, original);
        Assert.NotEqual(original, copy);
        foreach (long id in new[] { original, copy }) Assert.True(host.World.FindNpc(new NpcId(id))!.IsAlive);
        Assert.Equal(t.AtHome, host.World.Multiverse!.LinkOf(new NpcId(copy))!.Counterpart);
        Assert.Empty(host.World.Multiverse.Absent);
        Assert.Equal(2 * t.Coin, Supply(host.World) - before);

        // quem fica some da linha dele, e volta a ela no mesmo corpo
        Assert.Equal(t.Body.Value, Send(host, t.Home, new NpcId(copy), t.Copy));
    }

    /// <summary>O original a caminho de casa só existe na cápsula do registro: a cópia partir para o mesmo lugar não a pode apagar.</summary>
    [Fact]
    public void Copy_leaving_does_not_erase_the_original_still_on_the_way()
    {
        using var host = new MultiverseHost(rules: Easy, powers: Powers("multiverse.cross"));
        var t = Twins(host);
        foreach (var line in new[] { t.Line, t.Copy })
        {
            if (host.Library.CurrentId != line) Assert.True(host.Enter(line).Entered);
            host.World.TouchMultiverse().Request(new CrossingRequest(t.Body, host.World.CurrentDate.TotalMilliseconds, JumpPower));
            host.Live(1);
            Assert.True(host.World.FindNpc(t.Body)!.IsAway);
        }
        Assert.Equal(2, host.Service.Registry()!.Crossings.Count(c => c.To == t.Home && c.Waiting is not null));
        Assert.True(host.Enter(t.Home).Entered);
        host.Live(1);
        Assert.False(host.World.FindNpc(t.AtHome)!.IsAway);
        Assert.Equal(t.AtHome, Assert.Single(host.World.Multiverse!.Travelers).Home);
        Assert.Empty(host.Service.Registry()!.Crossings);
    }

    /// <summary>O jogador volta a um instante em que ele mesmo jogava (ou, com <paramref name="away"/>, em que o personagem dele esperava fora do
    /// mundo): o outro eu não some quando ele chega, segue a vida dele.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Other_self_the_player_was_driving_then_keeps_living_when_the_player_arrives(bool away)
    {
        using var host = new MultiverseHost(rules: Easy);
        host.Live(1);
        var me = Embodied(host);
        LiveFed(1);
        if (away) Assert.Equal(1, host.Gateway.ReleaseBodiesOnOpen());
        Assert.Equal(away, me.IsAway);
        LiveFed(1);
        if (away) Assert.True(host.Gateway.Embody(Player, me.Id, PossessionMode.Common));
        LiveFed(1);

        var jump = host.Service.Jump(3 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)! with { ByOrder = true }).Value!;
        var body = Body(host);
        var other = host.World.FindNpc(me.Id)!;
        Assert.Equal((jump.NpcId, Player), (body.Id.Value, body.PlayerCharacterOf));
        Assert.NotEqual(me.Id, body.Id);
        Assert.True(other.IsAlive);
        Assert.Equal((null, null, null), (other.ControllerId, other.PlayerCharacterOf, other.DisappearedAtTick));
        host.Live(6); // conduzido e parado, morreria de fome
        Assert.True(host.World.FindNpc(me.Id)!.IsAlive);

        void LiveFed(int days)
        {
            foreach (string need in new[] { "hunger", "thirst", "sleep" }) me.SetBuiltinNeedAtMs(need, 100, host.World.CurrentDate.TotalMilliseconds);
            host.Live(days);
        }
    }

    private const int Cost = 7;

    private static ExtraordinaryScenarioData Costly(int cost = Cost) => new(true,
        [new PowerDescriptor(JumpPower, "test", ["multiverse.cross"], "Active", cost > 0 ? [$"carrier.health:{cost}"] : [], "Guaranteed", [], [], [], [])]);

    /// <summary>Uma linha 30 dias atrás e o jogador que abre, de dentro do mundo, a passagem para ela.</summary>
    private static (Npc Me, Guid Home, Guid Line) OpenFromInside(MultiverseHost host, Action<Npc>? before = null)
    {
        host.Live(1);
        var line = host.Service.Jump(DayMs, false, null, "admin").Value!.Universe!.Id;
        host.Live(29);
        var me = Embodied(host);
        Give(host.World, me);
        for (int h = 1; h < 24; h++) host.Host.Clock.Tick(host.World);
        me.SetHealth(90);
        Assert.True(LivingWorld.Simulation.Extraordinary.Engine.ExtraordinaryInvocationEngine.InvokeAuthored(host.World, Context(host.World), me.Id, JumpPower, me.Id).IsSuccess);
        before?.Invoke(me);
        host.Host.Clock.Tick(host.World);
        host.StepInto(me, Assert.Single(host.World.Multiverse!.Portals!)); // #1453: só vai quem atravessa
        for (int i = 0; i < 100 && (host.World.Multiverse.Portals!.Any(p => !p.Used) || host.World.Multiverse.OngoingOf(me.Id) is not null || host.World.Multiverse.Requests.Count > 0); i++)
            host.Host.Clock.Tick(host.World, 100);
        return (me, host.Library.CurrentId, line);
    }

    [Fact]
    public async Task Long_crossing_opened_by_a_power_stops_when_the_player_cancels_between_rounds()
    {
        using var host = new MultiverseHost(rules: Easy with { CatchUpMaxDays = 1 }, powers: Costly());
        var (me, home, line) = OpenFromInside(host);
        var waited = System.Diagnostics.Stopwatch.StartNew();
        for (bool asked = false; !asked;) // a primeira brecha entre duas rodadas: a última terminou e a próxima ainda monta o mundo
        {
            if (waited.Elapsed.TotalSeconds > 120)
                Assert.Fail($"nenhuma rodada acabou em 120 s: andamento {host.Service.CurrentJob}; quem leva {host.Service.Following.Status} {host.Service.Following.Exception?.InnerException}; "
                    + $"rodada {host.Service.Running.Status}; vivo {me.IsAlive}, de quem {me.ControllerId}; pedidos {string.Join(' ', host.World.Multiverse!.Requests)}; {host.StoryOf(me.Id)}");
            lock (host.Library.Gate)
                if (host.Service.CurrentJob is { Done: true } round)
                {
                    asked = true;
                    Assert.Equal(403, host.Service.Cancel(round.JobId, "outro").Status);
                    Assert.True(host.Service.Cancel(round.JobId, Player).Ok);
                }
        }
        await host.Service.Following;
        var job = host.Service.CurrentJob!;
        Assert.Equal(("cancelled", true, false, false), (job.Stage, job.Done, job.Entered, job.Failed));
        Assert.Equal((home, me.Id), (host.Library.CurrentId, Body(host).Id));
        Assert.True(host.View(line).SimulatedToMs < 10 * DayMs);
        Assert.Equal(409, host.Service.Cancel(job.JobId, Player).Status);
        Assert.False(host.Library.Waits!());
    }

    [Fact]
    public async Task Refused_crossing_tells_the_player_why_and_gives_back_what_the_power_cost()
    {
        int free = await RefusedWith(0);
        Assert.Equal(free, await RefusedWith(Cost)); // a saúde de quem abriu com custo acaba igual à de quem abriu sem

        async Task<int> RefusedWith(int cost)
        {
            using var host = new MultiverseHost(rules: Easy, powers: Costly(cost));
            var (me, home, _) = OpenFromInside(host, me =>
            {
                Assert.Equal(90 - cost, me.Health);
                var other = host.World.Npcs.First(n => n.IsAlive && n.ControllerId is null && n.AgeYears(host.World.CurrentDate) > 20);
                Assert.True(host.Gateway.Embody("outro", other.Id, PossessionMode.Common));
            });
            await host.Service.Following;
            var job = host.Service.CurrentJob!;
            Assert.Equal(("refused", true, true, me.Id.Value), (job.Stage, job.Done, job.Failed, job.NpcId!.Value));
            Assert.Contains("outro jogador", job.Error, StringComparison.Ordinal);
            Assert.Equal(home, host.Library.CurrentId);
            Assert.Contains(host.Library.Repository.LoadEvents(BranchId.Root), e => e.Kind == nameof(WorldEventKind.CrossingWentWrong) && e.Payload == $"{me.Id.Value}|Refused|0");
            string why = CrossingRoll.Tell(CrossingRefusal.Held);
            Assert.Contains(PlayerDiary.Of(host.World, me, Player, null, null), e => e.Text?.EndsWith(why, StringComparison.Ordinal) == true);
            Assert.Contains(host.Service.Timeline(home, 50)!.Events, e => e.Payload == $"{me.Name}: {why}");
            Assert.False(host.Library.Waits!());
            return me.Health;
        }
    }

    /// <summary>O menu de mundos apaga pelos mesmos motivos que a rota do multiverso: nunca com alguém lá dentro ou a caminho.</summary>
    [Fact]
    public void World_menu_does_not_delete_a_line_or_a_home_someone_depends_on()
    {
        using var host = new MultiverseHost(rules: Easy);
        var far = host.Service.CreateForeign(new(File.ReadAllText(Path.Combine(MultiverseServiceTests.RepoRoot(), "scenarios", "default.json")), "Longe")).Value!.Id;
        var t = Twins(host);
        Assert.True(host.Enter(t.Home).Entered);
        Assert.Equal((409, 409), (host.Library.Delete(t.Line), host.Service.Remove(t.Line).Status));
        Assert.Equal(204, host.Library.Delete(t.Copy)); // ali só há quem nasceu com ela
        Assert.Equal(t.AtHome.Value, Send(host, t.Line, t.Body, t.Home));
        Assert.Equal(204, host.Library.Delete(t.Line));

        long gone = Send(host, t.Home, t.AtHome, far);
        Assert.Equal(409, host.Library.Delete(t.Home)); // a raiz é a casa de quem está fora dela
        Send(host, far, new NpcId(gone), t.Home);
        Assert.True(host.Enter(far).Entered);
        Assert.Equal(204, host.Library.Delete(t.Home));
        Assert.Equal([far], host.Service.Universes().Select(u => u.Id));
    }
}
