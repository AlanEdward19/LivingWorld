using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Population.Family;

/// <summary>O costume do casamento com alguém conduzido por um jogador (#192 com a regra da #923): pôr criado em casa, dar dote, largar o
/// serviço ou se prender nele por mais um ano é de quem conduz; solto o corpo, vale o de todos.</summary>
public class ConductedMarriageCustomTests
{
    private static readonly Personality Even = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static FamilyRules With(MarriageCustom custom) =>
        ScenarioRunner.DefaultFamilyRules with { Marriage = new MarriageCustomRules { Common = custom } };

    private static WorldState World(MarriageCustom? custom = null) =>
        ScenarioRunner.Create(7, familyRules: With(custom ?? new())).World;

    private static List<Household> Homes(WorldState world) => world.Households.Where(h => !h.IsEmpty).OrderBy(h => h.Id.Value).ToList();

    private static Npc Person(WorldState world, Sex sex, int age, Household home, long coins = 0, bool job = false,
        Personality? personality = null, NpcId? mother = null, NpcId? father = null, int culture = 1)
    {
        var npc = new Npc(
            world.NextNpcIdAndAdvance(), "npc", sex, world.CurrentDate.AddYears(-age), new CultureId(culture), home.Location,
            motherId: mother, fatherId: father, household: null, health: 100, personality: personality ?? Even,
            profession: new ProfessionType(1), currentLocation: home.Location, wallet: new Money(coins), city: home.City);
        world.AddNpc(npc);
        home.AddMember(npc.Id);
        npc.JoinHousehold(home.Id);
        if (job) npc.Hire(world.Workplaces[0].Id);
        return npc;
    }

    private static TickContext Ctx(WorldState world, Sink? sink = null) => new(world, world.Rng, world.Scheduler, sink ?? new Sink());

    [Fact]
    public void A_conducted_parent_gives_no_dowry_until_the_player_lets_go()
    {
        var world = World(new MarriageCustom { DowryShare = 0.5 });
        var homes = Homes(world);
        var father = Person(world, Sex.Male, 55, homes[0], coins: 40_000);
        var son = Person(world, Sex.Male, 28, homes[0], father: father.Id);

        long free = MarriageMeans.DowryOf(world, son);
        Assert.True(father.Incarnate("j").IsSuccess);
        long conducted = MarriageMeans.DowryOf(world, son);
        father.ReleaseController();

        Assert.Equal((true, 0L, free), (free > 0, conducted, MarriageMeans.DowryOf(world, son)));
    }

    /// <summary>Quantas casas tomam criado na feira, com <paramref name="conduct"/> agindo sobre os chefes antes dela.</summary>
    private static int HouseholdsThatHire(Action<Npc> conduct)
    {
        var world = World();
        var homes = Homes(world);
        foreach (var home in homes) world.FindNpc(home.Head)!.CreditWallet(new Money(50_000));
        for (int i = 0; i < 12; i++) Person(world, i % 2 == 0 ? Sex.Female : Sex.Male, 16 + i % 5, homes[i % 3]);
        world.CurrentDate = world.CurrentDate.AddYears(1);
        foreach (var home in homes) conduct(world.FindNpc(home.Head)!);
        var sink = new Sink();
        new ServiceSystem().Tick(world, Ctx(world, sink));
        return sink.Events.Count(e => e.Kind == WorldEventKind.ServiceBegan);
    }

    [Fact]
    public void A_conducted_head_takes_no_servant_on_their_own()
    {
        int free = HouseholdsThatHire(_ => { });
        int conducted = HouseholdsThatHire(head => Assert.True(head.Incarnate($"j{head.Id.Value}").IsSuccess));
        Assert.Equal((true, 0), (free > 0, conducted));
    }

    // ---------------------------------------------------------------- as propostas (#955)

    /// <summary>A feira de contratar, com casas ricas e jovens que podem servir; <paramref name="conduct"/> age antes dela.</summary>
    private static (WorldState World, List<Household> Homes, List<Npc> Young, Sink Sink) Fair(Action<List<Household>, List<Npc>, WorldState> conduct)
    {
        var world = World(new MarriageCustom { UsualAgeWomen = 18, UsualAgeMen = 18 }); // fundador nenhum solteiro: só estes doze procuram casa
        var homes = Homes(world);
        foreach (var home in homes) world.FindNpc(home.Head)!.CreditWallet(new Money(50_000));
        var young = Enumerable.Range(0, 12).Select(i => Person(world, i % 2 == 0 ? Sex.Female : Sex.Male, 17 + i % 4, homes[i % 3])).ToList();
        world.CurrentDate = world.CurrentDate.AddYears(1);
        conduct(homes, young, world);
        var sink = new Sink();
        new ServiceSystem().Tick(world, Ctx(world, sink));
        return (world, homes, young, sink);
    }

    private static LifeOffer Offer(WorldState world, Npc to, string kind) => Assert.Single(world.LifeOffers?.Open ?? [], o => o.To == to.Id.Value && o.Kind == kind);

    [Fact]
    public void A_conducted_youth_is_asked_to_serve_and_only_the_yes_moves_her()
    {
        Npc her = null!;
        var (world, homes, _, sink) = Fair((_, young, _) => Assert.True((her = young[0]).Incarnate("j").IsSuccess));
        Assert.Null(her.Service);
        Assert.Equal(homes[0].Id, her.Household);
        var offer = Offer(world, her, LifeOfferActs.Serve);
        Assert.True(offer.Amount > 0, "a soldada do ano aparece na proposta");

        Assert.True(LifeOffers.Answer(world, Ctx(world, sink), her, offer.Id, LifeOffers.AcceptVerb).IsSuccess);
        Assert.NotNull(her.Service);
        Assert.Equal(offer.Subject, her.Household!.Value.Value);

        Assert.Contains(LifeRequests.ForSelf(world, her), u => u.Id == "quit-service"); // sair antes também é dela
        Assert.True(LifeRequests.Do(world, Ctx(world, sink), her, LifeRequests.Self, "quit-service").IsSuccess);
        Assert.Null(her.Service);
        Assert.Equal(homes[0].Id, her.Household);
    }

    [Fact]
    public void A_conducted_head_is_asked_before_a_servant_moves_in()
    {
        var heads = new List<Npc>();
        var (world, _, _, sink) = Fair((homes, _, w) =>
        {
            foreach (var home in homes) { heads.Add(w.FindNpc(home.Head)!); Assert.True(heads[^1].Incarnate($"j{home.Id.Value}").IsSuccess); }
        });
        Assert.DoesNotContain(sink.Events, e => e.Kind == WorldEventKind.ServiceBegan);
        var offers = world.LifeOffers!.Open.Where(o => o.Kind == LifeOfferActs.Servant).ToList();
        Assert.NotEmpty(offers);
        var offer = offers[0];
        var head = heads.Single(h => h.Id.Value == offer.To);
        var youth = world.FindNpc(new NpcId(offer.From!.Value))!;
        Assert.Null(youth.Service);

        Assert.True(LifeOffers.Answer(world, Ctx(world, sink), head, offer.Id, LifeOffers.AcceptVerb).IsSuccess);
        Assert.NotNull(youth.Service);
        Assert.Equal(head.Household, youth.Household);
    }

    /// <summary>#955 com #192: o pedido aceito sem com que montar casa diz o que falta e segue de pé; com as moedas, casam.</summary>
    [Fact]
    public void Saying_yes_without_the_means_tells_what_is_missing_and_the_proposal_stands()
    {
        var world = World();
        var homes = Homes(world);
        var him = Person(world, Sex.Male, 28, homes[0], job: true);
        var her = Person(world, Sex.Female, 26, homes[1]);
        him.StartCourtship(her.Id);
        her.StartCourtship(him.Id);
        Assert.True(him.Incarnate("j").IsSuccess);
        var ctx = Ctx(world);
        new CourtshipSystem().HandleEvent(world, ctx, ctx.ScheduleEvent(ctx.CurrentTick, CourtshipSystem.SystemName, $"{him.Id.Value}|{her.Id.Value}"));
        var offer = Offer(world, him, LifeOfferActs.Marriage);

        var said = LifeOffers.Answer(world, ctx, him, offer.Id, LifeOffers.AcceptVerb);
        Assert.False(said.IsSuccess);
        Assert.Contains("faltam", said.Error, StringComparison.Ordinal);
        Assert.Equal(her.Id, him.CourtingWith);
        Assert.Equal(offer.Id, Offer(world, him, LifeOfferActs.Marriage).Id);

        him.CreditWallet(new Money(50_000));
        Assert.True(LifeOffers.Answer(world, ctx, him, offer.Id, LifeOffers.AcceptVerb).IsSuccess);
        Assert.Equal(her.Id, him.Spouse);
    }

    /// <summary>#955 com #192: a família que parte porque o jogador mandou não leva o criado, como a que parte sozinha.</summary>
    [Fact]
    public void The_servant_stays_behind_when_the_player_takes_the_family_away()
    {
        var world = World();
        var homes = Homes(world);
        var youth = Person(world, Sex.Male, 18, homes[0]);
        var head = world.FindNpc(homes[1].Head)!;
        ServiceSystem.Begin(world, Ctx(world), youth, homes[1], head);
        Assert.True(head.Incarnate("j").IsSuccess);

        LivingWorld.Simulation.Cities.Migration.MigrationSystem.Relocate(world, Ctx(world), homes[1], homes[1].City, new CityId(new Guid(1, 0, 0, new byte[8])));

        Assert.Null(youth.Service);
        Assert.Equal(homes[0].Id, youth.Household);
        Assert.DoesNotContain(youth.Id, homes[1].Members);
    }

    [Fact]
    public void The_purse_of_a_conducted_spouse_does_not_pay_for_a_servant()
    {
        int Hired(bool conducted)
        {
            var world = World();
            var homes = Homes(world);
            foreach (var home in homes)
            {
                var spouse = Person(world, Sex.Female, 40, home, coins: 50_000);
                if (conducted) Assert.True(spouse.Incarnate($"j{spouse.Id.Value}").IsSuccess);
            }
            for (int i = 0; i < 12; i++) Person(world, i % 2 == 0 ? Sex.Female : Sex.Male, 16 + i % 5, homes[i % 3]);
            world.CurrentDate = world.CurrentDate.AddYears(1);
            foreach (var npc in world.Npcs.Where(n => n.Wallet.Amount is > 0 and < 50_000)) npc.TryDebitWallet(npc.Wallet);
            var sink = new Sink();
            new ServiceSystem().Tick(world, Ctx(world, sink));
            return sink.Events.Count(e => e.Kind == WorldEventKind.ServiceBegan);
        }

        Assert.Equal((true, 0), (Hired(conducted: false) > 0, Hired(conducted: true)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_conducted_servant_neither_leaves_nor_is_bound_for_another_year(bool conducted)
    {
        var world = World();
        var homes = Homes(world);
        world.CurrentDate = world.CurrentDate.AddYears(1);
        var youth = Person(world, Sex.Female, 17, homes[0]); // pobre e nova: livre, ficaria presa mais um ano
        var unpaid = Person(world, Sex.Male, 17, homes[0]);  // a casa dele não tem com que pagar: livre, sai
        world.FindNpc(homes[1].Head)!.CreditWallet(new Money(50_000));
        ServiceSystem.Begin(world, Ctx(world), youth, homes[1], world.FindNpc(homes[1].Head)!);
        ServiceSystem.Begin(world, Ctx(world), unpaid, homes[2], world.FindNpc(homes[2].Head)!);
        world.CurrentDate = world.CurrentDate.AddYears(1);
        foreach (var id in homes[2].Members)
            if (world.FindNpc(id) is { } m) m.TryDebitWallet(m.Wallet);
        if (conducted)
            foreach (var npc in new[] { youth, unpaid }) Assert.True(npc.Incarnate($"j{npc.Id.Value}").IsSuccess);

        new ServiceSystem().Tick(world, Ctx(world));

        Assert.NotNull(youth.Service);
        Assert.Equal(conducted, CourtshipSystem.MayCourt(youth, world, world.CurrentDate));
        Assert.Equal(conducted ? homes[2].Id : homes[0].Id, unpaid.Household);
    }

    /// <summary>Noivos sem com que montar casa e um deles conduzido: os meses à espera do jogador não gastam os do noivado, nem o contrário.</summary>
    [Fact]
    public void Waiting_for_the_player_does_not_spend_the_months_of_the_betrothal()
    {
        var world = World();
        var homes = Homes(world);
        var him = Person(world, Sex.Male, 28, homes[0]);
        var her = Person(world, Sex.Female, 26, homes[1]);
        him.StartCourtship(her.Id);
        her.StartCourtship(him.Id);
        ScheduledEvent Next(string payload)
        {
            var ctx = Ctx(world);
            var due = ctx.ScheduleEvent(ctx.CurrentTick, CourtshipSystem.SystemName, payload);
            new CourtshipSystem().HandleEvent(world, ctx, due);
            return world.Scheduler.Snapshot().Where(e => e.SystemName == CourtshipSystem.SystemName).MaxBy(e => e.Id)!;
        }

        string pair = $"{him.Id.Value}|{her.Id.Value}";
        Assert.Equal($"{pair}|0|1", Next(pair).Payload); // sem renda: espera juntar
        Assert.True(her.Incarnate("j").IsSuccess);
        Assert.Equal($"{pair}|0|1", Next($"{pair}|0|1").Payload); // #1186: a espera por ela é dele, e não conta no noivado
        Assert.Equal(her.Id.Value, him.Engagement!.With);
        her.ReleaseController();
        Assert.Equal($"{pair}|0|2", Next($"{pair}|0|1").Payload);
    }
}
