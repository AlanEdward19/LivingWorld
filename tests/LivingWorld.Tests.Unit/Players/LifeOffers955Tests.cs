using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;

using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Tests.Shared.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#955, #1065, #1088: onde o morador decidiria, quem um jogador conduz recebe uma proposta: uma vez, com prazo, e só o sim muda a vida dele.</summary>
public class LifeOffers955Tests
{
    private static (Arm Arm, Npc Me, PlayerService Service) Own(ulong seed = 1, Func<WorldState, Npc>? pick = null)
    {
        var (arm, npc, service) = PlayerControlTests.Body(seed, pick, PlayerRules.Default);
        npc.MarkPlayerCharacter("alan");
        return (arm, npc, service);
    }

    /// <summary>Alguém solteiro de 18 a 35 anos; na vila de quatro dias todos têm par, então quem o tem passa a ter ficado só (viúvo sem luto).</summary>
    private static Npc Single(WorldState w, Sex sex, Npc? not = null)
    {
        var npc = w.Npcs.Where(n => n.IsAlive && n.Id != not?.Id && n.Id != not?.Spouse && n.Sex == sex
            && n.AgeYears(w.CurrentDate) is >= 18 and <= 45 && (not is null || !CourtshipSystem.IsFirstDegreeRelative(n, not))).OrderBy(n => n.Id.Value).First();
        foreach (var one in new[] { npc, npc.Spouse is { } s ? w.FindNpc(s) : null, npc.CourtingWith is { } c ? w.FindNpc(c) : null })
        {
            if (one is null) continue;
            one.EndMarriage();
            one.EndCourtship();
        }
        return npc;
    }

    /// <summary>Os últimos fatos em que a pessoa ou a casa aparece, para a falha dizer quem agiu.</summary>
    private static string Told(AllEvents sink, Npc me, long home) => string.Join("; ", sink.Events
        .Where(e => e.Payload.Split('|').Any(f => f == $"{me.Id.Value}" || f == $"{home}")).TakeLast(25).Select(e => $"{e.Tick}:{e.Kind} {e.Payload}"));

    /// <summary>O personagem próprio não bebe nem come sem ordem (#1187): quem anda dias sem mandar nada precisa mantê-lo vivo.</summary>
    private static void Days(WorldState w, WorldClock clock, Npc me, int days)
    {
        for (int h = 0; h < days * 24; h++)
        {
            OwnCare1187Tests.KeepAlive(w, me);
            clock.Run(w, 1);
        }
        Assert.True(me.IsAlive);
    }

    private static LifeOfferView Only(WorldState w, Npc me, string kind) => Assert.Single(LifeOffers.For(w, me), o => o.Kind == kind);

    private static Result<InteractionResult> Say(Arm arm, Npc me, long id, string verb) => PlayerInteractions.Interact(arm.World, arm.Ctx, me, LifeOffers.Kind, id, verb);

    [Fact]
    public void A_proposal_appears_once_says_the_deadline_and_silence_is_a_refusal()
    {
        var (arm, me, _) = Own(pick: w => Single(w, Sex.Male));
        var her = Single(arm.World, Sex.Female, me);
        LifeOfferActs.AskCourtship(arm.World, me, her);
        LifeOfferActs.AskCourtship(arm.World, me, her);
        var asked = Only(arm.World, me, LifeOfferActs.Courtship);
        Assert.Contains(her.Name, asked.Text, StringComparison.Ordinal);
        Assert.Contains("vale a recusa", asked.Deadline, StringComparison.Ordinal);
        Days(arm.World, arm.Clock, me, 8);
        Assert.DoesNotContain(LifeOffers.For(arm.World, me), o => o.Kind == LifeOfferActs.Courtship);
        Assert.Null(me.CourtingWith);
        Assert.True(arm.Sink.Events.Any(e => e.Kind == WorldEventKind.LifeProposalAnswered && e.Payload.EndsWith("sem-resposta", StringComparison.Ordinal)), Told(arm.Sink, me, -1));
        LifeOfferActs.AskCourtship(arm.World, me, her); // recusada há pouco: não insiste
        Assert.DoesNotContain(LifeOffers.For(arm.World, me), o => o.Kind == LifeOfferActs.Courtship);
    }

    /// <summary>Sem casa há um dia, e sem laço com ninguém além do que o teste põe.</summary>
    private static (Household Home, Npc Friend) LoseHome(WorldState w, Npc who)
    {
        var home = w.FindHousehold(who.Household!.Value)!;
        var kin = home.Members.SelectMany(m => Violence.KinOf(w, w.FindNpc(m)!)).Select(k => k.Household).ToHashSet();
        foreach (var key in w.Relationships.Keys.Where(k => home.Members.Contains(k.To) != home.Members.Contains(k.From)).ToList()) w.RemoveRelationship(key);
        var food = new LivingWorld.Domain.Geography.ResourceType(w.EconomyRules.FoodResourceId);
        var friend = w.Households.Where(h => h != home && h is { IsEmpty: false, Dwelling: not null } && h.City == home.City && !kin.Contains(h.Id) && h.Dwelling != home.Dwelling && h.Stock.GetValueOrDefault(food) > 0)
            .Select(h => w.FindNpc(h.Head)!).First(n => n.IsAlive && n.AgeYears(w.CurrentDate) >= 20);
        foreach (var npc in w.AliveNpcIndex.Alive) npc.RewritePersonality(Personality.Create(50, 50, 50, 50, 50, 50, 50, 0, 50, 50).Value!);
        home.Evict(w.CurrentDate.TotalHours - 24);
        return (home, friend);
    }

    private static void Likes(WorldState w, Npc from, Npc to) => w.GetOrCreateRelationship(new RelationshipKey(from.Id, to.Id), w.CurrentDate.TotalHours).Shift(RelationshipAxis.Affection, 90);

    /// <summary>#831: quem perde a casa e é conduzido por um jogador escolhe: aceitar a casa de quem oferece, levantar o abrigo, ou ficar na rua.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_homeless_player_chooses_between_the_house_offered_and_a_shelter_of_his_own(bool accept)
    {
        var (arm, me, _) = Own();
        var w = arm.World;
        var (home, friend) = LoseHome(w, me);
        Likes(w, friend, me);
        new LivingWorld.Simulation.Cities.ShelterSystem().Tick(w, arm.Ctx);
        Assert.True(home.IsHomeless); // nada muda sem ele
        var offer = Only(w, me, LifeOfferActs.Hosted);
        Assert.Contains(friend.Name, offer.Text, StringComparison.Ordinal);
        if (accept)
        {
            Assert.True(Say(arm, me, offer.Id, LifeOffers.AcceptVerb).IsSuccess);
            Assert.Equal(w.FindHousehold(friend.Household!.Value)!.Dwelling, home.Dwelling);
            Assert.NotNull(home.HostedSinceTick);
            return;
        }

        Assert.True(Say(arm, me, offer.Id, LifeOffers.DeclineVerb).IsSuccess);
        home.CampAt(me.CurrentLocation);
        var done = PlayerInteractions.Interact(w, arm.Ctx, me, LifeRequests.Kind, LifeRequests.Self, "shelter");
        Assert.True(done.IsSuccess, done.Error);
        Assert.False(home.IsHomeless);
        Assert.True(home.LostHome);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_lost_the_house_asks_the_player_they_like_and_only_his_yes_lets_them_in(bool accept)
    {
        var (arm, me, _) = Own();
        var w = arm.World;
        var mine = w.FindHousehold(me.Household!.Value)!;
        var guest = w.Households.First(h => h != mine && h is { IsEmpty: false, Dwelling: not null } && h.City == mine.City && w.FindNpc(h.Head)!.AgeYears(w.CurrentDate) >= 20
            && !h.Members.SelectMany(m => Violence.KinOf(w, w.FindNpc(m)!)).Any(k => k.IsAlive && k.Household != h.Id));
        var (home, _) = LoseHome(w, w.FindNpc(guest.Head)!);
        mine.Deposit(new LivingWorld.Domain.Geography.ResourceType(w.EconomyRules.FoodResourceId), 50);
        Likes(w, w.FindNpc(guest.Head)!, me);
        new LivingWorld.Simulation.Cities.ShelterSystem().Tick(w, arm.Ctx);
        Assert.Null(home.Dwelling);
        var offer = Only(w, me, LifeOfferActs.Welcome);
        Assert.True(Say(arm, me, offer.Id, accept ? LifeOffers.AcceptVerb : LifeOffers.DeclineVerb).IsSuccess);
        Assert.Equal(accept ? mine.Dwelling : null, home.Dwelling);
    }

    [Fact]
    public void Courting_and_marrying_wait_for_the_player_and_happen_with_his_yes()
    {
        var (arm, me, _) = Own(pick: w => Single(w, Sex.Male));
        var her = Single(arm.World, Sex.Female, me);
        LifeOfferActs.AskCourtship(arm.World, me, her);
        Assert.True(Say(arm, me, Only(arm.World, me, LifeOfferActs.Courtship).Id, "accept").IsSuccess);
        Assert.Equal(her.Id, me.CourtingWith);
        LifeOfferActs.AskMarriage(arm.World, me, her, CourtshipSystem.PatienceMonths(arm.World, her));
        Assert.Null(me.Spouse);
        var marry = Only(arm.World, me, LifeOfferActs.Marriage);
        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(arm.World)); // a proposta de pé atravessa o mundo salvo
        Assert.Equal(WorldSnapshot.CanonicalHash(arm.World), WorldSnapshot.CanonicalHash(restored));
        Assert.Equal(marry, Only(restored, restored.FindNpc(me.Id)!, LifeOfferActs.Marriage));
        var said = Say(arm, me, marry.Id, "accept");
        Assert.True(said.IsSuccess ? me.Spouse == her.Id : me.CourtingWith is null, said.Error); // a regra do morador decide se eles têm com que viver
    }

    [Fact]
    public void Refusing_the_marriage_ends_the_engagement()
    {
        var (arm, me, _) = Own(pick: w => Single(w, Sex.Male));
        var her = Single(arm.World, Sex.Female, me);
        me.StartCourtship(her.Id);
        her.StartCourtship(me.Id);
        LifeOfferActs.AskMarriage(arm.World, me, her, 3);
        Assert.True(Say(arm, me, Only(arm.World, me, LifeOfferActs.Marriage).Id, "decline").IsSuccess);
        Assert.True(me.CourtingWith is null && her.CourtingWith is null && me.Spouse is null);
    }

    /// <summary>#691: quem deixa o universo não casa, não muda nem perdoa à distância, seja ele quem ia responder ou quem propôs; e o noivado que ficou espera a paciência de quem ficou.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Leaving_the_universe_closes_what_was_proposed_without_marrying_or_forgiving(bool asked)
    {
        var (arm, me, _) = Own(pick: w => Single(w, Sex.Male));
        var w = arm.World;
        w.UseMultiverse(new LivingWorld.Domain.Multiverse.MultiverseRules());
        var her = Single(w, Sex.Female, me);
        me.StartCourtship(her.Id);
        her.StartCourtship(me.Id);
        LifeOfferActs.AskMarriage(w, me, her, 3);
        LifeOffers.Propose(w, LifeOfferActs.Debt, me, her, "{who} deve", "perde-se", subject: 9);
        LifeOffers.Agree(w, me, LifeOfferActs.Child, her.Id.Value, 0, 0, arm.Ctx.CurrentTick + 9999);
        var proposal = w.LifeOffers!.Open.First(o => o.Kind == LifeOfferActs.Marriage);
        var gone = asked ? me : her;
        gone.SetEngagement(new(asked ? her.Id.Value : me.Id.Value, SeenTick: arm.Ctx.CurrentTick)); // esperava quando partiu
        LivingWorld.Simulation.Multiverse.Crossing.Leave(w, arm.Ctx, gone, 77);

        Assert.Empty(w.LifeOffers!.Open);
        Assert.Empty(w.LifeOffers.Answers);
        Assert.Equal(2, arm.Sink.Events.Count(e => e.Kind == WorldEventKind.LifeProposalAnswered && e.Payload.EndsWith("|partiu", StringComparison.Ordinal)));
        Assert.DoesNotContain(arm.Sink.Events, e => e.Kind is WorldEventKind.LoanDefaulted or WorldEventKind.LoanRepaid);
        Assert.NotNull(LifeOfferActs.Accept(w, arm.Ctx, me, proposal with { From = gone.Id.Value })); // nem um sim atrasado vale

        var courtship = new CourtshipSystem();
        string pair = $"{me.Id.Value}|{her.Id.Value}";
        courtship.HandleEvent(w, arm.Ctx, arm.Ctx.ScheduleEvent(arm.Ctx.CurrentTick, CourtshipSystem.SystemName, pair));
        Assert.True(me.Spouse is null && her.Spouse is null);
        Assert.Equal(gone.Id, (asked ? her : me).CourtingWith); // ainda espera
        Assert.Equal(0, gone.Engagement!.SeenTick); // para quem está fora o tempo de espera não corre
        var patience = LivingWorld.Domain.Population.Family.EngagementRules.Default; // #1186: a mesma paciência, degrau por degrau, sem perguntar nada a quem não está
        for (int days = 0; me.CourtingWith is not null && days < (patience.MaxMonths + 6) * w.Calendar.DaysPerMonth; days += patience.ReviewDays)
        {
            w.CurrentDate = w.CurrentDate.AddDays(patience.ReviewDays);
            courtship.HandleEvent(w, arm.Ctx, arm.Ctx.ScheduleEvent(arm.Ctx.CurrentTick, CourtshipSystem.SystemName, pair + "|0"));
            Assert.Empty(w.LifeOffers.Open);
        }
        Assert.True(me.Spouse is null && her.Spouse is null && me.CourtingWith is null && her.CourtingWith is null);
        Assert.Contains(arm.Sink.Events, e => e.Kind == WorldEventKind.EngagementStrained && e.Payload.StartsWith($"{(asked ? her : me).Id.Value}|{gone.Id.Value}|", StringComparison.Ordinal));
    }

    /// <summary>O fim do namoro pergunta uma vez e fica marcado para o mês que vem; se a resposta já o encerrou, essa espera não desfaz o namoro novo de ninguém.</summary>
    [Fact]
    public void The_wedding_day_asks_the_player_and_a_wait_already_answered_touches_nobody()
    {
        var (arm, me, _) = Own(pick: w => Single(w, Sex.Male));
        var w = arm.World;
        var her = Single(w, Sex.Female, me);
        me.StartCourtship(her.Id);
        her.StartCourtship(me.Id);
        var courtship = new CourtshipSystem();
        string pair = $"{me.Id.Value}|{her.Id.Value}";
        courtship.HandleEvent(w, arm.Ctx, arm.Ctx.ScheduleEvent(arm.Ctx.CurrentTick, CourtshipSystem.SystemName, pair));
        Assert.Null(me.Spouse);
        var wait = Assert.Single(w.Scheduler.Snapshot(), e => e.SystemName == CourtshipSystem.SystemName && e.Payload == pair + "|0"); // #1186: o tempo que ela esperou fica nela, não no evento
        courtship.HandleEvent(w, arm.Ctx, wait);
        Assert.True(Say(arm, me, Only(w, me, LifeOfferActs.Marriage).Id, "decline").IsSuccess);
        Assert.Null(me.CourtingWith);
        var next = w.Npcs.First(n => n.IsAlive && n.Sex == Sex.Male && n.Id != me.Id && n.Id != her.Id);
        her.StartCourtship(next.Id);
        courtship.HandleEvent(w, arm.Ctx, wait);
        Assert.Equal(next.Id, her.CourtingWith);
    }

    [Fact]
    public void How_long_someone_waits_depends_on_who_they_are()
    {
        var w = Village(1).World;
        Assert.True(w.Npcs.Where(n => n.IsAlive).Select(n => CourtshipSystem.PatienceMonths(w, n)).Distinct().Count() > 1);
    }

    [Fact]
    public void A_better_job_is_offered_and_only_the_yes_changes_the_employer()
    {
        var (arm, me, _) = Own();
        var w = arm.World;
        var before = me.Employer;
        var other = w.Workplaces.Where(p => p.City == me.City && !p.Closed && p.Id != before).OrderBy(p => p.Id.Value)
            .First(p => w.EconomyCatalog.LocationTypeByProfession.Values.Contains(p.LocationType.Id));
        while (other.Employees.Count >= other.MaxVacancies) { var last = w.FindNpc(other.Employees[^1])!; other.Fire(last.Id); last.Fire(); }
        other.CreditTreasury(new Money(100_000));
        var trade = new ProfessionType(w.EconomyCatalog.LocationTypeByProfession.First(kv => kv.Value == other.LocationType.Id).Key);
        LifeOfferActs.AskJob(w, me, other, trade, before is { } b ? w.FindWorkplace(b) : null);
        Assert.Equal(before, me.Employer);
        var said = Say(arm, me, Only(w, me, LifeOfferActs.Job).Id, "accept");
        Assert.True(said.IsSuccess, said.Error);
        Assert.Equal(other.Id, me.Employer);
    }

    [Fact]
    public void A_neighbours_fish_and_a_partnership_take_money_only_with_the_yes()
    {
        var (arm, me, _) = Own();
        var w = arm.World;
        me.CreditWallet(new Money(500));
        var founder = w.Npcs.First(n => n.IsAlive && n.Id != me.Id && n.Household != me.Household && n.AgeYears(w.CurrentDate) > 20);
        long wallet = me.Wallet.Amount;
        LifeOfferActs.AskPartner(w, me, founder, 100);
        Assert.Equal(wallet, me.Wallet.Amount);
        Assert.True(Say(arm, me, Only(w, me, LifeOfferActs.Partner).Id, "accept").IsSuccess);
        Assert.Equal(wallet, me.Wallet.Amount); // o dinheiro só sai quando a oficina abre
        Assert.Equal(100, LifeOffers.Agreed(w, me, LifeOfferActs.Partner, founder.Id.Value)?.Amount);
        LifeOfferActs.AskPartner(w, me, founder, 100_000_000);
        Assert.True(LifeOffers.For(w, me).All(o => o.Kind != LifeOfferActs.Partner), "o sim que vale não é perguntado de novo");
    }

    [Fact]
    public void An_orphan_goes_to_the_player_only_with_the_yes()
    {
        var (arm, me, _) = Own();
        var w = arm.World;
        var child = w.Npcs.Where(n => n.IsAlive && n.Household is not null && n.Household != me.Household && n.AgeYears(w.CurrentDate) < 8).OrderBy(n => n.Id.Value).First();
        LifeOfferActs.AskOrphan(w, me, child);
        Assert.NotEqual(me.Household, child.Household);
        Assert.True(Say(arm, me, Only(w, me, LifeOfferActs.Orphan).Id, "accept").IsSuccess);
        Assert.Equal(me.Household, child.Household);
    }

    [Fact]
    public void Without_a_player_nothing_is_ever_proposed()
    {
        var arm = Village(2);
        LifeOfferActs.AskCourtship(arm.World, Single(arm.World, Sex.Male), Single(arm.World, Sex.Female));
        arm.Clock.Run(arm.World, 24 * 60);
        Assert.Null(arm.World.LifeOffers);
    }

    [Theory]
    [InlineData("village")]
    [InlineData("vila-pequena")]
    public void On_the_street_the_goal_says_who_is_there_and_the_order_moves_the_family_into_the_empty_house(string which)
    {
        WorldState w;
        WorldClock clock;
        var sink = new AllEvents();
        if (which == "village") (w, clock) = (Village(1).World, new WorldClock(LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultSystems(), sink: sink));
        else
        {
            (w, clock) = MenuWorlds.Load(which, 1);
            clock = new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink);
            clock.Run(w, 48);
        }
        var me = Pick(w);
        Assert.True(new PlayerService(sink).Incarnate(w, me.Id, "alan").IsSuccess);
        me.MarkPlayerCharacter("alan");
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(w, w.Rng, w.Scheduler, sink);
        var home = w.FindHousehold(me.Household!.Value)!;
        var left = home.Dwelling!.Value;
        home.Evict(w.CurrentDate.TotalHours);
        foreach (var o in w.Households.Where(h => h.Dwelling == left).ToList()) o.Evict(w.CurrentDate.TotalHours);
        var goal = PlayerGoals.Of(w, me).SingleOrDefault(g => g.Kind == "home.homeless");
        Assert.NotNull(goal);
        Assert.Contains("espera a sua decisão", goal.Reason, StringComparison.Ordinal);
        if (!w.StreetsOn) return; // sem o bloco das ruas não há obra nem casa vazia a ocupar
        var life = LifeRequests.ForSelf(w, me);
        Assert.Contains(life, u => u.Id == "house-price");
        var occupy = Assert.Single(life, u => u.Id == $"occupy:{left.Value}");
        Days(w, clock, me, 8);
        Assert.True(home.Id == me.Household, $"a família se desfez sem ordem: {Told(sink, me, home.Id.Value)}");
        Assert.True(home.IsHomeless, $"a mudança é só uma proposta: casa {home.Dwelling}, era {left}; {Told(sink, me, home.Id.Value)}");
        var said = PlayerInteractions.Interact(w, ctx, me, LifeRequests.Kind, LifeRequests.Self, occupy.Id);
        Assert.True(said.IsSuccess, said.Error);
        Assert.Equal(left, home.Dwelling);
    }

    [Fact]
    public void The_repair_of_the_players_house_waits_for_the_order_and_the_cost()
    {
        var (arm, me, _) = Own(pick: w => w.Npcs.First(n => n.IsAlive && n.Household is { } h && w.FindHousehold(h) is { Dwelling: not null } home && home.Head == n.Id
            && w.LifeStageRules.LifeStageOf(n.AgeYears(w.CurrentDate)) is not LifeStage.Child
            && w.Ground?.Builds.Exists(b => b.Building == home.Dwelling!.Value.Value) != true)); // sem obra de antes do jogador chegar
        var w = arm.World;
        if (!w.StreetsOn) return;
        // na vila toda casa tem mais de um adulto, e outro adulto livre pode encomendar: aqui só o personagem decide
        var mine = w.FindHousehold(me.Household!.Value)!;
        foreach (var other in mine.Members.Where(m => m != me.Id).Select(m => w.FindNpc(m)!).ToList())
        {
            mine.RemoveMember(other.Id);
            other.LeaveHousehold(w.CurrentDate);
        }
        var house = w.FindBuilding(w.FindHousehold(me.Household!.Value)!.Dwelling!.Value)!;
        house.TakeDamage(300);
        RepairWorks.Start(w, arm.Ctx);
        Assert.True(w.Ground!.Builds.All(b => b.Building != house.Id.Value), string.Join("; ", w.Ground.Builds.Where(b => b.Building == house.Id.Value).Select(b => $"{b.Kind} casa {b.Household} dono {b.Owner}, eu {me.Id} da casa {me.Household}, começou {b.StartTick}, agora {w.CurrentDate.TotalHours}; dono vivo {w.FindNpc(new NpcId(b.Owner))?.IsAlive} casa {w.FindNpc(new NpcId(b.Owner))?.Household}")));
        var asked = Only(w, me, LifeOfferActs.Repair);
        Assert.Contains("carteira", asked.Change, StringComparison.Ordinal);
        Assert.True(Say(arm, me, asked.Id, "accept").IsSuccess);
        Assert.Contains(w.Ground!.Builds, b => b.Building == house.Id.Value && b.Owner == me.Id.Value);
    }

    /// <summary>O que o jogador pede só aparece quando cabe, e a outra pessoa responde pela regra dela.</summary>
    [Fact]
    public void The_player_can_ask_and_the_answer_is_the_residents_rule()
    {
        var (arm, me, _) = Own(pick: w => Single(w, Sex.Male));
        var w = arm.World;
        var her = Single(w, Sex.Female, me);
        Beside(me, her, w.CurrentDate.TotalHours);
        Assert.Contains(LifeRequests.WithPerson(w, me, her), u => u.Id == "court");
        Assert.DoesNotContain(LifeRequests.WithPerson(w, me, her), u => u.Id is "marry" or "separate" or "child");
        var said = LifeRequests.Do(w, arm.Ctx, me, her.Id.Value, "court");
        Assert.True(said.IsSuccess, said.Error);
        Assert.Equal(said.Value!.StartsWith("done|", StringComparison.Ordinal), me.CourtingWith == her.Id); // recusar também é resposta, com motivo
        Assert.False(LifeRequests.Do(w, arm.Ctx, me, her.Id.Value, "separate").IsSuccess);
    }

    [Fact]
    public void Separating_ends_the_union_only_by_the_players_word()
    {
        var (arm, me, _) = Own(pick: w => w.Npcs.Where(n => n.IsAlive && n.Spouse is { } s && w.FindNpc(s) is { IsAlive: true }).OrderBy(n => n.Id.Value).First());
        var spouse = arm.World.FindNpc(me.Spouse!.Value)!;
        Assert.Contains(LifeRequests.WithPerson(arm.World, me, spouse), u => u.Id == "separate");
        var said = LifeRequests.Do(arm.World, arm.Ctx, me, spouse.Id.Value, "separate");
        Assert.True(said.IsSuccess, said.Error);
        Assert.True(me.Spouse is null && spouse.Spouse is null);
    }

    /// <summary>#165: prende <paramref name="me"/> onde ele está, pela corte ou por um sequestrador.</summary>
    private static void Lock(WorldState w, Npc me, bool kidnapped)
    {
        var at = me.CurrentLocation;
        if (kidnapped)
        {
            w.Crime!.AddCaptivity(new Captivity { Victim = me.Id.Value, Offender = w.Npcs.First(n => n.Id != me.Id).Id.Value, HoldX = at.X, HoldY = at.Y });
            return;
        }
        var crime = new CrimeCase { Id = w.Crime!.NextCaseId++, Kind = CrimeKind.Theft, Accused = me.Id.Value, Offender = me.Id.Value, Value = 100, City = me.City.Value, Witnesses = 1 };
        w.Crime.Cases.Add(crime);
        long now = w.CurrentDate.TotalHours;
        CourtCustody.Put(w, me, CustodyKind.Sentence, crime.Id, at, now + 20 * w.Calendar.HoursPerDay, now);
    }

    [Theory]
    [InlineData(false, "pres")]
    [InlineData(true, "sequestrad")]
    public void In_a_cell_the_player_still_answers_and_a_yes_that_needs_the_street_says_why(bool kidnapped, string word)
    {
        var (arm, me, service) = Own(pick: w => Single(w, Sex.Male));
        var w = arm.World;
        var her = Single(w, Sex.Female, me);
        var before = me.Employer;
        var shop = w.Workplaces.Where(p => p.City == me.City && !p.Closed && p.Id != before).OrderBy(p => p.Id.Value)
            .First(p => w.EconomyCatalog.LocationTypeByProfession.Values.Contains(p.LocationType.Id));
        LifeOfferActs.AskJob(w, me, shop, new ProfessionType(w.EconomyCatalog.LocationTypeByProfession.First(kv => kv.Value == shop.LocationType.Id).Key), null);
        LifeOfferActs.AskCourtship(w, me, her);
        Lock(w, me, kidnapped);
        long job = Only(w, me, LifeOfferActs.Job).Id, love = Only(w, me, LifeOfferActs.Courtship).Id;

        var reach = PlayerInteractions.Offers(w, me);
        Assert.Equal(2, reach.Count(o => o.Kind == LifeOffers.Kind)); // o menu mostra o que o aviso anuncia
        Assert.DoesNotContain(reach, o => o.Kind == LifeRequests.Kind);

        var yes = service.Interact(w, "alan", LifeOffers.Kind, job, "accept");
        Assert.False(yes.IsSuccess);
        Assert.StartsWith(PlayerCommands.Conflict, yes.Error, StringComparison.Ordinal);
        Assert.Contains(word, yes.Error, StringComparison.Ordinal);
        Assert.Contains("você não tem como trabalhar", yes.Error, StringComparison.Ordinal);
        Assert.Equal((before, job), (me.Employer, Only(w, me, LifeOfferActs.Job).Id)); // segue em aberto

        Assert.True(service.Interact(w, "alan", LifeOffers.Kind, job, "later").IsSuccess);
        Assert.True(service.Interact(w, "alan", LifeOffers.Kind, job, "decline").IsSuccess);
        Assert.DoesNotContain(LifeOffers.For(w, me), o => o.Kind == LifeOfferActs.Job);
        var promised = service.Interact(w, "alan", LifeOffers.Kind, love, "accept"); // a palavra dada cabe numa cela
        Assert.True(promised.IsSuccess, promised.Error);
        Assert.Equal(her.Id, me.CourtingWith);
    }

    /// <summary>Preso, ele não pode dizer sim a um teto: a família com outro adulto livre não espera a pena acabar; quem é só ele, espera.</summary>
    [Fact]
    public void The_family_of_a_jailed_player_does_not_wait_for_him_to_find_a_roof()
    {
        var (arm, me, _) = Own(pick: w => w.Npcs.Where(n => n.IsAlive && n.Spouse is { } s && w.FindNpc(s) is { IsAlive: true } other && other.Household == n.Household
            && n.Household is { } h && w.FindHousehold(h)!.Head != n.Id).OrderBy(n => n.Id.Value).First());
        var w = arm.World;
        var home = w.FindHousehold(me.Household!.Value)!;
        Assert.True(LifeOfferActs.Waiting(w, home) && LifeOfferActs.DeciderOf(w, home) == me);
        Lock(w, me, kidnapped: false);
        Assert.True(!LifeOfferActs.Waiting(w, home) && LifeOfferActs.DeciderOf(w, home) is null);
        foreach (var other in home.Members.Where(m => m != me.Id).ToList()) home.RemoveMember(other);
        Assert.True(LifeOfferActs.Waiting(w, home) && LifeOfferActs.DeciderOf(w, home) == me);
    }

    [Fact]
    public void Someone_who_still_owes_the_player_refuses_a_second_loan_and_no_coin_leaves()
    {
        var (arm, me, _) = Own();
        var w = arm.World;
        Assert.True(w.CreditOn);
        Assert.True(me.TryDebitWallet(me.Wallet).IsSuccess);
        me.CreditWallet(new Money(8));
        var other = w.Npcs.Where(n => n.IsAlive && n.Id != me.Id && n.Employer is not null && w.EconomyRules.WageByProfession.GetValueOrDefault(n.Profession.Id) > 0
            && n.AgeYears(w.CurrentDate) > 20).OrderBy(n => n.Id.Value).First();
        Assert.True(other.TryDebitWallet(other.Wallet).IsSuccess);
        string Least() => LifeRequests.WithPerson(w, me, other).Where(u => u.Id.StartsWith("lend:", StringComparison.Ordinal)).MinBy(u => long.Parse(u.Id[5..], System.Globalization.CultureInfo.InvariantCulture))!.Id;
        var first = LifeRequests.Do(w, arm.Ctx, me, other.Id.Value, Least());
        Assert.True(first.IsSuccess, first.Error);
        Assert.StartsWith("done|", first.Value, StringComparison.Ordinal);
        long mine = me.Wallet.Amount, hers = other.Wallet.Amount;
        var second = LifeRequests.Do(w, arm.Ctx, me, other.Id.Value, Least());
        Assert.StartsWith("refused|", second.Value, StringComparison.Ordinal);
        Assert.Contains("ainda deve um empréstimo", second.Value, StringComparison.Ordinal);
        Assert.Equal((mine, hers), (me.Wallet.Amount, other.Wallet.Amount));
        Assert.Single(w.Credit!.Loans, l => l.Lender == me.Id.Value && l.Borrower == other.Id.Value);
    }

    /// <summary>Largado o corpo, as propostas saem da mesa e a pessoa volta a decidir por si.</summary>
    [Fact]
    public void Letting_the_body_go_takes_the_open_proposals_away()
    {
        var (arm, me, _) = Own(pick: w => Single(w, Sex.Male));
        LifeOfferActs.AskCourtship(arm.World, me, Single(arm.World, Sex.Female, me));
        me.ReleaseController();
        arm.Clock.Run(arm.World, 2);
        Assert.True(arm.World.LifeOffers is null or { Open.Count: 0 });
    }
}
