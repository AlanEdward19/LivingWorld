using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Economy.Relief;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Economy;

/// <summary>#191: na carestia o celeiro serve comida a quem não tem, sem deixar estoque em casa de pobre, e o furto de comida procura o que
/// compensa.</summary>
public sealed class DearthKitchenTests
{
    private sealed class NoSink : IWorldEventSink { public void Record(WorldEvent evt) { } }

    /// <summary>A cozinha com meia ração do dia: os números dos testes não dependem do padrão.</summary>
    private static readonly DearthRules HalfRation = DearthRules.Default with { Kitchen = new DearthKitchenRules { ShareOfRation = 0.5 } };

    private static ResourceType Food(WorldState world) => new(world.EconomyRules.FoodResourceId);
    private static long Now(WorldState world) => world.CurrentDate.TotalHours;
    private static long Pantry(WorldState world, Household home) => home.Stock.GetValueOrDefault(Food(world));
    private static long Barns(WorldState world) => world.Workplaces.Sum(w => world.FindCropAt(w.Location)?.Barn ?? 0);
    private static long Seeds(WorldState world) => world.Workplaces.Sum(w => world.FindCropAt(w.Location)?.SeedReserve ?? 0);

    private static void Empty(WorldState world, Household home)
    {
        if (Pantry(world, home) > 0) home.Withdraw(Food(world), Pantry(world, home));
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { } m && m.Wallet.Amount > 0) m.TryDebitWallet(m.Wallet);
    }

    /// <summary>A vila sem comida nas casas, nas bancas e nos bolsos, e um pouco de grão no celeiro (o racionamento aperta).</summary>
    private static (WorldState World, WorldClock Clock, Workplace Farm, CropBatch Field) Dearth(DearthRules? rules, ulong seed = 23, long barn = 20_000)
    {
        var (world, clock) = ScenarioRunner.Create(seed, dearthRules: rules);
        var farm = world.Workplaces.OrderBy(w => w.Id.Value).First(w => w.LocationType.Id == CropSystem.DefaultFarmLocationTypeId);
        world.Invention!.Carried.Clear();
        foreach (var shop in world.Workplaces)
        {
            if (shop.Stock.GetValueOrDefault(Food(world)) is > 0 and var stock) shop.Withdraw(Food(world), stock);
            if (world.FindCropAt(shop.Location) is { } f) f.TakeBarn(f.Barn);
        }
        foreach (var home in world.Households) Empty(world, home);
        var field = world.FindCropAt(farm.Location)!;
        field.StoreBarn(barn);
        return (world, clock, farm, field);
    }

    private static Npc Grown(WorldState world) => world.Npcs.Where(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) is >= 20 and < 50)
        .OrderBy(n => n.Id.Value).First();

    [Fact]
    public void The_hungry_poor_eat_at_the_granary_as_often_as_hunger_calls_and_nothing_is_left_in_the_pantry()
    {
        var (world, _, farm, _) = Dearth(DearthRules.Default);
        Assert.True(DearthKitchen.Open(world, farm, rationing: true, Barns(world), seedMissing: 0, days: 100) > 0);
        var npc = Grown(world);
        var home = world.FindHousehold(npc.Household!.Value)!;
        npc.MoveTo(farm.Location, Now(world));
        long barn = Barns(world);

        for (int meal = 1; meal <= 3; meal++) // uma ração só por dia reprovaria na segunda
        {
            npc.SetHunger(5, Now(world));
            Assert.True(DearthKitchen.TryServe(world, npc, Now(world)), $"refeição {meal}");
            Assert.True(npc.HungerAt(Now(world)) > 30);
        }

        Assert.Equal(0, Pantry(world, home));
        Assert.Equal(barn - world.DearthMeals!.Served - world.DearthMeals.TakenHome, Barns(world));
        Assert.Equal(world.DearthMeals.TakenHome, world.Invention!.CarriedTotal(Food(world).Id));
    }

    [Fact]
    public void The_pot_ends_with_the_budget_of_the_day()
    {
        var (world, _, farm, _) = Dearth(HalfRation, barn: 200);
        long budget = DearthKitchen.Open(world, farm, rationing: true, Barns(world), seedMissing: 0, days: 100);
        Assert.Equal(1, budget); // metade da ração do dia (200 / 100)
        world.CurrentDate = world.CurrentDate.AddHours(HalfRation.Kitchen!.RollHours); // passada a hora do rol, é de quem vier
        var npc = Grown(world);
        npc.MoveTo(farm.Location, Now(world));
        npc.SetHunger(5, Now(world));
        Assert.True(DearthKitchen.TryServe(world, npc, Now(world)));
        npc.SetHunger(5, Now(world));
        Assert.False(DearthKitchen.TryServe(world, npc, Now(world)));
    }

    [Fact]
    public void The_kitchen_weighs_the_seed_still_to_be_sown_and_opens_only_when_the_granary_is_rationing()
    {
        var (world, _, farm, field) = Dearth(HalfRation, barn: 2_000);
        long barn = Barns(world);
        Assert.Equal(0, DearthKitchen.Open(world, farm, rationing: false, barn, 0, 100));
        Assert.Equal(0, DearthKitchen.Open(world, farm, rationing: true, barn, seedMissing: barn, 100));
        Assert.Equal(5, DearthKitchen.Open(world, farm, rationing: true, barn, barn / 2, 100)); // metade do grão é semente por semear
        Assert.Equal(10, DearthKitchen.Open(world, farm, rationing: true, barn, 0, 100));
        long seed = field.SeedReserve;
        var npc = Grown(world);
        npc.MoveTo(farm.Location, Now(world));
        npc.SetHunger(5, Now(world));
        DearthKitchen.TryServe(world, npc, Now(world));
        Assert.Equal(seed, field.SeedReserve);
    }

    /// <summary>#192: com o campo semeado, a semente que sobrou entra na ração. Trancada até o outono, a vila de quarenta morria toda com 1.700 grãos ao lado.
    /// Enquanto se semeia, ou sem a cozinha, ela fica guardada.</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void Seed_left_after_the_sowing_feeds_the_village_in_a_dearth(bool kitchen, bool sown, bool eaten)
    {
        var (world, clock, _, field) = Dearth(kitchen ? DearthRules.Default : new DearthRules(), barn: 1_000);
        while (world.AgricultureRules.IsSowingMonth(world.SeasonDate().Month)) world.CurrentDate = world.CurrentDate.AddHours(24);
        if (field.Status != CropStatus.Growing) field.StartSeason();
        if (sown) field.Sow(1_000, 1_000_000);
        else field.LayFallow();
        field.TakeSeed(field.SeedReserve);
        field.StoreSeed(5_000);
        clock.Run(world, 2 * 24);
        Assert.Equal(eaten, field.SeedReserve == 0);
        Assert.Equal(eaten, Barns(world) > 5_000);
    }

    /// <summary>#1206: na carestia a semeadura deixa na mesa o que leva a cidade até a ceifa. Sem isso levava o último grão, e a vila de 22 morria em dois meses.</summary>
    [Theory]
    [InlineData(true, 6_000, true)]
    [InlineData(false, 6_000, false)]
    public void The_sowing_leaves_on_the_table_the_grain_that_reaches_the_harvest(bool kitchen, long barn, bool kept)
    {
        var (world, clock, farm, field) = Dearth(kitchen ? DearthRules.Default : new DearthRules(), barn: 200_000);
        clock.Run(world, 10 * 24); // a fazenda toma as mãos dela
        int month = world.SeasonDate().Month, months = world.Calendar.MonthsPerYear;
        world.AgricultureRules = world.AgricultureRules with { SowStartMonth = month, SowEndMonth = (month + 1) % months }; // semeia-se agora
        foreach (var w in world.Workplaces)
            if (world.FindCropAt(w.Location) is { } f) { f.TakeSeed(f.SeedReserve); f.TakeBarn(f.Barn); }
        field.StoreBarn(barn);
        field.LayFallow();
        field.StartSeason();
        long fast = (long)(world.AliveNpcIndex.Alive.Count(n => n.City == farm.City) * new DearthKitchenRules().FastMeals);
        clock.Run(world, 20 * 24);
        string told = $"semeou {field.LastSeedSown}, sobraram {Barns(world)}, a mesa de um dia é {fast}, {farm.Employees.Count} mãos";
        Assert.True(field.LastSeedSown > 0, told);
        Assert.True(kept == Barns(world) > fast * 60, told);
    }

    /// <summary>#1206: colhido o campo e vazio o celeiro, a fome come da semente até a parte da mesa, e o resto vai para a terra. Trancada, a vila de 32 morreu
    /// inteira ao lado de quatro mil grãos.</summary>
    [Theory]
    [InlineData(true, null, true)]
    [InlineData(true, 0.0, false)] // primeiro a semente toda, por dado do cenário
    [InlineData(false, null, false)]
    public void Before_the_sowing_the_empty_table_eats_part_of_the_seed(bool kitchen, double? share, bool eats)
    {
        var rules = kitchen ? DearthRules.Default with { Kitchen = new DearthKitchenRules { TableShareOfReaping = share } } : new DearthRules();
        var (world, clock, _, field) = Dearth(rules, barn: 0);
        while (world.AgricultureRules.IsSowingMonth(world.SeasonDate().Month)) world.CurrentDate = world.CurrentDate.AddHours(24);
        field.LayFallow();
        field.TakeSeed(field.SeedReserve);
        field.StoreSeed(5_000);
        clock.Run(world, 2 * 24);
        Assert.Equal(eats, Barns(world) > 1_000);
        Assert.True(field.SeedReserve >= 2_400, $"{field.SeedReserve}"); // a outra metade é da terra
    }

    /// <summary>#1206: em ano normal o que sobra de semear passa muito da parte da mesa: com e sem ela, o mesmo grão, a mesma gente e o mesmo dinheiro.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void In_a_normal_year_the_part_of_the_table_changes_nothing(ulong seed)
    {
        string Lived(double? fast)
        {
            var (world, clock) = ScenarioRunner.Create(seed, dearthRules: DearthRules.Default with { Kitchen = new DearthKitchenRules { FastMealsPerMouth = fast } });
            var told = new List<string>();
            for (int month = 0; month < 2 * world.Calendar.MonthsPerYear; month++)
            {
                clock.Run(world, world.Calendar.HoursPerMonth);
                told.Add($"{world.AliveNpcIndex.Alive.Count} {Barns(world)} {Seeds(world)} {world.Workplaces.Sum(w => world.FindCropAt(w.Location)?.LastSeedSown ?? 0)} {world.AliveNpcIndex.Alive.Sum(n => n.Wallet.Amount)}");
            }
            Assert.Contains(told, t => t.Split(' ')[3] != "0"); // semeou-se no caminho
            return string.Join('\n', told);
        }
        Assert.Equal(Lived(0), Lived(null));
    }

    [Fact]
    public void Who_has_food_at_home_is_not_served()
    {
        var (world, _, farm, _) = Dearth(DearthRules.Default);
        DearthKitchen.Open(world, farm, rationing: true, Barns(world), 0, 100);
        var npc = Grown(world);
        world.FindHousehold(npc.Household!.Value)!.Deposit(Food(world), 5);
        npc.MoveTo(farm.Location, Now(world));
        npc.SetHunger(5, Now(world));
        Assert.Null(DearthKitchen.Calls(world, npc, Now(world)));
        Assert.False(DearthKitchen.TryServe(world, npc, Now(world)));
    }

    /// <summary>Quantas refeições do celeiro e quanta fome crítica a vila teve em alguns dias de carestia; confere o grão e a semente.</summary>
    private static (long Meals, long Critical, long SeedsLost) FewDays(ulong seed, bool on)
    {
        var (world, clock, _, _) = Dearth(on ? DearthRules.Default : new DearthRules(), seed);
        long seeds = Seeds(world), critical = 0;
        for (int h = 0; h < 5 * 24; h++)
        {
            clock.Run(world, 1);
            foreach (var n in world.AliveNpcIndex.Alive) if (n.HungerAt(Now(world)) < 20) critical++;
        }
        return (world.DearthMeals?.Served ?? 0, critical, seeds - Seeds(world));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void In_the_running_village_the_poor_walk_to_the_granary_and_go_less_hungry()
    {
        var seeds = Enumerable.Range(1, 10).Select(i => (ulong)i).ToArray();
        var on = seeds.Select(s => FewDays(s, true)).ToList();
        var off = seeds.Select(s => FewDays(s, false)).ToList();
        Assert.All(on, r => Assert.True(r.Meals > 0));
        Assert.All(off, r => Assert.Equal(0, r.Meals));
        Assert.True(on.Sum(r => r.Critical) < off.Sum(r => r.Critical), $"{on.Sum(r => r.Critical)} contra {off.Sum(r => r.Critical)}");
        Assert.Equal(off.Sum(r => r.SeedsLost), on.Sum(r => r.SeedsLost));
    }

    [Theory]
    [InlineData(40_000, 0.5, 80, 80)] // grão em pé para a semente e para a mesa: come-se do que se ceifa
    [InlineData(6_000, 0.5, 80, 40)] // o que está em pé mal dá a semente: metade do corte do dia é de quem não tem o que comer (#1197)
    [InlineData(6_000, 0, 80, 0)] // sem a regra, a semente toda vem primeiro, e a vila morria no meio da ceifa
    [InlineData(40_000, 0.5, 100_000, 250)] // nos dois, no máximo a comida de um dia
    [InlineData(6_000, 0.5, 100_000, 250)]
    public void At_the_harvest_the_hungry_eat_of_what_they_reap_and_the_seed_takes_the_rest(long standing, double share, long reaped, long expected)
    {
        var rules = DearthRules.Default with { Kitchen = new DearthKitchenRules { TableShareOfReaping = share } };
        var (world, _, farm, field) = Dearth(rules, barn: 0);
        long residents = world.AliveNpcIndex.Alive.Count(n => n.City == farm.City);
        long kept = DearthKitchen.FromTheReaping(world, farm, Ripe(field, standing), reaped, seedMissing: 10_000, residents, harvestDays: 40);
        Assert.Equal(100, residents); // 100 bocas × 2 refeições ÷ 0,8 = 250 por dia
        Assert.Equal(expected, kept);
        Assert.Equal(expected != 0, DearthKitchen.ServesTheReaping(world, farm, field, 10_000, residents, 40));
        Assert.Equal(0, DearthKitchen.FromTheReaping(world, farm, field, reaped: 1_000, seedMissing: 0, residents, harvestDays: 40)); // sem semente a guardar nada muda
        field.StoreBarn(10_000);
        Assert.Equal(0, DearthKitchen.FromTheReaping(world, farm, field, reaped: 1_000, seedMissing: 10_000, residents, harvestDays: 40)); // já há comida do dia
    }

    /// <summary>#1197: a mesa é da cidade. Com o celeiro da fazenda vizinha cheio, esta não separa outra comida do dia do que ceifa.</summary>
    [Theory]
    [InlineData(0, 250, true)]
    [InlineData(100, 150, true)]
    [InlineData(250, 0, true)] // a comida do dia já está no celeiro ao lado: serve-se inteira hoje, sem esticar até a colheita
    [InlineData(400, 0, false)] // há mais que a do dia: volta a ração
    public void At_the_harvest_the_farms_of_a_city_set_one_table(long nextDoor, long expected, bool serves)
    {
        var (world, _) = LivingWorld.Tests.Shared.Cities.MenuWorlds.Load("cidade-media", 4);
        var farms = world.Workplaces.Where(w => w.LocationType.Id == CropSystem.DefaultFarmLocationTypeId).ToList();
        foreach (var w in farms) world.FindCropAt(w.Location)!.TakeBarn(long.MaxValue);
        foreach (var home in world.Households) Empty(world, home);
        world.Invention?.Carried.Clear();
        long residents = world.AliveNpcIndex.Alive.Count(n => n.City == farms[0].City);
        long scale = residents * 10 / 4; // a comida de um dia: bocas × 2 ÷ 0,8
        world.FindCropAt(farms[1].Location)!.StoreBarn(nextDoor * scale / 250);
        long kept = DearthKitchen.FromTheReaping(world, farms[0], Ripe(world.FindCropAt(farms[0].Location)!, 6_000), 100_000, 10_000, residents, 40);
        Assert.InRange(kept, expected * scale / 250 - 1, expected * scale / 250 + 1);
        Assert.Equal(serves, DearthKitchen.ServesTheReaping(world, farms[0], world.FindCropAt(farms[0].Location)!, 10_000, residents, 40));
    }

    /// <summary>#1197: as três fazendas da cidade média soltavam, cada uma, a ração da cidade inteira.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Farms_of_one_city_share_one_ration_of_the_day(bool on)
    {
        var (world, clock) = LivingWorld.Tests.Shared.Cities.MenuWorlds.Load("cidade-media", 4, root => { if (!on) root.Remove("Dearth"); });
        var farms = world.Workplaces.Where(w => w.LocationType.Id == CropSystem.DefaultFarmLocationTypeId).ToList();
        Assert.True(farms.Count(f => f.City == farms[0].City) == 3);
        foreach (var farm in farms)
        {
            if (farm.Stock.GetValueOrDefault(Food(world)) is > 0 and var stock) farm.Withdraw(Food(world), stock);
            var field = world.FindCropAt(farm.Location)!;
            field.TakeBarn(field.Barn);
            field.StoreBarn(3_000);
        }
        long ration = Barns(world) / CropSystem.DaysToNextHarvest(world, world.AgricultureRules, world.FindCropAt(farms[0].Location)!);
        clock.Run(world, 2); // o mundo abre às 9 h, e a venda enche às 10 h
        long released = farms.Sum(f => f.Stock.GetValueOrDefault(Food(world)));
        if (on) Assert.InRange(released, 1, ration + farms.Count);
        else Assert.True(released > 2 * ration, $"{released} com ração {ration}"); // a conta de antes, sem a cozinha no dado
    }

    private static CropBatch Ripe(CropBatch field, long standing)
    {
        field.StartSeason();
        field.Sow(standing, standing * 1000);
        field.Ripen(0, standing);
        return field;
    }

    /// <summary>Quem passou mais de cinco dias seguidos com a fome em zero, com grão para uma refeição a cada poucos dias por boca.</summary>
    private static int LongFasts(ulong seed, bool on)
    {
        var (world, clock, _, _) = Dearth(on ? DearthRules.Default : new DearthRules(), seed, barn: 5_000);
        clock.Run(world, 12 * 24);
        int days = 5 * 24;
        return world.Npcs.Count(n => n.HungerZeroSinceTick is { } since && (n.IsAlive ? Now(world) - since : days) >= days);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void With_a_short_pot_the_turn_goes_round_and_far_fewer_go_days_on_end_without_a_meal()
    {
        var seeds = Enumerable.Range(1, 10).Select(i => (ulong)i).ToArray();
        int on = seeds.Sum(s => LongFasts(s, true)), off = seeds.Sum(s => LongFasts(s, false));
        Assert.True(on * 2 < off, $"{on} contra {off}");
    }

    // ---- o furto que compensa ----

    private static (WorldState World, Npc Thief, Household Near, Household Far) Thieves(DearthRules? rules, long near, long far, long barn = 0)
    {
        var (world, _, _, _) = Dearth(rules, barn: barn);
        var thief = Grown(world);
        var from = world.FindHousehold(thief.Household!.Value)!.Location;
        var others = world.Households.Where(h => h.Id != thief.Household && !h.IsEmpty && h.City == thief.City)
            .OrderBy(h => Math.Abs(h.Location.X - from.X) + Math.Abs(h.Location.Y - from.Y)).ThenBy(h => h.Id.Value).ToList();
        if (near > 0) others[0].Deposit(Food(world), near);
        if (far > 0) others[^1].Deposit(Food(world), far);
        return (world, thief, others[0], others[^1]);
    }

    private static TheftTarget? Target(WorldState world, Npc thief) => Theft.FindTarget(world, thief, TheftMotive.Hunger, foodOnly: true);

    [Fact]
    public void The_house_as_poor_as_the_thief_is_no_target_and_the_one_with_plenty_is()
    {
        var (world, thief, _, far) = Thieves(DearthRules.Default, near: 2, far: 500);
        Assert.Equal(far.Id, Target(world, thief)!.Value.House!.Id);

        var (poor, hungry, _, _) = Thieves(DearthRules.Default, near: 2, far: 0);
        Assert.Null(Target(poor, hungry));

        var (before, old, near, _) = Thieves(new DearthRules(), near: 2, far: 500); // sem a regra, o socorrido mais perto era o alvo
        Assert.Equal(near.Id, Target(before, old)!.Value.House!.Id);
    }

    [Fact]
    public void The_thief_reaches_the_food_the_kitchen_put_out_today_and_never_the_grain_kept_for_the_harvest()
    {
        var (closed, idle, _, _) = Thieves(HalfRation, near: 2, far: 0, barn: 1_000);
        Assert.Null(Target(closed, idle)); // celeiro cheio e trancado, sem cozinha: nada a levar

        var (world, thief, _, _) = Thieves(HalfRation, near: 2, far: 0, barn: 1_000);
        long out_ = OpenKitchen(world);
        var target = Target(world, thief)!.Value;
        Assert.Equal(TheftTargetKind.Barn, target.Kind);
        Assert.Equal(DearthRules.Default.Theft!.GranaryReach, target.Units); // um prato por vez, não a panela do dia
        var home = world.FindHousehold(thief.Household!.Value)!;
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new NoSink());
        for (ulong i = 0; i < 200; i++) Theft.Commit(world, ctx, thief, TheftMotive.Hunger, target, new WorldRng(i));
        Assert.Equal(out_, Pantry(world, home)); // duzentas tentativas levam só o do dia
        Assert.Equal(1_000 - out_, Barns(world));
        Assert.Null(Target(world, thief));
    }

    /// <summary>#164 com a #191: o ladrão vai a pé até a cozinha e leva o prato quando chega; quem chega com a panela vazia não leva nada.</summary>
    [Fact]
    public void The_thief_walks_to_the_kitchen_and_finds_there_only_what_is_still_out()
    {
        var (world, thief, _, _) = Thieves(HalfRation, near: 2, far: 0, barn: 1_000);
        long out_ = OpenKitchen(world);
        var home = world.FindHousehold(thief.Household!.Value)!;
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new NoSink());
        var target = Target(world, thief)!.Value;
        var farm = target.Where;
        Assert.Equal(TheftTargetKind.Barn, target.Kind);
        for (ulong i = 0; i < 200; i++)
        {
            thief.SetCurrentAction(ActionType.Idle, Now(world));
            thief.MoveTo(new CellCoord(farm.X + 3, farm.Y), Now(world));
            Assert.True(TheftTrip.Go(world, ctx, thief, TheftMotive.Hunger, target, new WorldRng(i)));
            var errand = world.Crime!.ErrandOf(thief.Id.Value)!;
            long before = Barns(world);
            Assert.Equal(ActionType.Travel, thief.CurrentAction);
            Errands.OnEvent(world, ctx, thief, $"{errand.DepartMs}", new WorldRng(i));
            Assert.Null(world.Crime.ErrandOf(thief.Id.Value));
            Assert.InRange(before - Barns(world), 0, target.Units);
        }
        Assert.Equal(out_, Pantry(world, home));
        Assert.Equal(1_000 - out_, Barns(world));
    }

    private static long OpenKitchen(WorldState world)
    {
        var farm = world.Workplaces.OrderBy(w => w.Id.Value).First(w => w.LocationType.Id == CropSystem.DefaultFarmLocationTypeId);
        long budget = DearthKitchen.Open(world, farm, rationing: true, Barns(world), seedMissing: 0, days: 50);
        Assert.Equal(10, budget);
        world.CurrentDate = world.CurrentDate.AddHours(HalfRation.Kitchen!.RollHours); // o que sobra depois do rol fica ao alcance
        return budget;
    }

    [Fact]
    public void A_house_fed_by_the_granary_is_remembered_for_the_days_of_the_rule()
    {
        var (world, _, farm, _) = Dearth(DearthRules.Default);
        DearthKitchen.Open(world, farm, rationing: true, Barns(world), 0, 100);
        var npc = Grown(world);
        var home = world.FindHousehold(npc.Household!.Value)!;
        npc.MoveTo(farm.Location, Now(world));
        npc.SetHunger(5, Now(world));
        Assert.False(DearthKitchen.RelievedLately(world, home, Now(world)));
        DearthKitchen.TryServe(world, npc, Now(world));
        Assert.True(DearthKitchen.RelievedLately(world, home, Now(world) + 29 * 24));
        Assert.False(DearthKitchen.RelievedLately(world, home, Now(world) + 31 * 24));
    }

    /// <summary>O caso que nasce do furto visto contra uma casa que comeu (ou não) do socorro: o valor julgado e a mágoa da vítima.</summary>
    private static (long Judged, bool Grudge) RobAHouse(bool relieved)
    {
        for (ulong s = 0; s < 200; s++)
        {
            var (world, thief, _, far) = Thieves(DearthRules.Default, near: 0, far: 500);
            if (relieved) world.DearthBook.Remember(far.Id.Value, Now(world));
            foreach (var id in far.Members) world.FindNpc(id)!.MoveTo(far.Location, Now(world));
            var ctx = new TickContext(world, world.Rng, world.Scheduler, new NoSink());
            Theft.Commit(world, ctx, thief, TheftMotive.Hunger, Target(world, thief)!.Value, new WorldRng(s));
            if (world.Crime!.Cases is [{ Accused: var accused } seen] && accused == thief.Id.Value)
                return (seen.Value, world.Crime.GrudgeOf(far.Head.Value, thief.Id.Value) is not null);
        }
        throw new InvalidOperationException("ninguém viu o furto em 200 sorteios");
    }

    [Fact]
    public void Robbing_a_house_just_relieved_is_judged_heavier_and_leaves_a_grudge()
    {
        var relieved = RobAHouse(relieved: true);
        var common = RobAHouse(relieved: false);
        Assert.Equal((long)Math.Ceiling(common.Judged * DearthRules.Default.Theft!.ReliefTheftGravity), relieved.Judged);
        Assert.True(relieved.Grudge);
        Assert.False(common.Grudge);
    }

    [Fact]
    public void The_chronicle_says_the_grain_left_the_granary()
    {
        var (world, thief, _, _) = Thieves(HalfRation, near: 2, far: 0, barn: 1_000);
        OpenKitchen(world);
        var sink = new Kept();
        Theft.Commit(world, new TickContext(world, world.Rng, world.Scheduler, sink), thief, TheftMotive.Hunger, Target(world, thief)!.Value, new WorldRng(1));
        Assert.Contains(sink.Events, e => e.Payload.Contains("|celeiro|", StringComparison.Ordinal));
    }

    private sealed class Kept : IWorldEventSink
    {
        public readonly List<WorldEvent> Events = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    // ---- bloco do cenário, snapshot e hash ----

    [Fact]
    public void Without_the_rule_the_world_stores_nothing_and_with_it_the_snapshot_returns_the_same_world()
    {
        var (off, _) = ScenarioRunner.Create(3);
        off.UseDearth(null);
        Assert.DoesNotContain("\"DearthRules\"", WorldSnapshot.Serialize(off));
        Assert.DoesNotContain("\"Dearth\"", WorldSnapshot.Serialize(off));
        var (empty, _) = ScenarioRunner.Create(3, dearthRules: new DearthRules());
        Assert.Equal(WorldSnapshot.CanonicalHash(off), WorldSnapshot.CanonicalHash(empty));
        // o hash volátil também é o de antes: nada do socorro existe num mundo sem ele (um contador zerado já mudava o hash)
        Assert.All(typeof(WorldState).GetProperties().Where(p => p.Name.StartsWith("Dearth", StringComparison.Ordinal)), p => Assert.Null(p.GetValue(empty)));

        var (world, clock, _, _) = Dearth(DearthRules.Default);
        clock.Run(world, 30);
        Assert.NotNull(world.Dearth);
        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
        Assert.Equal(world.Dearth!.Kitchens, copy.Dearth!.Kitchens);
    }

    [Theory]
    [InlineData("""{"Dearth":{"Kitchen":{"ShareOfRation":2}}}""", "ShareOfRation")]
    [InlineData("""{"Dearth":{"Kitchen":{"MaxWalkHours":0}}}""", "MaxWalkHours")]
    [InlineData("""{"Dearth":{"Theft":{"WorthDays":-1}}}""", "WorthDays")]
    [InlineData("""{"Dearth":{"Theft":{"ReliefTheftGravity":0}}}""", "ReliefTheftGravity")]
    [InlineData("""{"Dearth":{"Soup":{}}}""", "Soup")]
    public void The_scenario_block_names_the_wrong_field(string json, string field)
    {
        var read = DearthScenarioBlock.Read(json);
        Assert.False(read.IsSuccess);
        Assert.Contains(field, read.Error);
    }

    [Fact]
    public void The_scenario_block_is_optional_and_its_parts_too()
    {
        Assert.Null(DearthScenarioBlock.Read("{}").Value);
        var part = DearthScenarioBlock.Read("""{"Dearth":{"Kitchen":{}}}""").Value!;
        Assert.Equal(new DearthKitchenRules(), part.Kitchen);
        Assert.Null(part.Theft);
    }

    /// <summary>#191: o mundo gravado antes da regra (sem os campos no JSON) abre sem ela e com o hash de quando foi gravado.</summary>
    [Fact]
    public void A_world_saved_before_the_rule_reopens_without_it_and_keeps_its_hash()
    {
        var (world, _, farm, _) = Dearth(DearthRules.Default);
        Assert.True(DearthKitchen.Open(world, farm, rationing: true, Barns(world), 0, 100) > 0);
        var saved = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
        Assert.True(saved.Remove("DearthRules") && saved.Remove("Dearth"), "o mundo de hoje grava a regra e a cozinha aberta");
        world.UseDearth(null);

        var reopened = WorldSnapshot.Deserialize(saved.ToJsonString());

        Assert.Null(reopened.DearthRules);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
    }
}
