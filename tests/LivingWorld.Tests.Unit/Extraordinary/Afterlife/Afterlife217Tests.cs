using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Afterlife;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Opportunity;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.Extraordinary.Afterlife;

/// <summary>#217 (ADR-0079): os quatro casos do além, declarados em dados num cenário e com efeito sobre a vida dos outros: o corpo que
/// não envelhece, a volta da morte, a outra vida lembrada e o fantasma que assombra a casa.</summary>
public sealed partial class Afterlife217Tests
{
    private const string Ageless = "p-a", Raise = "p-b", Reborn = "p-c", Lingers = "p-d", Sees = "p-e", Frees = "p-f", Talks = "p-g";

    private static string Json(string afterlife = "", string raise = "\"soul.restore:40\", \"soul.restore-within:720\"") => $$"""
    { "Extraordinary": { "Enabled": true, {{afterlife}} "Descriptors": [
      { "Id": "p-a", "Source": "s", "Effects": ["soul.hold-age:24:25", "npc.health:2"], "Mode": "Passive", "Costs": ["carrier.hunger:4"],
        "Reliability": "Guaranteed", "ManifestationCondition": "world:tick-cycle:24:12:1" },
      { "Id": "p-b", "Source": "s", "Effects": [{{raise}}], "Mode": "Active", "Costs": ["carrier.health:15"], "Reliability": "Guaranteed" },
      { "Id": "p-c", "Source": "s", "Effects": ["npc.reincarnate:60", "soul.keep-memories:50", "soul.keep-bonds:50"], "Mode": "Triggered", "Reliability": "Guaranteed" },
      { "Id": "p-d", "Source": "s", "Effects": ["soul.persist-as-ghost", "soul.haunt:6:100", "soul.depart-after:2400"], "Mode": "Triggered", "Reliability": "Guaranteed" },
      { "Id": "p-e", "Source": "s", "Effects": ["soul.see-spirits"], "Mode": "Triggered", "Reliability": "Guaranteed" },
      { "Id": "p-f", "Source": "s", "Effects": ["soul.release"], "Mode": "Active", "Costs": ["carrier.sleep:5"], "Reliability": "Guaranteed" },
      { "Id": "p-g", "Source": "s", "Effects": ["mind.commune"], "Mode": "Active", "Reliability": "Guaranteed" }
    ] } }
    """;

    private static ExtraordinaryScenarioData Data(string afterlife = "", string rename = "p-")
    {
        var loaded = ExtraordinaryScenarioLoader.Load(Json(afterlife).Replace("\"p-", "\"" + rename, StringComparison.Ordinal));
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value!;
    }

    private sealed record Arm(WorldState World, WorldClock Clock, AllEvents Sink, TickContext Ctx)
    {
        public long Now => World.CurrentDate.TotalHours;
        public void Days(int days) => Clock.Run(World, (long)days * World.Calendar.HoursPerDay);
        public IEnumerable<WorldEvent> Of(WorldEventKind kind) => Sink.Events.Where(e => e.Kind == kind);
    }

    private sealed class AllEvents : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static Arm Village(ulong seed = 5, ExtraordinaryScenarioData? data = null, CrimeRules? crime = null, int days = 4)
    {
        var (world, _) = ScenarioRunner.Create(seed, extraordinary: data ?? Data(), crimeRules: crime);
        var sink = new AllEvents();
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: world.Extraordinary), sink: sink);
        clock.Run(world, days * world.Calendar.HoursPerDay);
        sink.Events.Clear();
        return new Arm(world, clock, sink, new TickContext(world, world.Rng, world.Scheduler, sink));
    }

    private static void Give(Arm arm, Npc npc, params string[] powers) => arm.World.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(
        npc.Id, powers, true, "active", new ExtraordinaryAppearanceState(1, "", ""), null, 1));

    private static bool Adult(WorldState world, Npc npc) =>
        world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Adult;

    /// <summary>Um casal adulto com uma criança em casa.</summary>
    private static (Npc Dead, Npc Spouse, Npc Child) Family(WorldState world)
    {
        foreach (var home in world.Households.Where(h => h.Dwelling is not null))
        {
            var people = home.Members.Select(m => world.FindNpc(m)!).Where(n => n.IsAlive).ToList();
            var dead = people.FirstOrDefault(n => Adult(world, n) && n.Spouse is not null);
            var spouse = people.FirstOrDefault(n => Adult(world, n) && dead?.Spouse == n.Id);
            var child = people.FirstOrDefault(n => n.AgeYears(world.CurrentDate) is >= 2 and < 14);
            if (dead is not null && spouse is not null && child is not null) return (dead, spouse, child);
        }
        throw new InvalidOperationException("nenhum casal adulto com criança em casa na vila");
    }

    private static void Tie(Arm arm, Npc from, Npc to, double trust, double affection)
    {
        var tie = arm.World.GetOrCreateRelationship(new RelationshipKey(from.Id, to.Id), arm.Now);
        tie.Shift(RelationshipAxis.Trust, trust - tie.Trust);
        tie.Shift(RelationshipAxis.Affection, affection - tie.Affection);
        tie.MarkContact(arm.Now);
    }

    private static void Kill(Arm arm, Npc npc) => NpcDeath.Apply(arm.World, arm.Ctx, npc, WorldEventKind.Accident);

    private static Result<ExtraordinaryInvocationResult> Use(Arm arm, Npc by, string power, Npc target) =>
        ExtraordinaryInvocationEngine.Invoke(arm.World, arm.Ctx, new ExtraordinaryInvocation(arm.World.NextEventId, by.Id, power, target.Id));

    private static Npc Stranger(Arm arm, params Npc[] not) => arm.World.Npcs.First(n => n.IsAlive && Adult(arm.World, n)
        && !not.Contains(n) && not.All(o => n.Household != o.Household && Ties.Bond(arm.World, n, o) < 30));

    // --- borda ---

    [Theory]
    [InlineData("\"Afterlife\": 3,", "Extraordinary.Afterlife")]
    [InlineData("\"Afterlife\": null,", "Extraordinary.Afterlife")]
    [InlineData("\"Afterlife\": { \"KeepBond\": 120 },", "Extraordinary.Afterlife.KeepBond")]
    [InlineData("\"Afterlife\": { \"LeaveAtDread\": 0 },", "Extraordinary.Afterlife.LeaveAtDread")]
    [InlineData("\"Afterlife\": { \"RecallFromAge\": 9, \"RecallToAge\": 4 },", "Extraordinary.Afterlife.RecallToAge")]
    [InlineData("\"Afterlife\": { \"Dreaded\": { \"Salience\": 50, \"Fear\": 2 } },", "Extraordinary.Afterlife.Dreaded")]
    [InlineData("\"Afterlife\": { \"RecallTraces\": [\"SexualAssault\"] },", "RecallTraces")]
    [InlineData("\"Afterlife\": { \"RecallTraces\": [\"Married\"] },", "RecallTraces")]
    [InlineData("\"Afterlife\": { \"RecallTraces\": [22] },", "RecallTraces")]
    [InlineData("\"Afterlife\": { \"RecallTraces\": [\"Place\", \"Place\"] },", "RecallTraces")]
    [InlineData("\"Afterlife\": { \"Outro\": 1 },", "Outro")]
    public void A_wrong_afterlife_block_is_refused_naming_the_field(string block, string field)
    {
        var loaded = ExtraordinaryScenarioLoader.Load(Json(block));
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"soul.restore:40\"", "soul.restore-within")]
    [InlineData("\"soul.restore-within:9\"", "soul.restore ")]
    [InlineData("\"soul.keep-memories:9\"", "npc.reincarnate")]
    [InlineData("\"soul.keep-bonds:9\"", "npc.reincarnate")]
    [InlineData("\"soul.haunt:6:50\"", "soul.persist-as-ghost")]
    [InlineData("\"soul.persist-as-ghost\", \"soul.depart-after:9\"", "soul.haunt")]
    public void A_modifier_without_its_effect_is_refused_naming_the_power(string effects, string missing)
    {
        var loaded = ExtraordinaryScenarioLoader.Load(Json(raise: effects));
        Assert.False(loaded.IsSuccess);
        Assert.Contains("Descriptors[p-b].Effects", loaded.Error, StringComparison.Ordinal);
        Assert.Contains(missing, loaded.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("soul.hold-age:0:20")]
    [InlineData("soul.hold-age:24")]
    [InlineData("soul.restore:101")]
    [InlineData("soul.restore:0")]
    [InlineData("soul.keep-bonds:101")]
    [InlineData("soul.haunt:6:0")]
    [InlineData("soul.haunt:6:101")]
    [InlineData("soul.depart-after:-3")]
    [InlineData("soul.release:2")]
    public void A_token_out_of_range_matches_no_primitive(string token) =>
        Assert.DoesNotContain(new SoulMechanic().Primitives, p => p.Accepts(token));

    // --- o corpo que não envelhece ---

    [Fact]
    public void The_ageless_body_stops_at_its_age_pays_for_it_and_still_dies_of_a_wound()
    {
        var arm = Village();
        var npc = arm.World.Npcs.First(n => n.IsAlive && n.AgeYears(arm.World.CurrentDate) is >= 30 and < 45);
        var control = arm.World.Npcs.First(n => n.IsAlive && n != npc && n.AgeYears(arm.World.CurrentDate) is >= 30 and < 45);
        Give(arm, npc, Ageless);
        npc.SetHealth(60);
        long age = arm.Now - npc.BirthDate.TotalHours, controlAge = arm.Now - control.BirthDate.TotalHours;
        // #167: o frio do mês também pesa no risco, e 60 dias depois é outra estação: compara-se o risco do corpo, sem ela
        double Risk() => MortalitySystem.WindowRisk(arm.World, npc, arm.Now, arm.World.Calendar.HoursPerMonth)
            / LivingWorld.Simulation.Climate.WeatherNow.SeasonHazard(arm.World, arm.Now);
        double risk = Risk();

        arm.Days(60);

        Assert.InRange(arm.Now - npc.BirthDate.TotalHours - age, 0, 48);              // a idade parou
        Assert.Equal(60 * 24, arm.Now - control.BirthDate.TotalHours - controlAge);   // a dos outros não
        Assert.True(npc.Health > 60);
        Assert.Contains(arm.Of(WorldEventKind.ExtraordinaryCostPaid), e => e.Payload.Contains(Ageless, StringComparison.Ordinal));
        npc.SetHealth(60);
        Assert.Equal(risk, Risk(), 4); // e quem lê a idade vê a mesma

        Kill(arm, npc);
        Assert.False(npc.IsAlive); // sem idade não é sem morte
    }

    [Fact]
    public void Below_the_declared_age_the_body_grows_and_nothing_is_paid()
    {
        var arm = Village();
        var child = arm.World.Npcs.First(n => n.IsAlive && n.AgeYears(arm.World.CurrentDate) is >= 5 and < 12);
        Give(arm, child, Ageless);
        long born = child.BirthDate.TotalHours;
        arm.Days(20);
        Assert.Equal(born, child.BirthDate.TotalHours);
        Assert.DoesNotContain(arm.Of(WorldEventKind.ExtraordinaryCostPaid), e => e.Payload.Contains(Ageless, StringComparison.Ordinal));
    }

    [Fact]
    public void Who_cannot_pay_ages_that_day()
    {
        var arm = Village();
        var npc = arm.World.Npcs.First(n => n.IsAlive && n.AgeYears(arm.World.CurrentDate) is >= 30 and < 45);
        Give(arm, npc, Ageless);
        npc.SetHunger(2, arm.Now);
        long born = npc.BirthDate.TotalHours;
        Assert.False(ExtraordinaryInvocationEngine.Invoke(arm.World, arm.Ctx, new ExtraordinaryInvocation(1, npc.Id, Ageless, npc.Id,
            Origin: ExtraordinaryInvocationOrigin.Triggered)).IsSuccess);
        Assert.Equal(born, npc.BirthDate.TotalHours);
    }

    // --- a volta da morte ---

    [Fact]
    public void The_dead_comes_back_in_the_declared_state_to_the_home_where_the_spouse_waits_and_lives_on()
    {
        var arm = Village();
        var (dead, spouse, child) = Family(arm.World);
        Tie(arm, spouse, dead, 90, 90);
        var healer = Stranger(arm, dead);
        Give(arm, healer, Raise);
        long age = arm.Now - dead.BirthDate.TotalHours;
        int before = healer.Health;
        Kill(arm, dead);
        Assert.DoesNotContain(dead.Id, arm.World.FindHousehold(spouse.Household!.Value)!.Members);
        arm.Days(3);
        Assert.False(dead.IsAlive);

        var used = Use(arm, healer, Raise, dead);

        Assert.True(used.IsSuccess, used.Error);
        Assert.True(dead.IsAlive);
        Assert.Equal((40, spouse.Household, age), (dead.Health, dead.Household, arm.Now - dead.BirthDate.TotalHours)); // o corpo não andou morto
        Assert.Contains(dead.Id, arm.World.FindHousehold(spouse.Household!.Value)!.Members);
        Assert.Contains(dead, arm.World.AliveNpcIndex.Alive);
        Assert.Null(dead.Employer); // a vaga foi dada
        Assert.Equal(before - 15, healer.Health);
        Assert.Contains(arm.Of(WorldEventKind.DeadReturned), e => e.Payload.StartsWith($"{dead.Id.Value}|{healer.Id.Value}|3|", StringComparison.Ordinal));
        Assert.Null(arm.World.Afterlife); // nada mais a trazer
        arm.Days(5);
        Assert.True(dead.IsAlive);
        Assert.NotEqual(ActionType.Idle, dead.CurrentAction); // vive: come, dorme, trabalha
        _ = child;
    }

    [Fact]
    public void Who_loved_him_is_glad_and_who_did_not_is_afraid_and_only_those_who_know_react()
    {
        var arm = Village();
        var (dead, spouse, _) = Family(arm.World);
        Tie(arm, spouse, dead, 90, 90);
        var healer = Stranger(arm, dead);
        var other = Stranger(arm, dead, healer);
        Tie(arm, dead, other, 20, 20);
        Tie(arm, other, dead, 20, 20);
        Give(arm, healer, Raise);
        Kill(arm, dead);
        Assert.True(Use(arm, healer, Raise, dead).IsSuccess);

        Resurrection.Learned(arm.World, arm.Ctx, dead, spouse, 95, ReturnNews.Saw, 2, -1);
        Resurrection.Learned(arm.World, arm.Ctx, dead, other, 0, ReturnNews.Saw, 2, -1);

        Assert.Contains(spouse.Psyche!.Memories, m => m.Kind == LifeEventKind.DeadReturned && m.Other == dead.Id.Value);
        Assert.Contains(other.Psyche!.Memories, m => m.Kind == LifeEventKind.DeadReturned && m.Other == dead.Id.Value);
        Assert.True(arm.World.Relationships[new RelationshipKey(spouse.Id, dead.Id)].Trust >= 90);
        Assert.True(arm.World.Relationships[new RelationshipKey(other.Id, dead.Id)].Trust < 20);
    }

    [Fact]
    public void The_news_of_the_dead_runs_by_sight_and_by_mouth()
    {
        var arm = Village();
        var (dead, spouse, _) = Family(arm.World);
        Tie(arm, spouse, dead, 90, 90);
        var healer = Stranger(arm, dead);
        Give(arm, healer, Raise);
        Kill(arm, dead);
        arm.Days(2);
        Assert.True(Use(arm, healer, Raise, dead).IsSuccess);
        arm.Days(3);
        Assert.Contains(arm.Of(WorldEventKind.LearnedAlive), e => e.Payload.StartsWith($"{spouse.Id.Value}|{dead.Id.Value}|", StringComparison.Ordinal));
        Assert.Contains(arm.World.CanonicalMemories.Concat(arm.World.VolatileMemories),
            m => m.OwnerId == spouse.Id && m.Content.Contains($"{dead.Name}", StringComparison.Ordinal) && m.Content.Contains("mort", StringComparison.Ordinal));
    }

    [Fact]
    public void Heirs_who_care_give_back_and_the_one_who_keeps_earns_a_grudge()
    {
        var arm = Village(crime: CrimeRules.Default);
        var (dead, spouse, child) = Family(arm.World);
        var healer = Stranger(arm, dead);
        Give(arm, healer, Raise);
        dead.CreditWallet(new Money(1000));
        Tie(arm, spouse, dead, 90, 90);
        Kill(arm, dead);
        var fallen = arm.World.Afterlife!.FallenOf(dead.Id.Value)!;
        long total = arm.World.Npcs.Sum(n => n.Wallet.Amount);
        long left = fallen.Shares.Sum(s => s.Amount);
        Assert.True(left >= 1000 && fallen.Shares.Count > 0);
        // o cônjuge deixou de se importar: fica com a parte dele
        var keeper = arm.World.Npcs.First(n => n.IsAlive && Adult(arm.World, n) && n != healer && Ties.Bond(arm.World, n, dead) < 60);
        fallen.Shares.Add(new EstateShare(keeper.Id.Value, 10));

        Assert.True(Use(arm, healer, Raise, dead).IsSuccess);

        Assert.True(dead.Wallet.Amount > 0);
        Assert.Equal(total, arm.World.Npcs.Sum(n => n.Wallet.Amount)); // só mudou de mão
        Assert.Contains(arm.Of(WorldEventKind.EstateReclaimed), e => e.Payload == $"{dead.Id.Value}|{keeper.Id.Value}|0|10");
        Assert.Contains(dead.Psyche!.Memories, m => m.Kind == LifeEventKind.Betrayed && m.Other == keeper.Id.Value);
        Assert.Contains(arm.World.Crime!.Grudges, g => g.Holder == dead.Id.Value && g.Target == keeper.Id.Value);
        _ = child;
    }

    [Fact]
    public void Who_married_again_stays_with_the_new_spouse()
    {
        var arm = Village();
        var (dead, spouse, _) = Family(arm.World);
        var healer = Stranger(arm, dead);
        Give(arm, healer, Raise);
        Kill(arm, dead);
        var other = arm.World.Npcs.First(n => n.IsAlive && n.Spouse is null && Adult(arm.World, n) && n != healer);
        spouse.EndMarriage();
        spouse.Marry(other.Id);
        other.Marry(spouse.Id);

        Assert.True(Use(arm, healer, Raise, dead).IsSuccess);

        Assert.Null(dead.Spouse);
        Assert.Equal(other.Id, spouse.Spouse);
        Assert.NotNull(dead.Household);
    }

    /// <summary>A viúva mudou de cidade: ele volta para a casa dela e conta na cidade dela, não na que deixou.</summary>
    [Fact]
    public void Who_comes_back_counts_in_the_city_where_the_family_lives_now()
    {
        var arm = Village();
        var (dead, spouse, _) = Family(arm.World);
        var healer = Stranger(arm, dead);
        Give(arm, healer, Raise);
        Kill(arm, dead);
        var elsewhere = new CityId(new Guid(77, 0, 0, new byte[8]));
        var home = arm.World.FindHousehold(spouse.Household!.Value)!;
        home.JoinCity(elsewhere);
        foreach (var id in home.Members) arm.World.FindNpc(id)!.JoinCity(elsewhere);

        Assert.True(Use(arm, healer, Raise, dead).IsSuccess);

        Assert.Equal((home.Id, elsewhere), (dead.Household!.Value, dead.City));
    }

    /// <summary>Os pais morreram e um vizinho acolheu a criança: o pai que volta e tem teto a leva de volta; a que vive com o outro dos dois fica.</summary>
    [Fact]
    public void The_children_others_took_in_go_back_to_the_parent_who_returns()
    {
        var arm = Village();
        var world = arm.World;
        var (dead, spouse, child) = Family(world);
        SetParent(child, dead);
        SetParent(child, spouse);
        var healer = Stranger(arm, dead);
        Give(arm, healer, Raise);
        var home = world.FindHousehold(dead.Household!.Value)!;
        var neighbour = world.Npcs.First(n => n.IsAlive && Adult(world, n) && n != healer && n.Household is { } h && h != home.Id && !world.FindHousehold(h)!.IsHomeless);
        Kill(arm, dead);
        OrphanCareSystem.Move(world, arm.Ctx, child, neighbour, "comunidade", detach: true);

        Assert.True(Use(arm, healer, Raise, dead).IsSuccess);

        Assert.Equal((home.Id, home.Id), (dead.Household!.Value, child.Household!.Value));
        Assert.Contains(child.Id, home.Members);
        Assert.DoesNotContain(child.Id, world.FindHousehold(neighbour.Household!.Value)!.Members);
    }

    [Fact]
    public void A_child_who_comes_back_never_lives_alone()
    {
        var arm = Village();
        var world = arm.World;
        var (father, mother, child) = Family(world);
        var healer = Stranger(arm, father, child);
        Give(arm, healer, Raise);
        Kill(arm, child);
        foreach (var npc in world.FindHousehold(father.Household!.Value)!.Members.Select(m => world.FindNpc(m)!).ToList()) Kill(arm, npc);
        _ = mother;

        Assert.True(Use(arm, healer, Raise, child).IsSuccess);

        var home = world.FindHousehold(child.Household!.Value)!;
        Assert.Contains(child.Id, home.Members);
        Assert.True(HouseholdRedistribution.HasLivingAdultOrElder(world, home, world.LifeStageRules, world.CurrentDate));
    }

    [Fact]
    public void Past_the_window_or_alive_or_reborn_nobody_brings_back()
    {
        var arm = Village();
        var (dead, spouse, _) = Family(arm.World);
        var healer = Stranger(arm, dead);
        Give(arm, healer, Raise);
        Assert.False(Use(arm, healer, Raise, spouse).IsSuccess);
        Kill(arm, dead);
        arm.Days(31);
        int health = healer.Health;
        Assert.False(Use(arm, healer, Raise, dead).IsSuccess);
        Assert.Equal(health, healer.Health); // e nada é cobrado
        Assert.Null(arm.World.Afterlife?.FallenOf(dead.Id.Value));
    }

    [Fact]
    public void A_carrier_who_loved_the_dead_brings_him_back_on_his_own()
    {
        var arm = Village();
        var (dead, spouse, _) = Family(arm.World);
        Give(arm, spouse, Raise);
        Tie(arm, spouse, dead, 95, 95);
        Assert.Empty(PowerOpportunityProvider.ApplicableTo(arm.World, spouse, arm.Now)); // sem morto, nada a fazer

        Kill(arm, dead);
        var opportunity = Assert.Single(PowerOpportunityProvider.ApplicableTo(arm.World, spouse, arm.Now));
        Assert.Equal(dead.Id, opportunity.SuggestedTarget);
        arm.Days(7);

        Assert.True(dead.IsAlive);
        Assert.Contains(arm.Of(WorldEventKind.DeadReturned), e => e.Payload.StartsWith($"{dead.Id.Value}|{spouse.Id.Value}|", StringComparison.Ordinal));
    }

    /// <summary>#1158: o poder que mira um morto também pesa o que cobra do corpo.</summary>
    [Fact]
    public void Bringing_back_weighs_what_it_takes_from_the_body()
    {
        PowerOpportunity[] Offered(string toll, int hunger = 100)
        {
            string json = Json().Replace("\"Costs\": [\"carrier.health:15\"]", $"\"Costs\": [\"carrier.hunger:15\"]{toll}", StringComparison.Ordinal);
            var arm = Village(data: ExtraordinaryScenarioLoader.Load(json).Value!);
            var (dead, spouse, _) = Family(arm.World);
            Give(arm, spouse, Raise);
            Tie(arm, spouse, dead, 95, 95);
            Kill(arm, dead);
            spouse.SetHunger(hunger, arm.Now);
            return [.. PowerOpportunityProvider.ApplicableTo(arm.World, spouse, arm.Now)];
        }

        const string lethal = ", \"Toll\": { \"Harms\": [{ \"Harm\": \"wound:100\", \"Chance\": 0.5 }] }";
        var (free, risky) = (Assert.Single(Offered("")), Assert.Single(Offered(lethal)));
        Assert.True(risky.EstimatedRisk > free.EstimatedRisk + 0.2, $"{risky.EstimatedRisk} contra {free.EstimatedRisk}");
        Assert.Equal((free.SuggestedTarget, free.Pull), (risky.SuggestedTarget, risky.Pull));
        Assert.Empty(Offered(lethal, hunger: 5)); // não tem com que pagar
    }

    [Fact]
    public void The_player_brings_back_by_the_same_path()
    {
        var arm = Village();
        arm.World.UsePlayers(PlayerRules.Default);
        var (dead, spouse, _) = Family(arm.World);
        Give(arm, spouse, Raise);
        Tie(arm, spouse, dead, 95, 95);
        Assert.True(PlayerCommands.Incarnate(arm.World, arm.Ctx, spouse.Id, "alan").IsSuccess);
        Kill(arm, dead);
        arm.Days(1);
        Assert.False(dead.IsAlive); // quem conduz decide: o motor não o faz por ele

        Assert.True(PlayerCommands.Act(arm.World, spouse.Id, "alan", ActionType.UsePower, Raise).IsSuccess);
        arm.Days(1);

        Assert.True(dead.IsAlive);
    }

    // --- a outra vida ---

    /// <summary>O doador morre, uma criança nasce com o que sobrou dele e cresce até lembrar. Quem o amava é um filho já crescido.</summary>
    private static (Npc Donor, Npc Kin, Npc Baby, Npc Spouse) RebornIn(Arm arm, Action<Npc, Npc>? before = null)
    {
        var world = arm.World;
        var (donor, spouse, baby) = Family(world);
        var kin = world.Npcs.First(n => n.IsAlive && Adult(world, n) && n.Id != donor.Id && n.Id != spouse.Id && n.Household != donor.Household);
        SetParent(kin, donor);
        Give(arm, donor, Reborn);
        Tie(arm, donor, kin, 80, 90);
        Tie(arm, kin, donor, 90, 90);
        Tie(arm, donor, spouse, 100, 100);
        before?.Invoke(donor, spouse);
        Kill(arm, donor);
        NpcInstantiationMechanic.ApplyPendingReincarnation(world, arm.Ctx, baby);
        return (donor, kin, baby, spouse);
    }

    private static void SetParent(Npc child, Npc parent) =>
        typeof(Npc).GetProperty(parent.Sex == Sex.Male ? nameof(Npc.FatherId) : nameof(Npc.MotherId))!.SetValue(child, (NpcId?)parent.Id);

    [Fact]
    public void The_child_keeps_part_of_the_memories_and_bonds_and_knows_the_person_when_it_sees_them()
    {
        var arm = Village();
        var (donor, kin, child, _) = RebornIn(arm);
        var life = arm.World.Afterlife!.PastLifeOf(child.Id.Value)!;
        var kept = life.Kept.Bonds.Single(b => b.Person == kin.Id.Value);
        Assert.Equal((40.0, 45.0), (kept.Trust, kept.Affection)); // metade, a perda que o poder declara
        string streets = $"as ruas de {arm.World.FindCity(donor.City)!.Name}";
        Assert.Contains(new KeptMemory(PastLifeTrace.Place, 50), life.Kept.Memories);

        life.PlaceKnown = true;
        var known = arm.World.GetOrCreateRelationship(new RelationshipKey(child.Id, kin.Id), arm.Now);
        known.Shift(RelationshipAxis.Affection, -known.Affection);
        double back = arm.World.GetOrCreateRelationship(new RelationshipKey(kin.Id, child.Id), arm.Now).Affection;
        foreach (var npc in new[] { child, kin }) npc.SetCurrentActionAtMs(ActionType.Idle, arm.World.CurrentDate.TotalMilliseconds);
        PlayerAbsenceBeside(child, kin, arm.Now);
        life.Kept = life.Kept with { Bonds = [kept] };
        while (child.AgeYears(arm.World.CurrentDate) > 9) child.HoldAge(arm.World.Calendar.HoursPerYear);
        PastLives.Check(arm.World, arm.Ctx, child.Id.Value);

        var recalled = Assert.Single(arm.Of(WorldEventKind.PastLifeRecalled));
        Assert.StartsWith($"{child.Id.Value}|{donor.Id.Value}|{kin.Id.Value}|", recalled.Payload, StringComparison.Ordinal);
        Assert.Equal(45, arm.World.Relationships[new RelationshipKey(child.Id, kin.Id)].Affection, 6);
        Assert.Contains(kin.Psyche!.Memories, m => m.Kind == LifeEventKind.PastLifeMet && m.Other == child.Id.Value);
        Assert.Contains(arm.World.CanonicalMemories.Concat(arm.World.VolatileMemories),
            m => m.OwnerId == child.Id && m.Content.Contains(streets, StringComparison.Ordinal));
        if (recalled.Payload.EndsWith("acolheu", StringComparison.Ordinal))
            Assert.True(arm.World.Relationships[new RelationshipKey(kin.Id, child.Id)].Affection >= back);
    }

    /// <summary>A lista é a permitida: um morto que viveu tudo o que o motor registra só passa o trabalho e o céu, sem nome de ninguém, e nada
    /// do que as lembranças dele dizem por escrito.</summary>
    [Fact]
    public void A_child_never_receives_what_is_not_on_the_allowed_list()
    {
        const string secret = "texto que a criança não pode ouvir";
        var arm = Village();
        var (donor, _, child, spouse) = RebornIn(arm, (donor, spouse) =>
        {
            foreach (var kind in Enum.GetValues<LifeEventKind>().Append((LifeEventKind)250)) // com o tipo vazio e um que ninguém conhece
                donor.SetPsyche((donor.Psyche ?? PsycheState.Empty) with
                {
                    Memories = [.. donor.Psyche?.Memories ?? [], new EpisodicMemory(kind, spouse.Id.Value, arm.Now, 100, arm.Now, donor.CurrentLocation, arm.Now)],
                });
            foreach (var kind in Enum.GetValues<KnowledgeKind>()) // a memória com texto, de cada tipo e sem tipo
                arm.World.AddNpcMemory(donor.Id, MemoryCategory.Episodic, secret, 100, arm.Now, [spouse.Id], donor.CurrentLocation, 50, kind, spouse.Id);
        });
        var kept = arm.World.Afterlife!.PastLifeOf(child.Id.Value)!.Kept;
        Assert.Equal([LifeEventKind.Hired, LifeEventKind.InventionWorked, LifeEventKind.SkySign, LifeEventKind.SkyStruck],
            kept.Lived.Select(m => m.Kind).Distinct().Order());
        Assert.All(kept.Lived, m => Assert.Equal((0L, null, null), (m.Other, m.Place, m.MarkedTick)));
        Assert.NotEmpty(kept.Memories);
        Assert.All(kept.Memories, m => Assert.True(Enum.IsDefined(m.Trace) && m.Person != spouse.Id.Value));
        var known = arm.World.CanonicalMemories.Concat(arm.World.VolatileMemories).Where(m => m.OwnerId == child.Id).Select(m => m.Id).ToHashSet();

        var had = child.Psyche?.Memories.Select(m => m.Kind).ToHashSet() ?? [];
        while (child.AgeYears(arm.World.CurrentDate) > 9) child.HoldAge(arm.World.Calendar.HoursPerYear);
        child.MoveTo(donor.CurrentLocation, arm.Now);
        PastLives.Check(arm.World, arm.Ctx, child.Id.Value); // conhece o lugar: desperta tudo o que passou
        Assert.Single(arm.Of(WorldEventKind.PastLifeRecalled));
        Assert.Subset(new HashSet<LifeEventKind>(had) { LifeEventKind.Hired, LifeEventKind.InventionWorked, LifeEventKind.SkySign, LifeEventKind.SkyStruck },
            child.Psyche!.Memories.Select(m => m.Kind).ToHashSet());
        var woke = arm.World.CanonicalMemories.Concat(arm.World.VolatileMemories).Where(m => m.OwnerId == child.Id && !known.Contains(m.Id)).ToList();
        Assert.Equal(kept.Memories.Count + 1, woke.Count); // uma por tipo permitido, mais a do lugar reconhecido
        Assert.All(woke, m => Assert.True(m.Kind is null && !m.Content.Contains(secret, StringComparison.Ordinal) && !m.Content.Contains(spouse.Name, StringComparison.Ordinal)));
    }

    /// <summary>O par do morto (cônjuge, ex, amante, namoro), quem lhe fez mal e quem não é parente de sangue não passam, por maior que seja o afeto.</summary>
    [Theory]
    [InlineData("conjuge")]
    [InlineData("ex")]
    [InlineData("amante")]
    [InlineData("namoro")]
    [InlineData("amigo")]
    [InlineData("agressor")]
    public void The_pair_of_the_dead_is_never_loved_by_the_child(string how)
    {
        var arm = Village();
        Npc? whom = null;
        var (_, kin, child, _) = RebornIn(arm, (donor, spouse) =>
        {
            whom = how == "conjuge" ? spouse : arm.World.Npcs.First(n => n.IsAlive && Adult(arm.World, n) && n.Id != spouse.Id && n.Id != donor.Id
                && n.FatherId != donor.Id && n.MotherId != donor.Id && donor.MotherId != n.Id && donor.FatherId != n.Id);
            if (how is not ("conjuge" or "amigo")) SetParent(whom, donor); // nem sendo parente
            Tie(arm, donor, whom, 100, 100);
            if (how == "ex") donor.SetUnion((donor.Union ?? new UnionState()) with { FormerSpouse = whom.Id.Value });
            if (how == "amante") whom.SetUnion((whom.Union ?? new UnionState()) with { AffairWith = donor.Id.Value });
            if (how == "namoro") donor.StartCourtship(whom.Id);
            if (how == "agressor")
                donor.SetPsyche((donor.Psyche ?? PsycheState.Empty) with { Memories = [new EpisodicMemory(LifeEventKind.Violence, whom.Id.Value, arm.Now, 90, arm.Now)] });
        });
        var bonds = arm.World.Afterlife!.PastLifeOf(child.Id.Value)!.Kept.Bonds;
        Assert.Contains(bonds, b => b.Person == kin.Id.Value);
        Assert.DoesNotContain(bonds, b => b.Person == whom!.Id.Value);
    }

    private static void PlayerAbsenceBeside(Npc who, Npc to, long tick) => Players.PlayerAbsenceTests.Beside(who, to, tick);

    [Fact]
    public void Who_did_not_love_the_dead_finds_the_child_strange()
    {
        var arm = Village();
        var (donor, _, child, _) = RebornIn(arm);
        var other = Stranger(arm, donor, child);
        var life = arm.World.Afterlife!.PastLifeOf(child.Id.Value)!;
        life.PlaceKnown = true;
        life.Kept = PastLifeKept.Nothing with { Bonds = [new KeptBond(other.Id.Value, 10, 30, 10)] };
        Tie(arm, other, child, 50, 0);
        foreach (var npc in new[] { child, other }) npc.SetCurrentActionAtMs(ActionType.Idle, arm.World.CurrentDate.TotalMilliseconds);
        PlayerAbsenceBeside(child, other, arm.Now);
        while (child.AgeYears(arm.World.CurrentDate) > 9) child.HoldAge(arm.World.Calendar.HoursPerYear);
        PastLives.Check(arm.World, arm.Ctx, child.Id.Value);
        Assert.EndsWith("estranhou", Assert.Single(arm.Of(WorldEventKind.PastLifeRecalled)).Payload, StringComparison.Ordinal);
        Assert.Equal(30, arm.World.Relationships[new RelationshipKey(other.Id, child.Id)].Trust, 6);
    }

    [Fact]
    public void Who_lives_another_life_is_not_brought_back()
    {
        var arm = Village();
        var (donor, _, _, spouse) = RebornIn(arm);
        Give(arm, spouse, Raise);
        Assert.False(Use(arm, spouse, Raise, donor).IsSuccess);
    }

    // --- o fantasma ---

    [Fact]
    public void The_ghost_haunts_the_home_until_the_family_that_did_not_love_him_leaves_and_nobody_moves_in()
    {
        // a mesma vila, a mesma morte: só um dos mortos fica como fantasma
        var (haunted, home, building, ghost) = DeadAtHome(Lingers);
        var (plain, same, _, _) = DeadAtHome(Reborn);

        Assert.Contains(haunted.Of(WorldEventKind.GhostNoticed), e => e.Payload.Contains($"|{ghost.Id.Value}|", StringComparison.Ordinal));
        Assert.Contains(haunted.Of(WorldEventKind.HouseAbandoned), e => e.Payload == $"{home.Id.Value}|{building.Value}|{ghost.Id.Value}");
        Assert.NotEqual(building, home.Dwelling);
        Assert.True(Haunting.Shunned(haunted.World, building));
        Assert.DoesNotContain(haunted.World.Households, h => !h.IsEmpty && h.Dwelling == building);
        Assert.Equal(building, same.Dwelling); // sem fantasma, a família segue em casa
        Assert.False(Haunting.Shunned(plain.World, building));
    }

    private static (Arm Arm, Household Home, BuildingId Building, Npc Dead) DeadAtHome(string power)
    {
        var arm = Village();
        var (dead, _, _) = Family(arm.World);
        var home = arm.World.FindHousehold(dead.Household!.Value)!;
        var building = home.Dwelling!.Value;
        foreach (var id in home.Members.Where(m => m != dead.Id).ToList()) Unloved(arm, arm.World.FindNpc(id)!, dead);
        Give(arm, dead, power);
        Kill(arm, dead);
        Assert.Equal(power == Lingers, dead.IsGhost);
        arm.Days(20);
        return (arm, home, building, dead);
    }

    [Fact]
    public void Who_talks_with_the_ghost_learns_whom_it_saw_and_fears_it_less()
    {
        var arm = Village();
        var (dead, spouse, child) = Family(arm.World);
        Give(arm, dead, Lingers);
        Give(arm, spouse, Talks);
        Kill(arm, dead);
        var haunting = arm.World.Afterlife!.HauntingOf(dead.Id.Value)!;
        haunting.Witnesses.Add(child.Id.Value);
        haunting.Dread.Add(new HouseholdDread { Household = spouse.Household!.Value.Value, Value = 80 });

        var opportunity = Assert.Single(PowerOpportunityProvider.ApplicableTo(arm.World, spouse, arm.Now));
        Assert.Equal((dead.Id, 80.0), (opportunity.SuggestedTarget!.Value, opportunity.Pull!.Value));
        var used = Use(arm, spouse, Talks, dead);

        Assert.True(used.IsSuccess, used.Error);
        Assert.Contains(arm.World.CanonicalMemories.Concat(arm.World.VolatileMemories),
            m => m.OwnerId == spouse.Id && m.Content.Contains(child.Name, StringComparison.Ordinal) && m.Content.Contains(dead.Name, StringComparison.Ordinal));
        Assert.Equal(55, haunting.Dread.Single().Value);
    }

    /// <summary>Quem mora com ele não é parente nem gosta dele (o parentesco puxa por si).</summary>
    private static void Unloved(Arm arm, Npc member, Npc dead)
    {
        if (member.Spouse == dead.Id) { member.EndMarriage(); dead.EndMarriage(); }
        Tie(arm, member, dead, 0, 0);
    }

    [Fact]
    public void Who_loved_him_sees_him_and_misses_him_others_only_hear_and_a_seer_sees()
    {
        var arm = Village();
        var world = arm.World;
        var (dead, spouse, _) = Family(world);
        Tie(arm, spouse, dead, 95, 95);
        var guest = Stranger(arm, dead, spouse);
        var seer = Stranger(arm, dead, spouse, guest);
        Give(arm, seer, Sees);
        Give(arm, dead, Lingers);
        Kill(arm, dead);
        var haunting = world.Afterlife!.HauntingOf(dead.Id.Value)!;
        var building = world.FindBuilding(new BuildingId(haunting.Building!.Value))!;
        foreach (var npc in new[] { spouse, guest, seer })
        {
            npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
            npc.MoveTo(building.Position!.Value, arm.Now);
            npc.EnterBuilding(building.Id, default, default);
        }
        Haunting.Appear(world, arm.Ctx, dead.Id.Value);

        string How(Npc npc) => arm.Of(WorldEventKind.GhostNoticed).Single(e => e.Payload.StartsWith($"{npc.Id.Value}|", StringComparison.Ordinal)).Payload.Split('|')[2];
        Assert.Equal(("viu", "ouviu", "viu"), (How(spouse), How(guest), How(seer)));
        Assert.Contains(guest.Psyche!.Memories, m => m.Kind == LifeEventKind.SawGhost && m.Other == dead.Id.Value);
    }

    /// <summary>O corpo conduzido no térreo só tem a célula (sem interior): na casa ele percebe o fantasma como qualquer um; fora dela, não.</summary>
    [Fact]
    public void A_driven_body_inside_the_house_perceives_the_ghost_too()
    {
        var arm = Village();
        var world = arm.World;
        var (dead, spouse, _) = Family(world);
        var guest = Stranger(arm, dead, spouse);
        Give(arm, dead, Lingers);
        Kill(arm, dead);
        var building = world.FindBuilding(new BuildingId(world.Afterlife!.HauntingOf(dead.Id.Value)!.Building!.Value))!;
        Assert.True(PlayerCommands.Incarnate(world, arm.Ctx, guest.Id, "alan", PossessionMode.Full).IsSuccess);
        if (guest.Interior is not null) guest.ExitBuilding();
        bool Noticed() => arm.Of(WorldEventKind.GhostNoticed).Any(e => e.Payload.StartsWith($"{guest.Id.Value}|", StringComparison.Ordinal));

        var (_, doorstep) = PlayerGround.DoorOf(building)!.Value;
        guest.MoveTo(doorstep, arm.Now);
        Haunting.Appear(world, arm.Ctx, dead.Id.Value);
        Assert.False(Noticed());

        guest.MoveTo(PlayerGround.DoorOf(building)!.Value.Door, arm.Now);
        Assert.Null(guest.Interior);
        Haunting.Appear(world, arm.Ctx, dead.Id.Value);
        Assert.True(Noticed());
    }

    /// <summary>#783: o canal de quem conduz o corpo recebe a aparição como o corpo a percebe, e quem não percebe não recebe nada.</summary>
    [Fact]
    public void Each_player_is_told_of_the_ghost_only_what_the_body_perceives()
    {
        var arm = Village();
        var world = arm.World;
        var (dead, spouse, _) = Family(world);
        Tie(arm, spouse, dead, 95, 95);
        var guest = Stranger(arm, dead, spouse);
        var away = Stranger(arm, dead, spouse, guest);
        Give(arm, dead, Lingers);
        Kill(arm, dead);
        var building = world.FindBuilding(new BuildingId(world.Afterlife!.HauntingOf(dead.Id.Value)!.Building!.Value))!;
        var floor = LivingWorld.Simulation.Cities.BuildingLayoutCache.Of(building).Layout.FloorLayouts[0];
        var inside = floor.Cells.First(c => LivingWorld.Domain.Cities.Buildings.InteriorWalkability.IsWalkable(c.Material)).Cell;
        foreach (var npc in new[] { spouse, guest })
        {
            npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
            npc.MoveTo(building.Position!.Value, arm.Now);
            npc.EnterBuilding(building.Id, default, inside);
        }
        if (away.Interior?.Building == building.Id) away.ExitBuilding();
        away.MoveTo(new LivingWorld.Domain.Geography.CellCoord(building.Position!.Value.X + 40, building.Position.Value.Y), arm.Now);

        var hub = new LivingWorld.Api.Players.GhostHub();
        var told = new Dictionary<string, List<LivingWorld.Api.Players.GhostMessage>>();
        foreach (var (player, body) in new[] { ("ama", spouse), ("visita", guest), ("longe", away) })
        {
            Assert.True(PlayerCommands.Incarnate(world, arm.Ctx, body.Id, player, PossessionMode.Full).IsSuccess);
            told[player] = [];
            hub.Listen(player, told[player].Add);
        }
        hub.Tell(world, null);
        Assert.All(told.Values, Assert.Empty); // assombrada, mas ainda não apareceu

        Haunting.Appear(world, arm.Ctx, dead.Id.Value);
        string hash = WorldSnapshot.CanonicalHash(world);
        hub.Tell(world, null);
        hub.Tell(world, null); // a mesma aparição não se repete
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(world));

        var saw = Assert.Single(told["ama"]);
        Assert.Equal(("saw", dead.Id.Value, dead.Name), (saw.How, saw.NpcId!.Value, saw.Observable!.Name));
        var local = new LivingWorld.Domain.Geography.CellCoord(saw.X!.Value - building.Position.Value.X, saw.Y!.Value - building.Position.Value.Y);
        Assert.Equal(0, saw.Floor);
        Assert.Contains(floor.Cells, c => c.Cell == local && LivingWorld.Domain.Cities.Buildings.InteriorWalkability.IsWalkable(c.Material)); // nunca numa parede
        Assert.NotEqual(inside, local); // nem em cima de quem o vê
        var heard = Assert.Single(told["visita"]);
        Assert.Equal(new LivingWorld.Api.Players.GhostMessage("heard", heard.Text, Body: guest.Id.Value), heard); // nem quem, nem onde
        Assert.DoesNotContain(dead.Name, heard.Text);
        Assert.Empty(told["longe"]);

        var late = new List<LivingWorld.Api.Players.GhostMessage>();
        using (hub.Listen("ama", late.Add)) hub.Tell(world, null);
        Assert.Equal("saw", Assert.Single(late).How); // quem reconecta no meio da aparição a recebe

        spouse.ExitBuilding();
        spouse.MoveTo(away.CurrentLocation, arm.Now);
        hub.Tell(world, null);
        Assert.Equal(["saw", "gone"], told["ama"].Select(m => m.How));
        Assert.Single(told["visita"]);
        world.Afterlife.HauntingOf(dead.Id.Value)!.AppearedAtTick--; // passou a hora
        hub.Tell(world, null);
        Assert.Equal(["heard", "gone"], told["visita"].Select(m => m.How));
        Assert.Empty(told["longe"]);
    }

    /// <summary>Uma aparição num prédio e o que o canal de <paramref name="viewer"/>, posto no andar <paramref name="floor"/>, recebe dela.</summary>
    private static LivingWorld.Api.Players.GhostMessage Appears(Arm arm, Npc dead, Npc viewer, LivingWorld.Domain.Cities.Buildings.Building building, int floor = 0)
    {
        var world = arm.World;
        var haunting = world.Afterlife!.HauntingOf(dead.Id.Value)!;
        (haunting.Building, haunting.X, haunting.Y) = (building.Id.Value, building.Position!.Value.X, building.Position.Value.Y);
        var cells = LivingWorld.Simulation.Cities.BuildingLayoutCache.Of(building).Layout.FloorLayouts[floor].Cells;
        viewer.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        viewer.MoveTo(building.Position.Value, arm.Now);
        viewer.EnterBuilding(building.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(floor), cells.First(c => LivingWorld.Domain.Cities.Buildings.InteriorWalkability.IsWalkable(c.Material)).Cell);
        Assert.True(PlayerCommands.Incarnate(world, arm.Ctx, viewer.Id, "alan", PossessionMode.Full).IsSuccess);
        var hub = new LivingWorld.Api.Players.GhostHub();
        var told = new List<LivingWorld.Api.Players.GhostMessage>();
        hub.Listen("alan", told.Add);
        Haunting.Appear(world, arm.Ctx, dead.Id.Value);
        hub.Tell(world, null);
        var message = Assert.Single(told);
        Assert.Equal(("saw", viewer.Id.Value), (message.How, message.Body!.Value));
        return message;
    }

    /// <summary>#783: o nome só vai a quem o tem: quem vê os mortos e nunca conheceu este não o lê, nem quem possui e ainda não o aprendeu (#209).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_name_of_the_ghost_is_not_told_to_who_does_not_know_it(bool known)
    {
        var arm = Village();
        var world = arm.World;
        world.UsePlayers(PlayerRules.Default with { Possession = PossessionRules.Default with { Knowledge = new PossessionKnowledge { Access = new MindAccessRules { Modes = new Dictionary<string, MindModeLimits> { ["common"] = new(0, 0), ["full"] = new(0, 0) } } } } });
        var (dead, spouse, _) = Family(world);
        Tie(arm, spouse, dead, 95, 95);
        var viewer = known ? spouse : world.Npcs.First(n => n.IsAlive && Adult(world, n) && !PossessorLore.Acquainted(world, n, dead));
        Give(arm, dead, Lingers);
        if (!known) Give(arm, viewer, Sees);
        Kill(arm, dead);
        var home = world.FindBuilding(new BuildingId(world.Afterlife!.HauntingOf(dead.Id.Value)!.Building!.Value))!;

        var saw = Appears(arm, dead, viewer, home);

        Assert.DoesNotContain(dead.Name, System.Text.Json.JsonSerializer.Serialize(saw, new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.Equal(known ? PossessorLore.NameFor(world, viewer, dead) : "", saw.Observable!.Name);
        Assert.Equal(known, saw.Text!.Contains(PossessorLore.NameFor(world, viewer, dead), StringComparison.Ordinal));
    }

    [Fact]
    public void Who_is_upstairs_sees_the_ghost_on_that_floor()
    {
        var arm = Village();
        var world = arm.World;
        var (dead, spouse, _) = Family(world);
        Tie(arm, spouse, dead, 95, 95);
        Give(arm, dead, Lingers);
        Kill(arm, dead);
        var tall = world.Buildings.First(b => b.Position is not null && LivingWorld.Simulation.Cities.BuildingLayoutCache.Of(b).Layout.Floors > 1);

        var saw = Appears(arm, dead, spouse, tall, floor: 1);

        var local = new LivingWorld.Domain.Geography.CellCoord(saw.X!.Value - tall.Position!.Value.X, saw.Y!.Value - tall.Position.Value.Y);
        Assert.Equal(1, saw.Floor);
        Assert.Contains(LivingWorld.Simulation.Cities.BuildingLayoutCache.Of(tall).Layout.FloorLayouts[1].Cells,
            c => c.Cell == local && LivingWorld.Domain.Cities.Buildings.InteriorWalkability.IsWalkable(c.Material));
    }

    [Fact]
    public void The_ghost_takes_the_sleep_of_who_sleeps_there()
    {
        var arm = Village();
        var world = arm.World;
        var (dead, spouse, _) = Family(world);
        Give(arm, dead, Lingers);
        Kill(arm, dead);
        var building = world.FindBuilding(new BuildingId(world.Afterlife!.HauntingOf(dead.Id.Value)!.Building!.Value))!;
        spouse.MoveTo(building.Position!.Value, arm.Now);
        spouse.EnterBuilding(building.Id, default, default);
        spouse.SetCurrentActionAtMs(ActionType.Sleep, world.CurrentDate.TotalMilliseconds);
        spouse.SetSleep(70, arm.Now);
        Haunting.Appear(world, arm.Ctx, dead.Id.Value);
        Assert.Equal(50, spouse.SleepAt(arm.Now));
    }

    [Fact]
    public void The_ghost_departs_at_its_term_or_when_someone_who_dreads_it_sends_it_away()
    {
        var term = Village();
        var (dead, _, _) = Family(term.World);
        Give(term, dead, Lingers);
        Kill(term, dead);
        term.Days(101);
        Assert.False(dead.IsGhost);
        Assert.Contains(term.Of(WorldEventKind.GhostDeparted), e => e.Payload == $"{dead.Id.Value}|prazo|-1");
        Assert.Null(term.World.Afterlife?.HauntingOf(dead.Id.Value));

        var sent = Village();
        var (ghost, spouse, _) = Family(sent.World);
        Give(sent, spouse, Frees);
        Assert.Empty(PowerOpportunityProvider.ApplicableTo(sent.World, spouse, sent.Now));
        Unloved(sent, spouse, ghost);
        Give(sent, ghost, Lingers);
        Kill(sent, ghost);
        sent.Days(12);
        Assert.False(ghost.IsGhost);
        Assert.Contains(sent.Of(WorldEventKind.GhostDeparted), e => e.Payload == $"{ghost.Id.Value}|libertado|{spouse.Id.Value}");
    }

    // --- determinismo ---

    private static Arm Everything(ulong seed, string rename = "p-")
    {
        var arm = Village(seed, Data(rename: rename));
        string P(string id) => rename + id[2..];
        var (dead, spouse, child) = Family(arm.World);
        Tie(arm, spouse, dead, 90, 90);
        var other = Stranger(arm, dead, spouse, child);
        Give(arm, spouse, P(Raise), P(Ageless), P(Frees));
        Give(arm, dead, P(Lingers), P(Reborn));
        Give(arm, other, P(Reborn), P(Lingers));
        Kill(arm, dead);
        Kill(arm, other);
        return arm;
    }

    [Fact]
    public void The_same_seed_gives_the_same_world_and_a_reopened_world_goes_on_the_same()
    {
        var a = Everything(9);
        var b = Everything(9);
        a.Days(10);
        b.Days(10);
        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(b.World));
        Assert.NotNull(a.World.Afterlife);

        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(reopened));
        a.Days(30);
        new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: reopened.Extraordinary)).Run(reopened, 30 * 24);
        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(reopened));
    }

    /// <summary>Dois anos com um terço da vila portando tudo: gente morre, volta, assombra e renasce, e o mundo segue inteiro.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Two_years_with_a_third_of_the_village_carrying_everything_keep_the_world_whole()
    {
        ParallelSeeds.ForEach(1, 6, seed =>
        {
            var arm = Village(seed);
            var world = arm.World;
            foreach (var npc in world.Npcs.Where(n => n.IsAlive && n.Id.Value % 3 == 0).ToList())
                Give(arm, npc, Raise, Reborn, Lingers, Frees, Talks);
            for (int month = 0; month < 24; month++)
            {
                if (month % 2 == 0) Kill(arm, world.Npcs.First(n => n.IsAlive && n.Id.Value % 3 == 0 && (n.Id.Value + month) % 4 == 0));
                arm.Days(30);
                Assert.DoesNotContain(world.Npcs, n => n.IsAlive && n.IsGhost);
                foreach (var home in world.Households)
                    Assert.All(home.Members, m => Assert.Equal(home.Id, world.FindNpc(m)!.Household));
                Assert.All(world.Npcs.Where(n => n.IsAlive), n => Assert.Contains(n, world.AliveNpcIndex.Alive));
                Assert.All(world.Afterlife?.Fallen ?? [], f => Assert.True(arm.Now - f.Tick <= 721 && !world.FindNpc(new NpcId(f.Npc))!.IsAlive));
            }
            Assert.Contains(arm.Sink.Events, e => e.Kind == WorldEventKind.GhostNoticed);
            Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world))));
        });
    }

    [Fact]
    public void No_rule_reads_the_name_of_the_power()
    {
        static IEnumerable<string> Story(Arm arm) => arm.Sink.Events.Where(e => e.Kind >= WorldEventKind.DeadReturned)
            .Select(e => $"{e.Tick}|{e.Kind}|{e.Payload}");
        var a = Everything(9);
        var b = Everything(9, "q-");
        a.Days(20);
        b.Days(20);
        Assert.NotEmpty(Story(a));
        Assert.Equal(Story(a), Story(b));
    }

    [Fact]
    public void Without_a_power_that_reaches_death_nothing_is_kept_nor_written()
    {
        var bare = new ExtraordinaryScenarioData(true, [new PowerDescriptor("x", "s", ["npc.health:1"], "Active", [], "Guaranteed", [], [], [], [])]);
        var arm = Village(data: bare);
        Kill(arm, Family(arm.World).Dead);
        arm.Days(3);
        Assert.Null(arm.World.Afterlife);
        Assert.DoesNotContain("Afterlife", WorldSnapshot.Serialize(arm.World), StringComparison.Ordinal);
        Assert.DoesNotContain(arm.World.PendingEvents, e => e.SystemName == AfterlifeSystem.SystemName);
    }
}
