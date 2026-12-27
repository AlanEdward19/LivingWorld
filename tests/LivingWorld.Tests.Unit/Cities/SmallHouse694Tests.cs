using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Cities.Repair427Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#694: o que deixava casas com a despensa cheia e gente com fome, ou com o chuveiro quebrado para sempre, nos mundos pequenos que andam de hora em hora.</summary>
public class SmallHouse694Tests
{
    /// <summary>A família cujo lote só aceita a casa menor (4 × 4) nasce com fogão, mesa e cadeira: a casa térrea encolhida ganha um andar.</summary>
    [Theory]
    [InlineData("altos-do-varal", 694UL)]
    [InlineData("bairro-das-horas", 694UL)]
    [InlineData("bairro-das-horas", 101UL)]
    [InlineData("campina-do-poente", 694UL)]
    [InlineData("vale-da-brasa", 694UL)]
    public void Every_family_is_born_in_a_house_with_a_stove_a_table_and_a_chair(string period, ulong seed)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "scenarios", "periods", period + ".json")))!.AsObject();
        root.Remove("Packs");
        root["Seed"] = seed;
        var world = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
        var lacking = new List<string>();
        foreach (var home in world.Households)
        {
            var house = world.FindBuilding(home.Dwelling!.Value)!;
            var pieces = HomeFurniture.Of(house, world.ObjectCatalog!);
            foreach (string id in new[] { "bed", "fridge", "stove", "table", "chair", "shower", "toilet" })
                if (!pieces.Any(p => p.Id.StartsWith(id, StringComparison.Ordinal) && p.Spot is not null)) lacking.Add($"casa {house.Id.Value} ({house.Shape}): {id}");
        }

        Assert.True(lacking.Count == 0, string.Join("; ", lacking));
    }

    /// <summary>O costume pede renda para casar, e o emprego do livro de carreiras é renda mesmo sem pôr a pessoa na equipe de um prédio; o casal sem trabalho nenhum espera, ainda que tenha moeda.</summary>
    [Fact]
    public void A_couple_marries_on_a_career_wage_and_not_without_any()
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "scenarios", "periods", "bairro-das-horas.json")))!.AsObject();
        root.Remove("Packs");
        var world = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
        var free = world.Npcs.Where(n => n.IsAlive && n.Employer is null && !LivingWorld.Simulation.Population.Family.Holdings.HoldsOwnHome(world, n)).OrderBy(n => n.Id.Value).ToList();
        var worker = free.First(n => world.Careers!.JobOf(n.Id.Value) is not null);
        var other = free.First(n => n != worker && world.Careers!.JobOf(n.Id.Value) is null);
        worker.CreditWallet(new Money(1_000_000));
        Assert.True(LivingWorld.Simulation.Population.Family.MarriageMeans.CanSetUp(world, worker, other));
        world.Careers!.RemoveJob(worker.Id.Value);
        Assert.False(LivingWorld.Simulation.Population.Family.MarriageMeans.CanSetUp(world, worker, other));
    }

    /// <summary>De hora em hora a passada do conserto corre antes da volta de minutos atrás: a ida à loja da peça termina, e a peça comprada conserta o chuveiro.</summary>
    [Fact]
    public void Hour_by_hour_the_resident_comes_back_with_the_part_and_repairs()
    {
        var run = Home(fail: 0);
        Fed(run);
        run.Marina.GainSkill(new SkillType(7), 90, 100);
        var broken = Break(run.World, run.Marina, "shower");
        bool bought = false;
        for (int hour = 0; hour < 48 && HouseOf(run.World, run.Marina).Broken?.Contains(broken) == true; hour++)
        {
            run.Clock.Tick(run.World);
            bought |= broken.PartCoins > 0;
        }

        Assert.True(bought, "a peça nunca foi comprada");
        Assert.DoesNotContain(broken, HouseOf(run.World, run.Marina).Broken ?? []);
    }

    /// <summary>A mãe sem moeda e o filho de 10 anos com a herança: ela leva o dinheiro dele ao mercado. Antes a ida ficava para "outro da casa", que era a criança.</summary>
    [Fact]
    public void A_parent_without_coins_shops_with_the_childs_money()
    {
        var run = Heir();
        var world = run.World;
        var home = world.FindHousehold(run.Marina.Household!.Value)!;
        long before = run.Rafael.Wallet.Amount;
        int dry = 0;
        Live(run, 10, w =>
        {
            w.Careers!.RemoveJob(run.Marina.Id.Value); // ninguém a emprega
            if (new[] { 1, 3, 4 }.All(r => home.Stock.GetValueOrDefault(new ResourceType(r)) == 0)) dry++;
        });
        var house = world.Food!.Of(home.Id.Value)!;
        Assert.True(house.BigRuns + house.TopUps > 0, $"ninguém foi ao mercado: {house.Deliveries} entregas, {dry} horas de despensa vazia");
        Assert.Equal(0, dry);
        Assert.InRange(run.Rafael.Wallet.Amount, before - 1_000, before - 1); // só a compra, não a herança inteira
    }

    /// <summary>A mãe sem moeda nem emprego e o filho de 10 anos com 5 mil da herança.</summary>
    private static Run Heir(bool son = true)
    {
        var run = Couple(body: false, edit: root =>
        {
            var child = root["AuthoredHouseholds"]![0]!["Members"]![1]!.AsObject();
            child["AgeYears"] = 10;
            child.Remove("Spouse");
            child.Remove("ProfessionId");
            child.Remove("Skills");
            root["AuthoredHouseholds"]![0]!["Members"]![0]!.AsObject().Remove("Spouse");
            root["CareerStart"]!.AsArray().RemoveAt(0); // o emprego era do marido
        });
        run.World.Careers!.RemoveJob(run.Marina.Id.Value);
        run.Marina.TryDebitWallet(run.Marina.Wallet);
        run.Rafael.CreditWallet(new Money(5_000));
        if (son) run.Rafael.RecordParent(LivingWorld.Domain.Population.Sex.Female, run.Marina.Id);
        return run;
    }

    /// <summary>O dinheiro do filho só muda de mão quando a ida ou a entrega começa, e o do filho levado de casa não é usado. A mãe de cama, com comida que ainda dá para esperar, não tira nada.</summary>
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void The_childs_money_moves_only_when_the_trip_begins(bool inBed, bool taken, bool moves)
    {
        var run = Heir();
        var (world, marina, rafael) = (run.World, run.Marina, run.Rafael);
        var home = world.FindHousehold(marina.Household!.Value)!;
        var g = Groceries.RulesOf(world)!.Groceries!;
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (int r in new[] { 1, 3, 4 })
            if (home.Stock.GetValueOrDefault(new ResourceType(r)) is > 0 and var had) home.Withdraw(new ResourceType(r), had);
        home.Deposit(new ResourceType(1), (long)Math.Ceiling((inBed ? g.Big.BelowDays - 0.1 : g.Delivery!.BelowDays + 0.1) * Groceries.PerDay(g, home))); // acabando, mas acima da entrega
        if (inBed)
            Assert.True(BodySymptoms.Start(world, marina, new LivingWorld.Domain.Objects.SymptomCause("test-bed", [new("fever", 100), new("weakness", 100)], RiseMin: 0, HoldMin: 3_000, FallMin: 60), now));
        if (taken)
            world.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default, new LivingWorld.Simulation.Crime.CrimeLedger { Captives = [new() { Victim = rafael.Id.Value, Offender = -1 }] });
        long before = rafael.Wallet.Amount;
        Live(run, 1, _ => { });
        Assert.Equal(inBed, BodySymptoms.WantsRest(world, marina, now + 3_600_000));
        Assert.Equal(moves, rafael.Wallet.Amount < before);
    }

    /// <summary>A criança acolhida, sem pai nem mãe na casa, paga só a parte dela da lista; o filho cobre a lista toda.</summary>
    [Fact]
    public void A_ward_pays_only_a_share_of_the_list()
    {
        long Spent(bool son)
        {
            var run = Heir(son);
            var home = run.World.FindHousehold(run.Marina.Household!.Value)!;
            foreach (int r in new[] { 1, 3, 4 })
                if (home.Stock.GetValueOrDefault(new ResourceType(r)) is > 0 and var had) home.Withdraw(new ResourceType(r), had);
            long before = run.Rafael.Wallet.Amount, first = 0;
            Live(run, 2, _ => { if (first == 0) first = before - run.Rafael.Wallet.Amount; });
            return first;
        }

        long ward = Spent(son: false), child = Spent(son: true);
        Assert.True(ward > 0 && child > 0, $"{ward} e {child}");
        Assert.InRange(ward, child / 2 - 1, child / 2 + 1);
    }

    /// <summary>A pequena de colo com só arroz e feijão na despensa: chora de fome e quem está em casa a serve. Antes chorava horas ao lado dos pais até a fome zerar.</summary>
    [Fact]
    public void A_baby_crying_beside_the_parents_is_fed_from_the_beans_in_the_pantry()
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "scenarios", "periods", "altos-do-varal.json")))!.AsObject();
        root.Remove("Packs");
        root["AuthoredHouseholds"]![18]!["Members"]![3]!["AgeYears"] = 0;
        var (world, first) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        var clock = new WorldClock(first.Systems, first.MaxIterationsPerTick);
        var baby = world.AliveNpcIndex.Alive.Single(n => n.AgeYears(world.CurrentDate) == 0);
        baby.SetDevelopment(LivingWorld.Domain.Ontogeny.DevelopmentState.Newborn); // ainda sem palavras: a fome vira choro
        var home = world.FindHousehold(baby.Household!.Value)!;
        int starving = 0;
        for (int hour = 0; hour < 10 * 24; hour++)
        {
            foreach (int r in new[] { 1, 3 })
                if (home.Stock.GetValueOrDefault(new ResourceType(r)) is > 0 and var fresh) home.Withdraw(new ResourceType(r), fresh);
            if (home.Stock.GetValueOrDefault(new ResourceType(4)) is < 30 and var dry) home.Deposit(new ResourceType(4), 30 - dry);
            if (hour == 48) baby.SetHunger(25, world.CurrentDate.TotalHours); // a fome que a faz chorar
            clock.Tick(world);
            if (baby.HungerAt(world.CurrentDate.TotalHours) <= 10) starving++;
        }

        Assert.True(starving == 0, $"{starving} horas com fome de 10 ou menos");
    }

    /// <summary>O órfão de 15 anos que mora só tem moeda e o mercado aberto: vai comprar (<c>aloneMinAgeYears</c>). Sem o dado ninguém da casa tem idade para ir, e ele fica com a despensa vazia.</summary>
    [Theory]
    [InlineData(10, true)]
    [InlineData(0, false)]
    public void A_teenager_living_alone_goes_to_the_market(int aloneFrom, bool shops)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "scenarios", "periods", "bairro-das-horas.json")))!.AsObject();
        root.Remove("Packs");
        root["Shopping"]!["groceries"]!["aloneMinAgeYears"] = aloneFrom;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, first) = loaded.Value;
        var clock = new WorldClock(first.Systems, first.MaxIterationsPerTick);
        var home = world.Households.First(h => h.Members.Count == 1 && world.FindNpc(h.Members[0])!.AgeYears(world.CurrentDate) == 72);
        var teen = world.FindNpc(home.Members[0])!;
        teen.HoldAge((72L - 15) * world.Calendar.HoursPerYear); // o cenário não aceita casa sem adulto
        teen.CreditWallet(new Money(500));
        foreach (int r in new[] { 1, 3, 4 })
            if (home.Stock.GetValueOrDefault(new ResourceType(r)) is > 0 and var had) home.Withdraw(new ResourceType(r), had);
        for (int hour = 0; hour < 5 * 24; hour++) clock.Tick(world);
        var house = world.Food!.Of(home.Id.Value)!;
        Assert.Equal(shops, house.BigRuns + house.TopUps > 0);
    }

    /// <summary>A filha de 14 anos com a despensa vazia vai ao mercado enquanto o pai está no turno; com o pai em casa, ou com comida, a compra é dele. Sem moeda dela, leva a que o pai deixou.</summary>
    [Theory]
    [InlineData(true, 0, true, true)]
    [InlineData(true, 0, false, true)]
    [InlineData(false, 0, true, false)]
    [InlineData(true, 40, true, false)]
    public void A_teenager_shops_while_the_parent_is_at_work(bool atWork, int pantry, bool ownMoney, bool shops)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "scenarios", "periods", "altos-do-varal.json")))!.AsObject();
        root.Remove("Packs");
        var (world, first) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        var clock = new WorldClock(first.Systems, first.MaxIterationsPerTick);
        while (world.CurrentDate.TotalHours != 34) clock.Tick(world);
        var home = world.Households.First(h => h.Members.Any(m => world.FindNpc(m)!.AgeYears(world.CurrentDate) == 14));
        var teen = home.Members.Select(m => world.FindNpc(m)!).First(n => n.AgeYears(world.CurrentDate) == 14);
        foreach (int r in new[] { 1, 3, 4 })
            if (home.Stock.GetValueOrDefault(new ResourceType(r)) is > 0 and var had) home.Withdraw(new ResourceType(r), had);
        if (pantry > 0) home.Deposit(new ResourceType(4), pantry);
        foreach (var member in home.Members.Select(m => world.FindNpc(m)!)) member.TryDebitWallet(member.Wallet);
        world.FindNpc(ownMoney ? teen.Id : teen.FatherId ?? teen.MotherId!.Value)!.CreditWallet(new Money(500));
        foreach (var id in home.Members.Where(m => world.FindNpc(m)!.AgeYears(world.CurrentDate) >= 16))
        {
            world.CareersLedger().RemoveJob(id.Value);
            world.CareersLedger().AddJob(new() { Npc = id.Value, Career = "escritorio", Level = 0, Employer = world.Workplaces[0].Id.Value, ReturnMs = atWork ? world.CurrentDate.TotalMilliseconds + 8L * 3_600_000 : 0 });
        }

        Assert.Equal(shops, Groceries.Shop(world, new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler), teen, world.CurrentDate.TotalMilliseconds) && world.Food!.Of(home.Id.Value)!.Trip?.Npc == teen.Id.Value);
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
