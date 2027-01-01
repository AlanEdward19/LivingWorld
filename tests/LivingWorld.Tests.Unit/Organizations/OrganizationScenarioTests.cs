using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Organizations;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Organizations;
using LivingWorld.Simulation.Population;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Organizations.OrganizationWorlds;

namespace LivingWorld.Tests.Unit.Organizations;

/// <summary>#116: o aceite por seeds, cada um com o braço de controle da mesma seed.</summary>
public class OrganizationScenarioTests(ITestOutputHelper output)
{
    private const int Seeds = 20;
    private const int Pass = 18;
    private const int Farmer = 1; // a fazenda sem folha de terra contrata sempre que há vaga; a ferraria só com encomenda

    private static long AllCoin(WorldState world) => Coin(world) + (world.Ground?.Builds.Sum(b => b.Escrow) ?? 0);

    // --- Moeda e consequência: a vila padrão por dez anos ---

    /// <summary>A vila por dez anos, conferindo a moeda a cada hora. Devolve o maior desvio, a caixa mais baixa vista e as pessoas do
    /// fim (o bloco no snapshot já mudaria o hash; aqui o que se compara é a vida delas).</summary>
    private static (long Leak, long LowestCash, int Guilds, string People) TenYears(ulong seed, OrganizationRules? rules)
    {
        var (world, clock) = ScenarioRunner.Create(seed, organizationRules: rules);
        long start = AllCoin(world), leak = 0, lowest = 0;
        for (long hour = 0; hour < 10 * world.Calendar.HoursPerYear; hour++)
        {
            clock.Run(world, 1);
            leak = Math.Max(leak, Math.Abs(AllCoin(world) - start - world.MoneyMinted.Amount + world.MoneyDestroyed.Amount));
            if (world.Organizations is { } ledger)
                foreach (var o in ledger.All) lowest = Math.Min(lowest, o.Treasury.Amount);
        }
        return (leak, lowest, world.Organizations?.All.Count ?? 0,
            string.Join(";", world.Npcs.Select(n => $"{n.Id.Value}:{n.IsAlive}:{n.Wallet.Amount}:{n.Employer?.Value}")));
    }

    [Trait("Category", "Scenario")]
    [Fact]
    public void Every_coin_is_accounted_for_each_hour_of_ten_years_and_without_the_guild_the_same_people_live_another_decade()
    {
        var runs = ParallelSeeds.Map(1, 2, seed => (With: TenYears(seed, Rules(t => t with { Guarantee = new OrganizationGuarantee(), Teaching = 0.5 })), Without: TenYears(seed, null)));
        Assert.All(runs, r =>
        {
            Assert.True(r.With.Guilds > 0);
            Assert.Equal((0, 0, 0), (r.With.Leak, r.With.LowestCash, r.Without.Leak));
            Assert.NotEqual(r.Without.People, r.With.People);
        });
    }

    // --- Continuidade ---

    /// <summary>Alguém que chega sozinho à vila, com casa, corpo e agenda iguais aos de qualquer morador.</summary>
    internal static Npc Settle(WorldState world, City city, int age)
    {
        var person = new AuthoredPerson("p", Sex.Male, age, Farmer, Mid);
        PopulationSeeder.SeedAuthored(world, new AuthoredHousehold(null, [person]), new CultureId(1), city.Location, city);
        return world.Npcs.Last();
    }

    /// <summary>Três mestres muito velhos fundam a guilda (dez anos têm de bastar para a vida deles) e os do ofício os conhecem. Dez
    /// anos depois ela segue, com outro líder e sem nenhum fundador vivo? O ofício é o do campo: a vila só sustenta um ferreiro, e
    /// guilda sem gente se dissolve.</summary>
    private static (bool Outlived, string Told) WithoutTheFounders(ulong seed)
    {
        var (world, clock) = ScenarioRunner.Create(seed, organizationRules: Rules(t => t with { FoundingMembers = 3 }));
        var city = world.ActiveCities().First();
        var known = world.AliveNpcIndex.Alive.Where(n => n.AgeYears(world.CurrentDate) is >= 18 and <= 50 && n.Profession.Id == Farmer).ToList();
        var masters = Enumerable.Range(0, 3).Select(i => Settle(world, city, 88 + i)).ToList();
        AllTrust(world, [.. masters, .. known]);
        var guild = OrganizationMechanic.Found(world, Ctx(world), Guild, city.Id, masters).Value!;
        clock.Run(world, 10 * world.Calendar.HoursPerYear);
        int founders = masters.Count(m => m.IsAlive);
        return (guild.IsActive && founders == 0 && guild.CurrentLeader is not null && guild.Leaders.Count > 1,
            $"{founders}v/{guild.Members.Count}m/{guild.Leaders.Count}l");
    }

    [Trait("Category", "Scenario")]
    [Fact]
    public void A_guild_outlives_all_its_founders_within_ten_years()
    {
        var runs = ParallelSeeds.Map(1, Seeds, WithoutTheFounders);
        output.WriteLine(string.Join(" ", runs.Select(r => r.Told)));
        Assert.True(runs.Count(r => r.Outlived) >= Pass);
    }

    // --- Socorro: menos fome entre os membros em aperto ---

    /// <summary>Dias de fome por pessoa-ano (alguma hora do dia em fome crítica, como o projeto a mede) das mesmas seis pessoas
    /// nos dois braços: gente do ofício que chegou sozinha à vila, sem parente nem amigo, conhecida só de trabalho. A cidade não tem
    /// caixa para esmola. Passados três meses, cada uma perde a carteira e a despensa a cada mês, por um ano.</summary>
    private static double HungryDays(ulong seed, OrganizationRules? rules)
    {
        var family = ScenarioRunner.DefaultFamilyRules;
        var (world, clock) = ScenarioRunner.Create(seed, organizationRules: rules,
            familyRules: family with { Pressure = family.Pressure! with { NeighbourAidHouses = 0 } });
        var city = world.ActiveCities().First();
        var trade = world.AliveNpcIndex.Alive.Where(n => n.AgeYears(world.CurrentDate) is >= 18 and <= 50 && n.Profession.Id == Farmer)
            .OrderBy(n => n.Id.Value).ToList();
        AllTrust(world, trade);
        var needy = Enumerable.Range(0, 6).Select(i => Settle(world, city, 25 + 4 * i)).ToList();
        foreach (var npc in needy)
        {
            foreach (var other in trade) { Trusts(world, other, npc, 60, affection: 5); Trusts(world, npc, other, 60, affection: 5); }
        }
        void EmptyTheCity() { foreach (var c in world.Cities) c.TryDebitTreasury(c.Treasury); }
        for (int day = 0; day < 90; day++) { EmptyTheCity(); clock.Run(world, 24); }

        long hungry = 0, days = 0;
        for (int day = 0; day < world.Calendar.HoursPerYear / 24; day++)
        {
            if (day % world.Calendar.DaysPerMonth == 0) foreach (var npc in needy) Ruin(world, npc);
            EmptyTheCity();
            var today = new HashSet<long>();
            for (int hour = 0; hour < 24; hour++)
            {
                clock.Run(world, 1);
                foreach (var npc in needy)
                    if (npc.IsAlive && 100 - npc.HungerAt(world.CurrentDate.TotalHours) > NeedDistressTally.Critical) today.Add(npc.Id.Value);
            }
            hungry += today.Count;
            days += needy.Count(n => n.IsAlive);
        }
        return hungry * (world.Calendar.HoursPerYear / 24.0) / days;
    }

    internal static void Ruin(WorldState world, Npc npc)
    {
        if (!npc.IsAlive || npc.Household is not { } id || world.FindHousehold(id) is not { } home) return;
        foreach (var member in home.Members.Select(m => world.FindNpc(m)!)) member.TryDebitWallet(member.Wallet);
        foreach (var resource in home.Stock.Keys.ToList()) home.Withdraw(resource, home.Stock[resource]);
    }

    [Trait("Category", "Scenario")]
    [Fact]
    public void Members_in_need_go_hungry_on_fewer_days_with_the_guild_than_without_it()
    {
        var pairs = ParallelSeeds.Map(1, Seeds, seed => (With: HungryDays(seed, Rules()), Without: HungryDays(seed, null)));
        output.WriteLine(string.Join(" ", pairs.Select(p => $"{p.With:F1}/{p.Without:F1}")));
        Assert.True(pairs.Count(p => p.With < p.Without) >= Pass);
    }

    // --- Nome: quem é de organização bem vista é contratado antes ---

    /// <summary>Uma vaga por dia para 24 desempregados do mesmo ofício, metade da guilda (sorteada). Quem é de fora pensa
    /// <paramref name="standing"/> dos membros. Devolve o dia médio da contratação dos membros.</summary>
    private static double DaysUntilHired(ulong seed, double standing)
    {
        const int people = 24;
        var (world, city) = Empty(seed);
        var random = new Random((int)seed);
        var seekers = Enumerable.Range(0, people).Select(i => AddPerson(world, city, 25 + i % 20, Farmer)).ToList();
        var members = seekers.OrderBy(_ => random.Next()).Take(people / 2).ToList();
        var guild = OrganizationMechanic.Found(world, Ctx(world), Guild, city.Id, members).Value!;
        var outsider = AddPerson(world, city);
        foreach (var member in members) Trusts(world, outsider, member, standing);
        foreach (var other in seekers.Except(members)) Trusts(world, outsider, other, Organization.NeutralReputation); // os outros, a régua
        Month(world); // o mês refaz a reputação pela opinião de fora
        Assert.Equal(standing, guild.Reputation, 6);

        var farm = world.EconomyCatalog.LocationTypeByProfession[Farmer];
        var hiredOn = new Dictionary<long, int>();
        for (int day = 1; day <= people; day++)
        {
            var shop = new Workplace(world.NextWorkplaceIdAndAdvance(), new LocationType(farm), city.Location, 1, [],
                new Dictionary<ResourceType, long>(), new Money(1_000_000), new Dictionary<ResourceType, long>(), city.Id);
            world.AddWorkplace(shop);
            new EmploymentSystem().Tick(world, Ctx(world));
            foreach (var npc in seekers) if (npc.Employer is not null) hiredOn.TryAdd(npc.Id.Value, day);
            world.CurrentDate = world.CurrentDate.AddHours(24);
        }
        return members.Average(m => hiredOn.GetValueOrDefault(m.Id.Value, people + 1));
    }

    [Fact]
    public void Members_of_a_well_regarded_guild_are_hired_sooner_than_with_a_neutral_name()
    {
        var pairs = ParallelSeeds.Map(1, Seeds, seed => (High: DaysUntilHired(seed, 95), Neutral: DaysUntilHired(seed, Organization.NeutralReputation)));
        output.WriteLine(string.Join(" ", pairs.Select(p => $"{p.High:F1}/{p.Neutral:F1}")));
        Assert.True(pairs.Count(p => p.High < p.Neutral) >= Pass);
    }

    // --- Nome no mundo inteiro ---

    /// <summary>A vila padrão por cinco anos, sem nada montado: a reputação das guildas a cada mês, e a confiança crua dos de fora
    /// nos membros (o que a conta de antes usava).</summary>
    private static (List<double> Names, List<double> Raw) NamesInTheVillage(ulong seed)
    {
        var (world, clock) = ScenarioRunner.Create(seed, organizationRules: Rules());
        var (names, raw) = (new List<double>(), new List<double>());
        for (int month = 0; month < 60; month++)
        {
            clock.Run(world, world.Calendar.HoursPerMonth);
            foreach (var guild in world.Organizations!.All)
            {
                if (!guild.IsActive || guild.FoundedAtTick + world.Calendar.HoursPerMonth > world.CurrentDate.TotalHours) continue;
                names.Add(guild.Reputation);
                raw.Add(world.Relationships.Where(t => guild.Has(t.Key.To.Value) && !guild.Has(t.Key.From.Value)
                    && world.FindNpc(t.Key.From) is { IsAlive: true } n && n.City == guild.City).Select(t => t.Value.Trust).DefaultIfEmpty(0).Average());
            }
        }
        return (names, raw);
    }

    /// <summary>#1444: com 20 vilas a `main` passava no limite exato (18); com 60 são 56 com e sem os pedidos entre moradores. A exigência é a mesma, 90%.</summary>
    private const int Villages = 60;

    [Trait("Category", "Scenario")]
    [Fact]
    public void In_the_ordinary_village_being_in_the_guild_does_not_hurt_the_name()
    {
        var runs = ParallelSeeds.Map(1, Villages, NamesInTheVillage);
        output.WriteLine(string.Join("\n", runs.Select(r => r.Names.Count == 0 ? "sem guilda"
            : $"nome {r.Names.Average():F1} ({r.Names.Min():F1} a {r.Names.Max():F1}); confiança crua {r.Raw.Average():F1}")));
        var withGuild = runs.Where(r => r.Names.Count > 0).ToList();
        Assert.True(withGuild.Count >= Villages * Pass / Seeds, $"só {withGuild.Count} vilas com guilda");
        Assert.True(withGuild.Count(r => r.Names.Average() >= Organization.NeutralReputation - 5) >= Villages * Pass / Seeds);
        Assert.All(withGuild, r => Assert.True(r.Raw.Average() < Organization.NeutralReputation - 5)); // a média crua sempre pareceu má fama
    }
}
