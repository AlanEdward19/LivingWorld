using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#205: a obra com trabalho de verdade: corta-se com ferramenta da casa, emprestada ou comprada, que se gasta; a prática rende; a
/// ajuda é um favor que se devolve; a vez na fila sai do estado; a lama e o tráfego pesam no calçamento.</summary>
public class WorksLabourTests
{
    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static readonly ResourceType Tool = new(4);

    private static (WorldState World, WorldClock Clock, Sink Sink) Village(ulong seed = 1, Func<StreetRules, StreetRules>? streets = null, string period = "vila-pequena")
    {
        var (world, clock) = MenuWorlds.Load(period, seed, streets: streets);
        var sink = new Sink();
        return (world, new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink), sink);
    }

    private static TickContext Ctx(WorldState world, Sink? sink = null) => new(world, world.Rng, world.Scheduler, sink);

    private static bool Adult(WorldState world, Npc npc) => world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Adult;

    private static List<Household> Homes(WorldState world) =>
        world.Households.Where(h => !h.IsEmpty && h.Members.Any(m => world.FindNpc(m) is { IsAlive: true } n && Adult(world, n))).OrderBy(h => h.Id.Value).ToList();

    private static Npc AdultOf(WorldState world, Household home) =>
        home.Members.OrderBy(m => m.Value).Select(m => world.FindNpc(m)!).First(n => n.IsAlive && Adult(world, n));

    private static BuildWork Work(WorldState world, Household home)
    {
        var work = new BuildWork
        {
            Id = 9000 + home.Id.Value,
            City = home.City.Value,
            Kind = BuildKind.House,
            Household = home.Id.Value,
            Owner = AdultOf(world, home).Id.Value,
            X = home.Location.X,
            Y = home.Location.Y,
            HoursTotal = 400,
            HoursLeft = 400,
            StartTick = world.CurrentDate.TotalHours,
            LastProgressTick = world.CurrentDate.TotalHours,
        };
        world.Ground!.Builds.Add(work);
        return work;
    }

    private static void StripTools(WorldState world)
    {
        foreach (var h in world.Households) if (h.Stock.GetValueOrDefault(Tool) is > 0 and var n) h.Withdraw(Tool, n);
        foreach (var w in world.Workplaces) if (w.Stock.GetValueOrDefault(Tool) is > 0 and var n) w.Withdraw(Tool, n);
    }

    private static CellCoord TreeNear(WorldState world, CellCoord at) => PlayerNature.NearestLive(world, at, 40) ?? throw new InvalidOperationException("sem árvore");

    // ---------------------------------------------------------------- a ferramenta

    [Fact]
    public void Felling_takes_longer_without_a_tool_and_less_with_practice_and_a_strong_body()
    {
        var (world, clock, _) = Village();
        clock.Run(world, 24);
        var npc = AdultOf(world, Homes(world)[0]);
        var tree = TreeNear(world, npc.CurrentLocation);
        double tooled = Felling.Factor(world, npc, tree, true), bare = Felling.Factor(world, npc, tree, false);
        Assert.Equal(world.StreetRules.Felling!.UntooledFactor, bare / tooled, 6);
        npc.GainSkill(new SkillType(world.StreetRules.WorkSkillId!.Value), 100, 100);
        Assert.Equal(1 - world.StreetRules.Felling.SkillSpan, Felling.Factor(world, npc, tree, true) / tooled, 6);
        var trees = Enumerable.Range(0, 60).SelectMany(x => Enumerable.Range(0, 60).Select(y => new CellCoord(x, y)))
            .Where(c => PlayerNature.TreeAt(world, c) is not null).Select(c => Felling.WoodFactor(world, world.StreetRules.Felling, c)).Distinct().ToList();
        Assert.True(trees.Count >= 3, "espécie e porte não mudam o corte");
    }

    [Fact]
    public void The_tool_is_the_own_one_then_a_borrowed_one_then_a_bought_one_and_never_the_same_piece_twice()
    {
        var (world, clock, sink) = Village();
        clock.Run(world, 24);
        StripTools(world);
        var homes = Homes(world);
        var (host, helperHome) = (homes[0], homes[1]);
        var work = Work(world, host);
        var npc = AdultOf(world, helperHome);
        work.Helpers.Add(npc.Id.Value);

        world.RemoveRelationshipsOf(npc.Id);
        Assert.Null(Felling.Find(world, work, npc)); // ninguém tem
        host.Deposit(Tool, 1);
        Assert.Equal(host.Id.Value, Felling.Find(world, work, npc)!.Value.Home); // a de quem encomenda, no caminho
        Assert.True(Felling.Find(world, work, npc)!.Value.Detour);
        work.Hauls.Add(new HaulTrip { Npc = 1, ToolHome = host.Id.Value, Source = "natureza" });
        Assert.Null(Felling.Find(world, work, npc)); // já está na mão de outro
        helperHome.Deposit(Tool, 1);
        Assert.Equal((helperHome.Id.Value, false), (Felling.Find(world, work, npc)!.Value.Home, Felling.Find(world, work, npc)!.Value.Detour)); // a dele
    }

    [Fact]
    public void A_tool_is_bought_with_real_coin_from_whoever_sells_it_and_becomes_the_houses()
    {
        var (world, clock, sink) = Village();
        clock.Run(world, 24);
        StripTools(world);
        var host = Homes(world)[0];
        var work = Work(world, host);
        var npc = AdultOf(world, host);
        world.RemoveRelationshipsOf(npc.Id);
        npc.Fire();
        var shop = world.Workplaces.First(w => w.City == host.City && !w.Closed);
        shop.Deposit(Tool, 1, world.EconomyRules);
        shop.SetPrice(Tool, 5);
        npc.CreditWallet(new Money(500));
        long before = Coins(world);
        long till = shop.Treasury.Amount;
        var trip = new HaulTrip { Npc = npc.Id.Value, Source = "natureza", Units = 2, X = 0, Y = 0 };
        Felling.Equip(world, work, trip, npc);
        Assert.True(trip.ToolBuy);
        npc.MoveTo(shop.Location, world.CurrentDate.TotalHours);
        Assert.True(Felling.Collect(world, Ctx(world, sink), world.FindActiveCity(host.City)!, work, trip, npc));
        Assert.Equal(1, host.Stock.GetValueOrDefault(Tool));
        Assert.Equal(till + 5, shop.Treasury.Amount);
        Assert.Equal(before, Coins(world));
        Assert.True(Felling.HasTool(trip));
    }

    /// <summary>Quem já está na loja quando a viagem começa também paga: na hora seguinte a peça é da casa, não um corte com ferramenta que ninguém comprou.</summary>
    [Fact]
    public void Who_starts_the_trip_already_at_the_shop_still_pays_for_the_tool()
    {
        var (world, clock, sink) = Village();
        clock.Run(world, 24);
        StripTools(world);
        var host = Homes(world)[0];
        var work = Work(world, host);
        var npc = AdultOf(world, host);
        world.RemoveRelationshipsOf(npc.Id);
        npc.Fire();
        var shop = world.Workplaces.First(w => w.City == host.City && !w.Closed);
        shop.Deposit(Tool, 1, world.EconomyRules);
        shop.SetPrice(Tool, 5);
        npc.CreditWallet(new Money(500));
        long till = shop.Treasury.Amount;
        npc.MoveTo(shop.Location, world.CurrentDate.TotalHours);
        var tree = TreeNear(world, host.Location);
        var trip = new HaulTrip { Npc = npc.Id.Value, Source = "natureza", Units = 2, X = tree.X, Y = tree.Y };
        Felling.Equip(world, work, trip, npc);
        Assert.True(trip.ToolBuy);
        Assert.Equal((shop.Location.X, shop.Location.Y), (trip.ToolX, trip.ToolY)); // a viagem passa pela coleta
        Assert.True(Felling.Collect(world, Ctx(world, sink), world.FindActiveCity(host.City)!, work, trip, npc));
        Assert.Equal((1, till + 5), (host.Stock.GetValueOrDefault(Tool), shop.Treasury.Amount));
        Assert.True(Felling.HasTool(trip));
        Assert.Null(trip.ToolX);
    }

    [Fact]
    public void The_treasury_buys_the_tool_of_a_work_of_the_city_and_who_cuts_keeps_it()
    {
        var (world, clock, sink) = Village();
        clock.Run(world, 24);
        StripTools(world);
        var home = Homes(world)[0];
        var work = Work(world, home);
        (work.Household, work.Owner) = (BuildWork.CityPays, BuildWork.CityPays);
        var npc = AdultOf(world, home);
        world.RemoveRelationshipsOf(npc.Id);
        npc.Fire();
        var shop = world.Workplaces.First(w => w.City == home.City && !w.Closed);
        shop.Deposit(Tool, 1, world.EconomyRules);
        shop.SetPrice(Tool, 5);
        var city = world.FindActiveCity(home.City)!;
        city.CreditTreasury(new Money(50));
        long before = Coins(world), chest = city.Treasury.Amount;
        var trip = new HaulTrip { Npc = npc.Id.Value, Source = "natureza", Units = 2, X = 0, Y = 0 };
        Felling.Equip(world, work, trip, npc);
        npc.MoveTo(shop.Location, world.CurrentDate.TotalHours);
        Assert.True(Felling.Collect(world, Ctx(world, sink), city, work, trip, npc));
        Assert.Equal((home.Id.Value, false, 1L), (trip.ToolHome!.Value, work.ToolShort, home.Stock.GetValueOrDefault(Tool)));
        Assert.Equal((before, chest - 5), (Coins(world), city.Treasury.Amount));
    }

    /// <summary>Quem escolhe a árvore pesa a caminhada e o corte: a primeira que aparece, se é nova, dá trabalho demais para a madeira que tem.</summary>
    [Fact]
    public void The_crew_walks_past_a_sapling_to_a_grown_tree()
    {
        var (world, clock, _) = Village();
        clock.Run(world, 24);
        var ground = world.StreetRules.Felling!;
        int better = 0, branches = 0;
        foreach (var home in Homes(world))
        {
            var site = home.Location;
            var near = WorkHaul.LiveTrees(world, site, 32);
            if (near.Count == 0) continue;
            var chosen = WorkHaul.WoodsFor(world, world.FindActiveCity(home.City)!, site, new ResourceType(1), felling: true);
            Assert.Equal(near.Min(t => Felling.LoadHours(world, site, t)), Felling.LoadHours(world, site, chosen));
            if (Felling.WoodFactor(world, ground, chosen) < Felling.WoodFactor(world, ground, near[0])) better++;
            // quem só colhe um galho para a bancada (#196) não anda até a mata grande
            if (WorkHaul.LiveTrees(world, site, 12, first: true) is [var nearest])
            {
                Assert.Equal(nearest, WorkHaul.WoodsFor(world, world.FindActiveCity(home.City)!, site, new ResourceType(1)));
                if (nearest != chosen) branches++;
            }
        }
        Assert.True(better > 0, "a primeira árvore era sempre a melhor");
        Assert.True(branches > 0, "o galho e a obra vinham sempre da mesma árvore");
    }

    /// <summary>A prática de obra (#169) e o ofício que nasce dela (#96) são a mesma coisa: contam uma vez, no rendimento e no jornal.</summary>
    [Fact]
    public void Practice_and_the_trade_born_of_it_count_once()
    {
        var (world, clock, _) = Village();
        clock.Run(world, 24);
        var npc = AdultOf(world, Homes(world)[0]);
        Assert.Equal(1, LivingWorld.Simulation.Cities.Streets.SiteWork.CraftOf(world, npc));
        npc.GainSkill(new SkillType(world.StreetRules.WorkSkillId!.Value), 100, 100);
        double practised = LivingWorld.Simulation.Cities.Streets.SiteWork.CraftOf(world, npc);
        Assert.Equal(1 + world.StreetRules.WorkSkillGain!.Value, practised, 9);

        var trade = new LivingWorld.Domain.Population.Trades.EmergentTrade
        {
            Key = LivingWorld.Domain.Population.Trades.EmergentTrade.ActivityKey(LivingWorld.Domain.Population.Trades.TradeActivity.SiteWork),
            Activity = LivingWorld.Domain.Population.Trades.TradeActivity.SiteWork,
            ProfessionId = 7001,
            SkillId = 7002,
            City = npc.City,
        };
        world.UseTrades(null, new LivingWorld.Domain.Population.Trades.EmergentTradeRules());
        world.TradesToWrite().Trades.Add(trade);
        npc.GainSkill(new SkillType(trade.SkillId), 100, 100);
        double born = LivingWorld.Simulation.Population.Trades.TradeWork.Output(world, npc, LivingWorld.Domain.Population.Trades.TradeActivity.SiteWork);
        Assert.True(born > 1);
        Assert.Equal(Math.Max(practised, born), LivingWorld.Simulation.Cities.Streets.SiteWork.CraftOf(world, npc), 9);
    }

    private static long Coins(WorldState world) => world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.Cities.Sum(c => c.Treasury.Amount);

    [Fact]
    public void Cutting_wears_the_tool_out_and_the_need_reaches_the_smiths_order_book()
    {
        var (world, clock, _) = Village();
        clock.Run(world, 24);
        StripTools(world);
        var home = Homes(world)[0];
        home.Deposit(Tool, 1);
        double yearHours = (double)world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear * world.StreetRules.CrewHoursPerDay;
        int hours = 0;
        while (!Felling.Wear(world, home.Id.Value, -1, 1)) Assert.True(++hours < yearHours, "não gasta");
        Assert.InRange(hours, yearHours / 2 - 2, yearHours / 2 + 2); // duas por ano de trabalho, como no campo
        Assert.Equal(0, home.Stock.GetValueOrDefault(Tool));
        var work = Work(world, home);
        long before = LivingWorld.Simulation.Economy.Production.ToolMechanic.OrderBook(world, home.City, Tool.Id);
        var npc = AdultOf(world, home);
        world.RemoveRelationshipsOf(npc.Id);
        npc.Fire();
        Felling.Equip(world, work, new HaulTrip { Npc = npc.Id.Value, Source = "natureza", Units = 2, X = 0, Y = 0 }, npc); // procurou e não achou
        Assert.True(work.ToolShort);
        Assert.Equal(before + 1, LivingWorld.Simulation.Economy.Production.ToolMechanic.OrderBook(world, home.City, Tool.Id));
    }

    /// <summary>O tronco começado é o mesmo para quem o continua: com outra ferramenta muda o que falta em horas, não o que já está cortado.</summary>
    [Fact]
    public void A_half_cut_log_is_the_same_log_for_whoever_goes_on_with_another_tool()
    {
        var (world, clock, _) = Village();
        clock.Run(world, 24);
        StripTools(world);
        var home = Homes(world)[0];
        var npc = AdultOf(world, home);
        world.RemoveRelationshipsOf(npc.Id);
        npc.Fire();
        var work = Work(world, home);
        var tree = TreeNear(world, home.Location);
        HaulTrip Trip() => new() { Npc = npc.Id.Value, Source = "natureza", Units = 2, X = tree.X, Y = tree.Y };
        long PerUnit(HaulTrip t) => t.GatherHours / t.Units;

        var bare = Trip();
        Felling.Equip(world, work, bare, npc);
        long slow = PerUnit(bare);
        bare.GatherDone = slow * 3 / 4;
        Felling.LeaveCut(world, work, bare);
        Assert.InRange(work.CutBegun, 700, 750);
        home.Deposit(Tool, 1);
        var tooled = Trip();
        Felling.Equip(world, work, tooled, npc);
        Felling.TakeUpCut(work, tooled);
        long quick = PerUnit(tooled);
        Assert.True(quick * 3 < slow, $"{quick} {slow}");
        Assert.InRange(tooled.GatherDone, quick * 7 / 10, quick - 1); // três quartos do tronco, e nunca uma unidade inteira de graça
        Assert.Equal(0, work.CutBegun);

        long before = tooled.GatherDone; // a ferramenta acaba no meio: o que está cortado continua cortado
        home.Withdraw(Tool, 1);
        Felling.Equip(world, work, tooled, npc);
        Assert.InRange(tooled.GatherDone * 1000 / PerUnit(tooled), before * 1000 / quick - 5, before * 1000 / quick + 30);

        for (long perUnit = 1; perUnit <= 60; perUnit++) // quem larga e volta no mesmo ritmo não ganha nem perde uma hora
            for (long done = 0; done < perUnit; done++)
            {
                var trip = new HaulTrip { Units = 1, GatherHours = perUnit, GatherDone = done };
                Felling.LeaveCut(world, work, trip);
                Felling.TakeUpCut(work, trip);
                Assert.Equal(done, trip.GatherDone);
            }
    }

    // ---------------------------------------------------------------- o favor

    [Fact]
    public void Help_is_a_favor_owed_that_pulls_the_house_back_and_helping_back_pays_it()
    {
        var (world, clock, _) = Village();
        clock.Run(world, 24);
        var homes = Homes(world);
        var (host, giver) = (homes[0], homes[1]);
        var (hostAdult, helper) = (AdultOf(world, host), AdultOf(world, giver));
        long now = world.CurrentDate.TotalHours;
        double before = Debt(world, hostAdult, helper);
        var work = Work(world, host);
        WorkFavors.Helped(world, work, helper, 40, now);
        Assert.Equal(40, WorkFavors.Owed(world, host.Id.Value, giver.Id.Value));
        Assert.True(Debt(world, hostAdult, helper) > before);
        world.Ground!.Builds.Remove(work);
        var theirs = Work(world, giver);
        Assert.True(WorkFavors.Pull(world, hostAdult, theirs) > 0);
        Assert.Contains(host.Id.Value, WorkFavors.Debtors(world, giver.Id.Value));
        WorkFavors.Helped(world, theirs, hostAdult, 50, now);
        Assert.Equal(0, WorkFavors.Owed(world, host.Id.Value, giver.Id.Value)); // pagou
        Assert.Equal(10, WorkFavors.Owed(world, giver.Id.Value, host.Id.Value)); // e o que passou é favor dele

        static double Debt(WorldState w, Npc a, Npc b) => w.Relationships.TryGetValue(new RelationshipKey(a.Id, b.Id), out var r) ? r.Debt : 0;
    }

    [Fact]
    public void An_unreturned_favor_cools_the_one_who_gave_it_and_becomes_a_subject()
    {
        var (world, clock, _) = Village();
        clock.Run(world, 24);
        var homes = Homes(world);
        var (host, giver) = (homes[0], homes[1]);
        var (hostAdult, helper) = (AdultOf(world, host), AdultOf(world, giver));
        long now = world.CurrentDate.TotalHours, late = now + (world.StreetRules.Favors!.GraceDays + 5L) * world.Calendar.HoursPerDay;
        var bond = world.GetOrCreateRelationship(new RelationshipKey(helper.Id, hostAdult.Id), now);
        bond.Shift(RelationshipAxis.Affection, 60);
        double warm = bond.Affection;
        WorkFavors.Helped(world, Work(world, host), helper, 40, now);
        WorkFavors.Monthly(world, now + 24);
        Assert.Equal(warm, bond.Affection); // dentro do prazo
        Assert.False(WorkFavors.Overdue(world, host.Id.Value, giver.Id.Value));
        WorkFavors.Monthly(world, late);
        Assert.True(bond.Affection < warm);
        world.Ground!.Favors![0].LastTick = now - (world.StreetRules.Favors.GraceDays + 5L) * world.Calendar.HoursPerDay;
        Assert.True(WorkFavors.Overdue(world, host.Id.Value, giver.Id.Value));
        WorkFavors.Monthly(world, late + (world.StreetRules.Favors.GraceDays + 5L) * world.Calendar.HoursPerDay);
        Assert.Empty(world.Ground.Favors ?? []); // passado o dobro do prazo, ninguém cobra mais; a mágoa ficou
    }

    /// <summary>#206: a cultura que descansa noutro dia faz o mutirão nesse dia; o mundo é o mesmo período com o dia de descanso trocado.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(6)]
    public void The_communal_work_day_is_the_day_the_culture_rests(int rest)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor("vila-pequena"))!;
        root["Seed"] = 1;
        foreach (var shift in root["Rhythm"]!["Shifts"]!.AsArray())
            shift!["RestWeekdays"] = new System.Text.Json.Nodes.JsonArray(rest);
        LivingWorld.Tests.Shared.Behavior.RoutineProbe.WithoutCalendar(root.AsObject()); // com folga no calendário social (#149), é ela que vale
        var loaded = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        clock.Run(world, 24);
        var people = world.Npcs.Where(n => n.IsAlive && Adult(world, n)
            && (n.Employer is not { } e || world.FindCropAt(world.FindWorkplace(e)!.Location) is null)).Take(5).ToList(); // a lavoura tem o segundo dia da entressafra
        Assert.NotEmpty(people);
        for (int d = 0; d < 2 * world.Calendar.DaysPerWeek; d++)
        {
            bool restDay = world.Calendar.WeekdayOf(world.CurrentDate.TotalHours / world.Calendar.HoursPerDay) == rest;
            Assert.All(people, n => Assert.Equal(restDay, SiteWork.MutiraoToday(world, n)));
            clock.Run(world, 24);
        }
    }

    /// <summary>#206: o favor de obra vira assunto: quem deve o lembra, quem ajudou o cobra; pago, some da conversa.</summary>
    [Fact]
    public void A_work_favor_is_a_subject_of_conversation_until_it_is_paid()
    {
        var root = SandboxFixtures.Parse();
        var loaded = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        var a = world.Npcs.Single(n => n.Name == "Marina");
        var b = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        long now = world.CurrentDate.TotalHours, old = now - (world.StreetRules.Favors!.GraceDays + 5L) * world.Calendar.HoursPerDay;
        Assert.DoesNotContain(DialogueOffers.For(world, a, b), c => c.Id is "remind-favor" or "own-favor");
        WorkFavors.Helped(world, new BuildWork { Household = b.Household!.Value.Value, City = b.City!.Value }, a, 20, old);
        Assert.Contains(DialogueOffers.For(world, a, b), c => c.Id == "remind-favor");
        Assert.Contains(DialogueOffers.For(world, b, a), c => c.Id == "own-favor");
        WorkFavors.Helped(world, new BuildWork { Household = a.Household!.Value.Value, City = a.City!.Value }, b, 20, now);
        Assert.DoesNotContain(DialogueOffers.For(world, a, b), c => c.Id is "remind-favor" or "own-favor");
    }

    [Fact]
    public void The_host_with_food_to_spare_feeds_the_helpers_from_its_pantry_and_the_hungry_decide_by_it()
    {
        var (world, clock, _) = Village();
        clock.Run(world, 24);
        var homes = Homes(world);
        var (host, helper) = (homes[0], AdultOf(world, homes[1]));
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var work = Work(world, host);
        if (host.Stock.GetValueOrDefault(food) is > 0 and var had) host.Withdraw(food, had);
        Assert.False(WorkFavors.CanFeed(world, work));
        host.Deposit(food, 3 * host.Members.Count + 4);
        Assert.True(WorkFavors.CanFeed(world, work));
        long now = world.CurrentDate.TotalHours;
        helper.SetHunger(20, now);
        WorkFavors.Helped(world, work, helper, world.StreetRules.Favors!.HoursPerMeal, now);
        Assert.Equal(3 * host.Members.Count + 3, host.Stock.GetValueOrDefault(food));
        Assert.True(helper.HungerAt(now) > 20);
    }

    // ---------------------------------------------------------------- a fila e a rua

    [Fact]
    public void The_queue_serves_housing_first_when_people_have_no_place_and_jobs_when_they_have()
    {
        var rules = new WorkQueueRules();
        var none = new Dictionary<ResourceType, long>();
        var house = new BuildingRecipe(new Dictionary<ResourceType, long> { [new(1)] = 20 }, 240, 6);
        var hall = new BuildingRecipe(new Dictionary<ResourceType, long> { [new(1)] = 20 }, 240, 0);
        var shop = hall with { Workplace = new WorkplaceProvision(2, 4) };
        double S(BuildingRecipe r, WorkQueue.Need need, long paid = 0) => WorkQueue.Score(rules, need, r,
            new LivingWorld.Domain.Cities.Buildings.ConstructionProject(new CityId(Guid.Empty), 1, paid == 0 ? none : new Dictionary<ResourceType, long> { [new(1)] = paid }, 240));
        Assert.True(S(house, new(0.4, 0.1)) > S(shop, new(0.4, 0.1)));
        Assert.True(S(shop, new(0, 0.4)) > S(house, new(0, 0.4)));
        Assert.True(S(hall, new(0, 0)) > S(house, new(0, 0))); // sem aperto, a obra de todos
        Assert.True(S(house, new(0.1, 0.1), paid: 20) > S(house, new(0.1, 0.1))); // a já paga passa à frente
    }

    /// <summary>Duas obras na fila: a vez vai à que mais falta faz, e a que a perde solta a turma e o que vinha a caminho.</summary>
    [Fact]
    public void The_turn_goes_to_the_house_when_people_have_no_place_and_the_other_lets_its_crew_and_loads_go()
    {
        var (world, _) = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(File.ReadAllText(LivingWorld.Tests.Shared.RepoFolder.Of("scenarios", "test-civilization.json"))).Value;
        var sink = new Sink();
        var city = world.ActiveCities().First();
        var recipes = world.CityCatalog.BuildingRecipes;
        LivingWorld.Domain.Cities.Buildings.ConstructionProject Project(int type) => new(city.Id, type, new Dictionary<ResourceType, long>(), recipes[type].TicksToBuild);
        var house = Project(recipes.Where(r => r.Value.HousingCapacityProvided > 0).Min(r => r.Key));
        var hall = Project(recipes.Where(r => r.Value.HousingCapacityProvided == 0).Min(r => r.Key));
        (hall.Current, hall.WorkId) = (true, 77);
        foreach (var queued in city.ConstructionQueue.ToList()) city.RemoveConstructionProject(queued);
        city.EnqueueConstruction(hall);
        city.EnqueueConstruction(house);
        var carrier = AdultOf(world, Homes(world)[0]);
        hall.Crew.Add(carrier.Id.Value);
        // já com a carga nas mãos, num mundo sem a regra da carga pousada (`Cargo`): sem devolver, ficaria com ela para sempre
        Assert.Null(world.InventionRules?.Cargo);
        var load = recipes[hall.BuildingTypeId].Inputs.Keys.OrderBy(r => r.Id).First();
        Assert.True(LivingWorld.Simulation.Invention.Hands.PickUp(world, carrier, load, 2, 10, LivingWorld.Simulation.Invention.Hands.Work).IsSuccess);
        hall.Hauls = [new() { Npc = carrier.Id.Value, Resource = load.Id, Units = 2, Stage = 1 }];
        long square = city.Stock.GetValueOrDefault(load);
        foreach (var b in world.BuildingsIn(city.Id).ToList()) world.RemoveBuilding(b);
        Assert.Equal(1, WorkQueue.Need.Of(world, city).Housing); // ninguém tem casa
        WorkQueue.Choose(world, Ctx(world, sink), city);
        Assert.Same(house, WorkQueue.Current(world, city));
        Assert.Same(house, WorkQueue.ForLabour(world, city));
        Assert.Empty(hall.Crew);
        Assert.Null(hall.Hauls);
        Assert.False(LivingWorld.Simulation.Invention.Hands.Busy(world, carrier));
        Assert.Equal(square + 2, city.Stock.GetValueOrDefault(load));
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.SiteWorkLeft && e.Payload == $"{carrier.Id.Value}|77|vez");
    }

    /// <summary>Uma casa em obra com a mata por perto, uma ferramenta, e dois adultos da casa na turma: o primeiro é conduzido por um jogador.</summary>
    private static (WorldState World, Sink Sink, BuildWork Work, Household Home, Npc Led, Npc Mate) LedAtWork()
    {
        var (world, clock, sink) = Village();
        do clock.Run(world, 1); while (world.CurrentDate.Hour != 9); // de manhã, com luz para ir e voltar
        StripTools(world);
        var home = Homes(world).First(h => h.Members.Count(m => world.FindNpc(m) is { IsAlive: true } n && Adult(world, n)) >= 2);
        home.Deposit(Tool, 1);
        var adults = home.Members.OrderBy(m => m.Value).Select(m => world.FindNpc(m)!).Where(n => n.IsAlive && Adult(world, n)).ToList();
        world.Ground!.Builds.Clear();
        foreach (var npc in adults) { LivingWorld.Simulation.Invention.Hands.Take(world, npc); npc.MoveTo(home.Location, world.CurrentDate.TotalHours); }
        var work = Work(world, home);
        (work.MaterialResource, work.MaterialNeeded) = (world.StreetRules.HouseMaterialResourceId, 40);
        work.Crew.AddRange([adults[0].Id.Value, adults[1].Id.Value]);
        adults[0].Incarnate("alan");
        return (world, sink, work, home, adults[0], adults[1]);
    }

    [Fact]
    public void A_body_led_by_a_player_gets_no_trip_without_an_order_and_never_ties_up_the_tool_on_the_way()
    {
        var (world, sink, work, home, led, mate) = LedAtWork();
        WorkHaul.Tick(world, Ctx(world, sink), work);
        Assert.Equal(mate.Id.Value, Assert.Single(work.Hauls).Npc); // o outro vai, embora o conduzido venha antes na turma
        work.Hauls.Clear();
        work.Crew.Remove(mate.Id.Value);
        WorkHaul.Tick(world, Ctx(world, sink), work);
        Assert.Empty(work.Hauls); // sozinho e sem ordem: nada
        led.SetControlledAction(LivingWorld.Domain.Behavior.ActionType.Work);
        WorkHaul.Tick(world, Ctx(world, sink), work);
        var trip = Assert.Single(work.Hauls); // no lote, com ordem de trabalhar
        Assert.Equal((led.Id.Value, home.Id.Value), (trip.Npc, trip.ToolHome!.Value));
        Assert.NotNull(Felling.HomeWithTool(world, home.Id.Value, Tool)); // e a ferramenta segue livre enquanto ele não está na árvore
        var (lot, tree) = (led.CurrentLocation, new CellCoord(trip.X, trip.Y));
        led.MoveTo(tree, world.CurrentDate.TotalHours);
        WorkHaul.Tick(world, Ctx(world, sink), work);
        Assert.Null(Felling.HomeWithTool(world, home.Id.Value, Tool));
        Assert.Equal(home.Id.Value, PlayerTasks.ToolHome(world, led)); // está com ele: cortar à mão ali usa a mesma peça

        // sai da árvore, o outro pega a ferramenta, e na volta ele não corta com a mesma peça
        led.MoveTo(lot, world.CurrentDate.TotalHours);
        WorkHaul.Tick(world, Ctx(world, sink), work);
        work.Hauls.Add(new HaulTrip { Npc = mate.Id.Value, Source = "natureza", Units = 1, X = tree.X, Y = tree.Y, ToolHome = home.Id.Value, Started = world.CurrentDate.TotalHours });
        work.Crew.Add(mate.Id.Value);
        led.MoveTo(tree, world.CurrentDate.TotalHours);
        WorkHaul.Tick(world, Ctx(world, sink), work);
        Assert.False(Felling.HasTool(work.Hauls.Single(h => h.Npc == led.Id.Value)));
    }

    [Fact]
    public void A_body_let_go_on_the_way_does_not_cut_with_the_tool_another_took()
    {
        var (world, sink, work, home, led, mate) = LedAtWork();
        work.Crew.Remove(mate.Id.Value);
        led.SetControlledAction(LivingWorld.Domain.Behavior.ActionType.Work);
        WorkHaul.Tick(world, Ctx(world, sink), work);
        var trip = Assert.Single(work.Hauls);
        Assert.Equal(home.Id.Value, trip.ToolHome);
        var tree = new CellCoord(trip.X, trip.Y);

        // no meio da viagem o outro leva a única peça, e só então o jogador solta o corpo
        work.Crew.Add(mate.Id.Value);
        work.Hauls.Add(new HaulTrip { Npc = mate.Id.Value, Source = "natureza", Units = 1, X = tree.X, Y = tree.Y, ToolHome = home.Id.Value, Started = world.CurrentDate.TotalHours });
        led.Disappear(world.CurrentDate.TotalHours);
        led.MoveTo(tree, world.CurrentDate.TotalHours);
        WorkHaul.Tick(world, Ctx(world, sink), work);
        Assert.NotEqual(home.Id.Value, work.Hauls.Single(h => h.Npc == led.Id.Value).ToolHome);
        Assert.Equal(home.Id.Value, work.Hauls.Single(h => h.Npc == mate.Id.Value).ToolHome); // quem a tem continua com ela
    }

    /// <summary>A peça some no meio do corte (furto, ou o local fecha): a hora seguinte já é sem ferramenta. Enquanto está lá, gasta-se.</summary>
    [Theory]
    [InlineData("casa")]
    [InlineData("furto")]
    [InlineData("fechou")]
    public void Who_cuts_with_a_tool_that_is_gone_stops_using_it(string how)
    {
        var (world, sink, work, home, led, mate) = LedAtWork();
        led.Disappear(world.CurrentDate.TotalHours);
        work.Crew.Remove(led.Id.Value);
        var shop = world.Workplaces.First(w => !w.Closed && w.City == mate.City);
        bool lent = how != "casa";
        if (lent)
        {
            home.Withdraw(Tool, home.Stock.GetValueOrDefault(Tool));
            shop.Deposit(Tool, 1, world.EconomyRules);
        }
        var tree = TreeNear(world, home.Location);
        var trip = new HaulTrip { Npc = mate.Id.Value, Source = "natureza", Units = 4, X = tree.X, Y = tree.Y, Reached = true, Started = world.CurrentDate.TotalHours };
        if (lent) trip.ToolShop = shop.Id.Value; else trip.ToolHome = home.Id.Value;
        work.Hauls.Add(trip);
        mate.MoveTo(tree, world.CurrentDate.TotalHours);
        Felling.Retime(world, work, trip, mate);
        var (city, tooled) = (world.FindActiveCity(new CityId(work.City))!, trip.GatherHours);
        long key = lent ? -shop.Id.Value - 1 : home.Id.Value;
        long Worn() => world.Ground!.ToolWear?.Find(r => r[0] == key)?[1] ?? 0;

        Felling.Hour(world, Ctx(world, sink), city, work, trip, mate);
        Assert.True(Felling.HasTool(trip));
        long worn = Worn();
        Assert.True(worn > 0);

        if (how == "fechou") shop.SetClosed(true);
        else if (lent) shop.Withdraw(Tool, 1);
        else home.Withdraw(Tool, 1);
        Felling.Hour(world, Ctx(world, sink), city, work, trip, mate);
        Assert.False(Felling.HasTool(trip));
        Assert.Equal(worn, Worn());
        Assert.True(trip.GatherHours > tooled, $"{tooled} -> {trip.GatherHours}");
    }

    [Fact]
    public void Nobody_takes_the_tool_of_a_players_home_without_asking()
    {
        var (world, _, _) = Village();
        StripTools(world);
        var homes = Homes(world);
        var (mine, theirs) = (homes[0], homes[1]);
        var (player, cutter) = (AdultOf(world, mine), AdultOf(world, theirs));
        cutter.Fire();
        world.RemoveRelationshipsOf(cutter.Id);
        mine.Deposit(Tool, 1);
        var work = Work(world, theirs);
        work.Crew.Add(player.Id.Value);
        Assert.Equal(mine.Id.Value, Felling.Find(world, work, cutter)!.Value.Home); // colega de obra: empresta
        player.Incarnate("alan");
        Assert.Null(Felling.Find(world, work, cutter)); // de casa de jogador, só pedindo
        work.Crew.Clear();
        world.GetOrCreateRelationship(new RelationshipKey(cutter.Id, player.Id), world.CurrentDate.TotalHours).Shift(RelationshipAxis.Affection, 90);
        Assert.Null(Felling.Find(world, work, cutter)); // nem como amigo
        player.Disappear(world.CurrentDate.TotalHours);
        Assert.Equal(mine.Id.Value, Felling.Find(world, work, cutter)!.Value.Home);
        player.Incarnate("alan");
        Assert.Equal(mine.Id.Value, Felling.Find(world, Work(world, mine), cutter)!.Value.Home); // a obra é da casa dele: a ferramenta vai junto
        theirs.Deposit(Tool, 1);
        mine.Withdraw(Tool, 1);
        Assert.Null(Felling.Find(world, work, player)); // e ele não leva a dos outros sem querer
    }

    [Fact]
    public void The_order_at_the_smith_ends_when_no_more_wood_is_needed()
    {
        var (world, sink, work, _, _, _) = LedAtWork();
        work.ToolShort = true;
        work.Hauls.Add(new HaulTrip { Npc = work.Crew[1], Source = "natureza", Units = 40, X = 0, Y = 0, Started = world.CurrentDate.TotalHours });
        WorkHaul.Tick(world, Ctx(world, sink), work);
        Assert.Equal(1, Felling.Orders(world, new(work.City), Tool.Id)); // ainda cortam sem ela
        work.Hauls.Clear();
        work.MaterialOnSite = 40;
        WorkHaul.Tick(world, Ctx(world, sink), work);
        Assert.Equal(0, Felling.Orders(world, new(work.City), Tool.Id));
    }

    [Fact]
    public void Mud_and_traffic_make_the_same_street_worth_more_to_pave()
    {
        var (world, clock, _) = Village();
        clock.Run(world, 24);
        var city = world.ActiveCities().First();
        world.Ground!.MudPm = null;
        double dry = PavingDecision.MireOf(world, city, 0), busy = PavingDecision.MireOf(world, city, 400);
        world.Ground.MudPm = new() { [city.Id.Value.ToString("N")] = 200 };
        Assert.Equal(0, dry);
        Assert.True(busy > dry);
        Assert.Equal(busy + 0.2, PavingDecision.MireOf(world, city, 400), 6);
    }

    /// <summary>Épica #687: o mundo gravado antes das regras da obra reabre com o mesmo hash, e nele elas ficam desligadas.</summary>
    [Fact]
    public void A_world_saved_before_these_rules_reopens_with_the_same_hash_and_the_rules_off()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 1);
        var (removed, same, reopened) = SavedBefore.Reopen(world, "Felling", "Queue", "Favors", "PavingNeed", "WorkSkillId", "WorkSkillName", "WorkSkillPerHour", "WorkSkillGain");
        Assert.Equal(8, removed);
        Assert.True(same);
        var rules = reopened.StreetRules;
        Assert.True(rules is { Felling: null, Queue: null, Favors: null, PavingNeed: null, WorkSkillId: null, WorkSkillName: null, WorkSkillPerHour: null, WorkSkillGain: null });
        // com as regras desligadas nada novo entra no estado: um ano depois o retrato ainda é o de antes
        var (off, clock) = MenuWorlds.Load("vila-pequena", 1, streets: r => r.With205Mode("off"));
        clock = new WorldClock([.. clock.Systems.Where(s => s is not LivingWorld.Simulation.Favors.FavorSystem)]); // #1444: o livro dos pedidos também se chama Favors
        clock.Run(off, off.Calendar.HoursPerYear);
        var (extra, unchanged, _) = SavedBefore.Reopen(off, "ToolWear", "MudPm", "Favors", "EarlyMinutes", "ToolHome", "ToolShop", "ToolX", "ToolY",
            "ToolBuy", "ToolShort", "CutBegun", "WorthPm", "Current", "SinceMeal");
        Assert.Equal((0, true), (extra, unchanged));
    }
}
