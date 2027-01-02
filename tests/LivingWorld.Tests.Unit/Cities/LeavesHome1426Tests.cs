using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Migration;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Phones;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1426: quem saía de casa sem ter para onde ir ganhava um domicílio sem moradia e sem despejo. A compra da lista pede uma porta de onde sair, a compra a pé era só de quem foi
/// despejado, e a vontade de comprar virava cama: dormia, descansado, até morrer de sede em quatro dias ou de fome em quarenta e seis, com dinheiro no bolso.</summary>
public sealed class LeavesHome1426Tests
{
    private const int Days = 6;

    private static (WorldState World, WorldClock Clock) Town(ulong? seed = null)
    {
        string scenarios = Path.Combine(SandboxFixtures.RepoRoot(), "scenarios");
        var (json, ids) = PeriodPacks.Split(File.ReadAllText(Path.Combine(scenarios, "periods", "campina-do-poente.json"))).Value;
        json = WorldPackMerger.Apply(json, ids.Select(id => WorldPack.Parse(File.ReadAllText(Path.Combine(scenarios, "packs", id, "pack.json"))).Value!).ToList()).Value!.Json;
        if (seed is { } other)
        {
            var scenario = System.Text.Json.Nodes.JsonNode.Parse(json)!;
            scenario["Seed"] = other;
            json = scenario.ToJsonString();
        }

        return ScenarioLoaderV2.LoadWorld(json).Value;
    }

    /// <summary>Clarice e Edite separam-se e ficam na cidade; Rute (empregada, com dinheiro) e Glória abandonam a casa e vão para outra; a última muda-se por vontade própria.</summary>
    [Theory]
    [InlineData("Clarice", 97, UnionEndMode.Annulment)]
    [InlineData("Edite", 193, UnionEndMode.Separation)]
    [InlineData("Rute", 4425, UnionEndMode.Abandonment)]
    [InlineData("Glória", 118, UnionEndMode.Abandonment)]
    [InlineData("Edite", 193, null)]
    public void Who_leaves_home_gets_up_to_eat_and_drink(string name, long coins, UnionEndMode? mode)
    {
        var (world, clock) = Town();
        clock.Run(world, 30);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var npc = world.Npcs.First(n => n.Name == name && n.Spouse is not null);
        npc.TryDebitWallet(npc.Wallet);
        npc.CreditWallet(new Money(coins));
        if (mode is { } end) UnionDissolution.Separate(world, ctx, npc, world.FindNpc(npc.Spouse!.Value)!, end);
        else EmigrationSystem.MoveTo(world, ctx, npc, world.ActiveCities().First(c => c.Id != npc.City).Id);
        npc.SetHunger(30, world.CurrentDate.TotalHours);

        int asleep = 0, starving = 0;
        for (int hour = 0; hour < Days * 24; hour++)
        {
            clock.Tick(world);
            Assert.True(npc.IsAlive, $"{name} morreu na hora {hour}");
            if (npc.CurrentAction == ActionType.Sleep) asleep++;
            if (npc.HungerAt(world.CurrentDate.TotalHours) <= 0) starving++;
        }

        string told = $"{name}: {asleep} h dormindo e {starving} h com a fome no limite, em {Days * 24} h";
        Assert.True(asleep <= Days * 12, told);
        Assert.True(starving <= Days, told);
        Assert.True(npc.Household is { } id && world.FindHousehold(id) is { } home && (home.Dwelling is not null || home.LostHome || home.PendingRelocationCity is not null), "sem moradia, sem despejo e sem viagem: esquecida");
    }

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);

    private static Household HomeOf(WorldState world, Npc npc) => world.FindHousehold(npc.Household!.Value)!;

    private static Npc FreeAdult(WorldState world, Func<Npc, bool> which) => world.Npcs.First(n => n is { IsAlive: true, ControllerId: null, Spouse: null } && n.AgeYears(world.CurrentDate) is >= 20 and < 60 && which(n));



    /// <summary>Um domicílio que nasceu sem moradia e sem marca nenhuma, como nos mundos salvos antes da regra.</summary>
    private static Household Forgotten(WorldState world, Npc npc)
    {
        var old = HomeOf(world, npc);
        var home = new Household(world.NextHouseholdIdAndAdvance(), old.Location, npc.Id, [npc.Id], city: npc.City);
        world.AddHousehold(home);
        old.RemoveMember(npc.Id);
        npc.JoinHousehold(home.Id);
        return home;
    }

    /// <summary>Vinte mães saem de casa com os filhos pequenos no mesmo dia, em três sementes; são 28 crianças em cada. Ninguém morre e nenhuma criança fica sem água.
    /// Antes valia um teto de 18 h com fome para uma criança só: a mesma criança passa de 0 a 19 h conforme a semente, na main e na #1562, e o teto media o acaso. O teto de agora é a média por criança:
    /// nestas sementes as duas deram 3,1 h. E nenhuma criança passa de quatro horas por dia: a pior da main teve 21 h nos seis dias, e a da #1562, 19 h.</summary>
    [Fact]
    public void The_children_who_go_along_eat_and_drink_too()
    {
        int starving = 0, children = 0;
        foreach (ulong? seed in new ulong?[] { null, 301, 302 })
        {
            var (world, clock) = Town(seed);
            clock.Run(world, 30);
            // a guarda do filho maior é sorteada; a regra da idade tenra manda o pequeno com a mãe
            world.FamilyRules = world.FamilyRules with { Unions = world.FamilyRules.Unions with { TenderYearsAge = 12 } };
            var going = new List<(Npc Child, Npc Mother)>();
            foreach (var child in world.Npcs)
            {
                if (child.IsAlive && child.AgeYears(world.CurrentDate) < 12 && child.MotherId is { } m && world.FindNpc(m) is { IsAlive: true, Spouse: not null } mother && mother.Household == child.Household) going.Add((child, mother));
            }

            foreach (var mother in going.Select(g => g.Mother).Distinct().ToList())
            {
                var left = mother.Household!.Value;
                UnionDissolution.Separate(world, Ctx(world), mother, world.FindNpc(mother.Spouse!.Value)!, UnionEndMode.Separation);
                Assert.NotEqual(left, mother.Household);
            }

            Assert.All(going, g => Assert.Equal(g.Mother.Household, g.Child.Household));
            int dry = 0;
            var hungry = new Dictionary<NpcId, int>();
            for (int hour = 0; hour < Days * 24; hour++)
            {
                clock.Tick(world);
                long now = world.CurrentDate.TotalHours;
                foreach (var (child, mother) in going)
                {
                    Assert.True(child.IsAlive && mother.IsAlive, $"{child.Name} ou {mother.Name} morreu na hora {hour}, semente {seed}");
                    if (child.ThirstAt(now) <= 0) dry++;
                    if (child.HungerAt(now) > 0) continue;
                    starving++;
                    hungry[child.Id] = hungry.GetValueOrDefault(child.Id) + 1;
                }
            }

            children += going.Count;
            Assert.Equal(0, dry);
            var worst = hungry.MaxBy(h => h.Value);
            Assert.True(worst.Value <= Days * 4, $"{world.FindNpc(worst.Key)?.Name}: {worst.Value} h com a fome no limite, semente {seed}");
        }

        Assert.True(children >= 60, $"só {children} crianças foram junto");
        Assert.True(starving <= children * 4.0, $"{starving} h com a fome no limite para {children} crianças, em {Days * 24} h cada");
    }

    /// <summary>O ex ainda gosta de quem saiu e seria quem mais quer recebê-lo: mesmo assim, não é para lá que ele volta de favor.</summary>
    [Fact]
    public void Nobody_goes_back_to_the_former_spouse_as_a_guest()
    {
        var (world, clock) = Town();
        clock.Run(world, 30);
        var leaver = world.Npcs.First(n => n.Name == "Edite" && n.Spouse is not null);
        var former = world.FindNpc(leaver.Spouse!.Value)!;
        UnionDissolution.Separate(world, Ctx(world), leaver, former, UnionEndMode.Separation);
        var (guest, home) = (HomeOf(world, leaver), HomeOf(world, former));
        foreach (var key in world.Relationships.Keys.Where(k => k.To == leaver.Id).ToList()) world.RemoveRelationship(key);
        world.GetOrCreateRelationship(new RelationshipKey(former.Id, leaver.Id), world.CurrentDate.TotalHours).Shift(RelationshipAxis.Affection, 100);
        home.Deposit(new ResourceType(world.EconomyRules.FoodResourceId), 50);

        TakingIn.TryHost(world, Ctx(world), guest);
        Assert.NotEqual(home.Dwelling, guest.Dwelling);

        guest.Evict(world.CurrentDate.TotalHours);
        leaver.SetUnion(leaver.Union! with { FormerSpouse = null }); // o mesmo caso sem a separação: aí, sim, é ele quem a recebe
        Assert.True(TakingIn.TryHost(world, Ctx(world), guest));
        Assert.Equal(home.Dwelling, guest.Dwelling);
    }

    /// <summary>A geada é cobrada logo depois do abrigo, no mesmo passo do dia: quem já estava sem moradia se abriga antes dela.</summary>
    [Fact]
    public void A_forgotten_family_has_a_roof_before_the_frost_of_the_same_day()
    {
        var (world, clock) = Town();
        clock.Run(world, 30);
        var home = Forgotten(world, FreeAdult(world, n => HomeOf(world, n).Members.Count > 1));
        new ShelterSystem().Tick(world, Ctx(world));
        Assert.True(home.Dwelling is not null || home.ShelterSinceTick is not null, "na rua, na noite em que a regra a achou");
    }

    [Fact]
    public void The_child_left_alone_belongs_to_the_town_it_lives_in()
    {
        var (world, _) = Town();
        var child = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) < 12);
        HouseholdRedistribution.CreateUnitaryHousehold(world, child);
        Assert.Equal(child.City, HomeOf(world, child).City);
        Assert.True(HomeOf(world, child).LostHome);
    }

    private static (WorldState World, WorldClock Clock, Household Home, BuildingId House) Housed()
    {
        var (world, clock) = Town();
        clock.Run(world, 30);
        var head = world.Npcs.First(n => n is { IsAlive: true, Spouse: not null } && HomeOf(world, n) is { Dwelling: not null } h && h.Head == n.Id);
        return (world, clock, HomeOf(world, head), HomeOf(world, head).Dwelling!.Value);
    }

    private static void MoveTo(WorldState world, Household home, City to)
    {
        home.BeginRelocation(to.Id);
        foreach (var id in home.Members) world.FindNpc(id)!.MoveTo(to.Location, world.CurrentDate.TotalHours);
        new RelocationArrivalSystem().Tick(world, Ctx(world));
    }

    [Fact]
    public void Who_moves_to_another_town_leaves_the_house_behind()
    {
        var (world, _, home, house) = Housed();
        Assert.Contains(home, world.HouseholdsIn(house));
        var away = world.ActiveCities().First(c => c.Id != home.City);
        MoveTo(world, home, away);
        Assert.Equal(away.Id, home.City);
        Assert.Null(home.Dwelling);
        Assert.True(home.LostHome, "tem de procurar casa na cidade nova");
        Assert.DoesNotContain(home, world.HouseholdsIn(house)); // vazia: o dono vende ou aluga
    }

    [Fact]
    public void Who_moves_to_another_town_stops_paying_rent_for_the_old_house()
    {
        var (world, _, home, _) = Housed();
        var landlord = world.Npcs.First(n => n.IsAlive && n.Household != home.Id);
        Assert.True(CareerWork.Rent(world, home.Id.Value, landlord, world.CurrentDate.TotalMilliseconds).IsSuccess);
        Assert.Null(world.Careers!.TenancyOf(home.Id.Value)!.Building);
        MoveTo(world, home, world.ActiveCities().First(c => c.Id != home.City));
        Assert.Null(world.Careers!.TenancyOf(home.Id.Value));
        Assert.DoesNotContain(world.Careers.Bills, b => b.Household == home.Id.Value && RentalWork.IsRent(world, b.Bill));
    }

    /// <summary>O aluguel em aberto não some calado: o locador recebe o que há na carteira e fica sabendo do que perdeu.</summary>
    [Theory]
    [InlineData(1000, 300, 0, "rent-settled")]
    [InlineData(100, 100, 200, "rent-lost")]
    [InlineData(0, 0, 300, "rent-lost")]
    public void Who_moves_away_settles_the_rent_with_what_it_has(long purse, long paid, long lost, string notice)
    {
        var (world, _, home, _) = Housed();
        var landlord = world.Npcs.First(n => n.IsAlive && n.Household != home.Id);
        Assert.True(CareerWork.Rent(world, home.Id.Value, landlord, world.CurrentDate.TotalMilliseconds).IsSuccess);
        if (!world.Careers!.Bills.Any(b => b.Household == home.Id.Value && RentalWork.IsRent(world, b.Bill)))
            world.Careers.AddBill(new BillState { Household = home.Id.Value, Bill = CareerWork.CatalogOf(world)!.Bills.First(b => b.TenantsOnly).Id, NextIssueDay = 99 });
        var rent = world.Careers.Bills.First(b => b.Household == home.Id.Value && RentalWork.IsRent(world, b.Bill));
        (rent.Open, rent.Fee) = (280, 20);
        var members = home.Members.Select(m => world.FindNpc(m)!).ToList();
        foreach (var n in members) Assert.True(n.TryDebitWallet(n.Wallet).IsSuccess);
        members[^1].CreditWallet(new Money(purse)); // quem tem o dinheiro não é o chefe
        long had = landlord.Wallet.Amount;

        MoveTo(world, home, world.ActiveCities().First(c => c.Id != home.City));

        Assert.Equal(had + paid, landlord.Wallet.Amount);
        Assert.Equal(purse - paid, members.Sum(n => n.Wallet.Amount));
        Assert.Equal(lost > 0 ? lost : paid, Assert.Single(world.Careers.Notices, n => n.Npc == landlord.Id.Value && n.Kind == notice).Amount);
    }

    /// <summary>Sem locador vivo nem cidade que receba, ninguém paga: o dinheiro não some da carteira.</summary>
    [Fact]
    public void Rent_that_nobody_can_receive_is_not_charged()
    {
        var (world, _, home, _) = Housed();
        var ledger = world.Careers!;
        ledger.SetTenancy(home.Id.Value, long.MaxValue);
        ledger.AddBill(new BillState { Household = home.Id.Value, Bill = CareerWork.CatalogOf(world)!.Bills.First(b => b.TenantsOnly).Id, NextIssueDay = 99, Open = 280 });
        world.FindNpc(home.Head)!.CreditWallet(new Money(1000));
        long had = home.Members.Sum(m => world.FindNpc(m)!.Wallet.Amount);
        CareerWork.CloseHouse(world, home, null);
        Assert.Equal(had, home.Members.Sum(m => world.FindNpc(m)!.Wallet.Amount));
        Assert.Null(ledger.TenancyOf(home.Id.Value));
    }

    /// <summary>A luz da casa deixada não segue no nome de quem já foi, pague ele aluguel ou não.</summary>
    [Fact]
    public void Who_moves_away_leaves_every_bill_of_the_old_house()
    {
        var (world, _, home, _) = Housed();
        string light = CareerWork.CatalogOf(world)!.Bills.First(b => b.AllHouses).Id;
        if (world.Careers!.BillOf(home.Id.Value, light) is null) world.Careers.AddBill(new BillState { Household = home.Id.Value, Bill = light, NextIssueDay = 99 });
        Assert.Null(world.Careers.TenancyOf(home.Id.Value));
        MoveTo(world, home, world.ActiveCities().First(c => c.Id != home.City));
        Assert.DoesNotContain(world.Careers.Bills, b => b.Household == home.Id.Value);
    }

    private static BuildWork Site(WorldState world, Household home)
    {
        var work = new BuildWork { Id = 9_000, City = home.City.Value, Kind = BuildKind.House, Building = -1, Household = home.Id.Value, Owner = home.Head.Value, HoursTotal = 100_000, HoursLeft = 100_000, LastProgressTick = world.CurrentDate.TotalHours };
        world.Ground!.Builds.Add(work);
        return work;
    }

    /// <summary>Quem está sem teto e constrói sozinho leva meses: se uma casa vaga na cidade, entra nela e larga a obra.</summary>
    [Fact]
    public void Who_is_building_alone_without_a_roof_takes_the_house_that_falls_empty()
    {
        var (world, clock, home, _) = Housed();
        home.Evict(world.CurrentDate.TotalHours, onItsOwn: true);
        var work = Site(world, home);
        for (int hour = 0; hour < 15 * 24 && home.Dwelling is null; hour++)
        {
            foreach (var n in home.Members.Select(m => world.FindNpc(m)!)) Assert.True(n.TryDebitWallet(n.Wallet).IsSuccess); // sem com que alugar, nem com o salário destes dias: quem aluga segue com a obra
            clock.Run(world, 1);
        }
        Assert.NotNull(home.Dwelling);
        Assert.Null(world.Careers?.TenancyOf(home.Id.Value)); // entrou na casa vaga, não alugou
        Assert.DoesNotContain(work, world.Ground!.Builds);
    }

    /// <summary>A obra da cidade de antes não segue no nome de quem se mudou: com ela, a família não procurava casa nem construía na nova.</summary>
    [Fact]
    public void Who_moves_away_leaves_the_unfinished_house_behind()
    {
        var (world, _, home, _) = Housed();
        var work = Site(world, home);
        MoveTo(world, home, world.ActiveCities().First(c => c.Id != home.City));
        Assert.DoesNotContain(work, world.Ground!.Builds);
    }

    /// <summary>Vai e volta: a casa que deixou está entre as vagas da cidade, e a família acha onde morar ao voltar.</summary>
    [Fact]
    public void The_house_left_behind_can_be_taken_and_who_comes_back_finds_a_home()
    {
        var (world, clock, home, house) = Housed();
        var town = world.FindCity(home.City)!;
        MoveTo(world, home, world.ActiveCities().First(c => c.Id != home.City));
        Assert.Contains(BuildWorks.VacantHouses(world, town), b => b.Id == house);
        MoveTo(world, home, town);
        for (int day = 0; day < 15 && home.Dwelling is null; day++) clock.Run(world, 24);
        Assert.NotNull(home.Dwelling);
    }

    [Fact]
    public void The_guest_keeps_the_roof_when_the_host_family_moves_away()
    {
        var (world, clock, home, house) = Housed();
        var guest = Forgotten(world, FreeAdult(world, n => n.City == home.City && n.Household != home.Id && HomeOf(world, n).Members.Count > 1));
        world.MoveHousehold(guest, house, home.Location);
        guest.MarkHosted(world.CurrentDate.TotalHours);
        MoveTo(world, home, world.ActiveCities().First(c => c.Id != home.City));
        Assert.Equal([guest], world.HouseholdsIn(house));
        clock.Run(world, 48);
        Assert.False(guest.LostHome, "na rua porque quem o acolheu se mudou");
    }

    /// <summary>O tempo de levantar o abrigo só conta como passado para quem foi esquecido: o despejado de há pouco espera as horas dele.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public void Who_was_evicted_just_now_has_no_shelter_yet_at_midnight(int hoursAgo, bool sheltered)
    {
        var (world, _, home, _) = Housed();
        home.Evict(world.CurrentDate.TotalHours - hoursAgo, onItsOwn: true);
        new ShelterSystem().Tick(world, Ctx(world));
        Assert.Equal(sheltered, home.ShelterSinceTick is not null);
    }

    /// <summary>Em casa, com a despensa vazia e fome, o descansado levanta (13 h); o cansado fica na cama (1 h da manhã). Só a fome chama: o corpo vai para a cama sem sede
    /// e com o resto em dia, porque a ida ao banheiro no meio da noite, que cai em hora diferente em cada mundo, não é o que se mede aqui; por isso vale em mais de uma semente.</summary>
    [Theory]
    [InlineData(null, 34, 100, false)]
    [InlineData(null, 42, 15, true)]
    [InlineData(301UL, 42, 15, true)]
    [InlineData(7UL, 42, 15, true)]
    public void The_rested_get_up_hungry_and_the_tired_sleep_on(ulong? seed, int hours, int sleep, bool stays)
    {
        var (world, clock) = Town(seed);
        clock.Run(world, hours);
        var npc = world.Npcs.First(n => n.Name == "Edite"); // sem emprego: a noite é dela
        var home = HomeOf(world, npc);
        foreach (var (resource, amount) in home.Stock.ToList()) home.Withdraw(resource, amount);
        long now = world.CurrentDate.TotalHours;
        npc.MoveTo(home.Location, now);
        npc.SetCurrentAction(ActionType.Sleep, now);
        npc.SetSleep(sleep, now);
        Wardrobe.LieDown(world, npc, world.CurrentDate.TotalMilliseconds); // de pijama, como quem se deita no jogo
        npc.SetWardrobe(npc.Wardrobe! with { Items = [.. npc.Wardrobe.Items.Select(g => g.Place == GarmentPlace.Worn ? g with { WornMs = 0 } : g)] }); // e limpo: com o sujo no corpo, ela levanta quatro minutos quando o limpo seca no varal, e a hora disso muda de mundo para mundo
        npc.SetHunger(15, now);
        npc.SetThirst(100, now);
        foreach (var (id, need) in npc.ExtraNeeds!.ToList()) npc.SetExtraNeed(id, new LazyNeed(100, world.CurrentDate.TotalMilliseconds, need.DecayRatePerHour));
        SimulationWakeTestHelper.Wake(world, npc);
        int asleep = 0;
        for (int hour = 0; hour < 3; hour++)
        {
            clock.Tick(world);
            if (npc.CurrentAction == ActionType.Sleep) asleep++;
        }

        Assert.True(stays ? asleep == 3 : asleep <= 1, $"{npc.Name}: {asleep} de 3 h na cama");
    }
}
