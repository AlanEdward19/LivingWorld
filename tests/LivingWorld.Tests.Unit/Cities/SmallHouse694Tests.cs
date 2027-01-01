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
    private static Run Heir(bool son = true, int hour = 7)
    {
        var run = Couple(body: false, hour, edit: root =>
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

    /// <summary>A lista curta: a parte da acolhida não paga nem uma unidade, e ela, que tem o dinheiro, paga a unidade inteira. Sem tê-lo, dá o que tem.</summary>
    [Fact]
    public void A_ward_pays_at_least_one_unit_of_a_short_list()
    {
        var run = Heir(son: false);
        var g = Groceries.RulesOf(run.World)!.Groceries!;
        var home = run.World.FindHousehold(run.Marina.Household!.Value)!;
        Assert.Equal(3, Groceries.HousematesMoney(run.World, g, run.Marina, home, cost: 4, least: 3, take: false));
        run.Rafael.TryDebitWallet(new Money(run.Rafael.Wallet.Amount - 2));
        Assert.Equal(2, Groceries.HousematesMoney(run.World, g, run.Marina, home, cost: 4, least: 3, take: false));
    }

    /// <summary>O dinheiro do filho não abre a reserva da casa: com menos que ela na casa toda, a mãe sem moeda não sai pelo fresco (antes ia e voltava sem nada); com mais, sai.</summary>
    [Theory]
    [InlineData(-1, false)]
    [InlineData(200, true)]
    public void The_childs_money_does_not_open_the_reserve(int above, bool shops)
    {
        var run = Heir();
        var home = run.World.FindHousehold(run.Marina.Household!.Value)!;
        var g = Groceries.RulesOf(run.World)!.Groceries!;
        bool went = false;
        void Set(WorldState w) // de hora em hora: sem o fresco, com o básico para dias (a reserva vale), ela sem moeda e o filho com o que o caso diz
        {
            went |= w.Food?.Of(home.Id.Value)?.Trip is { Delivery: false, FreshOnly: true };
            w.Careers!.RemoveJob(run.Marina.Id.Value);
            foreach (int r in new[] { 1, 3, 4 })
                if (home.Stock.GetValueOrDefault(new ResourceType(r)) is > 0 and var had) home.Withdraw(new ResourceType(r), had);
            home.Deposit(new ResourceType(4), (long)(4 * Groceries.PerDay(g, home)));
            foreach (var npc in new[] { run.Marina, run.Rafael }) npc.TryDebitWallet(npc.Wallet);
            run.Rafael.CreditWallet(new Money(HomePlan.ReserveOf(w, run.Marina, HomePlan.Of(w)!.Goals!, w.CurrentDate.TotalMilliseconds) + above));
        }

        Set(run.World);
        Assert.True(run.Rafael.Wallet.Amount > 10);
        Live(run, 2, Set);
        Assert.Equal(shops, went);
    }

    /// <summary>A mulher sem moeda, em casa com a despensa vazia e o mercado aberto, e o marido no trabalho com a carteira cheia: ela faz a compra com o dinheiro da casa. Com comida em casa, a carteira dele é dele.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_wife_shops_with_the_husbands_money_only_when_the_pantry_is_empty(bool empty)
    {
        var run = Couple(body: false, 10);
        var world = run.World;
        run.Clock.Tick(world);
        var home = world.FindHousehold(run.Marina.Household!.Value)!;
        var g = Groceries.RulesOf(world)!.Groceries!;
        world.CareersLedger().RemoveJob(run.Marina.Id.Value);
        foreach (int r in new[] { 1, 3, 4 })
            if (home.Stock.GetValueOrDefault(new ResourceType(r)) is > 0 and var had) home.Withdraw(new ResourceType(r), had);
        if (!empty) home.Deposit(new ResourceType(4), (long)(4 * Groceries.PerDay(g, home)));
        run.Marina.TryDebitWallet(run.Marina.Wallet);
        run.Rafael.CreditWallet(new Money(5_000));
        long his = run.Rafael.Wallet.Amount;
        Assert.Equal(empty ? 30 : 0, Groceries.HousematesMoney(world, g, run.Marina, home, cost: 30, least: 3, take: false));
        bool went = Groceries.Shop(world, new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler), run.Marina, world.CurrentDate.TotalMilliseconds);
        Assert.Equal(empty, went && world.Food!.Of(home.Id.Value)!.Trip is not null);
        Assert.Equal(empty, run.Rafael.Wallet.Amount < his);
    }

    /// <summary>O marido que um jogador conduz fica com o dele, ainda que a despensa esteja vazia.</summary>
    [Fact]
    public void The_wife_does_not_take_the_money_of_a_husband_a_player_drives()
    {
        var run = Couple(body: false, 10);
        var world = run.World;
        run.Clock.Tick(world);
        var home = world.FindHousehold(run.Marina.Household!.Value)!;
        world.CareersLedger().RemoveJob(run.Marina.Id.Value);
        foreach (int r in new[] { 1, 3, 4 })
            if (home.Stock.GetValueOrDefault(new ResourceType(r)) is > 0 and var had) home.Withdraw(new ResourceType(r), had);
        run.Marina.TryDebitWallet(run.Marina.Wallet);
        run.Rafael.CreditWallet(new Money(5_000));
        Assert.True(run.Service.Incarnate(world, run.Rafael.Id, "alan", LivingWorld.Domain.Population.PossessionMode.Full).IsSuccess);
        long his = run.Rafael.Wallet.Amount;
        Assert.Equal(0, Groceries.HousematesMoney(world, Groceries.RulesOf(world)!.Groceries!, run.Marina, home, cost: 30, least: 3, take: true));
        Groceries.Shop(world, new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler), run.Marina, world.CurrentDate.TotalMilliseconds);
        Assert.Equal(his, run.Rafael.Wallet.Amount);
    }

    /// <summary>A conta do aceite de cinco anos: quem casa e sai com a carteira não é despesa da casa; quem mora ali e gasta é.</summary>
    [Fact]
    public void Leaving_home_with_the_wallet_is_not_spending_and_paying_is()
    {
        var run = Couple(body: false);
        var home = run.World.FindHousehold(run.Marina.Household!.Value)!;
        var spending = new LivingWorld.Tests.Shared.Economy.HouseSpending();
        run.Marina.CreditWallet(new Money(1_000));
        run.Rafael.CreditWallet(new Money(30_000));
        spending.Hour(run.World);
        run.Marina.TryDebitWallet(new Money(70));
        spending.Hour(run.World);
        Assert.Equal(70, spending.Of(home.Id.Value));
        home.RemoveMember(run.Rafael.Id);
        run.Marina.TryDebitWallet(new Money(30)); // na mesma hora em que ele sai
        spending.Hour(run.World);
        Assert.Equal(100, spending.Of(home.Id.Value));
        spending.Restart();
        spending.Hour(run.World);
        Assert.Equal(0, spending.Of(home.Id.Value));
    }

    /// <summary>De cama, com moeda para a comida e não para a taxa: o filho completa, e a entrega vem.</summary>
    [Fact]
    public void The_child_covers_the_delivery_fee()
    {
        var run = Heir(hour: 10);
        var world = run.World;
        run.Clock.Tick(world); // o livro da comida nasce no primeiro passo
        var home = world.FindHousehold(run.Marina.Household!.Value)!;
        var g = Groceries.RulesOf(world)!.Groceries!;
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (int r in new[] { 1, 3, 4 })
            if (home.Stock.GetValueOrDefault(new ResourceType(r)) is > 0 and var had) home.Withdraw(new ResourceType(r), had);
        run.Marina.CreditWallet(new Money(Groceries.FreshPrice(world, g)));
        Assert.True(BodySymptoms.Start(world, run.Marina, new LivingWorld.Domain.Objects.SymptomCause("test-bed", [new("fever", 100), new("weakness", 100)], RiseMin: 0, HoldMin: 3_000, FallMin: 60), now));
        Assert.True(BodySymptoms.WantsRest(world, run.Marina, now));
        Assert.True(Groceries.Shop(world, new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler), run.Marina, now));
        Assert.True(world.Food!.Of(home.Id.Value)!.Trip is { Delivery: true, Carried: > 0 });
    }

    /// <summary>A pequena que chora de fome no quintal: alguém de casa com idade a traz. Só o irmão de 1 ano em casa não a busca; na rua ou no quintal do vizinho ninguém sai atrás dela.</summary>
    [Theory]
    [InlineData("quintal", 30, true)]
    [InlineData("quintal", 1, false)]
    [InlineData("recuo", 30, true)]
    [InlineData("rua", 30, false)]
    [InlineData("vizinho", 30, false)]
    public void A_baby_crying_in_the_yard_is_fetched_by_someone_old_enough(string where, int minderAge, bool fetched)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "scenarios", "periods", "altos-do-varal.json")))!.AsObject();
        root.Remove("Packs");
        SandboxFixtures.WithoutNewShops(root); // #1534, #1281: o lugar e a hora da cena são os do mundo sem eles
        root["AuthoredHouseholds"]![18]!["Members"]![3]!["AgeYears"] = 0;
        root["AuthoredHouseholds"]![18]!["Members"]![2]!["AgeYears"] = 1;
        var world = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
        var baby = world.AliveNpcIndex.Alive.Single(n => n.AgeYears(world.CurrentDate) == 0);
        var home = world.FindHousehold(baby.Household!.Value)!;
        LivingWorld.Simulation.Cities.LotView Lot(long building)
        {
            var (place, origin, croft) = LivingWorld.Simulation.Cities.CityStreets.Placed(world, world.ActiveCities().First()).Single(p => p.Building.Id.Value == building);
            return LivingWorld.Simulation.Cities.CityStreets.LotOf(world, world.ActiveCities().First(), place, origin, croft);
        }

        var lot = Lot(home.Dwelling!.Value.Value);
        int Far(CellCoord c) => Math.Max(Math.Abs(c.X - home.Location.X), Math.Abs(c.Y - home.Location.Y));
        var other = world.Households.Where(h => h.Id != home.Id && h.Dwelling is { } d && Lot(d.Value).FrontPath.Count > 0).MinBy(h => Far(Lot(h.Dwelling!.Value.Value).FrontPath[0]))!;
        Assert.True(Far(Lot(other.Dwelling!.Value.Value).FrontPath[0]) <= 6 && Far(lot.Street!.Value) <= 6, "o vizinho e a rua ficam ao alcance do choro: o que decide é o lote, e não a distância");
        baby.MoveTo(where switch { "quintal" => lot.Croft[0], "recuo" => new(lot.FrontPath[0].X + 1, lot.FrontPath[0].Y), "rua" => lot.Street!.Value, _ => Lot(other.Dwelling!.Value.Value).FrontPath[0] }, world.CurrentDate.TotalHours);
        foreach (var m in home.Members.Select(m => world.FindNpc(m)!).Where(m => m != baby))
            m.MoveTo(minderAge == 1 && m.AgeYears(world.CurrentDate) > 1 ? other.Location : home.Location, world.CurrentDate.TotalHours);
        Assert.Equal(fetched, LivingWorld.Simulation.Population.Family.ChildCare.MinderAtHome(world, home, baby));
    }

    /// <summary>A chave declarada nula no período desliga a regra do catálogo, em <c>Careers</c> e em <c>Shopping</c>; a ausente a herda.</summary>
    [Fact]
    public void A_declared_null_turns_the_catalog_rule_off_in_both_blocks()
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "scenarios", "periods", "altos-do-varal.json")))!.AsObject();
        root.Remove("Packs");
        root["Careers"]!.AsObject().Remove("pension");
        root["Shopping"]!["groceries"]!.AsObject().Remove("delivery");
        var inherits = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
        root["Careers"]!["pension"] = null;
        root["Shopping"]!["groceries"]!["delivery"] = null;
        var off = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
        Assert.NotNull(LivingWorld.Simulation.Careers.CareerWork.CatalogOf(inherits)!.Pension);
        Assert.Null(LivingWorld.Simulation.Careers.CareerWork.CatalogOf(off)!.Pension);
        Assert.NotNull(Groceries.RulesOf(inherits)!.Groceries!.Delivery);
        Assert.Null(Groceries.RulesOf(off)!.Groceries!.Delivery);
    }

    /// <summary>O pai no posto do bairro (<c>OnSite</c>, sem hora de volta no livro) também está fora: a filha faz a compra. No mesmo posto e em casa, ele a faz.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_teenager_shops_while_the_parent_is_at_the_post_on_the_map(bool working)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "scenarios", "periods", "altos-do-varal.json")))!.AsObject();
        root.Remove("Packs");
        SandboxFixtures.WithoutNewShops(root); // #1534, #1281: o lugar e a hora da cena são os do mundo sem eles
        var (world, first) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        var clock = new WorldClock(first.Systems, first.MaxIterationsPerTick);
        while (world.CurrentDate.TotalHours != 34) clock.Tick(world);
        var home = world.Households.First(h => h.Members.Any(m => world.FindNpc(m)!.AgeYears(world.CurrentDate) == 14));
        var teen = home.Members.Select(m => world.FindNpc(m)!).First(n => n.AgeYears(world.CurrentDate) == 14);
        foreach (int r in new[] { 1, 3, 4 })
            if (home.Stock.GetValueOrDefault(new ResourceType(r)) is > 0 and var had) home.Withdraw(new ResourceType(r), had);
        teen.CreditWallet(new Money(500));
        var shop = world.Workplaces.First(w => w.LocationType.Id == 5);
        foreach (var npc in home.Members.Select(m => world.FindNpc(m)!).Where(n => n.AgeYears(world.CurrentDate) >= 16))
        {
            world.CareersLedger().RemoveJob(npc.Id.Value);
            world.CareersLedger().AddJob(new() { Npc = npc.Id.Value, Career = "comercio", Level = 0, Employer = shop.Id.Value });
            npc.SetCurrentAction(working ? LivingWorld.Domain.Behavior.ActionType.Work : LivingWorld.Domain.Behavior.ActionType.Idle, world.CurrentDate.TotalHours);
            npc.MoveTo(working ? shop.Location : home.Location, world.CurrentDate.TotalHours);
            Assert.False(LivingWorld.Simulation.Careers.CareerWork.IsAway(world, npc));
        }

        Assert.Equal(working, Groceries.Shop(world, new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler), teen, world.CurrentDate.TotalMilliseconds) && world.Food!.Of(home.Id.Value)!.Trip?.Npc == teen.Id.Value);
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
        SandboxFixtures.WithoutNewShops(root); // #1534, #1281: o lugar e a hora da cena são os do mundo sem eles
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

    /// <summary>O adulto que não está em casa para comprar (preso, ou levado) não segura a compra do filho; o que está, segura.</summary>
    [Theory]
    [InlineData("preso", true)]
    [InlineData("levado", true)]
    [InlineData("em casa", false)]
    public void A_teenager_shops_when_the_adults_were_taken_away(string adults, bool shops)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "scenarios", "periods", "altos-do-varal.json")))!.AsObject();
        root.Remove("Packs");
        SandboxFixtures.WithoutNewShops(root); // #1534, #1281: o lugar e a hora da cena são os do mundo sem eles
        var (world, first) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        var clock = new WorldClock(first.Systems, first.MaxIterationsPerTick);
        while (world.CurrentDate.TotalHours != 34) clock.Tick(world);
        var home = world.Households.First(h => h.Members.Any(m => world.FindNpc(m)!.AgeYears(world.CurrentDate) == 14));
        var teen = home.Members.Select(m => world.FindNpc(m)!).First(n => n.AgeYears(world.CurrentDate) == 14);
        foreach (int r in new[] { 1, 3, 4 })
            if (home.Stock.GetValueOrDefault(new ResourceType(r)) is > 0 and var had) home.Withdraw(new ResourceType(r), had);
        teen.CreditWallet(new Money(500));
        foreach (var id in home.Members.Where(m => world.FindNpc(m)!.AgeYears(world.CurrentDate) >= 16))
        {
            world.CareersLedger().RemoveJob(id.Value);
            if (adults == "preso") (world.Crime!.Court ??= new()).Custody.Add(new() { Npc = id.Value, Kind = LivingWorld.Simulation.Crime.CustodyKind.Awaiting });
            if (adults == "levado") (world.Crime!.Captives ??= []).Add(new() { Victim = id.Value });
            Assert.Equal(shops, world.IsTakenAway(id));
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
