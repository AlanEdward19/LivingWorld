using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Phones;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#1366: o celular (contatos, mensagem, dinheiro, contas, vagas) e a moradia de aluguel, nas regras que valem para quem joga e para quem ninguém conduz.</summary>
public class PhoneTests
{
    private sealed record Play(WorldState World, WorldClock Clock, PlayerService Service, Npc Me)
    {
        public Result<InteractionResult> Do(string verb) => Service.Interact(World, "ana", PhoneWork.Kind, 0, verb);
        public PhoneView View => PhoneViews.Of(World, Me)!;
        public Household Home => World.FindHousehold(Me.Household!.Value)!;
        public Npc Person(string name) => World.Npcs.First(n => n.Name.StartsWith(name, StringComparison.Ordinal));
        public long Money => World.Npcs.Sum(n => n.Wallet.Amount) + World.Workplaces.Sum(w => w.Treasury.Amount) + World.Cities.Sum(c => c.Treasury.Amount);
        public long Now => World.CurrentDate.TotalMilliseconds;
        public TickContext Ctx => new(World, World.Rng, World.Scheduler);
    }

    private static (WorldState World, WorldClock Clock) World(Action<JsonObject>? edit = null)
    {
        var root = SandboxFixtures.Parse();
        edit?.Invoke(root);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return (loaded.Value.World, loaded.Value.Clock);
    }

    private static Play Start(string who = "Marina", long money = 2000, Action<JsonObject>? edit = null)
    {
        var (world, clock) = World(edit);
        world.UsePlayers(null);
        world.ClearOpeningPass();
        var me = world.Npcs.First(n => n.Name.StartsWith(who, StringComparison.Ordinal));
        me.CreditWallet(new Money(money));
        var service = new PlayerService(new LivingWorld.Tests.Unit.Players.PlayerAbsenceTests.AllEvents());
        Assert.True(service.Incarnate(world, me.Id, "ana", PossessionMode.Full).IsSuccess);
        return new Play(world, clock, service, me);
    }

    [Fact]
    public void Contacts_are_only_people_she_knows_and_the_family_comes_first()
    {
        var p = Start();

        var contacts = p.View.Contacts;

        Assert.Equal(p.Person("Rafael").Id.Value, contacts[0].Id);
        Assert.DoesNotContain(contacts, c => c.Id == p.Me.Id.Value);
        var strangers = p.World.Npcs.Where(n => n.Id != p.Me.Id && n.Household != p.Me.Household && !p.World.Relationships.ContainsKey(new RelationshipKey(p.Me.Id, n.Id))).ToList();
        foreach (var stranger in strangers)
        {
            Assert.DoesNotContain(contacts, c => c.Id == stranger.Id.Value);
            Assert.Contains("contatos", p.Do($"message:{stranger.Id.Value}:how").Error);
        }
    }

    [Fact]
    public void A_message_changes_the_bond_gets_an_answer_and_does_not_repeat_at_once()
    {
        var p = Start();
        var other = p.Person("Rafael");
        for (int h = 0; h < 48 && (CareerWork.IsAway(p.World, other) || other.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Sleep); h++) p.Clock.Tick(p.World);

        var sent = p.Do($"message:{other.Id.Value}:how");

        Assert.True(sent.IsSuccess, sent.Error);
        var note = Assert.Single(p.View.Contacts[0].Notes);
        Assert.True(note.Mine);
        Assert.False(string.IsNullOrEmpty(note.Reply));
        Assert.DoesNotContain("{", note.Text + note.Reply);
        Assert.Contains("já mandou", p.Do($"message:{other.Id.Value}:how").Error);
    }

    [Fact]
    public void Who_is_asleep_answers_only_after_waking()
    {
        var p = Start();
        var other = p.Person("Rafael");
        for (int h = 0; h < 48 && other.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Sleep; h++) p.Clock.Tick(p.World);
        Assert.Equal(LivingWorld.Domain.Behavior.ActionType.Sleep, other.CurrentAction);
        Assert.True(p.Do($"message:{other.Id.Value}:how").IsSuccess);
        Assert.Null(p.World.Careers!.Phone![0].Reply);

        for (int h = 0; h < 48 && p.World.Careers.Phone[0].Reply is null; h++) p.Clock.Tick(p.World);

        Assert.NotNull(p.World.Careers.Phone[0].Reply);
    }

    [Fact]
    public void Money_only_changes_hands()
    {
        var p = Start(money: 500);
        var other = p.Person("Rafael");
        long before = p.Money, mine = p.Me.Wallet.Amount, his = other.Wallet.Amount;

        Assert.True(p.Do($"send:{other.Id.Value}:120").IsSuccess);

        Assert.Equal((mine - 120, his + 120, before), (p.Me.Wallet.Amount, other.Wallet.Amount, p.Money));
        Assert.Contains(p.View.Bank.Moves, m => m.Amount == -120);
        Assert.Contains("faltam", p.Do($"send:{other.Id.Value}:4999").Error);
        Assert.False(p.Do($"send:{other.Id.Value}:-5").IsSuccess);
        Assert.False(p.Do($"send:{other.Id.Value}:0").IsSuccess);
        Assert.False(p.Do("send:abc:9").IsSuccess);
        Assert.Equal(before, p.Money);
    }

    [Fact]
    public void Jobs_are_searched_from_the_phone_and_every_career_shows_its_ladder()
    {
        var p = Start();
        Assert.Empty(p.View.Work.Listings);

        Assert.True(p.Do("search").IsSuccess);

        Assert.True(p.View.Work.Searched);
        Assert.NotEmpty(p.View.Work.Listings);
        Assert.True(p.View.Work.Careers.Count >= 12);
        Assert.True(p.View.Work.Careers.Count(c => c.Levels.Count > 1) >= 12);
        Assert.Contains("não tem emprego", p.Do("quit").Error);
    }

    [Fact]
    public void A_family_rents_pays_the_first_month_and_can_give_the_keys_back()
    {
        var p = Start();
        var offer = p.View.Housing.Offers[0];
        long before = p.Money, building = offer.Building, old = p.Home.Dwelling!.Value.Value;

        var signed = p.Do(offer.Verb);

        Assert.True(signed.IsSuccess, signed.Error);
        Assert.Equal(building, p.Home.Dwelling!.Value.Value);
        Assert.NotEqual(old, building);
        Assert.Equal(before, p.Money);
        Assert.DoesNotContain(p.View.Housing.Offers, o => o.Building == building);
        Assert.Equal(offer.Rent, p.World.Careers!.TenancyOf(p.Home.Id.Value)!.Rent);
        Assert.True(p.View.Housing.CanLeave);

        Assert.True(p.Do("leave").IsSuccess);

        Assert.Null(p.Home.Dwelling);
        Assert.Null(p.World.Careers!.TenancyOf(p.Home.Id.Value));
        Assert.DoesNotContain(p.World.Careers.Bills, b => b.Household == p.Home.Id.Value && b.Bill == "aluguel");
        Assert.Contains(p.View.Housing.Offers, o => o.Building == building);
    }

    [Fact]
    public void Rent_comes_every_period_at_the_agreed_price_and_debt_holds_the_keys()
    {
        var p = Start(money: 50_000);
        var offer = p.View.Housing.Offers[0];
        Assert.True(p.Do(offer.Verb).IsSuccess);
        long home = p.Home.Id.Value;
        var bill = p.World.Careers!.BillOf(home, "aluguel")!;
        bill.NextIssueDay = p.Now / ((long)p.World.Calendar.HoursPerDay * WorldMillis.PerHour);

        CareerWork.TickBills(p.World, p.Ctx, p.Now);

        Assert.Equal(offer.Rent, bill.Open);
        Assert.Contains("em aberto", p.Do("leave").Error);
        Assert.Contains("em aberto", p.Do(p.View.Housing.Offers[0].Verb).Error);
        long before = p.Money;
        Assert.True(p.Do("pay:aluguel").IsSuccess);
        Assert.Equal(before, p.Money);
        Assert.True(p.Do("leave").IsSuccess);
    }

    [Fact]
    public void Who_cannot_pay_the_first_month_stays_and_hears_why()
    {
        var p = Start(money: 0);
        foreach (var member in p.Home.Members.Select(m => p.World.FindNpc(m)!)) member.TryDebitWallet(member.Wallet);
        var (home, money) = (p.Home.Dwelling, p.Money);

        Assert.Contains("faltam", p.Do(p.View.Housing.Offers[0].Verb).Error);

        Assert.Equal((home, money), (p.Home.Dwelling, p.Money));
    }

    [Fact]
    public void A_home_to_let_is_nobodys_empty_house_and_a_homeless_family_rents_it_by_the_same_rule()
    {
        var (world, _) = World();
        var city = world.ActiveCities().First();
        long let = world.Careers!.Rentals![0].Building;
        Assert.DoesNotContain(BuildWorks.VacantHouses(world, city), b => b.Id.Value == let);
        var head = world.Npcs.First(n => n.Name.StartsWith("Dona Lúcia", StringComparison.Ordinal));
        var home = world.FindHousehold(head.Household!.Value)!;
        home.Evict(world.CurrentDate.TotalHours, onItsOwn: true);
        head.TryDebitWallet(head.Wallet);

        RentalWork.Daily(world, world.CurrentDate.TotalMilliseconds);
        Assert.Null(home.Dwelling); // sem dinheiro para dois períodos não assina

        head.CreditWallet(new Money(5000));
        RentalWork.Daily(world, world.CurrentDate.TotalMilliseconds);
        Assert.Equal(world.Careers.Rentals.OrderBy(r => r.Rent).First().Building, home.Dwelling!.Value.Value);
        Assert.NotNull(world.Careers.TenancyOf(home.Id.Value));

        world.MoveHousehold(home, world.Buildings.First(b => b.Id.Value != let && b.BuildingTypeId == -1).Id, head.CurrentLocation);
        RentalWork.Daily(world, world.CurrentDate.TotalMilliseconds);
        Assert.Null(world.Careers.TenancyOf(home.Id.Value)); // quem se mudou por outro caminho não segue devendo
    }

    [Fact]
    public void Each_lease_in_the_same_building_has_its_own_meter_and_the_lights_are_split()
    {
        var (world, _) = World();
        var ledger = world.CareersLedger();
        var homes = world.Households.Where(h => h.Dwelling is not null).OrderBy(h => h.Id.Value).Take(2).ToList();
        Assert.Equal(2, homes.Count);
        var building = homes[0].Dwelling!.Value;
        world.MoveHousehold(homes[1], building, world.FindNpc(homes[1].Members[0])!.CurrentLocation);

        Assert.False(SharedMeters.HasNeighbour(world, homes[0].Id.Value)); // de favor na casa do outro: uma conta só
        Assert.Equal(5, SharedMeters.ShareOfLights(world, ledger, homes[0], 5));

        foreach (var home in homes) Lease(ledger, home.Id.Value, building.Value);
        Assert.True(SharedMeters.HasNeighbour(world, homes[0].Id.Value));
        Assert.Equal(3, SharedMeters.ShareOfLights(world, ledger, homes[0], 5));
        Assert.Equal(2, SharedMeters.ShareOfLights(world, ledger, homes[1], 5));

        world.SetLight(building.Value, 1, true);
        Assert.Equal(0, CareerWork.CutLights(world, homes[0].Id.Value)); // a conta cortada de um não apaga o vizinho
        Assert.Contains(world.Lights!.On, l => l.Building == building.Value);

        static void Lease(CareerLedger ledger, long household, long building)
        {
            ledger.SetTenancy(household, 0);
            var deal = ledger.TenancyOf(household)!;
            (deal.Rent, deal.Building) = (100, building);
        }
    }

    [Fact]
    public void A_pack_that_replaces_one_career_does_not_break_the_others()
    {
        var (world, _) = World(root => root["Careers"] = JsonNode.Parse("""
            {"careers":[{"id":"escritorio","name":"Escritório","employerType":2,"commuteMin":40,"performance":{"needs":{"sleep":1}},
                "levels":[{"id":"outro","title":"Outro cargo","wagePerHour":9,"startHour":9,"hours":8,"days":[1]}]}]}
            """));
        var kitchen = world.ObjectCatalog!.Careers!.Careers.First(c => c.Id == "cozinha");
        Assert.Equal("outro", world.ObjectCatalog.Careers.Careers.First(c => c.Id == "escritorio").Levels[0].Id);
        Assert.All(kitchen.Levels, l => Assert.NotEmpty(l.AwayEffects!)); // o turno comum chega ao primeiro cargo e, por ele, aos outros
        Assert.Equal(10, kitchen.Levels[2].StartHour);
    }

    [Fact]
    public void The_lease_survives_the_fire_and_the_wedding_whole()
    {
        var p = Start();
        var offer = p.View.Housing.Offers[0];
        Assert.True(p.Do(offer.Verb).IsSuccess);
        var home = p.Home;
        var house = p.World.FindBuilding(home.Dwelling!.Value)!;
        p.World.TouchFire();
        LivingWorld.Simulation.Fire.FireHomes.Unhouse(p.World, p.Ctx, home, house);
        Assert.Null(p.World.Careers!.TenancyOf(home.Id.Value)); // parado enquanto a casa não existe

        LivingWorld.Simulation.Fire.FireHomes.Rehouse(p.World, p.Ctx, house);

        var deal = p.World.Careers.TenancyOf(home.Id.Value)!;
        Assert.Equal((offer.Rent, (long?)offer.Building), (deal.Rent, deal.Building));
        Assert.NotNull(p.World.Careers.BillOf(home.Id.Value, "aluguel"));

        // quem alugava sozinho casa: o domicílio é outro, o contrato e a conta são os mesmos
        var couple = SoloFor(p.World, p.Person("Dona Lúcia"));
        foreach (var member in home.Members.ToList()) { p.World.FindNpc(member)!.LeaveHousehold(p.World.CurrentDate); home.RemoveMember(member); }
        p.World.MoveHousehold(couple, house.Id, house.Position!.Value);
        LeaseRules.PassTo(p.World, couple, home.Id, null);
        Assert.Null(p.World.Careers.TenancyOf(home.Id.Value));
        Assert.Equal(offer.Rent, p.World.Careers.TenancyOf(couple.Id.Value)!.Rent);
        Assert.NotNull(p.World.Careers.BillOf(couple.Id.Value, "aluguel"));
    }

    private static Household SoloFor(WorldState world, Npc npc)
    {
        if (npc.Household is { } old) { world.FindHousehold(old)!.RemoveMember(npc.Id); npc.LeaveHousehold(world.CurrentDate); }
        return LivingWorld.Simulation.Population.Family.SoloHousehold.Found(world, npc);
    }

    [Fact]
    public void A_tenant_does_not_sell_or_tear_down_what_belongs_to_the_landlord()
    {
        var p = Start();
        Assert.True(p.Do(p.View.Housing.Offers[0].Verb).IsSuccess);
        var house = p.World.FindBuilding(p.Home.Dwelling!.Value)!;
        long before = p.Me.Wallet.Amount;

        foreach (var verb in new[] { "sell:0", "discard:0", "stash:0" })
            Assert.Contains("ela fica", LivingWorld.Simulation.Objects.HomeCommands.Check(p.World, p.Me, house.Id.Value, verb).Error);
        Assert.Contains("só com o dono", LivingWorld.Simulation.Objects.HomeCommands.Check(p.World, p.Me, house.Id.Value, "storey:drop").Error);
        Assert.Contains("alugada", PlayerOrders.SellHouse(p.World, p.Ctx, p.Me, p.Home, house).Error);

        Assert.Equal(before, p.Me.Wallet.Amount);

        // a nova já está em casa: a do locador sai para dar lugar, sem render nada (é o que o plano da casa de um morador faz)
        (house.Edit ??= new LivingWorld.Domain.Cities.Buildings.HomeEdit()).Parcels.Add(new LivingWorld.Domain.Cities.Buildings.Parcel(98, "nada-parecido", 0, 0, "depot"));
        Assert.Contains("ela fica", LivingWorld.Simulation.Objects.HomeCommands.Check(p.World, p.Me, house.Id.Value, "discard:0").Error);
        string first = LivingWorld.Simulation.Objects.HomeFurniture.Of(house, p.World.ObjectCatalog!)[0].Id;
        house.Edit.Parcels.Add(new LivingWorld.Domain.Cities.Buildings.Parcel(99, first, 0, 0, "depot"));
        Assert.Contains("ela fica", LivingWorld.Simulation.Objects.HomeCommands.Check(p.World, p.Me, house.Id.Value, "sell:0").Error);
        var out0 = LivingWorld.Simulation.Objects.HomeCommands.Apply(p.World, p.Ctx, p.Me, house.Id.Value, "discard:0");
        Assert.True(out0.IsSuccess, out0.Error);
        Assert.Equal(before, p.Me.Wallet.Amount);
    }

    [Fact]
    public void A_tenant_who_moves_to_an_empty_house_owes_nothing_there_and_may_change_it()
    {
        var p = Start();
        p.World.CareersLedger().SetTenancy(p.Home.Id.Value, -1); // contrato autorado, sem prédio
        Assert.True(LeaseRules.BelongsToAnother(p.World, p.Me, p.Home.Dwelling!.Value.Value));
        var empty = p.World.Buildings.First(b => b.BuildingTypeId == -1 && b.Id != p.Home.Dwelling && !p.World.Careers!.Lets(b.Id.Value));
        foreach (var other in p.World.Households.Where(h => h.Dwelling == empty.Id).ToList()) other.Evict(p.World.CurrentDate.TotalHours);

        Assert.Null(BuildWorks.Occupy(p.World, p.Ctx, p.Me, p.Home, empty.Id.Value));

        Assert.Null(p.World.Careers!.TenancyOf(p.Home.Id.Value));
        Assert.False(LeaseRules.BelongsToAnother(p.World, p.Me, empty.Id.Value));
    }

    [Fact]
    public void Who_arrived_alone_signs_and_founds_a_household()
    {
        var p = Start();
        p.Home.RemoveMember(p.Me.Id);
        p.Me.LeaveHousehold(p.World.CurrentDate);
        long before = p.Money;

        var signed = p.Do(p.View.Housing.Offers[0].Verb);

        Assert.True(signed.IsSuccess, signed.Error);
        Assert.Equal([p.Me.Id], p.Home.Members);
        Assert.Equal(before, p.Money);
    }

    [Fact]
    public void An_adult_does_not_invite_a_child_who_is_not_family()
    {
        var (world, _) = World();
        var adult = world.Npcs.First(n => n.Name.StartsWith("Marina", StringComparison.Ordinal));
        var child = world.Npcs.First(n => n.Household is not null && n.Household != adult.Household);
        Assert.True(LeaseRules.MayInvite(world, adult, child));
        typeof(Npc).GetProperty(nameof(Npc.BirthDate))!.SetValue(child, world.CurrentDate.AddHours(-13 * world.Calendar.HoursPerYear));

        Assert.False(LeaseRules.MayInvite(world, adult, child));
        Assert.False(LeaseRules.MayInvite(world, child, adult));
        var come = world.ObjectCatalog!.Phone!.Find("come")!;
        Assert.Contains("só na família", PhoneWork.CannotSend(world, come, adult, child, world.CurrentDate.TotalMilliseconds));
    }

    [Fact]
    public void A_lonely_resident_writes_to_the_player_and_the_player_answers()
    {
        var p = Start(edit: root => { });
        var friend = p.Person("Dona Lúcia");
        LivingWorld.Simulation.Objects.SocialInteractions.NoteContact(p.World, friend, p.Me, p.Now);
        p.World.Relationships[new RelationshipKey(friend.Id, p.Me.Id)].Shift(RelationshipAxis.Affection, 80);
        for (int d = 0; d < 20 && p.World.Careers!.Phone is not { Count: > 0 }; d++)
        {
            foreach (var _ in Enumerable.Range(0, 24)) p.Clock.Tick(p.World);
        }

        var note = p.World.Careers!.Phone!.First(n => n.To == p.Me.Id.Value);
        Assert.Null(note.Reply);
        Assert.True(p.Do($"answer:{note.Id}:yes").IsSuccess);
        Assert.NotNull(note.Reply);
        Assert.False(p.Do($"answer:{note.Id}:yes").IsSuccess);
    }

    [Fact]
    public void The_same_seed_gives_the_same_phone_and_the_save_brings_it_back()
    {
        Play Run()
        {
            var p = Start();
            Assert.True(p.Do($"message:{p.Person("Rafael").Id.Value}:how").IsSuccess);
            Assert.True(p.Do(p.View.Housing.Offers[0].Verb).IsSuccess);
            for (int h = 0; h < 72; h++) p.Clock.Tick(p.World);
            return p;
        }

        var (a, b) = (Run(), Run());

        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(b.World));
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(back));
    }

    [Theory]
    [InlineData("name", "")]
    [InlineData("minAgeYears", 0)]
    [InlineData("maxTransfer", 0)]
    [InlineData("messages", null)]
    public void Broken_phone_data_is_refused_with_the_field(string field, object? value)
    {
        var root = SandboxFixtures.Parse();
        var phone = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "phone.json")))!["Phone"]!.DeepClone();
        phone[field] = value is null ? null : JsonValue.Create(value);
        root["Phone"] = phone;

        Assert.Contains($"Phone.{field}", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
    }

    [Theory]
    [InlineData("""[{ "Name": "X", "X": 1, "Y": 1, "Rent": 0 }]""", "Rent")]
    [InlineData("""[{ "Name": "X", "X": 1, "Y": 1, "Rent": 10, "Landlord": "Ninguém" }]""", "Landlord")]
    [InlineData("""[{ "Name": "X", "X": 1, "Y": 1, "Rent": 10, "BuildingTypeId": 5 }]""", "BuildingTypeId")]
    public void Broken_rentals_are_refused_with_the_field(string json, string field)
    {
        var root = SandboxFixtures.Parse();
        root["Rentals"] = JsonNode.Parse(json);

        Assert.Contains(field, ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
    }
}
