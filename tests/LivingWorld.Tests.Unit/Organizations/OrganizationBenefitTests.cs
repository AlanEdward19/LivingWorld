using LivingWorld.Domain.Cities;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Organizations;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Credit;
using LivingWorld.Simulation.Organizations;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Organizations.OrganizationWorlds;

namespace LivingWorld.Tests.Unit.Organizations;

/// <summary>#786: a guilda avaliza o empréstimo do membro e faz o mestre ensinar mais, pelos sistemas de crédito e de ofício que já
/// existem. Os dois benefícios são campos do tipo, ligados no preset.</summary>
public class OrganizationBenefitTests(ITestOutputHelper output)
{
    private const int Seeds = 20;
    private const int Pass = 18;
    private const int Farmer = 1;
    private const long Asked = 100, MonthlyWage = 1000;
    private const int Term = 12;

    private static readonly OrganizationRules Vouching = Rules(t => t with { Relief = null, Teaching = 0 });
    private static readonly OrganizationRules Plain = Rules(t => t with { Relief = null, Teaching = 0, Guarantee = null });

    private static LoanOffer? Ask(WorldState world, Npc npc) =>
        Lending.Find(world, npc, Asked, Term, collateral: false, MonthlyWage);

    /// <summary>Uma guilda com caixa, um membro sem parente nem amigo com dinheiro, e uma cidade que só empresta com garantia.</summary>
    private static (WorldState World, City City, Npc Member, Organization Guild) InNeed(OrganizationRules rules, long cash = 1000)
    {
        var (world, city, people, guild) = WithGuild(rules: rules);
        city.CreditTreasury(new Money(1_000_000));
        guild.Credit(new Money(cash));
        return (world, city, people[0], guild);
    }

    private static Loan Borrow(WorldState world, Npc npc)
    {
        var loan = Lending.Grant(world, Ctx(world), Ask(world, npc)!, npc, LoanPurpose.Food, workplace: 0);
        npc.TryDebitWallet(npc.Wallet); // comeu o dinheiro
        return loan;
    }

    private static void Months(WorldState world, int months, Sink sink, Action? eachMonth = null)
    {
        for (int i = 0; i < months; i++)
        {
            new CreditSystem().Tick(world, Ctx(world, sink));
            eachMonth?.Invoke();
            world.CurrentDate = world.CurrentDate.AddHours(world.Calendar.HoursPerMonth);
        }
    }

    [Fact]
    public void A_member_borrows_on_the_guilds_word_what_nobody_lends_him_on_his_own()
    {
        var (world, _, member, guild) = InNeed(Vouching);
        Assert.Equal(guild.Id, Ask(world, member)?.Guarantor);
        Assert.Null(Ask(world, AddPerson(world, world.Cities[0]))); // quem não é membro

        var (without, _, same, _) = InNeed(Plain);
        Assert.Null(Ask(without, same));
    }

    [Fact]
    public void Who_is_trusted_borrows_without_spending_the_guilds_word()
    {
        var (world, city, member, _) = InNeed(Vouching);
        var friend = AddPerson(world, city, wallet: 1_000_000);
        Trusts(world, member, friend, 90);
        Trusts(world, friend, member, 90);
        Assert.Equal((friend.Id, 0L), (Ask(world, member)!.Lender!.Id, Ask(world, member)!.Guarantor));
    }

    [Fact]
    public void The_guild_never_vouches_for_more_than_its_share_of_the_chest_and_a_refusal_changes_nothing()
    {
        var (world, _, member, guild) = InNeed(Vouching, cash: 500);
        int lent = 0;
        foreach (var npc in world.Npcs.ToList())
            if (Ask(world, npc) is not null) { Borrow(world, npc); lent++; }
        long worst = world.CreditBook.Loans.Sum(l => l.Balance + l.ChargeCap - l.Charged);
        Assert.InRange(lent, 1, world.Npcs.Count - 1); // uns couberam, outros não
        Assert.True(worst <= guild.Treasury.Amount / 2, $"avalizou {worst} com {guild.Treasury.Amount} em caixa");

        string before = WorldSnapshot.CanonicalHash(world);
        Assert.Null(Ask(world, world.Npcs.Last()));
        Assert.Equal(before, WorldSnapshot.CanonicalHash(world));
        Assert.NotNull(member);
    }

    [Fact]
    public void When_the_debtor_fails_the_guild_pays_the_lender_keeps_no_grudge_and_the_member_is_out()
    {
        var (world, city, member, guild) = InNeed(Vouching);
        var rich = AddPerson(world, city, wallet: 1_000_000);
        city.TryDebitTreasury(city.Treasury); // só o rico empresta, e só com garantia
        Trusts(world, rich, member, 0, affection: 30);
        long coin = Coin(world), wealth = rich.Wallet.Amount, chest = guild.Treasury.Amount;
        Borrow(world, member);
        long eaten = coin - Coin(world);
        var sink = new Sink();
        Months(world, 12, sink, () => Assert.Equal(coin, Coin(world) + eaten)); // a cada mês, moeda só muda de dono

        var failed = Assert.Single(sink.Of(WorldEventKind.LoanDefaulted));
        Assert.EndsWith("|aval", failed.Payload);
        Assert.Empty(world.CreditBook.Loans);
        Assert.True(rich.Wallet.Amount >= wealth, "o credor perdeu apesar do aval");
        Assert.Equal(chest - guild.Treasury.Amount, rich.Wallet.Amount - wealth + Asked);
        Assert.False(guild.Has(member.Id.Value));
        Assert.Equal(member.Id.Value.ToString(), Assert.Single(sink.Of(WorldEventKind.OrganizationLeft)).Payload!.Split('|')[1]);
        Assert.Equal(0, OrganizationMechanic.Trust(world, rich.Id, member.Id)); // não virou traição: a confiança era zero e ficou
        Assert.Equal(30, world.Relationships[new(rich.Id, member.Id)].Affection);
        Assert.Null(Ask(world, member)); // a fama de mau pagador fica
    }

    [Fact]
    public void Who_let_the_guild_pay_is_not_admitted_again_while_the_village_remembers()
    {
        bool Readmitted(OrganizationRules rules)
        {
            var (world, city, people, guild) = WithGuild(rules: rules);
            var outcast = AddPerson(world, city);
            foreach (var other in people) Trusts(world, other, outcast, 80);
            world.CreditBook.MarkDefault(outcast.Id.Value, -1, world.CurrentDate.TotalHours, 0);
            for (int i = 0; i < 24; i++) Month(world);
            return guild.Has(outcast.Id.Value);
        }
        Assert.False(Readmitted(Vouching));
        Assert.True(Readmitted(Plain));
    }

    [Fact]
    public void The_guarantee_survives_the_snapshot_and_a_loan_without_one_writes_nothing()
    {
        var (world, _, member, guild) = InNeed(Vouching);
        Borrow(world, member);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(guild.Id, Assert.Single(back.CreditBook.Loans).Guarantor);
        world.CreditBook.Loans[0].Guarantor = 0;
        Assert.DoesNotContain("Guarantor", WorldSnapshot.Serialize(world));
    }

    [Fact]
    public void When_two_guilds_become_one_the_one_that_keeps_the_chest_keeps_the_word_given()
    {
        var (world, city, member, guild) = InNeed(Vouching);
        Borrow(world, member);
        var mother = AddCity(world, 6, 6);
        var hosts = Enumerable.Range(0, 5).Select(i => AddPerson(world, mother, 30 + i)).ToList();
        var other = OrganizationMechanic.Found(world, Ctx(world), Guild, mother.Id, hosts).Value!;
        world.MergeCityInto(city, mother);
        Month(world);
        Assert.False(guild.IsActive);
        Assert.Equal(other.Id, Assert.Single(world.CreditBook.Loans).Guarantor);
    }

    /// <summary>Uma guilda que avaliza a dívida do membro com um rico e acaba por falta de gente (sobram o devedor e mais um).</summary>
    private static (WorldState World, Npc Rich, Npc Debtor, Npc Other, Organization Guild, long Worst) Ended()
    {
        var (world, city, people, guild) = WithGuild(rules: Vouching);
        guild.Credit(new Money(1001));
        var rich = AddPerson(world, city, wallet: 1_000_000);
        Trusts(world, rich, people[0], 0, affection: 30); // empresta, mas só com garantia: a cidade não tem moeda
        Borrow(world, people[0]);
        var loan = Assert.Single(world.CreditBook.Loans);
        Assert.Equal((rich.Id.Value, guild.Id), (loan.Lender, loan.Guarantor));
        long coin = Coin(world);
        foreach (var dead in people.Skip(2)) NpcDeath.Apply(world, Ctx(world), dead, WorldEventKind.Death);
        Assert.False(guild.IsActive);
        Assert.Equal(coin, Coin(world));
        return (world, rich, people[0], people[1], guild, loan.Balance + loan.ChargeCap - loan.Charged);
    }

    [Fact]
    public void A_guild_that_ends_keeps_what_it_vouches_for_and_the_lender_comes_before_the_members()
    {
        var (world, rich, debtor, other, guild, worst) = Ended();
        Assert.Equal(worst, guild.Treasury.Amount); // só o pior caso fica; o resto já é dos membros
        Assert.Equal(1001 - worst, debtor.Wallet.Amount + other.Wallet.Amount);
        debtor.TryDebitWallet(debtor.Wallet);
        long wealth = rich.Wallet.Amount, share = other.Wallet.Amount, coin = Coin(world);
        var sink = new Sink();
        Months(world, 12, sink, () => Assert.Equal(coin, Coin(world)));

        string[] failed = Assert.Single(sink.Of(WorldEventKind.LoanDefaulted)).Payload!.Split('|');
        Assert.Equal(("0", "aval"), (failed[3], failed[5])); // o credor não perdeu nada
        Assert.True(rich.Wallet.Amount - wealth >= Asked);
        Assert.Equal(worst, rich.Wallet.Amount - wealth + other.Wallet.Amount - share); // a sobra é do outro membro, não de quem falhou
        Assert.Equal((0L, 0L), (guild.Treasury.Amount, debtor.Wallet.Amount));
        Assert.Null(guild.Heirs);
    }

    [Fact]
    public void When_the_debt_is_paid_the_reserve_of_an_ended_guild_goes_back_to_its_last_members_even_after_a_snapshot()
    {
        var (before, _, debtor, other, guild, worst) = Ended();
        debtor.CreditWallet(new Money(10_000));
        var world = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(before));
        Assert.Equal(WorldSnapshot.CanonicalHash(before), WorldSnapshot.CanonicalHash(world));
        long share = other.Wallet.Amount, coin = Coin(world);
        var sink = new Sink();
        Months(world, Term + 1, sink, () => Assert.Equal(coin, Coin(world)));

        Assert.Single(sink.Of(WorldEventKind.LoanRepaid));
        Assert.Equal(0, world.Organizations!.Find(guild.Id)!.Treasury.Amount);
        Assert.Equal(worst / 2, world.FindNpc(other.Id)!.Wallet.Amount - share);
        Assert.DoesNotContain("Heirs", WorldSnapshot.Serialize(world));
    }

    [Fact]
    public void Benefits_out_of_range_are_refused_naming_the_field_and_the_preset_brings_both()
    {
        Assert.Equal("Types['guilda'].Teaching: fora de [0,10]", Rules(t => t with { Teaching = -1 }).Validate());
        Assert.Equal("Types['guilda'].Guarantee.TreasuryShare: fora de [0,1]",
            Rules(t => t with { Guarantee = new OrganizationGuarantee { TreasuryShare = 2 } }).Validate());
        Assert.All(MedievalOrganizations.Types, t => Assert.Equal((0.5, 0.5), (t.Guarantee!.TreasuryShare, t.Teaching)));
    }

    // --- Aceite por seeds, na vila padrão com tudo ligado ---

    /// <summary>Quantas vezes, em um ano, seis pessoas do ofício sem parente nem amigo, que perdem carteira e despensa a cada mês,
    /// conseguiram empréstimo para comer. A guilda existe nos dois braços, com a mesma caixa; só muda o aval.</summary>
    private static int FoodLoans(ulong seed, OrganizationRules rules)
    {
        var (world, _) = ScenarioRunner.Create(seed, organizationRules: rules);
        var sink = new Sink();
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), 1000, sink);
        var city = world.ActiveCities().First();
        var needy = Enumerable.Range(0, 6).Select(i => Settle(world, city, 25 + 4 * i)).ToList();
        var guild = OrganizationMechanic.Found(world, Ctx(world), Guild, city.Id, needy).Value!;
        guild.Credit(new Money(5000));
        for (int month = 0; month < 12; month++)
        {
            foreach (var npc in needy.Where(n => n.IsAlive)) OrganizationScenarioTests.Ruin(world, npc);
            clock.Run(world, world.Calendar.HoursPerMonth);
        }
        var ids = needy.Select(n => n.Id.Value.ToString()).ToHashSet();
        return sink.Of(WorldEventKind.LoanGranted).Count(e => e.Payload!.Split('|') is var p && ids.Contains(p[3]) && p[4] == "comida");
    }

    private static Npc Settle(WorldState world, City city, int age) => OrganizationScenarioTests.Settle(world, city, age);

    [Trait("Category", "Scenario")]
    [Fact]
    public void Members_get_more_food_loans_when_the_guild_vouches()
    {
        var pairs = ParallelSeeds.Map(1, Seeds, seed => (With: FoodLoans(seed, Vouching), Without: FoodLoans(seed, Plain)));
        output.WriteLine(string.Join(" ", pairs.Select(p => $"{p.With}/{p.Without}")));
        Assert.True(pairs.Count(p => p.With > p.Without) >= Pass);
    }

    /// <summary>Quanto os jovens que a vila já tem em idade de aprendiz aprendem do ofício em um ano com um mestre da guilda.</summary>
    private static double Learned(ulong seed, double teaching)
    {
        var (world, clock) = ScenarioRunner.Create(seed, organizationRules: Rules(t => t with { Teaching = teaching }));
        var skills = ScenarioRunner.DefaultSkillsRules;
        var trade = skills.SkillByProfession[Farmer];
        double Age(Npc n) => n.AgeYears(world.CurrentDate);
        var farmers = world.AliveNpcIndex.Alive.Where(n => n.Profession.Id == Farmer && Age(n) is >= 20 and <= 55)
            .OrderByDescending(n => n.Skills.Get(trade)).Take(5).ToList();
        Assert.True(OrganizationMechanic.Found(world, Ctx(world), Guild, world.ActiveCities().First().Id, farmers).IsSuccess);
        var youths = world.AliveNpcIndex.Alive.Where(n => Age(n) >= skills.Learning.ApprenticeAgeYears
            && world.LifeStageRules.LifeStageOf((int)Age(n)) == LifeStage.Child).ToList();
        Assert.NotEmpty(youths);
        foreach (var youth in youths) { youth.ClearMentor(); youth.AssignMentor(farmers[0].Id); }
        double before = youths.Average(y => y.Skills.Get(trade));
        clock.Run(world, world.Calendar.HoursPerYear);
        return youths.Average(y => y.Skills.Get(trade)) - before;
    }

    [Trait("Category", "Scenario")]
    [Fact]
    public void Apprentices_of_a_guild_that_teaches_learn_the_trade_faster()
    {
        var pairs = ParallelSeeds.Map(1, Seeds, seed => (With: Learned(seed, 0.5), Without: Learned(seed, 0)));
        output.WriteLine(string.Join(" ", pairs.Select(p => $"{p.With:F1}/{p.Without:F1}")));
        Assert.True(pairs.Count(p => p.With > p.Without) >= Pass);
    }
}
