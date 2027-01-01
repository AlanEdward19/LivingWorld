using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Study;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Packs;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Study;

/// <summary>#1371: a mesa do salão da escola e o barril da taverna gastam o que o lugar tem guardado; o lugar repõe comprando na cidade; quem passa de fora usa o que é do lugar.</summary>
public partial class PowerStudyTests
{
    private const int TavernType = 19, SchoolType = 11;
    private static readonly ResourceType Food = new(1), Water = new(2);

    private static Workplace Of(WorldState w, int type) => w.Workplaces.Single(p => p.LocationType.Id == type);

    /// <summary>Põe a pessoa dentro do lugar, ao lado de uma peça que tem este uso; devolve o índice dela.</summary>
    private static int Beside(WorldState w, Npc npc, Workplace shop, string use)
    {
        var building = w.FindBuilding(shop.Building!.Value)!;
        var pieces = HomeFurniture.Of(building, w.ObjectCatalog!);
        int piece = Enumerable.Range(0, pieces.Count).First(i => pieces[i].Spot is not null && w.ObjectCatalog!.Find(pieces[i].Id)!.Uses!.Any(u => u.Id == use));
        var target = ObjectUsage.Resolve(w, building.Id.Value, piece, use).Value!;
        var origin = building.Position!.Value;
        Place(w, npc, building.Position!.Value); // larga o que fazia sozinho
        npc.SetBodyTask(null);
        npc.Step(0, 0, w.CurrentDate.TotalMilliseconds);
        Assert.True(InteriorEntry.TryEnter(w, npc, building.Id, new FloorLevel(target.Floor), new CellCoord(target.Cell.X - origin.X, target.Cell.Y - origin.Y)).IsSuccess);
        return piece;
    }

    [Fact]
    public void A_drink_at_the_tavern_leaves_the_barrel_and_is_paid_for()
    {
        var (w, clock) = PackFixtures.World(Period(), Pack());
        w.UsePlayers(w.Players with { BodyPace = false });
        clock.Run(w, 1);
        clock.Run(w, 1, 1000);
        var (hero, tavern) = (w.FindNpc(new(0))!, Of(w, TavernType));
        hero.Incarnate("jogo");
        hero.CreditWallet(new Money(50));
        hero.SetThirst(20, w.CurrentDate.TotalHours);
        int piece = Beside(w, hero, tavern, "arcana-mug");
        var ctx = new TickContext(w, w.Rng, w.Scheduler, new AllEvents());

        var offer = PlayerInteractions.Offers(w, hero).First(o => o.Kind == "object" && o.Id == tavern.Building!.Value.Value * 1000 + piece);
        Assert.Contains(offer.Uses!, u => u.Name.Contains("2 moedas"));
        long held = tavern.Stock[Water], till = tavern.Treasury.Amount, purse = hero.Wallet.Amount, home = w.FindHousehold(hero.Household!.Value)!.Stock.GetValueOrDefault(Water);
        Assert.True(held > 0);
        var begun = PlayerInteractions.Interact(w, ctx, hero, "object", offer.Id, "use:arcana-mug");
        Assert.True(begun.IsSuccess, begun.Error);
        for (int i = 0; i < 1500 && hero.BodyTask is not null; i++) clock.Run(w, 1, 1000);

        Assert.Equal((held - 1, till + 2, purse - 2), (tavern.Stock[Water], tavern.Treasury.Amount, hero.Wallet.Amount));
        Assert.Equal(home, w.FindHousehold(hero.Household.Value)!.Stock.GetValueOrDefault(Water)); // a despensa de casa não paga a conta da taverna
        Assert.True(hero.ThirstAt(w.CurrentDate.TotalHours) >= 35, $"sede {hero.ThirstAt(w.CurrentDate.TotalHours)}");

        tavern.Withdraw(Water, tavern.Stock[Water]);
        Assert.Contains("acabou", ObjectUsage.Begin(w, ctx, hero, tavern.Building!.Value.Value, piece, "arcana-mug").Error);
        tavern.Deposit(Water, 1, w.EconomyRules);
        hero.TryDebitWallet(hero.Wallet);
        Assert.Contains("faltam moedas", ObjectUsage.Begin(w, ctx, hero, tavern.Building.Value.Value, piece, "arcana-mug").Error);
    }

    [Fact]
    public void Hungry_pupils_eat_at_the_school_table_while_there_is_food_on_it()
    {
        var s = new Scene();
        var (w, school) = (s.World, Of(s.World, SchoolType));
        var (teacher, there, away, _, _) = Lesson(s, 17);
        long now = w.CurrentDate.TotalHours, held = school.Stock[Food];
        foreach (var npc in new[] { teacher, there, away }) npc.SetHunger(40, now);
        StudyLessonsTeach(s);
        Assert.Equal(held - 2, school.Stock[Food]);
        Assert.Equal((90, 90, 40), (there.HungerAt(now), teacher.HungerAt(now), away.HungerAt(now)));

        school.Withdraw(Food, school.Stock[Food]);
        there.SetHunger(40, now);
        StudyLessonsTeach(s);
        Assert.Equal(40, there.HungerAt(now)); // mesa vazia não alimenta
    }

    [Fact]
    public void Residents_choose_the_tavern_in_their_free_time_each_at_their_own_hour_and_pay_for_what_they_drink()
    {
        var (w, clock) = PackFixtures.World(PackFixtures.Edit(Period(), root => Cities.SandboxFixtures.WithoutNewShops(root)), Pack());
        clock.Run(w, 1);
        var tavern = Of(w, TavernType);
        long till = 0;
        var visits = new HashSet<(long Npc, long Day)>();
        var hours = new HashSet<long>();
        for (int hour = 0; hour < 24 * 14; hour++)
        {
            long coins = tavern.Treasury.Amount;
            clock.Run(w, 1);
            if (tavern.Treasury.Amount > coins) till += tavern.Treasury.Amount - coins; // numa hora em que ele também repõe o estoque, conta a menos
            foreach (var o in w.Careers?.Outings ?? [])
            {
                if (o.Place != PastimeOuting.Venue || o.Stage != "there" || o.Store != tavern.Id.Value) continue; // o bar do bairro (#1281) é outro lugar
                Assert.True(StudyPeople.Knows(w, StudyPeople.Rules(w)!, w.FindNpc(new(o.Npc))!)); // quem é de fora não acha a rua
                if (visits.Add((o.Npc, w.CurrentDate.TotalHours / 24))) hours.Add(w.CurrentDate.TotalHours % 24);
            }
        }

        string seen = $"{visits.Count} idas, {visits.Select(v => v.Npc).Distinct().Count()} pessoas, horas {string.Join(",", hours.Order())}, {till} moedas";
        Assert.True(visits.Count >= 5 && visits.Select(v => v.Npc).Distinct().Count() >= 3 && hours.Count >= 3 && till > 0, seen);
    }

    [Fact]
    public void The_guest_orders_only_what_the_body_asks_and_the_purse_allows()
    {
        var s = new Scene();
        var (w, tavern) = (s.World, Of(s.World, TavernType));
        long now = w.CurrentDate.TotalHours;
        Beside(w, s.Folk, tavern, "arcana-mug");
        s.Folk.SetHunger(95, now);
        s.Folk.SetThirst(99, now);
        s.Folk.CreditWallet(new Money(5_000));
        long held = tavern.Stock[Water], purse = s.Folk.Wallet.Amount;
        Assert.False(PlacePantry.Order(w, s.Ctx, s.Folk, tavern)); // sem sede nem fome
        s.Folk.SetThirst(40, now);
        Assert.True(PlacePantry.Order(w, s.Ctx, s.Folk, tavern));
        Assert.Equal((purse - 2, held - 1, "arcana-mug"), (s.Folk.Wallet.Amount, tavern.Stock[Water], s.Folk.BodyTask?.Use));

        s.Folk.SetBodyTask(null);
        s.Folk.SetThirst(40, now);
        s.Folk.TryDebitWallet(s.Folk.Wallet);
        Assert.False(PlacePantry.Order(w, s.Ctx, s.Folk, tavern)); // sem dinheiro
        s.Folk.CreditWallet(new Money(5_000));
        tavern.Withdraw(Water, tavern.Stock[Water]);
        Assert.False(PlacePantry.Order(w, s.Ctx, s.Folk, tavern)); // barril vazio
    }

    [Fact]
    public void The_last_grown_up_stays_home_with_a_small_child()
    {
        var w = new Scene(hours: 13).World; // à noite, com os adultos de volta do trabalho
        int minds = (w.FamilyRules.SmallChild ?? LivingWorld.Domain.Population.Family.SmallChildRules.Default).MinderFromAgeYears;
        long now = w.CurrentDate.TotalMilliseconds;
        bool Free(Npc n) => !LivingWorld.Simulation.Careers.CareerWork.IsAway(w, n);
        var home = w.Households.First(h => h.Members.Any(m => w.FindNpc(m)!.AgeYears(w.CurrentDate) < minds) && h.Members.Count(m => w.FindNpc(m)! is var n && n.AgeYears(w.CurrentDate) >= 18 && Free(n)) >= 2);
        foreach (var id in home.Members) Place(w, w.FindNpc(id)!, home.Location);
        var grown = home.Members.Select(m => w.FindNpc(m)!).Where(n => n.AgeYears(w.CurrentDate) >= minds && Free(n)).ToList();
        Assert.False(PastimeOuting.LeavesSmall(w, grown[0], now, now));
        foreach (var other in grown[1..]) other.Invite(new Invitation(CustomKind.Lesson, 1, 1, w.CurrentDate.TotalHours + 1, w.CurrentDate.TotalHours + 2, 0));
        Assert.True(PastimeOuting.LeavesSmall(w, grown[0], now, now + 3L * WorldMillis.PerHour)); // quem ficaria com ela sai antes da volta
        foreach (var other in grown[1..]) other.Invite(null);
        foreach (var other in grown[1..]) Place(w, other, new CellCoord(1, 1));
        Assert.True(PastimeOuting.LeavesSmall(w, grown[0], now, now));
    }

    [Fact]
    public void A_class_ahead_keeps_the_teacher_from_the_tavern()
    {
        var s = new Scene();
        long now = s.World.CurrentDate.TotalHours, hour = LivingWorld.Domain.Shared.WorldMillis.PerHour;
        s.Folk.Invite(new Invitation(CustomKind.Lesson, 1, 1, now + 2, now + 4, 0));
        Assert.True(PastimeOuting.Expected(s.World, s.Folk, now * hour, (now + 3) * hour));
        Assert.False(PastimeOuting.Expected(s.World, s.Folk, now * hour, (now + 2) * hour));
        Assert.False(PastimeOuting.Expected(s.World, s.Folk, (now + 4) * hour, (now + 9) * hour));
    }

    [Fact]
    public void Nobody_sets_out_with_a_class_ahead_or_to_a_tavern_in_ruins_and_nobody_orders_after_the_stay()
    {
        var s = new Scene(hours: 13);
        var (w, tavern) = (s.World, Of(s.World, TavernType));
        long now = w.CurrentDate.TotalMilliseconds, hour = w.CurrentDate.TotalHours;
        var pastimes = HomePlan.Of(w)!.Pastimes!;
        var item = pastimes.Items.Single(i => i.Outing is { Place: PastimeOuting.Venue, Store: TavernType });
        bool Can(Npc n) => PastimeOuting.Can(w, n, item, pastimes.LeaveSlackMin, now);
        Assert.DoesNotContain(w.Npcs, n => n.IsAlive && !StudyPeople.Knows(w, StudyPeople.Rules(w)!, n) && Can(n));
        var guest = w.Npcs.First(n => n.IsAlive && n.Invitation is null && Can(n));
        guest.Invite(new Invitation(CustomKind.Lesson, 1, 1, hour + 1, hour + 2, 0));
        Assert.False(Can(guest));
        guest.Invite(null);
        Assert.True(Can(guest));
        var purse = guest.Wallet;
        guest.TryDebitWallet(purse);
        Assert.False(Can(guest)); // sem com que pagar, escolhe outra coisa
        guest.CreditWallet(purse);

        Beside(w, guest, tavern, "arcana-mug");
        guest.SetThirst(40, hour);
        guest.CreditWallet(new Money(5_000));
        var visit = new OutingState { Npc = guest.Id.Value, Item = item.Id, Place = PastimeOuting.Venue, Stage = "there", LeftMs = now, BackMs = now, X = tavern.Location.X, Y = tavern.Location.Y, Store = tavern.Id.Value };
        PastimeOuting.Add(w.CareersLedger(), visit);
        Assert.False(PastimeOuting.Enjoy(w, s.Ctx, guest)); // a estada acabou: é hora de voltar
        visit.BackMs = now + WorldMillis.PerHour;
        int ruin = w.FireRules!.RuinPm;
        w.Fire!.SetDamage(tavern.Building!.Value.Value, ruin);
        Assert.False(PastimeOuting.Enjoy(w, s.Ctx, guest));
        Assert.DoesNotContain(w.Npcs, n => n.IsAlive && Can(n));
        w.Fire.SetDamage(tavern.Building.Value.Value, 0);
        Assert.True(PastimeOuting.Enjoy(w, s.Ctx, guest));
    }

    [Fact]
    public void The_food_the_pantry_lacks_comes_before_the_drink()
    {
        var s = new Scene();
        var (w, now) = (s.World, s.World.CurrentDate.TotalMilliseconds);
        var home = w.FindHousehold(s.Folk.Household!.Value)!;
        s.Folk.CreditWallet(new Money(5_000));
        home.Deposit(Food, 200);
        long full = PlacePantry.Purse(w, s.Folk, now);
        home.Withdraw(Food, home.Stock.GetValueOrDefault(Food));
        Assert.True(full > PlacePantry.Purse(w, s.Folk, now));
    }

    private static void StudyLessonsTeach(Scene s) => LivingWorld.Simulation.Extraordinary.Study.StudyLessons.Teach(s.World, s.Ctx, s.World.Extraordinary.Study!);

    [Fact]
    public void The_school_buys_what_it_served_from_the_town_without_making_food_or_money()
    {
        var s = new Scene();
        var (w, school) = (s.World, Of(s.World, SchoolType));
        long target = school.Stock[Food];
        school.Withdraw(Food, target);
        var sellers = w.Workplaces.Where(p => p.City == school.City && !PlacePantry.Keeps(w, p, Food)).ToList();
        foreach (var shop in sellers) shop.Withdraw(Food, shop.Stock.GetValueOrDefault(Food));
        s.Folk.CreditWallet(new Money(50));
        Assert.False(LivingWorld.Simulation.Crime.Theft.CanBuy(w, s.Folk, Food.Id)); // a mesa da outra escola está cheia, mas não é comida à venda
        var college = Of(w, 15);
        college.Withdraw(Food, college.Stock[Food]);
        PlacePantry.Daily(w, s.Ctx);
        Assert.Equal(0, school.Stock.GetValueOrDefault(Food)); // ninguém tem para vender

        sellers[0].Deposit(Food, 40, w.EconomyRules);
        school.TryDebitTreasury(school.Treasury); // caixa vazio: a mesa é de graça, a cidade paga
        w.FindActiveCity(school.City)!.CreditTreasury(new Money(10_000));
        long money = Money(w);
        PlacePantry.Daily(w, s.Ctx);
        Assert.Equal((10, 30), (school.Stock[Food], sellers[0].Stock[Food])); // um quarto por dia, e o resto fica para as casas
        Assert.Equal(0, college.Stock.GetValueOrDefault(Food)); // o quarto do dia é de todas as mesas juntas
        Assert.Equal(money, Money(w));

        // quem não pode pagar não gasta a cota do dia dos outros: sem caixa na taverna nem na cidade, a escola compra com o dela
        var (tavern, town) = (Of(w, TavernType), w.FindActiveCity(school.City)!);
        foreach (var broke in new[] { tavern, college }) broke.TryDebitTreasury(broke.Treasury);
        town.TryDebitTreasury(town.Treasury);
        tavern.Withdraw(Food, tavern.Stock.GetValueOrDefault(Food));
        school.CreditTreasury(new Money(1000));
        PlacePantry.Daily(w, s.Ctx);
        Assert.Equal((17, 0), (school.Stock[Food], tavern.Stock.GetValueOrDefault(Food))); // 10 de antes e um quarto de 30
        town.CreditTreasury(new Money(10_000));

        sellers[0].Deposit(Food, 5000, w.EconomyRules);
        PlacePantry.Daily(w, s.Ctx);
        PlacePantry.Daily(w, s.Ctx);
        Assert.Equal(target, school.Stock[Food]); // cheia, não compra mais
    }
}
