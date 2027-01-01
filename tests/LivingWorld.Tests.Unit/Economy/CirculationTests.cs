using System.Text.Json.Nodes;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Circulation;
using LivingWorld.Simulation.Economy.Labor.Daily;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.Economy;

/// <summary>#168: o destino da moeda. As casas compram ferro da oficina, o ferro vem do minério da terra da cidade, a fazenda comum fecha a
/// conta no preço e no grão, e o cofre da cidade gasta o que passa da reserva. Cada peça tem o braço de controle (a mesma seed sem ela).</summary>
public sealed class CirculationTests
{
    private const int Day = 24, Month = 30 * Day;
    private static readonly ResourceType Iron = new(4), Food = new(1);

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static (WorldState World, WorldClock Clock, Sink Sink) Create(CirculationRules? circulation, ulong seed = 5, int people = 30, InitialCoinRules? coin = null,
        LivingWorld.Domain.Population.Family.FamilyRules? family = null, bool before189 = false, LivingWorld.Domain.Behavior.NeedsRules? needs = null)
    {
        var rules = ScenarioRunner.DefaultEconomyRules with { Circulation = circulation, InitialCoin = coin };
        var (world, clock) = ScenarioRunner.Create(seed, initialPopulation: people, economyRules: rules, familyRules: family, needsRules: needs,
            hearthRules: before189 ? LivingWorld.Domain.Hearth.HearthRules.Disabled : null, wildlifeRules: before189 ? LivingWorld.Domain.Ecology.WildlifeRules.Disabled : null,
            agricultureRules: before189 ? LivingWorld.Domain.Economy.AgricultureRules.Default : null,
            // a vila de antes também não tinha o trabalho de obra (#205) nem as regras novas do crime (#164); a de hoje roda com tudo ligado
            cityLayout: before189 ? ScenarioRunner.DefaultCityLayout with { Streets = ScenarioRunner.DefaultCityLayout.Streets.With205Mode("off") } : null,
            crimeRules: before189 ? LivingWorld.Tests.Unit.Cognition.WorldWithout.CrimeBeforeConduct : null);
        var sink = new Sink();
        return (world, new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink), sink);
    }

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new Sink());

    private static long Coin(WorldState world) => world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount)
        + world.Cities.Sum(c => c.Treasury.Amount) + (world.Ground?.Builds.Sum(b => b.Escrow) ?? 0);

    private static long IronIn(WorldState world) => world.Households.Sum(h => h.Stock.GetValueOrDefault(Iron)) + world.Workplaces.Sum(w => w.Stock.GetValueOrDefault(Iron));

    private static void Give(LivingWorld.Domain.Cities.City city, Workplace from, long amount)
    {
        Assert.True(from.TryDebitTreasury(new Money(amount)).IsSuccess);
        city.CreditTreasury(new Money(amount));
    }

    // ---------------------------------------------------------------- o preço e o salário da fazenda comum

    /// <summary>Falta gente na terra e o caixa está abaixo da reserva: a fazenda comum sobe até a tabela e para. Com o caixa na reserva, paga
    /// acima dela. Com o laço ligado, sobe mesmo com o caixa curto, pelo preço que repõe o caixa.</summary>
    [Theory]
    [InlineData(false, 5, 1000, 1000)]
    [InlineData(false, 5, 990, 1000)]
    [InlineData(false, 13, 1000, 1040)]
    [InlineData(false, 5, 1200, 1190)]
    [InlineData(true, 5, 1000, 1040)]
    public void The_common_farm_pays_above_the_table_only_with_a_full_chest(bool loop, int payrolls, int wageBefore, int wageAfter)
    {
        var (world, clock, _) = Create(new CirculationRules { CommonFarm = new() { PriceRecoversRaises = loop } });
        clock.Run(world, 5 * Day);
        var farm = world.Workplaces.First(w => w.LocationType.Id == 1);
        foreach (var id in farm.Employees.Skip(6).ToList())
        {
            farm.Fire(id);
            world.FindNpc(id)!.Fire();
        }
        farm.SetPrice(Food, 5); // o preço de quem repõe o caixa: a venda paga a folha com sobra
        farm.SetWagePm(wageBefore);
        long payroll = CommonFarm.MonthPayroll(world, farm);
        Give(world.Cities.Single(), farm, farm.Treasury.Amount - payroll * payrolls);
        long table = payroll / farm.Employees.Count;
        Assert.Equal(wageAfter, LivingWorld.Simulation.Economy.Labor.WageMarket.Next(world, new WageRules(), farm, table, idle: 0, payroll));
    }

    /// <summary>O laço entre a #168 e a #170: o salário segue o preço, esvazia o caixa, e o caixa vazio sobe o preço outra vez. Com
    /// <c>PriceRecoversRaises</c> os dois se empurram; sem ela, a fazenda paga acima da tabela só com o caixa na reserva. No mundo de hoje
    /// (#189, #167) o corte segura o preço e o salário do mesmo jeito; em 3 a 5 de 20 vilas a venda do celeiro enche o caixa até a reserva, e aí a fazenda paga acima da tabela porque pode.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_common_farm_price_and_wage_stop_pushing_each_other_up_before_189() => TheLoopIsCut(before189: true, seeds: 20);

    /// <summary>A mesma prova no mundo de hoje, em 80 vilas (#164): a mediana de 20 vilas ia de 1037 a 1133 conforme o grupo, com a de 80 em 1062. Não cabe na CI das PRs; roda na suíte dos cenários.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    [Trait("Speed", "Slow")]
    public void The_common_farm_price_and_wage_stop_pushing_each_other_up() => TheLoopIsCut(before189: false, seeds: 80);

    private static void TheLoopIsCut(bool before189, int seeds)
    {
        const int Years = 12, Last = 4;
        var arms = ParallelSeeds.Map(1, (ulong)seeds, seed =>
        {
            (double Price, double Wage) Run(bool loop)
            {
                var (world, clock, _) = Create(CirculationRules.Default with { CommonFarm = new CommonFarmRules { PriceRecoversRaises = loop } }, seed, people: 100, coin: new(),
                    // sem a mente da #163, #146 e #150 também: com ela o laço começa mais tarde (até o ano 12 o salário passou de 1100 em só 6 de 20 vilas), e o corte o segura igual (1061)
                    before189: before189, needs: ScenarioRunner.DefaultNeedsRules with { Psyche = LivingWorld.Tests.Unit.Cognition.WorldWithout.Off("biases") },
                    family: ScenarioRunner.FamilyRulesWithout("Marriage")); // a cena de quando a #770 mediu o laço, sem #173 nem #201: com elas ele começa em menos vilas até o ano 12 (11 de 20, contra 14), e o corte segura o salário igual (1050, contra 1042)
                var farm = world.Workplaces.First(w => w.LocationType.Id == LivingWorld.Simulation.Economy.Production.CropSystem.DefaultFarmLocationTypeId);
                var food = new ResourceType(world.EconomyRules.FoodResourceId);
                clock.Run(world, (Years - Last) * 12 * Month);
                double price = 0, wage = 0;
                for (int m = 0; m < Last * 12; m++)
                {
                    clock.Run(world, Month);
                    price += farm.Prices[food];
                    wage += farm.WagePm;
                }
                return (price / (Last * 12), wage / (Last * 12));
            }
            return (Loop: Run(true), Cut: Run(false));
        });
        string seen = string.Join(" ", arms.Select((a, i) => $"{i + 1}:{a.Loop.Price:F1}/{a.Loop.Wage:F0} x {a.Cut.Price:F1}/{a.Cut.Wage:F0}"));
        // média pareada com intervalo de 95%: em algumas vilas o laço só começa depois do ano 12, e aí os dois lados andam juntos
        Assert.True(LowerBound([.. arms.Select(a => a.Loop.Wage - a.Cut.Wage)]) > 0, seen);
        Assert.True(LowerBound([.. arms.Select(a => a.Loop.Price - a.Cut.Price)]) > 0, seen);
        Assert.True((before189 ? arms.Average(a => a.Cut.Wage) : arms.Select(a => a.Cut.Wage).Order().ElementAt(seeds / 2)) < 1100, seen); // com o corte o salário para na tabela (1000), sem ele vai ao teto (1600)

        static double LowerBound(double[] d)
        {
            double mean = d.Average(), sd = Math.Sqrt(d.Sum(x => (x - mean) * (x - mean)) / (d.Length - 1));
            return mean - 2.093 * sd / Math.Sqrt(d.Length); // t de Student, 19 graus de liberdade; com 79 seria 1,99, e fica o mais exigente
        }
    }

    // ---------------------------------------------------------------- o ferro das casas

    [Fact]
    public void Houses_buy_iron_from_the_forge_and_without_the_rule_only_the_farm_does()
    {
        var on = Create(CirculationRules.Default with { CityPurse = null, CommonFarm = null });
        var off = Create(null);
        for (int m = 0; m < 4; m++)
        {
            on.Clock.Run(on.World, Month);
            off.Clock.Run(off.World, Month);
        }
        Assert.True(on.World.Households.Sum(h => h.Stock.GetValueOrDefault(Iron)) > 0, "nenhuma casa comprou");
        Assert.Equal(0, off.World.Households.Sum(h => h.Stock.GetValueOrDefault(Iron)));
        var bought = on.Sink.Events.Where(e => e.Kind == WorldEventKind.HomeWaresBought).ToList();
        Assert.NotEmpty(bought);
        Assert.All(bought, e => Assert.True(long.Parse(e.Payload.Split('|')[4]) >= long.Parse(e.Payload.Split('|')[3])));
        Assert.DoesNotContain(off.Sink.Events, e => e.Kind == WorldEventKind.HomeWaresBought);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void In_twenty_seeds_the_forge_sells_to_houses_and_the_control_never_does()
    {
        const int Seeds = 20, Needed = 18, Months = 3;
        var arms = ParallelSeeds.Map(1, Seeds, seed =>
        {
            var on = Create(ScenarioRunner.DefaultEconomyRules.Circulation, seed);
            var off = Create(null, seed);
            on.Clock.Run(on.World, Months * Month);
            off.Clock.Run(off.World, Months * Month);
            return (On: on.World.PurchaseTally.HomeWaresUnits, Off: off.World.PurchaseTally.HomeWaresUnits);
        });
        Assert.True(arms.Count(a => a.On > 0) >= Needed, string.Join(",", arms.Select(a => a.On)));
        Assert.All(arms, a => Assert.Equal(0, a.Off));
    }

    [Fact]
    public void A_house_only_buys_with_coin_above_its_reserve()
    {
        var rules = new HomeWaresRules();
        var (world, _, _) = Create(new CirculationRules { HomeWares = rules });
        var forge = world.Workplaces.First(w => w.LocationType.Id == 2);
        forge.Deposit(Iron, 500, world.EconomyRules);
        var homes = world.Households.Where(h => !h.IsEmpty).OrderBy(h => h.Id.Value).Take(2).ToList();
        foreach (var npc in world.Npcs) npc.TryDebitWallet(npc.Wallet);
        var rich = world.FindNpc(homes[1].Members[0])!;
        rich.CreditWallet(new Money(100_000));
        new HomeWaresSystem().Tick(world, Ctx(world));
        Assert.Equal(0, homes[0].Stock.GetValueOrDefault(Iron));
        long kit = (long)Math.Ceiling(HomeWaresSystem.KitOf(world, homes[1], rules));
        Assert.Equal(kit, homes[1].Stock.GetValueOrDefault(Iron));
        Assert.Equal(100_000 - kit * ScenarioRunner.ForgeToolPrice, rich.Wallet.Amount);
        Assert.Equal(500 - kit, forge.Stock[Iron]);
    }

    [Fact]
    public void The_knife_and_the_pot_in_use_are_not_raw_material()
    {
        var rules = new HomeWaresRules();
        var (world, _, _) = Create(new CirculationRules { HomeWares = rules });
        var home = world.Households.First(h => !h.IsEmpty);
        long kit = (long)Math.Ceiling(HomeWaresSystem.KitOf(world, home, rules));
        home.Withdraw(Iron, home.Stock.GetValueOrDefault(Iron));
        home.Deposit(Iron, kit);
        Assert.Equal(0, HomeWaresSystem.SpareOf(world, home, Iron));
        home.Deposit(Iron, 2);
        Assert.Equal(2, HomeWaresSystem.SpareOf(world, home, Iron)); // o que sobra do jogo, sim
        home.Deposit(Food, 7);
        Assert.Equal(home.Stock[Food], HomeWaresSystem.SpareOf(world, home, Food));
        Assert.Equal(kit + 2, HomeWaresSystem.SpareOf(Create(null).World, home, Iron)); // sem a regra, tudo como antes
    }

    [Fact]
    public void The_wallet_of_who_a_player_conducts_does_not_buy_wares_for_the_house()
    {
        var (world, _, _) = Create(new CirculationRules { HomeWares = new() });
        world.Workplaces.First(w => w.LocationType.Id == 2).Deposit(Iron, 500, world.EconomyRules);
        var home = world.Households.Where(h => h.Members.Count >= 2).OrderBy(h => h.Id.Value).First();
        foreach (var npc in world.Npcs) npc.TryDebitWallet(npc.Wallet);
        var player = world.FindNpc(home.Members[0])!;
        player.CreditWallet(new Money(100_000));
        Assert.True(player.Incarnate("jogador").IsSuccess);
        new HomeWaresSystem().Tick(world, Ctx(world));
        Assert.Equal((0L, 100_000L), (home.Stock.GetValueOrDefault(Iron), player.Wallet.Amount));

        var other = world.FindNpc(home.Members[1])!; // a moeda dos outros da casa segue comprando
        other.CreditWallet(new Money(100_000));
        new HomeWaresSystem().Tick(world, Ctx(world));
        Assert.True(home.Stock.GetValueOrDefault(Iron) > 0 && other.Wallet.Amount < 100_000);
        Assert.Equal(100_000, player.Wallet.Amount);
    }

    [Fact]
    public void Orders_from_houses_reach_the_forge_order_book()
    {
        var (world, _, _) = Create(new CirculationRules { HomeWares = new() });
        var city = world.Cities.Single();
        long before = ToolMechanic.OrderBook(world, city.Id, Iron.Id);
        foreach (var npc in world.Npcs) npc.CreditWallet(new Money(10_000));
        new HomeWaresSystem().Tick(world, Ctx(world)); // a oficina começa vazia: tudo fica encomendado
        long wanted = world.Households.Where(h => !h.IsEmpty).Sum(h => (long)Math.Ceiling(HomeWaresSystem.KitOf(world, h, new())));
        Assert.True(ToolMechanic.OrderBook(world, city.Id, Iron.Id) >= before + wanted);
    }

    [Fact]
    public void A_house_without_pot_and_knife_loses_more_food_than_one_with_the_kit()
    {
        var (world, _, _) = Create(new CirculationRules { HomeWares = new() });
        var home = world.Households.First(h => !h.IsEmpty);
        Assert.Equal(1 + new HomeWaresRules().BareSpoilage, HomeWaresSystem.SpoilageFactor(world, home), 6);
        home.Deposit(Iron, (long)Math.Ceiling(HomeWaresSystem.KitOf(world, home, new())));
        Assert.Equal(1, HomeWaresSystem.SpoilageFactor(world, home), 6);
        Assert.Equal(1, HomeWaresSystem.SpoilageFactor(Create(null).World, home), 6);
    }

    // ---------------------------------------------------------------- o minério

    [Fact]
    public void Iron_comes_out_of_the_city_ore_and_an_empty_bog_gives_only_what_grew_back()
    {
        var ore = new OreRules { Deposit = 1_000, RegrowthPerYear = 0 };
        var (world, _, _) = Create(new CirculationRules { Ore = ore });
        var forge = world.Workplaces.First(w => w.LocationType.Id == 2);
        var city = world.Cities.Single();
        long total = 0;
        for (int day = 1; day <= 400; day++) total += OreMechanic.Smelt(world, forge, 50, 5, 1, day * Day);
        Assert.Equal((long)(ore.Deposit / ore.OrePerIron), total); // todo o ferro possível, nem uma unidade a mais
        Assert.True(city.Commons!.OreLeft < ore.OrePerIron);
        Assert.Equal(50, OreMechanic.Smelt(Create(null).World, forge, 50, 5, 1, Day)); // sem a regra, o ferro sai do nada, como antes
    }

    /// <summary>Cavado todo dia, o brejo esgotado dá no ano tudo o que recresce no ano: a sobra de cada dia não se perde.</summary>
    [Fact]
    public void A_bog_dug_every_day_gives_all_the_ore_that_grows_in_the_year()
    {
        var ore = new OreRules { Deposit = 1_000, RegrowthPerYear = 500 }; // 1,4 por dia
        var (world, _, _) = Create(new CirculationRules { Ore = ore });
        var forge = world.Workplaces.First(w => w.LocationType.Id == 2);
        int year = world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear;
        long now = 0;
        long Dig(int days) { long made = 0; for (int d = 0; d < days; d++) made += OreMechanic.Smelt(world, forge, 50, 50, 5, now += Day); return made; }
        Dig(year); // esgota
        Assert.InRange(Dig(4 * year) * ore.OrePerIron, 4 * 500 - ore.OrePerIron, 4 * 500 + ore.OrePerIron);
    }

    [Fact]
    public void Digging_the_ore_takes_part_of_the_working_day()
    {
        var (world, _, _) = Create(new CirculationRules { Ore = new() });
        var forge = world.Workplaces.First(w => w.LocationType.Id == 2);
        long made = OreMechanic.Smelt(world, forge, 100, 10, 2, Day);
        Assert.InRange(made, 1, 9);
    }

    // ---------------------------------------------------------------- a fazenda comum

    [Fact]
    public void The_common_farm_price_covers_the_payroll_and_rises_when_the_chest_is_short()
    {
        var (world, clock, _) = Create(new CirculationRules { CommonFarm = new() });
        clock.Run(world, 5 * Day); // gente contratada
        var farm = world.Workplaces.First(w => w.LocationType.Id == 1);
        long residents = world.Households.Sum(h => h.Members.Count);
        farm.TryDebitTreasury(farm.Treasury);
        long empty = CommonFarm.CostPrice(world, farm)!.Value;
        farm.CreditTreasury(new Money(CommonFarm.MonthPayroll(world, farm) * 12));
        long level = CommonFarm.CostPrice(world, farm)!.Value;
        farm.CreditTreasury(new Money(CommonFarm.MonthPayroll(world, farm) * 24));
        long full = CommonFarm.CostPrice(world, farm)!.Value;
        Assert.True(empty > level && level >= full, $"{empty} {level} {full}");
        // com o caixa curto, vender a comida do ano a esse preço paga a folha do ano
        Assert.True(empty * residents * world.AgricultureRules.HandKeepPerYear >= CommonFarm.MonthPayroll(world, farm) * 12);
    }

    [Fact]
    public void A_short_barn_raises_the_price_above_the_cost_of_the_common_farm()
    {
        long Price(double cover)
        {
            var (world, clock, _) = Create(new CirculationRules { CommonFarm = new() });
            clock.Run(world, 5 * Day);
            var farm = world.Workplaces.First(w => w.LocationType.Id == 1);
            var field = world.FindCropAt(farm.Location)!;
            var rules = world.AgricultureRules;
            long residents = world.Households.Sum(h => h.Members.Count);
            double days = CropSystem.DaysToNextHarvest(world, rules, field);
            double need = residents * rules.HandKeepPerYear / 360.0 * (days * (1 + rules.BarnPriceMargin)
                + rules.BarnReserveYears * (rules.Granary is null ? 360 : days)); // #167: com quem decide guardar, a reserva encolhe conforme a ceifa chega
            farm.Withdraw(Food, farm.Stock.GetValueOrDefault(Food));
            field.TakeBarn(field.Barn);
            field.StoreBarn((long)(need * cover) + 1);
            farm.Deposit(Food, residents, world.EconomyRules); // banca abastecida nos dois braços: a oferta do dia não mexe no preço
            farm.TryDebitTreasury(farm.Treasury); // cofre vazio: o custo passa do piso
            farm.SetPrice(Food, 1);
            new MarketPricingSystem().Tick(world, Ctx(world));
            return farm.Prices[Food];
        }

        // com 80% do que precisa, a falta no piso (1) mal passaria de 1; ela tem de contar em cima do custo
        long full = Price(1.5), shortBarn = Price(0.8);
        Assert.True(shortBarn > full, $"celeiro curto {shortBarn} contra cheio {full}");
    }

    [Fact]
    public void A_short_chest_pays_part_of_the_wage_in_grain_and_nothing_is_lost_on_the_way()
    {
        var (world, clock, _) = Create(new CirculationRules { CommonFarm = new() });
        clock.Run(world, 5 * Day);
        var farm = world.Workplaces.First(w => w.LocationType.Id == 1);
        var field = world.FindCropAt(farm.Location)!;
        Give(world.Cities.Single(), farm, farm.Treasury.Amount - CommonFarm.MonthPayroll(world, farm) * 2);
        foreach (var home in world.Households) home.Withdraw(Food, home.Stock.GetValueOrDefault(Food));
        long Grain() => field.Barn + world.Households.Sum(h => h.Stock.GetValueOrDefault(Food));
        long grain = Grain(), coin = Coin(world), barn = field.Barn;
        new LivingWorld.Simulation.Economy.Labor.WagePaymentSystem().Tick(world, Ctx(world));
        Assert.True(field.Barn < barn, "nenhum salário saiu em grão");
        Assert.Equal(grain, Grain());
        Assert.Equal(coin, Coin(world));
    }

    /// <summary>Com o celeiro abaixo do que a cidade come até a colheita, ninguém recebe em grão: o pouco que há é da ração de todos. Acima,
    /// só sai o que passa.</summary>
    [Theory]
    [InlineData(0.9)]
    [InlineData(1.0)]
    [InlineData(1.1)]
    public void Wages_in_grain_never_take_what_the_city_eats_until_the_harvest(double cover)
    {
        var (world, clock, _) = Create(new CirculationRules { CommonFarm = new() });
        clock.Run(world, 5 * Day);
        var farm = world.Workplaces.First(w => w.LocationType.Id == 1);
        var field = world.FindCropAt(farm.Location)!;
        Give(world.Cities.Single(), farm, farm.Treasury.Amount - CommonFarm.MonthPayroll(world, farm) / 2);
        foreach (var home in world.Households) home.Withdraw(Food, home.Stock.GetValueOrDefault(Food));
        long need = (long)Math.Ceiling(world.Households.Sum(h => h.Members.Count) * world.AgricultureRules.HandKeepPerYear / 360.0
            * CropSystem.DaysToNextHarvest(world, world.AgricultureRules, field));
        field.TakeBarn(field.Barn);
        field.StoreBarn((long)(need * cover));
        long before = field.Barn;
        new LivingWorld.Simulation.Economy.Labor.WagePaymentSystem().Tick(world, Ctx(world));
        if (cover <= 1) Assert.Equal(before, field.Barn);
        else Assert.InRange(field.Barn, need, before - 1);
    }

    [Fact]
    public void The_city_stops_topping_up_the_farm_every_month()
    {
        static long TopUps(CirculationRules? rules)
        {
            var (world, clock, _) = Create(rules);
            for (int m = 0; m < 12; m++) clock.Run(world, Month);
            return world.PurchaseTally.FarmTopUps;
        }
        long before = TopUps(null), after = TopUps(new CirculationRules { CommonFarm = new() });
        Assert.True(before >= 6 && after == 0, $"antes {before}, depois {after}");
    }

    [Fact]
    public void In_an_emergency_the_city_covers_one_month_of_payroll_and_no_more()
    {
        var (world, clock, _) = Create(new CirculationRules { CommonFarm = new() });
        clock.Run(world, 5 * Day);
        var farm = world.Workplaces.First(w => w.LocationType.Id == 1);
        Give(world.Cities.Single(), farm, farm.Treasury.Amount);
        new LivingWorld.Simulation.Economy.Labor.OwnerDrawSystem().Tick(world, Ctx(world));
        Assert.Equal(CommonFarm.MonthPayroll(world, farm), farm.Treasury.Amount);
    }

    // ---------------------------------------------------------------- o cofre da cidade

    [Fact]
    public void The_purse_above_the_reserve_goes_back_to_every_house_by_head()
    {
        var rules = new CityPurseRules { GranaryHoursPerThousand = 0 };
        var (world, _, _) = Create(new CirculationRules { CityPurse = rules });
        var city = world.Cities.Single();
        Give(city, world.Workplaces[0], 200_000);
        long before = Coin(world), reserve = CityPurseSystem.Reserve(world, city.Id, rules);
        var wallets = world.Households.Where(h => !h.IsEmpty).ToDictionary(h => h.Id, h => h.Members.Sum(m => world.FindNpc(m)!.Wallet.Amount));
        new CityPurseSystem().Tick(world, Ctx(world));
        var gains = world.Households.Where(h => !h.IsEmpty).Select(h => (h.Members.Sum(m => world.FindNpc(m)!.Wallet.Amount) - wallets[h.Id]) / h.Members.Count).Distinct().ToList();
        Assert.Single(gains);
        Assert.True(gains[0] > 0);
        Assert.Equal(before, Coin(world));
        // e a cidade nunca reparte a reserva
        city.TryDebitTreasury(new Money(city.Treasury.Amount - reserve));
        long kept = city.Treasury.Amount;
        new CityPurseSystem().Tick(world, Ctx(world));
        Assert.Equal(kept, city.Treasury.Amount);
    }

    /// <summary>Encontro com a #172: a partilha enche as carteiras; quem tem folga recusa o dia no começo e o aceita depois de um tempo parado.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_lives_on_the_common_share_takes_day_work_again_after_a_while_idle(bool purse)
    {
        var (world, clock, _) = Create(purse ? new CirculationRules { CityPurse = new CityPurseRules() } : new CirculationRules { HomeWares = new HomeWaresRules() });
        clock.Run(world, Day);
        var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Adult);
        Assert.True(world.Workplaces.OrderByDescending(w => w.Treasury.Amount).First().TryDebitTreasury(new Money(50_000)).IsSuccess);
        npc.CreditWallet(new Money(50_000));
        var home = world.FindHousehold(npc.Household!.Value)!.Location;
        void IdleFor(int days)
        {
            world.DayLabourBook.Idle.Clear();
            world.DayLabourBook.Idle.Add(new IdleSpell { Npc = npc.Id.Value, Since = world.CurrentDate.TotalHours - (long)days * Day });
        }
        IdleFor(0);
        Assert.Equal(0, DayWork.OfferValue(world, npc, home)); // acabou de parar: vive do guardado
        IdleFor(world.EconomyRules.DayLabour!.SearchAfterDays);
        double later = DayWork.OfferValue(world, npc, home);
        if (purse) Assert.True(later >= world.StreetRules.SiteJoinMin, $"{later}");
        else Assert.Equal(0, later); // sem a partilha a conta é a de antes
    }

    [Fact]
    public void A_full_purse_does_not_tax_wages()
    {
        var (world, _, _) = Create(new CirculationRules { CityPurse = new() });
        var city = world.Cities.Single();
        Assert.Equal(world.EconomyRules.WageTaxRate, CityPurseSystem.TaxRate(world, city));
        Give(city, world.Workplaces[0], 200_000);
        Assert.Equal(0, CityPurseSystem.TaxRate(world, city));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_city_pays_a_crew_to_mend_the_barn_and_the_barn_then_loses_less()
    {
        var (world, clock, sink) = Create(CirculationRules.Default, people: 60);
        var farm = world.Workplaces.First(w => w.LocationType.Id == 1);
        long initial = Coin(world);
        for (int m = 0; m < 24 && farm.GranaryTick == 0; m++)
        {
            clock.Run(world, Month);
            Assert.Equal(initial, Coin(world));
        }
        Assert.True(farm.GranaryTick > 0, "a obra não acabou");
        var done = sink.Events.First(e => e.Kind == WorldEventKind.BuildWorkDone && e.Payload.Split('|')[2] == "celeiro").Payload.Split('|');
        Assert.True(long.Parse(done[6]) > 0 && long.Parse(done[8]) > 0, "ninguém trabalhou ou recebeu");
        Assert.True(CityPurseSystem.GranaryLossFactor(world, farm, world.CurrentDate.TotalHours) < 1);
        Assert.Equal(1, CityPurseSystem.GranaryLossFactor(world, farm, farm.GranaryTick + (long)(new CityPurseRules().GranaryYears + 1) * 12 * Month), 6);
    }

    // ---------------------------------------------------------------- a moeda inicial

    [Fact]
    public void The_initial_coin_is_the_same_sum_in_more_hands()
    {
        var before = Create(null, people: 100).World;
        var after = Create(null, people: 100, coin: new()).World;
        Assert.Equal(Coin(before), Coin(after)); // a soma declarada não muda
        long forgeBefore = before.Workplaces.First(w => w.LocationType.Id == 2).Treasury.Amount, forgeAfter = after.Workplaces.First(w => w.LocationType.Id == 2).Treasury.Amount;
        Assert.True(forgeAfter < forgeBefore / 2, $"{forgeAfter}");
        Assert.True(after.Cities.Single().Treasury.Amount > 0);
        Assert.True(after.Npcs.Sum(n => n.Wallet.Amount) > Coin(after) / 2);
        Assert.Equal(WorldSnapshot.CanonicalHash(after), WorldSnapshot.CanonicalHash(Create(null, people: 100, coin: new()).World));
    }

    // ---------------------------------------------------------------- conservação, snapshot e desligado

    [Fact]
    public void Coin_and_iron_are_conserved_every_day_with_every_rule_on()
    {
        var (world, clock, _) = Create(CirculationRules.Default, coin: new());
        long coin = Coin(world), iron = IronIn(world);
        for (int d = 0; d < 125; d++)
        {
            clock.Run(world, Day);
            Assert.Equal(coin, Coin(world));
            Assert.Equal(iron + world.ResourceProduced.GetValueOrDefault(Iron) - world.ResourceConsumed.GetValueOrDefault(Iron), IronIn(world));
        }
    }

    [Fact]
    public void The_tally_counts_the_coin_of_who_left_the_village()
    {
        var (world, clock, _) = Create(CirculationRules.Default);
        clock.Run(world, 2 * Month); // salário no bolso
        var tally = new LivingWorld.Simulation.Observation.EconomyTally(world);
        // alguém sem emprego e a quem nenhum vivo aponta, com moeda no bolso
        var leaver = world.Npcs.First(n => n.IsAlive && n.Employer is null && !world.Npcs.Any(o => o.Id != n.Id
            && (o.MotherId == n.Id || o.FatherId == n.Id || o.Spouse == n.Id || o.Mentor == n.Id || o.CourtingWith == n.Id)));
        var giver = world.Npcs.First(n => n.IsAlive && n.Id != leaver.Id && n.Wallet.Amount > 0);
        var coin = new Money(giver.Wallet.Amount);
        Assert.True(giver.TryDebitWallet(coin).IsSuccess);
        leaver.CreditWallet(coin);
        tally.SampleYear(0);

        leaver.LeaveWorld(world.CurrentDate); // banido ou emigrado: vai com a moeda dele
        world.AliveNpcIndex.OnDied(leaver);
        world.FindHousehold(leaver.Household!.Value)!.RemoveMember(leaver.Id);
        tally.SampleYear(10);

        // anos depois a ficha é arquivada e a moeda sai com registro
        new WorldClock([new LivingWorld.Simulation.Population.Archive.ColdArchiveSystem()]).Run(world, (world.PerfRules.ColdArchiveAfterYears + 1L) * world.Calendar.HoursPerYear);
        Assert.Null(world.FindNpc(leaver.Id));
        tally.SampleYear(20);

        // moeda destruída por outra causa não passa por saída de gente: a soma tem de denunciar
        world.BurnCirculatingMoney(Ctx(world), new Money(7), "outra-causa");
        tally.SampleYear(30);
        Assert.Equal(tally.Samples[2].WrittenOff, tally.Samples[3].WrittenOff);

        static long Total(LivingWorld.Simulation.Observation.EconomyTally.Sample s) => s.Wallets + s.Farm + s.Forge + s.Other + s.Cities;
        Assert.True(tally.Samples[1].Wallets < tally.Samples[0].Wallets);
        Assert.Equal(Total(tally.Samples[0]), Total(tally.Samples[1]));
        Assert.Equal(coin.Amount, tally.Samples[2].WrittenOff - tally.Samples[0].WrittenOff);
        Assert.Equal(Total(tally.Samples[0]), Total(tally.Samples[2]) + coin.Amount);
    }

    [Fact]
    public void A_saved_world_goes_on_exactly_like_the_one_that_was_not_saved()
    {
        var (world, clock, _) = Create(CirculationRules.Default);
        clock.Run(world, 2 * Month + 5);
        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
        Assert.Equal(world.Cities.Single().Commons!.WareOrders, copy.Cities.Single().Commons!.WareOrders);
        clock.Run(world, Month);
        new WorldClock(clock.Systems, clock.MaxIterationsPerTick).Run(copy, Month);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
    }

    [Fact]
    public void Without_the_rules_nothing_new_is_written_in_the_snapshot()
    {
        var (world, clock, _) = Create(null);
        clock.Run(world, Month + 5);
        string json = WorldSnapshot.Serialize(world);
        foreach (var name in new[] { "\"Circulation\"", "\"InitialCoin\"", "\"Commons\"", "\"GranaryTick\"" }) Assert.DoesNotContain(name, json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{}", null, 200_000, true)]
    [InlineData("{\"Ore\":{\"Deposit\":7},\"HomeWares\":null}", null, 7, false)]
    [InlineData("{\"Ore\":{\"OrePerIron\":0}}", "Circulation.Ore", 0, false)]
    [InlineData("{\"Oro\":{}}", "Circulation", 0, false)]
    public void The_scenario_file_turns_pieces_on_and_off(string block, string? error, long deposit, bool wares)
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["EconomyEnabled"] = true,
            ["FoodResourceId"] = 1,
            ["WaterResourceId"] = 2,
            ["PriceSensitivity"] = 0.2,
            ["CapacityByResourceLocation"] = new Dictionary<string, int> { ["1,1"] = 10 },
            ["SpoilagePerDayByResource"] = new Dictionary<string, double>(),
            ["WageByProfession"] = new Dictionary<string, int> { ["1"] = 90 },
            ["PriceFloor"] = new Dictionary<string, int> { ["1"] = 1 },
            ["PriceCeiling"] = new Dictionary<string, int> { ["1"] = 20 },
            ["DemandBaselinePerNpc"] = new Dictionary<string, double> { ["1"] = 0.5 },
            ["Recipes"] = new Dictionary<string, object>(),
            ["LocationTypeByProfession"] = new Dictionary<string, int> { ["1"] = 1 },
            ["MaxVacanciesByLocationType"] = new Dictionary<string, int> { ["1"] = 5 },
        }))!.AsObject();
        json["Circulation"] = System.Text.Json.Nodes.JsonNode.Parse(block);
        var parsed = LivingWorld.Simulation.Economy.EconomyScenarioLoader.ParseRules(json);
        if (error is not null)
        {
            Assert.False(parsed.IsSuccess);
            Assert.Contains(error, parsed.Error, StringComparison.Ordinal);
            return;
        }
        Assert.True(parsed.IsSuccess, parsed.Error);
        Assert.Equal((deposit, wares), (parsed.Value!.Circulation!.Ore!.Deposit, parsed.Value.Circulation.HomeWares is not null));
    }

    [Theory]
    [InlineData("HomeWares")]
    [InlineData("Ore")]
    [InlineData("CommonFarm")]
    [InlineData("CityPurse")]
    public void A_rule_out_of_its_domain_is_named(string block)
    {
        var bad = block switch
        {
            "HomeWares" => new CirculationRules { HomeWares = new() { WearPerYear = 2 } },
            "Ore" => new CirculationRules { Ore = new() { OrePerIron = 0 } },
            "CommonFarm" => new CirculationRules { CommonFarm = new() { KindShareMax = 1.5 } },
            _ => new CirculationRules { CityPurse = new() { ShareOutPerMonth = -1 } },
        };
        Assert.Equal(block, bad.Invalid());
        Assert.Null(CirculationRules.Default.Invalid());
    }

    /// <summary>#168: um mundo gravado antes da regra (sem os campos novos no JSON) abre com o mesmo hash e segue andando.</summary>
    [Fact]
    public void A_world_saved_before_the_rule_opens_with_the_same_hash()
    {
        var (world, clock, _) = Create(CirculationRules.Default);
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

    private static readonly string[] NewFields = ["Circulation", "InitialCoin", "Commons", "GranaryTick"];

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
