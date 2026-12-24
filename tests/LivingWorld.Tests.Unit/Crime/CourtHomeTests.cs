using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Ontogeny;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Snapshot;
using static LivingWorld.Tests.Unit.Crime.CourtTests;
using static LivingWorld.Tests.Unit.Crime.CrimeTestWorld;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#165: o que a prisão faz com a casa (os filhos acolhidos, a comida da cidade) e o estado da corte no formato gravado.</summary>
public class CourtHomeTests
{
    private static readonly int Hpd = Calendar.HoursPerDay;

    private static Household House(WorldState world, City city, CellCoord at, params Npc[] members)
    {
        var home = Home(world, at, members);
        home.JoinCity(city.Id);
        return home;
    }

    private static Npc Child(WorldState world, City city, Npc parent, int age) => Resident(world, city, father: parent.Id, age: age, name: "Lia");

    private static void Free(WorldState world, Npc npc) =>
        CourtCustody.Release(world, Ctx(world), world.Crime!.Court!.CustodyOf(npc.Id.Value)!, "cumpriu");

    [Fact]
    public void The_children_of_a_lone_prisoner_are_taken_in_and_go_home_when_the_parent_is_free()
    {
        var (world, city) = Town(ontogeny: OntogenyDefaults.Human);
        var grandmother = Resident(world, city, age: 62, wallet: 500, sex: Sex.Female);
        var parent = Resident(world, city, father: grandmother.Id);
        Npc baby = Child(world, city, parent, 3), older = Child(world, city, parent, 8);
        var home = House(world, city, new CellCoord(3, 3), parent, baby, older);
        var kin = House(world, city, new CellCoord(4, 4), grandmother);

        new OrphanCareSystem().Tick(world, Ctx(world));
        Assert.Equal((home.Id, home.Id), (baby.Household!.Value, older.Household!.Value)); // com o pai em casa ninguém é acolhido

        Assert.True(CourtCustody.Arrest(world, Ctx(world), parent, 1, "furto", "guarda"));
        new OrphanCareSystem().Tick(world, Ctx(world));
        Assert.Equal((kin.Id, kin.Id), (baby.Household!.Value, older.Household!.Value));
        Assert.Contains(parent.Id, home.Members); // a casa continua dele

        CourtSession.Daily(world, Ctx(world), 1, courtDay: false); // sem caso aberto a corte solta
        Assert.Null(world.Crime!.Court!.CustodyOf(parent.Id.Value));
        CourtSession.Daily(world, Ctx(world), 2, courtDay: false);
        Assert.Equal((home.Id, home.Id), (baby.Household!.Value, older.Household!.Value));
        Assert.Equal([parent.Id, baby.Id, older.Id], home.Members);
        Assert.Equal([grandmother.Id], kin.Members);
        Assert.Empty(world.Crime.Court.Wards!);
    }

    [Fact]
    public void Another_adult_at_home_keeps_the_children_and_a_prisoner_never_takes_anyone_in()
    {
        var (world, city) = Town(ontogeny: OntogenyDefaults.Human);
        var parent = Resident(world, city);
        var aunt = Resident(world, city, sex: Sex.Female);
        var baby = Child(world, city, parent, 3);
        var home = House(world, city, new CellCoord(3, 3), parent, aunt, baby);
        CourtCustody.Arrest(world, Ctx(world), parent, 1, "furto", "guarda");
        new OrphanCareSystem().Tick(world, Ctx(world));
        Assert.Equal(home.Id, baby.Household);

        var orphan = Child(world, city, aunt, 5);
        House(world, city, new CellCoord(6, 6), orphan);
        CourtCustody.Arrest(world, Ctx(world), aunt, 2, "furto", "guarda"); // os dois únicos adultos da vila presos
        new OrphanCareSystem().Tick(world, Ctx(world));
        Assert.Equal(home.Id, baby.Household);
        Assert.NotEqual(home.Id, orphan.Household);
    }

    [Fact]
    public void A_child_whose_jailed_parent_never_comes_back_stays_with_who_took_it_in()
    {
        var (world, city) = Town(ontogeny: OntogenyDefaults.Human);
        var grandmother = Resident(world, city, age: 62, wallet: 500);
        var parent = Resident(world, city, father: grandmother.Id);
        var baby = Child(world, city, parent, 3);
        House(world, city, new CellCoord(3, 3), parent, baby);
        var kin = House(world, city, new CellCoord(4, 4), grandmother);
        CourtCustody.Arrest(world, Ctx(world), parent, 1, "furto", "guarda");
        new OrphanCareSystem().Tick(world, Ctx(world));
        Justice.Banish(world, Ctx(world), parent, new CrimeCase { Id = 1, Kind = CrimeKind.Theft }, "sentenca");
        CourtSession.Daily(world, Ctx(world), 1, courtDay: false);
        Assert.Equal(kin.Id, baby.Household);
        Assert.Empty(world.Crime!.Court!.Wards!);
    }

    /// <summary>A casa pobre junta a moeda na mão de quem compra: nunca na do chefe preso, que não vai à banca, e a dele não conta como recurso da casa.</summary>
    [Fact]
    public void The_family_of_a_prisoner_neither_hands_its_coin_to_him_nor_counts_on_his()
    {
        (long Head, long Spouse) After(bool jailed)
        {
            var (world, city) = Town();
            var head = Resident(world, city, wallet: 40);
            var spouse = Resident(world, city, sex: Sex.Female, wallet: 40);
            House(world, city, new CellCoord(3, 3), head, spouse, Child(world, city, head, 4));
            if (jailed) CourtCustody.Arrest(world, Ctx(world), head, 1, "furto", "guarda");
            new MutualAidSystem().Tick(world, Ctx(world));
            Assert.Equal(80, head.Wallet.Amount + spouse.Wallet.Amount);
            return (head.Wallet.Amount, spouse.Wallet.Amount);
        }

        Assert.True(After(jailed: false).Head > 40); // solto, é ele quem compra pela casa
        Assert.Equal((40, 40), After(jailed: true));
    }

    /// <summary>Em toda prisão, não só na do furto por fome; e só a casa que precisa.</summary>
    [Theory]
    [InlineData(CrimeKind.Homicide, false, true)]
    [InlineData(CrimeKind.Theft, false, true)]
    [InlineData(CrimeKind.Homicide, true, false)] // quem ficou ganha salário
    public void The_city_feeds_the_home_of_every_prisoner_when_nobody_there_can(CrimeKind kind, bool earner, bool helped)
    {
        var (world, city) = Town(treasury: 1000);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var stall = Shop(world, 4, new CellCoord(5, 5), new() { [food.Id] = 500 }, prices: new() { [food.Id] = 2 });
        stall.JoinCity(city.Id);
        var prisoner = Resident(world, city);
        var spouse = Resident(world, city, sex: Sex.Female);
        if (earner) spouse.Hire(stall.Id);
        var home = House(world, city, new CellCoord(3, 3), prisoner, spouse, Child(world, city, prisoner, 4));
        world.Crime!.Cases.Add(new CrimeCase { Id = 1, Kind = kind, Accused = prisoner.Id.Value, Offender = prisoner.Id.Value, Motive = "ganancia", City = city.Id.Value });
        long coin = Coin(world);
        CourtCustody.Arrest(world, Ctx(world), prisoner, 1, Justice.KindName(kind), "guarda");

        CourtSession.Daily(world, Ctx(world), 1, courtDay: false);

        Assert.Equal(helped ? 14 * 3 : 0, home.Stock.GetValueOrDefault(food));
        Assert.Equal(coin, Coin(world));
        long treasury = city.Treasury.Amount;
        CourtSession.Daily(world, Ctx(world), 2, courtDay: false); // com comida em casa a cidade não compra de novo
        Assert.Equal(treasury, city.Treasury.Amount);
    }

    private static (WorldState World, City City, Npc Parent) Busy()
    {
        var (world, city) = Town(new CourtRules { BailPayChance = 1 }, treasury: 500, ontogeny: OntogenyDefaults.Human);
        var grandmother = Resident(world, city, age: 62, wallet: 5000);
        var parent = Resident(world, city, father: grandmother.Id);
        var bailed = Resident(world, city, father: grandmother.Id);
        var gone = Resident(world, city);
        House(world, city, new CellCoord(3, 3), parent, Child(world, city, parent, 3));
        House(world, city, new CellCoord(4, 4), grandmother);
        CrimeCase Open(long id, Npc accused)
        {
            var crime = new CrimeCase { Id = id, Kind = CrimeKind.Theft, Accused = accused.Id.Value, Offender = accused.Id.Value, Value = 100, City = city.Id.Value, Appeal = true };
            world.Crime!.Cases.Add(crime);
            return crime;
        }
        CourtCustody.Arrest(world, Ctx(world), parent, Open(1, parent).Id, "furto", "guarda");
        new OrphanCareSystem().Tick(world, Ctx(world));
        var second = Open(2, bailed);
        CourtCustody.Arrest(world, Ctx(world), bailed, 2, "furto", "guarda");
        Assert.True(CourtCustody.TryBail(world, Ctx(world), bailed, second, world.Rng.OneShot("b")));
        Justice.Banish(world, Ctx(world), gone, new CrimeCase { Id = 3, Kind = CrimeKind.Theft }, "sentenca");
        var court = world.Crime!.Court!;
        court.Debts.Add(new PenalDebt { Npc = bailed.Id.Value, City = city.Id.Value, Coin = 7 });
        court.EnsureCity(city.Id.Value).Guards.Add(bailed.Id.Value);
        Assert.True(court is { Custody.Count: 1, Bonds.Count: 1, Outlaws.Count: 1, Wards.Count: 1 });
        return (world, city, parent);
    }

    /// <summary>O jogo grava no formato posicional (por posição, não por nome): o estado da corte vai e volta inteiro, no bloco completo e no diff.</summary>
    [Fact]
    public void The_court_survives_the_positional_save_full_and_delta()
    {
        var (world, _, parent) = Busy();
        var full = PositionalSnapshot.EncodeFull(world, out var root);
        var back = PositionalSnapshot.DecodeFull(full);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(world.Crime!.Court), System.Text.Json.JsonSerializer.Serialize(back.Crime!.Court));
        Assert.True(back.Crime.Cases[0].Appeal);

        world.CurrentDate = world.CurrentDate.AddHours(Hpd);
        Free(world, parent);
        CourtSession.Daily(world, Ctx(world), 1, courtDay: false);
        var later = PositionalSnapshot.DecodeDelta(PositionalSnapshot.EncodeDelta(world, root), full);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(later));
        Assert.Empty(later.Crime!.Court!.Custody);
    }

    /// <summary>Um mundo posicional gravado antes destes campos (sem eles na árvore) abre com o mesmo hash de quem nunca os usou.</summary>
    [Fact]
    public void A_positional_save_from_before_the_new_fields_opens_with_the_same_hash()
    {
        var (world, _, _) = Busy();
        var bytes = PositionalSnapshot.EncodeFull(world, out _);
        var tree = PositionalTreeCodec.Decode(PositionalSnapshot.Body(bytes));
        Assert.True(Strip(tree, "Wards", "Appeal") >= 3);
        var body = PositionalTreeCodec.Encode(tree);
        var old = new byte[9 + body.Length]; // magic, tipo sem o bit de compressão, corpo cru
        bytes.AsSpan(0, 8).CopyTo(old);
        body.CopyTo(old, 9);

        var reopened = PositionalSnapshot.DecodeFull(old);

        world.Crime!.Court!.Wards = null;
        foreach (var crime in world.Crime.Cases) crime.Appeal = null;
        Assert.Null(reopened.Crime!.Court!.Wards);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
    }
}
