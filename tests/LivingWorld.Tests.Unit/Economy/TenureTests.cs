using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Wells;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Credit;
using LivingWorld.Simulation.Economy.Tenure;
using LivingWorld.Simulation.Economy.Venture;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.Economy;

/// <summary>#171: casa e terra com dono — preço, venda, aluguel, herança, garantia, penhora e corte. Pares da mesma seed, com e sem a regra.</summary>
public sealed class TenureTests
{
    private const int Day = 24, Month = 30 * Day, Year = 12 * Month;
    private const int Seeds = 20, Needed = 18;

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static (WorldState World, WorldClock Clock, Sink Sink) Create(TenureRules? rules, ulong seed = 5, int people = 40, bool savings = true)
    {
        var (world, clock) = ScenarioRunner.Create(seed, initialPopulation: people, economyRules: ScenarioRunner.DefaultEconomyRules with { Tenure = rules, InitialCoin = savings ? ScenarioRunner.DefaultEconomyRules.InitialCoin : null });
        var sink = new Sink();
        return (world, new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink), sink);
    }

    /// <summary>A vila já com o livro das posses (um dia andado).</summary>
    private static (WorldState World, WorldClock Clock, Sink Sink) Village(ulong seed = 5, TenureRules? rules = null, int people = 40, bool savings = true)
    {
        var made = Create(rules ?? TenureRules.Default, seed, people, savings);
        made.Clock.Run(made.World, 2 * Day);
        return made;
    }

    private static TickContext Ctx(WorldState world, IWorldEventSink sink) => new(world, world.Rng, world.Scheduler, sink);

    private static long Coin(WorldState world) => world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount)
        + world.Cities.Sum(c => c.Treasury.Amount) + (world.Ground?.Builds.Sum(b => b.Escrow) ?? 0);

    /// <summary>Uma casa em que o dono mora, com a família dele.</summary>
    private static (HomeTitle Title, Building House, Household Home, Npc Owner) OwnHome(WorldState world, Func<Household, bool>? which = null)
    {
        foreach (var t in world.Titles!.Homes)
            if (t.Owner >= 0 && world.FindNpc(new NpcId(t.Owner)) is { IsAlive: true, Household: { } hid } owner
                && world.FindHousehold(hid) is { } home && home.Dwelling?.Value == t.Building && (which?.Invoke(home) ?? true))
                return (t, world.FindBuilding(new BuildingId(t.Building))!, home, owner);
        throw new InvalidOperationException("a vila não tem casa própria assim");
    }

    private static double Demand(WorldState world) => HousePricing.Demand(world, world.Cities.First().Id, HousePricing.Tenants(world));

    // ---------------------------------------------------------------- posse a cada tick

    [Fact]
    [Trait("Speed", "Slow")]
    public void For_ten_years_every_house_and_every_parcel_has_one_owner_and_its_own_ground()
    {
        var (world, clock, sink) = Create(TenureRules.Default, seed: 3);
        clock.Run(world, 1);
        long coin = Coin(world);
        var lived = new Dictionary<long, long>();
        for (long h = 1; h < 10L * Year; h++)
        {
            clock.Run(world, 1);
            var book = world.Titles!;
            Assert.Equal(world.Buildings.Count(b => Deeds.IsHome(world, b)), book.Homes.Count);
            for (int i = 1; i < book.Homes.Count; i++) Assert.True(book.Homes[i - 1].Building < book.Homes[i].Building, "casa com dois títulos");
            foreach (var t in book.Homes) Assert.NotNull(world.FindBuilding(new BuildingId(t.Building)));
            var cells = new HashSet<int>();
            foreach (var p in book.Parcels)
            {
                Assert.NotEmpty(p.Cells);
                foreach (int c in p.Cells)
                {
                    Assert.True(cells.Add(c), $"célula {c} em duas parcelas");
                    Assert.True(Fields.Free(world, c % world.Map.Width, c / world.Map.Width), $"parcela {p.Id} em cima de prédio ou rua");
                }
            }
            if (h % Day != 1) continue;
            Assert.Equal(coin, Coin(world));
            // quem é dono está vivo (ou fora com volta), ou é a comuna; toda casa que mudou de morador tem o evento do dia
            foreach (long owner in book.Homes.Select(t => t.Owner).Concat(book.Parcels.Select(p => p.Owner)).Distinct())
                Assert.True(owner == HomeTitle.Commune || world.FindNpc(new NpcId(owner)) is not null);
        }
        foreach (var e in sink.Events.Where(e => e.Kind == WorldEventKind.HouseOccupied)) lived[long.Parse(e.Payload.Split('|')[0])] = long.Parse(e.Payload.Split('|')[1]);
        foreach (var t in world.Titles!.Homes.Where(t => t.Occupant >= 0)) Assert.Equal(t.Occupant, lived[t.Building]);
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.PropertyTransferred && e.Payload.Contains("|heranca|", StringComparison.Ordinal));
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.LandRentPaid);
    }

    // ---------------------------------------------------------------- preço

    [Fact]
    public void A_house_costs_more_where_more_families_have_no_roof()
    {
        var pairs = ParallelSeeds.Map(1, Seeds, seed =>
        {
            long Price(int homeless)
            {
                var (world, _, _) = Village(seed);
                var house = OwnHome(world).House;
                foreach (var h in world.Households.Where(h => !h.IsEmpty && h.Dwelling is not null && h.Dwelling != house.Id).OrderBy(h => h.Id.Value).Take(homeless).ToList())
                {
                    // a casa em que moravam pega outra família: a cidade não ganha casa vazia
                    var left = h.Dwelling!.Value;
                    h.Evict(world.CurrentDate.TotalHours);
                    if (!world.Households.Any(o => o.Dwelling == left)) world.TitleBook.Homes.RemoveAll(t => t.Building == left.Value);
                }
                return HousePricing.Of(world, house, Demand(world));
            }
            return (Seed: seed, Tight: Price(4), Loose: Price(0));
        });
        string text = string.Join(" ", pairs.Select(p => $"{p.Seed}:{p.Tight}/{p.Loose}"));
        Assert.True(pairs.Count(p => p.Tight > p.Loose) >= Needed, text);
    }

    [Fact]
    public void A_bigger_or_newer_house_is_worth_more()
    {
        var (world, _, _) = Village();
        var house = OwnHome(world).House;
        long now = world.CurrentDate.TotalHours;
        Building Like(int width, long built) => new(new BuildingId(900), house.City, house.BuildingTypeId, built, house.Position, 0, shape: new BuildingShape(width, 6, 1));
        Assert.True(HousePricing.Of(world, Like(8, now), 1) > HousePricing.Of(world, Like(4, now), 1));
        Assert.True(HousePricing.Of(world, Like(4, now), 1) > HousePricing.Of(world, Like(4, now - 20L * Year), 1));
    }

    // ---------------------------------------------------------------- compra, aluguel, troca

    [Fact]
    public void An_empty_house_is_bought_or_let_by_its_owner_and_the_coin_only_changes_hands()
    {
        var (world, _, _) = Village();
        var sink = new Sink();
        var ctx = Ctx(world, sink);
        var (title, house, _, owner) = OwnHome(world);
        var buyer = world.Households.First(h => !h.IsEmpty && h.City == house.City && Deeds.TieOf(world, title.Owner, h).Length == 0);
        long coin = Coin(world), before = owner.Wallet.Amount;
        foreach (var id in buyer.Members) world.FindNpc(id)!.TryDebitWallet(world.FindNpc(id)!.Wallet);
        long gone = coin - Coin(world);
        world.FindNpc(buyer.Head)!.CreditWallet(new Money(gone));

        var rent = HouseMarket.OfferFor(world, buyer, house, 1)!.Value;
        if (gone < HousePricing.Of(world, house, 1)) Assert.NotEqual("venda", rent.Kind);
        var rich = world.Workplaces.OrderByDescending(w => w.Treasury.Amount).First();
        Assert.True(rich.TryDebitTreasury(new Money(5_000)).IsSuccess);
        world.FindNpc(buyer.Head)!.CreditWallet(new Money(5_000));
        var offer = HouseMarket.OfferFor(world, buyer, house, 1)!.Value;
        Assert.Equal("venda", offer.Kind);
        var head = world.FindNpc(buyer.Head)!;
        Assert.True(head.Incarnate("jogador").IsSuccess);
        Assert.NotEqual("venda", HouseMarket.OfferFor(world, buyer, house, 1)?.Kind); // conduzida por um jogador, a casa não compra sem ordem
        head.ReleaseController();
        HouseMarket.Take(world, ctx, buyer, house, offer);
        Assert.Equal(buyer.Head.Value, title.Owner);
        Assert.Equal(before + offer.Price, owner.Wallet.Amount);
        Assert.Equal(coin, Coin(world));
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.PropertyTransferred && e.Payload.Contains("|venda|", StringComparison.Ordinal));
    }

    [Fact]
    public void A_tenant_pays_the_owner_and_one_who_cannot_leaves_for_another_roof_within_the_notice()
    {
        var (world, clock, sink) = Village();
        var (title, _, home, _) = OwnHome(world);
        var landlord = world.Npcs.First(n => n.IsAlive && Deeds.TieOf(world, n.Id.Value, home).Length == 0);
        Deeds.Transfer(world, Ctx(world, sink), title, landlord.Id.Value, "venda", 0);
        Deeds.Daily(world, Ctx(world, sink));
        Assert.True(title.Rent > 0);
        long purse = landlord.Wallet.Amount, coin = Coin(world);
        var head = world.FindNpc(home.Head)!;
        Assert.True(world.Workplaces.OrderByDescending(w => w.Treasury.Amount).First().TryDebitTreasury(new Money(title.Rent)).IsSuccess);
        head.CreditWallet(new Money(title.Rent));
        HouseMarket.CollectRent(world, Ctx(world, sink));
        Assert.Equal(purse + title.Rent, landlord.Wallet.Amount);
        Assert.Equal(coin, Coin(world));

        // sem moeda: atrasa, recebe o prazo e sai para outro teto
        for (int m = 0; m <= world.EconomyRules.Tenure!.GraceMonths; m++)
        {
            foreach (var id in home.Members) world.FindNpc(id)!.TryDebitWallet(world.FindNpc(id)!.Wallet);
            HouseMarket.CollectRent(world, Ctx(world, sink));
        }
        Assert.True(title.LeaveBy > world.CurrentDate.TotalHours);
        long from = title.Building;
        title.Rent *= 1000; // o salário do mês não cobre o que ela deve (quem junta a dívida antes do prazo fica: teste do jogador)
        clock.Run(world, (world.EconomyRules.Tenure.NoticeDays + 1) * Day);
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.Evicted && e.Payload == $"{home.Id.Value}|{from}");
        Assert.True(home.IsEmpty || home.Dwelling is not null, "ficou sem teto");
        Assert.NotEqual(from, home.Dwelling?.Value);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_family_in_a_tight_house_moves_to_a_bigger_empty_one_and_keeps_the_old_deed(bool conducted, bool ruined)
    {
        var (world, _, _) = Village(people: 60);
        var sink = new Sink();
        var (title, big, home, owner) = OwnHome(world, h => h.Members.Count >= 3);
        Building Add(int width)
        {
            var b = new Building(world.NextBuildingIdAndAdvance(), big.City, big.BuildingTypeId, world.CurrentDate.TotalHours,
                big.Position, big.Orientation, shape: new BuildingShape(width, 4, 1));
            world.AddBuilding(b);
            world.TitleBook.Add(new HomeTitle { Building = b.Id.Value, City = b.City.Value, Owner = owner.Id.Value });
            return b;
        }
        var small = Add(3);
        home.MoveIn(small.Id, home.Location); // mora no casebre, e a casa grande dela está vazia
        Deeds.Daily(world, Ctx(world, sink));
        if (conducted) Assert.True(owner.Incarnate("jogador").IsSuccess);
        if (ruined)
        {
            world.UseFire(new LivingWorld.Domain.Fire.FireRules { Causes = [] });
            world.Fire!.SetDamage(big.Id.Value, 1000);
        }
        for (int m = 0; m < 12; m++) HouseMarket.Swap(world, Ctx(world, sink), m);
        if (conducted || ruined) // a casa de quem um jogador conduz não se muda sem ordem; #1338: nem ninguém se muda para o que o fogo deixou em ruína
        {
            Assert.Equal(small.Id, home.Dwelling);
            return;
        }
        Assert.Equal(big.Id, home.Dwelling);
        Assert.Equal(owner.Id.Value, world.Titles!.HomeOf(small.Id.Value)!.Owner);
        Assert.Equal(owner.Id.Value, title.Owner);
    }

    // ---------------------------------------------------------------- preso, velho e jogador

    private static void Jail(WorldState world, Npc npc)
    {
        var crime = new CrimeCase { Id = world.Crime!.NextCaseId++, Kind = CrimeKind.Theft, Accused = npc.Id.Value, Offender = npc.Id.Value, Value = 10, City = npc.City.Value, Witnesses = 1 };
        world.Crime.Cases.Add(crime);
        long now = world.CurrentDate.TotalHours;
        CourtCustody.Put(world, npc, CustodyKind.Sentence, crime.Id, npc.CurrentLocation, now + 60 * Day, now);
        Assert.True(world.IsHeld(npc.Id));
    }

    /// <summary>#165: quem está na cadeia continua dono, mas não vende, não aluga e não compra; o aluguel que corria continua correndo.</summary>
    [Fact]
    public void Who_is_in_jail_stays_the_owner_but_does_not_deal_and_the_rent_goes_on()
    {
        var (world, _, sink) = Village();
        var (title, house, home, owner) = OwnHome(world);
        var buyer = world.Households.First(h => !h.IsEmpty && h.Id != home.Id && Deeds.TieOf(world, owner.Id.Value, h).Length == 0
            && world.FindNpc(h.Head) is { IsAlive: true });
        var rich = world.FindNpc(buyer.Head)!;
        rich.CreditWallet(new Money(1_000_000));
        Assert.Equal("venda", HouseMarket.OfferFor(world, buyer, house, 1)?.Kind);
        Jail(world, owner);
        Assert.Null(HouseMarket.OfferFor(world, buyer, house, 1)); // nem venda nem aluguel: a casa espera o dono sair
        Assert.Equal("propria", HouseMarket.OfferFor(world, home, house, 1)?.Kind); // a família dele continua nela
        Assert.Equal(owner.Id.Value, title.Owner);

        // quem compraria foi preso: não compra casa nem terra
        var (_, other, _, _) = OwnHome(world, h => h.Id != home.Id && h.Id != buyer.Id && Deeds.TieOf(world, h.Head.Value, buyer).Length == 0);
        Assert.Equal("venda", HouseMarket.OfferFor(world, buyer, other, 1)?.Kind);
        Jail(world, rich);
        Assert.NotEqual("venda", HouseMarket.OfferFor(world, buyer, other, 1)?.Kind);
        HouseMarket.SellLand(world, Ctx(world, sink));
        Assert.DoesNotContain(world.Titles!.Parcels, p => p.Owner == rich.Id.Value);

        // a casa do preso já alugada: o inquilino paga a ele, e o preso que é inquilino deve como todos
        Assert.True(buyer.Dwelling is not null);
        buyer.MoveIn(house.Id, home.Location);
        home.Evict(world.CurrentDate.TotalHours);
        Deeds.Daily(world, Ctx(world, sink));
        Assert.True(title.Rent > 0);
        long purse = owner.Wallet.Amount, coin = Coin(world);
        HouseMarket.CollectRent(world, Ctx(world, sink));
        Assert.Equal(purse + title.Rent, owner.Wallet.Amount);
        Assert.Equal(coin, Coin(world));
        foreach (var id in buyer.Members) world.FindNpc(id)!.TryDebitWallet(world.FindNpc(id)!.Wallet);
        HouseMarket.CollectRent(world, Ctx(world, sink));
        Assert.Equal(1, buyer.RentArrearsMonths);
    }

    /// <summary>#760: o velho que vai morar com o filho leva a despensa e continua dono da casa vazia, que ele pode vender ou alugar.</summary>
    [Fact]
    public void An_elder_who_moves_in_with_a_child_keeps_the_deed_and_the_empty_house_can_be_let()
    {
        var (world, clock, sink) = Village();
        var (title, house, home, elder) = OwnHome(world);
        var target = world.Households.First(h => !h.IsEmpty && h.Id != home.Id && h.Dwelling is not null);
        foreach (var id in home.Members.ToList()) // o caminho do HouseholdCareSystem: todos os da casa entram na do parente e ela se desfaz
        {
            var mover = world.FindNpc(id)!;
            home.RemoveMember(id);
            mover.LeaveHousehold(world.CurrentDate);
            target.AddMember(id);
            mover.JoinHousehold(target.Id);
        }
        HouseholdCleanup.DissolveIfEmpty(world, Ctx(world, sink), home);
        Deeds.Daily(world, Ctx(world, sink));
        Assert.Equal((elder.Id.Value, -1L, 0L), (title.Owner, title.Occupant, title.Rent));
        var family = world.Households.First(h => !h.IsEmpty && h.Id != target.Id && Deeds.TieOf(world, elder.Id.Value, h).Length == 0);
        world.FindNpc(family.Head)!.CreditWallet(new Money(1_000_000));
        var offer = HouseMarket.OfferFor(world, family, house, 1);
        Assert.Equal("venda", offer?.Kind);
        long purse = elder.Wallet.Amount;
        HouseMarket.Take(world, Ctx(world, sink), family, house, offer!.Value);
        Assert.Equal(purse + offer.Value.Price, elder.Wallet.Amount);
        Assert.Equal(Deeds.HolderOf(world, family).Value, title.Owner);
    }

    /// <summary>#923: a casa de quem um jogador conduz não se vende nem se aluga sem ele, e o aviso de despejo chega à tela com o prazo e a
    /// dívida; com o dinheiro na bolsa antes do prazo, a família fica.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_player_sees_the_notice_with_the_days_left_and_stays_if_the_debt_is_paid(bool pays)
    {
        var (world, clock, sink) = Village();
        var (title, house, home, head) = OwnHome(world);
        var stranger = world.Households.First(h => !h.IsEmpty && h.Id != home.Id && Deeds.TieOf(world, head.Id.Value, h).Length == 0);
        world.FindNpc(stranger.Head)!.CreditWallet(new Money(1_000_000));
        Assert.True(head.Incarnate("jogador").IsSuccess);
        Assert.Null(HouseMarket.OfferFor(world, stranger, house, 1));

        var landlord = world.Npcs.First(n => n.IsAlive && Deeds.TieOf(world, n.Id.Value, home).Length == 0);
        Deeds.Transfer(world, Ctx(world, sink), title, landlord.Id.Value, "venda", 0);
        Deeds.Daily(world, Ctx(world, sink));
        Assert.Null(PlayerHome.NoticeOf(world, head));
        int months = world.EconomyRules.Tenure!.GraceMonths + 1;
        for (int m = 0; m < months; m++)
        {
            foreach (var id in home.Members) world.FindNpc(id)!.TryDebitWallet(world.FindNpc(id)!.Wallet);
            HouseMarket.CollectRent(world, Ctx(world, sink));
        }
        var notice = PlayerHome.NoticeOf(world, head)!;
        Assert.Equal((title.Building, months * title.Rent), (notice.BuildingId, notice.Owed));
        Assert.Contains($"faltam {world.EconomyRules.Tenure.NoticeDays} dias", notice.Text);
        Assert.Contains($"{notice.Owed} moedas", notice.Text);
        Assert.Contains(PlayerGoals.Of(world, head), g => g.Reason == notice.Text);
        if (pays)
        {
            head.CreditWallet(new Money(notice.Owed));
            long purse = landlord.Wallet.Amount;
            HouseMarket.Rehouse(world, Ctx(world, sink));
            Assert.Equal(purse + notice.Owed, landlord.Wallet.Amount);
            Assert.Equal((0L, 0, title.Building), (title.LeaveBy, home.RentArrearsMonths, home.Dwelling!.Value.Value));
            Assert.Null(PlayerHome.NoticeOf(world, head));
            return;
        }
        for (int d = 0; d < world.EconomyRules.Tenure.NoticeDays && home.Dwelling?.Value == title.Building; d++)
        {
            foreach (var id in home.Members) world.FindNpc(id)?.TryDebitWallet(world.FindNpc(id)!.Wallet);
            Assert.NotNull(PlayerHome.NoticeOf(world, head)); // enquanto mora nela, o prazo está na tela
            world.CurrentDate = world.CurrentDate.AddHours(Day);
            HouseMarket.Rehouse(world, Ctx(world, sink));
        }
        Assert.NotEqual(title.Building, home.Dwelling?.Value);
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.Evicted && e.Payload == $"{home.Id.Value}|{title.Building}");
    }

    // ---------------------------------------------------------------- terra

    /// <summary>#194, #790: o poço, o prédio público e a rua que tomam o chão de uma parcela particular não tiram a terra do dono: ela é demarcada
    /// de novo ao lado, com os mesmos hectares.</summary>
    [Theory]
    [InlineData("poço")]
    [InlineData("prédio")]
    [InlineData("calçamento")]
    public void A_well_or_a_public_work_on_private_land_leaves_the_owner_with_the_same_hectares_beside_it(string work)
    {
        var (world, clock, _) = Village();
        var parcel = world.Titles!.Parcels[0];
        var owner = world.Npcs.First(n => n.IsAlive);
        parcel.Owner = owner.Id.Value;
        double hectares = parcel.Hectares;
        int size = parcel.Cells.Count, taken = parcel.Cells[size / 2];
        var cell = new CellCoord(taken % world.Map.Width, taken / world.Map.Width);
        if (work == "poço")
        {
            (world.Ground!.Wells ??= []).Add(new Well { Id = 9_999, City = world.Cities.First().Id.Value, X = cell.X, Y = cell.Y, BuiltTick = world.CurrentDate.TotalHours });
            world.Ground.BuildsDone++; // o que toda obra pronta faz
        }
        else if (work == "prédio")
        {
            var model = world.Buildings.First(b => b.Position is not null);
            world.AddBuilding(new Building(world.NextBuildingIdAndAdvance(), model.City, model.BuildingTypeId, world.CurrentDate.TotalHours, cell, model.Orientation, shape: new BuildingShape(3, 3, 1)));
        }
        else
        {
            world.Ground!.SetPaving(taken, GroundSurface.Stone, 1000);
            world.Ground.WorksDone++;
        }
        clock.Run(world, 1);
        Assert.DoesNotContain(world.Titles.Parcels, p => p.Cells.Contains(taken));
        Assert.Equal((owner.Id.Value, hectares, size), (parcel.Owner, parcel.Hectares, parcel.Cells.Count));
    }

    [Fact]
    public void Common_land_is_bought_and_the_farm_pays_the_years_rent_to_its_owner()
    {
        var (world, _, _) = Village();
        var sink = new Sink();
        var farm = world.Workplaces.First(w => w.LocationType.Id == 1);
        var field = world.FindCropAt(farm.Location)!;
        field.Ripen(world.CurrentDate.TotalHours, 200_000);
        field.Reap(200_000);
        Assert.All(world.Titles!.Parcels, p => Assert.Equal(HomeTitle.Commune, p.Owner));
        Assert.Equal(field.ArableSeed / world.AgricultureRules.SeedPerHectare, world.Titles.Parcels.Sum(p => p.Hectares), 6);
        var parcel = world.Titles.Parcels[0];
        long rent = HousePricing.YearRent(world, parcel);
        Assert.True(rent > 0);
        var forge = world.Workplaces.First(w => w.LocationType.Id == 2);
        var buyer = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 25 and < 50);
        long wealth = forge.Treasury.Amount;
        Assert.True(forge.TryDebitTreasury(new Money(wealth)).IsSuccess);
        buyer.CreditWallet(new Money(wealth));
        long coin = Coin(world), city = world.Cities.First().Treasury.Amount;
        Assert.True(buyer.Incarnate("jogador").IsSuccess);
        HouseMarket.SellLand(world, Ctx(world, sink));
        Assert.NotEqual(buyer.Id.Value, parcel.Owner); // quem um jogador conduz não compra terra sem ordem
        Assert.Equal(coin, Coin(world));
        if (parcel.Owner != HomeTitle.Commune) parcel = world.Titles.Parcels.First(p => p.Owner == HomeTitle.Commune);
        city = world.Cities.First().Treasury.Amount;
        rent = HousePricing.YearRent(world, parcel);
        buyer.ReleaseController();
        HouseMarket.SellLand(world, Ctx(world, sink));
        Assert.Equal(buyer.Id.Value, parcel.Owner);
        Assert.Equal(HousePricing.OfLand(world, parcel), world.Cities.First().Treasury.Amount - city);
        long purse = buyer.Wallet.Amount;
        Fields.PayRent(world, Ctx(world, sink));
        Assert.Equal(purse + rent, buyer.Wallet.Amount);
        Assert.Equal(coin, Coin(world));
    }

    /// <summary>O cenário pode desligar a rua de verdade: a posse segue (dono, aluguel, terra), só a troca por casa melhor situada não acontece.</summary>
    [Fact]
    public void A_village_without_drawn_streets_keeps_its_deeds_for_a_year()
    {
        var (world, clock) = ScenarioRunner.Create(2, initialPopulation: 40,
            cityLayout: CityLayoutRules.Default with { Streets = StreetRules.Off });
        long coin = Coin(world);
        var empty = world.Households.First(h => !h.IsEmpty && h.Dwelling is not null);
        clock.Run(world, 24);
        empty.Evict(world.CurrentDate.TotalHours); // uma casa vazia: há o que trocar
        clock.Run(world, world.Calendar.HoursPerYear);
        Assert.Equal(coin, Coin(world));
        Assert.NotEmpty(world.Titles!.Homes);
        Assert.All(world.Titles.Homes, t => Assert.True(t.Owner == HomeTitle.Commune || world.FindNpc(new NpcId(t.Owner)) is { IsAlive: true }));
    }

    /// <summary>O mais rico da vila não compra a terra toda: a família para no lote dela e as outras parcelas vão para outras famílias.</summary>
    [Fact]
    public void The_richest_family_stops_buying_land_at_its_holding_and_others_buy_the_rest()
    {
        var (world, _, sink) = Village();
        var field = world.FindCropAt(world.Workplaces.First(w => w.LocationType.Id == 1).Location)!;
        field.Ripen(world.CurrentDate.TotalHours, 200_000);
        field.Reap(200_000);
        var heads = world.Households.Where(h => !h.IsEmpty && world.FindNpc(h.Head) is { IsAlive: true, ControllerId: null } n && n.AgeYears(world.CurrentDate) >= 20)
            .Take(8).ToList();
        for (int i = 0; i < heads.Count; i++) world.FindNpc(heads[i].Head)!.CreditWallet(new Money(i == 0 ? 50_000_000 : 1_000_000));
        long coin = Coin(world);
        var land = world.Titles!.Parcels;
        int forSale = (int)(land.Count * TenureRules.Default.MaxPrivateLand);
        for (int i = 0; i < forSale; i++) HouseMarket.SellLand(world, Ctx(world, sink));
        double Held(Household h) => land.Where(p => p.Owner >= 0 && h.Members.Contains(new NpcId(p.Owner))).Sum(p => p.Hectares);
        Assert.True(Held(heads[0]) > land[0].Hectares); // comprou mais de uma
        Assert.All(world.Households, h => Assert.True(Held(h) <= TenureRules.Default.MaxHoldingHectares + 1e-6));
        Assert.True(land.Where(p => p.Owner != HomeTitle.Commune).Select(p => p.Owner).Distinct().Count() >= 4);
        Assert.Equal(coin, Coin(world));
    }

    // ---------------------------------------------------------------- espólio

    [Fact]
    public void House_land_and_share_pass_to_the_heirs_by_the_norm_on_the_day_of_the_death()
    {
        var (world, _, _) = Village(people: 60);
        var sink = new Sink();
        var (title, _, _, owner) = OwnHome(world, h => world.FindNpc(new NpcId(world.Titles!.HomeOf(h.Dwelling!.Value.Value)!.Owner)) is { Spouse: { } s }
            && world.FindNpc(s) is { IsAlive: true } && h.Members.Contains(s));
        var parcel = world.Titles!.Parcels[0];
        parcel.Owner = owner.Id.Value;
        var shop = world.Workplaces.First(w => w.LocationType.Id == 2);
        shop.SetPartners([new WorkplaceStake(owner.Id, 3_001)]);
        var heirs = EstateSystem.NormHeirs(world, owner).Where(h => h.Id != shop.Owner).ToList();
        var spouse = owner.Spouse!.Value;
        NpcDeath.Apply(world, Ctx(world, sink), owner, WorldEventKind.Death);
        Assert.Equal(spouse.Value, title.Owner);
        Assert.Contains(heirs, h => h.Id.Value == parcel.Owner);
        Assert.Equal(3_001, shop.Partners!.Sum(s => s.Basis));
        Assert.Equal(heirs.Select(h => h.Id.Value).Order(), shop.Partners!.Select(s => s.Npc.Value).Order());
        Assert.Equal(2 + heirs.Count, sink.Events.Count(e => e.Kind == WorldEventKind.PropertyTransferred && e.Payload.Contains("|heranca|", StringComparison.Ordinal)));
    }

    // ---------------------------------------------------------------- garantia, penhora e corte

    private static Loan Lend(WorldState world, Npc lender, Npc borrower, long balance, long installment) => world.CreditBook.Add(new Loan
    {
        Lender = lender.Id.Value,
        Borrower = borrower.Id.Value,
        Purpose = LoanPurpose.Founding,
        Principal = balance,
        Balance = balance,
        Installment = installment,
        ChargeCap = 0,
        StartTick = world.CurrentDate.TotalHours,
    });

    [Fact]
    public void A_defaulted_pledge_gives_the_house_to_the_lender_and_the_family_is_housed_within_the_notice()
    {
        var (world, clock, sink) = Village();
        var (title, house, home, owner) = OwnHome(world);
        var lender = world.Npcs.First(n => n.IsAlive && n.Spouse is null && Deeds.TieOf(world, n.Id.Value, home).Length == 0 && n.AgeYears(world.CurrentDate) >= 20);
        long price = HousePricing.Of(world, house, Demand(world));
        var loan = Lend(world, lender, owner, price / 2, 10);
        loan.House = title.Building;
        Assert.False(Pledges.IsFree(world, title.Building, 0));
        long coin = Coin(world), purse = lender.Wallet.Amount, debtor = owner.Wallet.Amount;
        Debts.WriteOff(world, Ctx(world, sink), loan, 0, "penhora");
        Assert.Equal(lender.Id.Value, title.Owner);
        Assert.Equal(Math.Min(purse, price - price / 2), owner.Wallet.Amount - debtor); // o que passa da dívida volta
        Assert.Equal(coin, Coin(world));
        Assert.DoesNotContain(sink.Events, e => e.Kind == WorldEventKind.LoanDefaulted); // a casa cobriu a dívida
        clock.Run(world, (world.EconomyRules.Tenure!.NoticeDays + 1) * Day);
        Assert.True(home.IsEmpty || home.Dwelling is not null, "ficou sem teto");
        Assert.NotEqual(title.Building, home.Dwelling?.Value);
    }

    /// <summary>A mesma vila, os mesmos fundadores, forjas de quatro tamanhos: quantas aberturas saem com empréstimo.</summary>
    [Fact]
    public void With_a_house_or_land_to_pledge_more_founders_get_the_opening_loan()
    {
        var pairs = ParallelSeeds.Map(1, Seeds, seed =>
        {
            int Loans(bool pledge)
            {
                // #168: o teste reparte ele mesmo a poupança, do caixa das oficinas; com a do começo por cima, todo fundador já tem a entrada
                var (world, _, _) = Village(seed, people: 60, savings: false);
                var adults = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 20 and < 60).OrderBy(n => n.Id.Value).ToList();
                // a poupança que a vila tem depois de anos: tirada do caixa das oficinas, metade dos crescidos com mais, metade com menos
                var shops = world.Workplaces.ToList();
                for (int i = 0; i < adults.Count; i++)
                    if (shops[i % shops.Count].TryDebitTreasury(new Money(1_000 + 1_500 * (i % 2))).IsSuccess) adults[i].CreditWallet(new Money(1_000 + 1_500 * (i % 2)));
                // depois de anos, a vila tem parte da terra em mãos particulares (o teto do cenário), uma parcela por dono; nos dois braços
                var field = world.FindCropAt(world.Workplaces.First(w => w.LocationType.Id == 1).Location)!;
                field.Ripen(world.CurrentDate.TotalHours, 100_000);
                field.Reap(100_000);
                var land = world.Titles!.Parcels;
                for (int i = 0; i < (int)(land.Count * TenureRules.Default.MaxPrivateLand); i++) land[i].Owner = adults[i].Id.Value;
                if (!pledge) // só a oficina em garantia: nada mais é de ninguém
                {
                    foreach (var t in world.Titles.Homes) t.Owner = HomeTitle.Commune;
                    foreach (var p in land) p.Owner = HomeTitle.Commune;
                }
                var rules = world.EconomyRules.Venture!;
                var trade = VentureTrade.Of(world, ScenarioRunner.DefaultSkillsRules, 2)!;
                int got = 0;
                foreach (var founder in adults)
                {
                    var plan = VenturePlan.For(world, rules, trade, founder.City);
                    long forge = Debts.ShopValue(world, world.Workplaces.First(w => w.LocationType.Id == 2)) + (long)(rules.WorkingCapitalMonths * plan.MonthlyPayroll);
                    foreach (long size in new[] { 1, 2, 3, 4 }) // da meia forja à forja em dobro
                        if (VentureCapital.Raise(world, rules, founder, forge * size / 2, allowPartners: false, plan: plan) is { Borrowed: > 0 }) got++;
                }
                return got;
            }
            return (Seed: seed, With: Loans(true), Without: Loans(false));
        });
        string text = string.Join(" ", pairs.Select(p => $"{p.Seed}:{p.With}/{p.Without}"));
        Assert.True(pairs.Count(p => p.With > p.Without) >= Needed, text);
    }

    [Fact]
    public void With_the_lender_in_court_fewer_debts_end_unpaid()
    {
        var pairs = ParallelSeeds.Map(1, Seeds, seed =>
        {
            (int Defaults, int Judged, bool Coin) Run(int courtMonths)
            {
                // #168: o devedor daqui só tem o salário, menor que a parcela; com a poupança do começo ele paga tudo e não há o que julgar
                var (world, _, _) = Village(seed, TenureRules.Default with { CourtMonths = courtMonths }, people: 60, savings: false);
                var sink = new Sink();
                var workers = world.Npcs.Where(n => n.IsAlive && n.Employer is not null).OrderBy(n => n.Id.Value).ToList();
                var lender = world.Npcs.Where(n => n.IsAlive && n.Employer is null).OrderBy(n => n.Id.Value).First();
                // parcela maior do que o salário paga: o devedor atrasa todo mês
                foreach (var w in workers.Take(10)) Lend(world, lender, w, 1_200, 400);
                long coin = Coin(world);
                var clock = new WorldClock([new LivingWorld.Simulation.Economy.Labor.WagePaymentSystem(), new CreditSystem()], 1_000, sink);
                clock.Run(world, 4L * Year);
                return (sink.Events.Count(e => e.Kind == WorldEventKind.LoanDefaulted), sink.Events.Count(e => e.Kind == WorldEventKind.DebtJudged), coin == Coin(world));
            }
            return (Seed: seed, On: Run(TenureRules.Default.CourtMonths), Off: Run(0));
        });
        string text = string.Join(" ", pairs.Select(p => $"{p.Seed}:{p.On.Defaults}({p.On.Judged})/{p.Off.Defaults}"));
        Assert.All(pairs, p => Assert.True(p.On.Coin && p.Off.Coin, text));
        Assert.All(pairs, p => Assert.Equal(0, p.Off.Judged));
        Assert.True(pairs.Count(p => p.On.Defaults < p.Off.Defaults) >= Needed, text);
    }

    [Fact]
    public void A_shop_that_reopens_takes_a_new_partner_and_the_old_shares_shrink()
    {
        var (world, _, _) = Village(people: 60);
        var sink = new Sink();
        var shop = world.Workplaces.First(w => w.LocationType.Id == 2);
        // quem financia é a mãe ou o pai: a vila recém-criada não tem parente adulto, então o filho nasce aqui (como em VentureTests)
        var kin = world.Npcs.OrderBy(n => n.Id.Value).First(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 45 and < 60
            && !world.Workplaces.Any(w => w.Owner == n.Id));
        var child = new Npc(world.NextNpcIdAndAdvance(), "filho", Sex.Male, world.CurrentDate.AddYears(-25), ScenarioRunner.DefaultCulture,
            kin.CurrentLocation, motherId: kin.Sex == Sex.Female ? kin.Id : null, fatherId: kin.Sex == Sex.Male ? kin.Id : null,
            household: null, health: 100, personality: Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!,
            profession: new ProfessionType(2), currentLocation: kin.CurrentLocation, city: kin.City);
        world.AddNpc(child);
        var old = world.Npcs.OrderBy(n => n.Id.Value).First(n => n.IsAlive && n != child && n != kin && n.Id != kin.Spouse
            && n.AgeYears(world.CurrentDate) is >= 25 and < 60);
        shop.AssignOwner(child.Id);
        shop.SetPartners([new WorkplaceStake(old.Id, 4_000)]);
        shop.SetClosed(true);
        long cash = shop.Treasury.Amount;
        Assert.True(shop.TryDebitTreasury(new Money(cash)).IsSuccess);
        foreach (var who in new[] { child, child.Spouse is { } sp ? world.FindNpc(sp)! : child }) who.TryDebitWallet(who.Wallet);
        kin.CreditWallet(new Money(cash));
        long coin = Coin(world);
        var rules = world.EconomyRules.Venture! with { PartnershipAppeal = 0 }; // quem financia prefere a sociedade
        var trade = VentureTrade.Of(world, ScenarioRunner.DefaultSkillsRules, 2)!;
        Assert.NotNull(VentureFounding.TryReopen(world, Ctx(world, sink), rules, trade, VenturePlan.For(world, rules, trade, child.City), child, shop));
        Assert.Contains(shop.Partners!, s => s.Npc == kin.Id && s.Basis > 0);
        Assert.InRange(shop.Partners!.First(s => s.Npc == old.Id).Basis, 1, 3_999);
        Assert.InRange(shop.Partners!.Sum(s => s.Basis), 1, WorkplaceStake.Whole);
        Assert.Equal(coin, Coin(world));
    }

    [Fact]
    public void The_building_record_shows_who_owns_the_house()
    {
        var (world, _, _) = Village();
        var (title, _, _, owner) = OwnHome(world);
        var sheet = LivingWorld.Api.Visual.Observable.EntityInspectionQuery.Inspect(world, "building", title.Building.ToString(),
            LivingWorld.Api.Visual.Observable.PresentationNames.None, null)!;
        Assert.Contains(sheet.Links, l => l.Relation == "owner" && l.Id == owner.Id.Value.ToString());
    }

    // ---------------------------------------------------------------- snapshot e regra

    [Fact]
    public void A_saved_world_with_deeds_goes_on_the_same()
    {
        var (world, clock, _) = Village();
        clock.Run(world, 10 * Day);
        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
        clock.Run(world, 25 * Day);
        new WorldClock(clock.Systems, clock.MaxIterationsPerTick, new Sink()).Run(copy, 25 * Day);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
    }

    /// <summary>O livro muda sem avisar ninguém: o hash e a gravação leem o dono de agora, não o de quando o hash foi feito da última vez.</summary>
    [Fact]
    public void The_hash_and_the_saved_block_follow_every_change_of_owner()
    {
        var (world, _, _) = Village();
        string before = WorldSnapshot.CanonicalHash(world);
        PositionalSnapshot.EncodeFull(world, out _);
        var title = world.Titles!.Homes.First(t => t.Owner >= 0);
        title.Owner = HomeTitle.Commune;
        Assert.NotEqual(before, WorldSnapshot.CanonicalHash(world));
        Assert.Equal(IncrementalHasher.Compute(world, useCache: false), WorldSnapshot.CanonicalHash(world));
        Assert.Equal(HomeTitle.Commune, PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _)).Titles!.HomeOf(title.Building)!.Owner);
    }

    [Fact]
    public void Without_the_rule_nothing_new_is_written()
    {
        var (world, clock, _) = Create(null);
        clock.Run(world, Month);
        var node = JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
        Assert.False(node.ContainsKey("Titles"));
        Assert.False(node["EconomyRules"]!.AsObject().ContainsKey("Tenure"));
    }

    [Fact]
    public void A_rule_out_of_its_domain_is_named()
    {
        Assert.Null(TenureRules.Default.Invalid());
        Assert.Equal("NoticeDays", (TenureRules.Default with { NoticeDays = 0 }).Invalid());
        Assert.Equal("MaxPrivateLand", (TenureRules.Default with { MaxPrivateLand = 2 }).Invalid());
        Assert.Equal("LandRentShare", (TenureRules.Default with { LandRentShare = 0 }).Invalid());
    }

    /// <summary>#171: um mundo gravado antes da regra (sem os campos novos no JSON) abre com o mesmo hash e segue andando.</summary>
    [Fact]
    public void A_world_saved_before_the_rule_opens_with_the_same_hash()
    {
        var (world, clock, _) = Create(TenureRules.Default);
        clock.Run(world, 35 * 24);
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        Assert.True(Strip(saved, inRules: false) > 0); // a vila de hoje tem a regra
        string old = WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(saved.ToJsonString()));
        var reopened = JsonNode.Parse(WorldSnapshot.Serialize(WorldSnapshot.Deserialize(saved.ToJsonString())))!;
        // o que entra no hash; os contadores voláteis (ResourceConsumed) já recomeçavam ao abrir
        foreach (var property in WorldSnapshot.ReflectedProperties.Where(p => p.IsDefined(typeof(CanonicalAttribute), false)))
            Assert.Equal("", FirstDifference(saved[property.Name], reopened[property.Name], property.Name));
        var going = WorldSnapshot.Deserialize(reopened.ToJsonString());
        Assert.Equal(old, WorldSnapshot.CanonicalHash(going));
        clock.Run(going, 24);
    }

    /// <summary>Onde os dois JSON diferem primeiro (vazio = iguais).</summary>
    private static string FirstDifference(JsonNode? a, JsonNode? b, string path)
    {
        if (JsonNode.DeepEquals(a, b)) return "";
        if (a is JsonObject x && b is JsonObject y)
            foreach (string key in x.Select(p => p.Key).Union(y.Select(p => p.Key)))
                if (FirstDifference(x[key], y[key], $"{path}.{key}") is { Length: > 0 } inner) return inner;
        if (a is JsonArray m && b is JsonArray n && m.Count == n.Count)
            for (int i = 0; i < m.Count; i++) if (FirstDifference(m[i], n[i], $"{path}[{i}]") is { Length: > 0 } inner) return inner;
        return $"{path}: {a?.ToJsonString()} / {b?.ToJsonString()}";
    }

    private static readonly string[] NewFields = ["Tenure", "Titles"];

    /// <summary>Tira do JSON os campos que a regra trouxe.</summary>
    private static int Strip(JsonNode? node, bool inRules)
    {
        int removed = 0;
        if (node is JsonObject o)
        {
            if (!inRules) foreach (string name in NewFields) if (o.Remove(name)) removed++;
            foreach (var (key, child) in o.ToList()) removed += Strip(child, key == "StreetRules" || inRules);
        }
        else if (node is JsonArray a) foreach (var child in a) removed += Strip(child, inRules);
        return removed;
    }
}
