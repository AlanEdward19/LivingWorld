using LivingWorld.Api.Multiverse;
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
public class TravelerTests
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
        Assert.True(jump.Outcome is "success" or "criticalSuccess" or "partialSuccess", jump.Outcome);
        var child = host.Library.CurrentId;
        Assert.Equal(jump.NpcId, Body(host).Id.Value);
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
        host.Wait();
        var job = host.Service.Job(entered.Value!.JobId)!;
        Assert.False(job.Failed, job.Error);
        Assert.Equal((true, home, me.Id.Value), (job.Entered, host.Library.CurrentId, job.NpcId!.Value));

        // a casa andou 30 dias, como quem viajou: nem antes, nem depois
        Assert.Equal(40 * DayMs, host.World.CurrentDate.TotalMilliseconds);
        var back = Body(host);
        Assert.Equal((me.Id, house), (back.Id, back.Household!.Value));
        Assert.Equal(livedMs, host.World.CurrentDate.TotalMilliseconds - back.BirthDate.TotalMilliseconds);
        Assert.Equal(bornMs, back.BirthDate.TotalMilliseconds);
        Assert.Null(back.DisappearedAtTick);
        Assert.NotNull(host.World.FindNpc(relative.Id));
        Assert.Empty(host.World.Multiverse!.Absent);
        Assert.DoesNotContain("homeOfTraveler", host.View(home).AnchorKinds);
        host.Live(5); // e o mundo segue com ele
        Assert.Equal(45 * DayMs, host.World.CurrentDate.TotalMilliseconds);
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
        Guid jobId;
        lock (host.Library.Gate)
        {
            var entered = host.Service.Enter(line, host.Service.VoyagerOf(Player));
            Assert.True(entered.Ok, entered.Error);
            jobId = entered.Value!.JobId;
            var other = host.World.Npcs.First(n => n.IsAlive && n.ControllerId is null && n.AgeYears(host.World.CurrentDate) > 20);
            Assert.True(host.Gateway.Embody("outro", other.Id, PossessionMode.Common));
        }
        host.Wait();
        var job = host.Service.Job(jobId)!;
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
        var jump = host.Service.Jump(DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Value!;
        Assert.True(jump.Outcome is "failure" or "criticalFailure", jump.Outcome);
        Assert.Null(jump.Universe);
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
}
