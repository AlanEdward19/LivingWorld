using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Organizations;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Organizations;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Organizations.OrganizationWorlds;
using City = LivingWorld.Domain.Cities.City;

namespace LivingWorld.Tests.Unit.Organizations;

/// <summary>#1504: a família do crime cobra, castiga, paga e cai, e a moeda só muda de mão.</summary>
public class Rackets1504Tests
{
    private static OrganizationType Family(string id, RacketRules? racket = null) =>
        new() { Id = id, FoundingMembers = 3, MinMembers = 2, FoundingTrust = 100, JoinPerMonth = 0, Racket = racket ?? new RacketRules() };

    private static (WorldState World, City City) Town(params OrganizationType[] types)
    {
        var made = Empty(rules: new OrganizationRules { Types = types });
        made.World.UseCrime(new CrimeRules(true, new ViolenceRules(), new JusticeRules(), new InheritanceRules()));
        return made;
    }

    private static Organization Form(WorldState world, City city, string type, int x, int members = 4)
    {
        var people = Enumerable.Range(0, members).Select(_ => AddPerson(world, city)).ToList();
        foreach (var p in people) p.MoveTo(new CellCoord(x, 5), 0);
        var made = OrganizationMechanic.Found(world, Ctx(world), type, city.Id, people);
        Assert.True(made.IsSuccess, made.Error);
        return made.Value!;
    }

    private static Workplace Shop(WorldState world, City city, int x, long till, NpcId? owner = null)
    {
        var shop = new Workplace(world.NextWorkplaceIdAndAdvance(), new LocationType(77), new CellCoord(x, 5), 2, [],
            new Dictionary<ResourceType, long> { [new ResourceType(1)] = 100 }, new Money(0), new Dictionary<ResourceType, long>(), city.Id, owner: owner);
        world.AddWorkplace(shop);
        shop.CreditTreasury(new Money(Payroll.WorkingReserve(world, shop))); // o giro da loja fica de fora da cobrança
        shop.CountTakings();
        shop.CreditTreasury(new Money(till)); // o que entrou no mês
        return shop;
    }

    private static long Spare(WorldState world, Workplace shop) => shop.Treasury.Amount - Payroll.WorkingReserve(world, shop);

    private static readonly RacketRules Feared = new() { RefuseChance = 0 }, Defied = new() { RefuseChance = 1 };

    [Fact]
    public void The_shop_pays_the_family_and_the_family_pays_its_people_without_making_coin()
    {
        var (world, city) = Town(Family("a", Feared));
        var family = Form(world, city, "a", 5);
        var shop = Shop(world, city, 6, 1000);
        long before = Coin(world);

        Month(world);

        Assert.Equal(880, Spare(world, shop));
        Assert.Equal(before, Coin(world));
        long boss = world.FindNpc(new NpcId(family.CurrentLeader!.Value))!.Wallet.Amount;
        Assert.Equal(30, boss); // metade dos 120 em seis partes, três para o chefe
        Assert.Equal(60, family.Treasury.Amount);
        Assert.Equal(100, shop.Stock.Values.Single());
    }

    [Fact]
    public void A_shop_that_barely_lives_and_the_familys_own_front_are_left_alone()
    {
        var (world, city) = Town(Family("a", Feared));
        var family = Form(world, city, "a", 5);
        var poor = Shop(world, city, 6, 40);
        var front = Shop(world, city, 7, 1000, new NpcId(family.Members[1].Npc));
        Month(world);
        Assert.Equal((40, 1000), (Spare(world, poor), Spare(world, front)));
    }

    [Fact]
    public void Who_refuses_loses_stock_and_the_crime_has_a_victim_who_knows()
    {
        var (world, city) = Town(Family("a", Defied));
        var family = Form(world, city, "a", 5);
        var owner = AddPerson(world, city);
        owner.RewritePersonality(owner.Personality with { RiskAversion = 0 });
        var shop = Shop(world, city, 6, 1000, owner.Id);
        Month(world);
        Assert.Equal((1000, 70), (Spare(world, shop), shop.Stock.Values.Single()));
        var crime = Assert.Single(world.Crime!.Cases);
        Assert.Equal((Rackets.Motive, owner.Id.Value), (crime.Motive, crime.Victim));
        Assert.True(family.Has(crime.Accused) && crime.Accused != family.CurrentLeader);
    }

    [Fact]
    public void Each_street_has_one_family_and_when_it_falls_the_other_takes_over()
    {
        var (world, city) = Town(Family("a", Feared), Family("b", Feared));
        var west = Form(world, city, "a", 2);
        var east = Form(world, city, "b", 60);
        var shop = Shop(world, city, 4, 1000);
        Assert.Same(west, Rackets.Holder(world, [west, east], shop));
        foreach (var member in west.Members.Skip(1).ToList()) world.FindNpc(new NpcId(member.Npc))!.Die(world.CurrentDate);
        Month(world);
        Assert.False(west.IsActive);
        Assert.Same(east, Rackets.Holder(world, [west, east], shop));
    }

    [Fact]
    public void The_family_takes_in_who_needs_it_and_not_who_lives_well()
    {
        var (world, city) = Town(Family("a"));
        var poor = AddPerson(world, city, wallet: 0);
        Assert.Null(Rackets.Ineligible(world, new RacketRules(), poor));
        var well = AddPerson(world, city, wallet: 100_000);
        well.Hire(Shop(world, city, 6, 10).Id);
        Assert.NotNull(Rackets.Ineligible(world, new RacketRules(), well));
        Assert.NotNull(Rackets.Ineligible(world, new RacketRules(), AddPerson(world, city, wallet: 100_000))); // sem emprego, mas sem falta de nada
    }

    [Fact]
    public void Nobody_young_and_nobody_on_the_laws_side_enters_by_any_door()
    {
        var type = Family("a");
        var (world, city) = Town(type);
        var family = Form(world, city, "a", 5);
        var teen = AddPerson(world, city, age: 16);
        Assert.Contains("jovem", OrganizationMechanic.Ineligible(world, type, city.Id, null, teen));
        Assert.False(OrganizationMechanic.Admit(world, Ctx(world), family.Id, teen).IsSuccess);
        Assert.Contains("MinAge", new RacketRules { MinAge = 15 }.Validate());
    }

    [Fact]
    public void A_shop_with_nothing_to_break_is_threatened_and_no_crime_is_made_up()
    {
        var (world, city) = Town(Family("a", Defied));
        Form(world, city, "a", 5);
        var owner = AddPerson(world, city);
        owner.RewritePersonality(owner.Personality with { RiskAversion = 0 });
        var shop = Shop(world, city, 6, 1000, owner.Id);
        Assert.True(shop.Withdraw(new ResourceType(1), 100).IsSuccess);
        Month(world);
        Assert.Equal(1000, Spare(world, shop));
        Assert.Empty(world.Crime!.Cases);
    }

    [Fact]
    public void The_places_the_scenario_spares_pay_nothing()
    {
        var (world, city) = Town(Family("a", Feared with { Spares = [77] }));
        Form(world, city, "a", 5);
        var hall = Shop(world, city, 6, 1_800_000);
        Month(world);
        Assert.Equal(1_800_000, Spare(world, hall));
    }

    [Fact]
    public void The_family_takes_a_share_of_the_month_and_never_of_what_the_shop_opened_with()
    {
        var (world, city) = Town(Family("a", Feared));
        Form(world, city, "a", 5);
        var shop = Shop(world, city, 6, 0);
        shop.CreditTreasury(new Money(1_000_000));
        shop.CountTakings(); // o capital
        shop.CreditTreasury(new Money(500));
        Month(world);
        Assert.Equal(1_000_000 + 500 - 60, Spare(world, shop));
        Month(world); // nada entrou: nada se cobra
        Assert.Equal(1_000_440, Spare(world, shop));
    }

    [Fact]
    public void A_shop_is_only_watched_in_the_first_month()
    {
        var (world, city) = Town(Family("a", Feared));
        Form(world, city, "a", 5);
        var shop = new Workplace(world.NextWorkplaceIdAndAdvance(), new LocationType(77), new CellCoord(6, 5), 2, [], new Dictionary<ResourceType, long>(), new Money(900_000), new Dictionary<ResourceType, long>(), city.Id);
        world.AddWorkplace(shop);
        Month(world);
        Assert.Equal((900_000, 0), (shop.Treasury.Amount, shop.TakenIn));
    }

    [Fact]
    public void Each_family_takes_people_in_and_the_type_lives_only_where_the_data_says()
    {
        var type = Family("a") with { Places = 2, JoinPerMonth = 1, AdmissionTrust = 0 };
        var (world, city) = Town(type);
        var (first, second) = (Form(world, city, "a", 2), Form(world, city, "a", 60));
        var poor = AddPerson(world, city, wallet: 0);
        foreach (var member in second.Members) Trusts(world, world.FindNpc(new NpcId(member.Npc))!, poor, 90); // só a segunda o conhece
        Month(world);
        Assert.Equal((false, true), (first.Has(poor.Id.Value), second.Has(poor.Id.Value)));
        Assert.Null(OrganizationMechanic.Ineligible(world, type with { Cities = [city.Name] }, city.Id, null, poor));
        Assert.Contains("não existe na cidade", OrganizationMechanic.Ineligible(world, type with { Cities = ["Outra"] }, city.Id, null, poor));
        Assert.Contains("vida dupla", OrganizationMechanic.Ineligible(world, type with { Side = "outlaw" }, city.Id, null, poor));
        Assert.Contains("jovem", OrganizationMechanic.Ineligible(world, type with { MinAge = 40 }, city.Id, null, poor));
    }

    [Fact]
    public void Who_is_in_one_family_never_joins_another_whatever_the_order_of_the_doors()
    {
        var (world, city) = Town(Family("a") with { Places = 2, JoinPerMonth = 1, AdmissionTrust = 0 });
        var (first, second) = (Form(world, city, "a", 2), Form(world, city, "a", 60));
        foreach (var (inside, other) in new[] { (first, second), (second, first) })
            foreach (var mine in inside.Members)
                foreach (var theirs in other.Members) Trusts(world, world.FindNpc(new NpcId(theirs.Npc))!, world.FindNpc(new NpcId(mine.Npc))!, 90); // a outra os quer
        for (int i = 0; i < 3; i++) Month(world);
        Assert.Empty(first.Members.Select(m => m.Npc).Intersect(second.Members.Select(m => m.Npc)));
    }

    [Theory]
    [InlineData("accept")]
    [InlineData("decline")]
    [InlineData("report")]
    public void The_player_hears_the_demand_and_chooses(string choice)
    {
        var (world, city) = Town(Family("a", Feared));
        Form(world, city, "a", 5);
        var owner = AddPerson(world, city);
        var shop = Shop(world, city, 6, 1000, owner.Id);
        owner.Incarnate("alan");
        Month(world);
        Assert.Equal((1000, 100), (Spare(world, shop), shop.Stock.Values.Single())); // nada acontece antes da resposta
        var demand = Assert.Single(LifeOffers.For(world, owner));
        Assert.Contains("120 moedas", demand.Text);
        if (choice == "report") Assert.Contains("guarda", LifeRequests.Do(world, Ctx(world), owner, LifeRequests.Self, "report-racket").Value);
        else Assert.True(LifeOffers.Answer(world, Ctx(world), owner, demand.Id, choice).IsSuccess);
        Assert.Empty(LifeOffers.For(world, owner));
        Assert.Equal(choice == "accept" ? 880 : 1000, Spare(world, shop));
        Assert.Equal(choice == "decline" ? 70 : 100, shop.Stock.Values.Single());
        if (choice == "report") Assert.Equal(owner.Id.Value, Assert.Single(world.Crime!.Cases).ReportedBy); // sem guarda comprada, anotam
    }

    [Fact]
    public void The_guard_bought_by_the_family_does_not_write_it_down_and_the_break_in_is_the_same_case()
    {
        var (world, city) = Town(Family("a", Feared with { HushPower = 1, BribeBelow = 100 }));
        var family = Form(world, city, "a", 5);
        family.Credit(new Money(500));
        var guard = AddPerson(world, city);
        guard.RewritePersonality(guard.Personality with { Conscientiousness = 10, Altruism = 10 });
        (world.Crime!.Court ??= new CourtLedger()).EnsureCity(city.Id.Value).Guards.Add(guard.Id.Value);
        var owner = AddPerson(world, city);
        var shop = Shop(world, city, 6, 1000, owner.Id);
        owner.Incarnate("alan");
        Month(world);
        LifeRequests.Do(world, Ctx(world), owner, LifeRequests.Self, "report-racket");
        Assert.Equal(70, shop.Stock.Values.Single());
        var crime = Assert.Single(world.Crime!.Cases);
        Assert.Equal(30, crime.Value); // o que se quebrou, e não os 120 que pediam
    }

    [Fact]
    public void A_shop_that_changed_hands_does_not_pay_for_the_old_owners_answer()
    {
        var (world, city) = Town(Family("a", Feared));
        Form(world, city, "a", 5);
        var owner = AddPerson(world, city);
        var shop = Shop(world, city, 6, 1000, owner.Id);
        owner.Incarnate("alan");
        Month(world);
        shop.AssignOwner(AddPerson(world, city).Id);
        var demand = Assert.Single(LifeOffers.For(world, owner));
        LifeOffers.Answer(world, Ctx(world), owner, demand.Id, "accept");
        Assert.Equal(1000, Spare(world, shop));
    }

    [Fact]
    public void A_new_family_does_not_collect_for_the_months_when_nobody_ruled()
    {
        var (world, city) = Town(Family("a", Feared));
        var shop = Shop(world, city, 6, 1000);
        Month(world); // ninguém manda ali
        Assert.Equal(0, shop.TakenIn);
        Form(world, city, "a", 5);
        Month(world);
        Assert.Equal(1000, Spare(world, shop));
    }

    [Fact]
    public void The_player_who_belongs_gets_a_share()
    {
        var (world, city) = Town(Family("a", Feared));
        var family = Form(world, city, "a", 5);
        var shop = Shop(world, city, 6, 1000);
        var member = world.FindNpc(new NpcId(family.Members.First(m => m.Npc != family.CurrentLeader).Npc))!;
        member.Incarnate("outro");
        long before = member.Wallet.Amount;
        Month(world);
        Assert.Equal((880, 100), (Spare(world, shop), shop.Stock.Values.Single()));
        Assert.Equal(10, member.Wallet.Amount - before); // uma parte das seis
    }

    [Theory]
    [InlineData(20, 0.2)] // todos aceitam: quase nenhuma queixa anda
    [InlineData(90, 1.0)] // guarda reta: anda como qualquer uma
    public void The_bought_guard_hushes_only_the_protection_case(int upright, double heard)
    {
        var (world, city) = Town(Family("a"));
        var family = Form(world, city, "a", 5);
        family.Credit(new Money(500));
        var guard = AddPerson(world, city);
        guard.RewritePersonality(guard.Personality with { Conscientiousness = upright, Altruism = upright });
        (world.Crime!.Court ??= new CourtLedger()).EnsureCity(city.Id.Value).Guards.Add(guard.Id.Value);
        var crime = new CrimeCase { Accused = family.Members[1].Npc, City = city.Id.Value, Motive = Rackets.Motive };
        Assert.Equal(heard, Rackets.Heard(world, crime), 6);
        crime.Motive = "furto";
        Assert.Equal(1, Rackets.Heard(world, crime));
    }

    [Fact]
    public void The_scenario_can_open_with_a_family_already_formed()
    {
        var rules = new OrganizationRules { Types = [Family("a")], Founded = [new FoundedOrganization { Type = "a", Members = ["Um", "Dois"], Treasury = 300 }] };
        var (world, city) = Empty(rules: rules);
        Assert.Contains("'Um' não existe", Rackets.Open(world));
        AddPerson(world, city).Rename("Um");
        AddPerson(world, city).Rename("Dois");
        AddPerson(world, city, age: 15).Rename("Novo");
        foreach (var (members, says) in new (IReadOnlyList<string>, string)[] { (["Um", "Um"], "repetido"), (["Um", "Novo"], "jovem"), (null!, "MinMembers"), (["Um", null!], "não existe") })
        {
            var bad = Empty(rules: new OrganizationRules { Types = rules.Types, Founded = [new FoundedOrganization { Type = "a", Members = members }] }).World;
            AddPerson(bad, bad.Cities.First()).Rename("Um");
            AddPerson(bad, bad.Cities.First(), age: 15).Rename("Novo");
            Assert.Contains(says, Rackets.Open(bad));
        }
        Assert.Null(Rackets.Open(world));
        var family = Assert.Single(world.Organizations!.All);
        Assert.Equal((2, 300, world.Npcs.First().Id.Value), (family.Members.Count, family.Treasury.Amount, family.CurrentLeader!.Value));
    }
}
