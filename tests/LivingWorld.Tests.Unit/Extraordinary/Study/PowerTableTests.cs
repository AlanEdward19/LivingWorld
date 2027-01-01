using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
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
    public void Residents_go_out_to_the_tavern_at_night_drink_from_the_barrel_and_pay()
    {
        var (w, clock) = PackFixtures.World(Period(), Pack());
        var night = w.Extraordinary.Study!.Society!.Night!;
        clock.Run(w, 1);
        var tavern = Of(w, TavernType);
        int drinks = 0, nights = 0;
        long mugs = 0;
        var guests = new HashSet<long>();
        for (int day = 0; day < 14; day++)
        {
            while (w.CurrentDate.TotalHours % 24 != night.Hour - 1) clock.Run(w, 1);
            long till = tavern.Treasury.Amount, held = tavern.Stock[Water];
            clock.Run(w, night.Hours + 1);
            long earned = tavern.Treasury.Amount - till;
            if (w.PowerStudy!.Rosters.Find(r => r.Class == "night:19") is not { } roster || roster.Day != w.CurrentDate.TotalHours / 24) { Assert.True(earned <= 0); continue; }
            nights++;
            mugs += held - tavern.Stock.GetValueOrDefault(Water);
            drinks += (int)Math.Max(0, earned) / 2;
            guests.UnionWith(roster.Students);
            Assert.All(roster.Students, id =>
            {
                var npc = w.FindNpc(new(id))!;
                Assert.True(npc.AgeYears(w.CurrentDate) >= 18 && w.CarrierOf(npc.Id) is not null, $"{npc.Name} não é do povo ou é menor");
            });
        }

        Assert.Equal(drinks, mugs);
        Assert.True(nights >= 3 && drinks >= 5 && guests.Count >= 3, $"{nights} noites, {drinks} canecas, {guests.Count} pessoas");
    }

    [Fact]
    public void A_guest_sits_at_a_free_piece_never_spends_the_last_coins_and_an_empty_barrel_serves_no_one()
    {
        var s = new Scene();
        var (w, tavern) = (s.World, Of(s.World, TavernType));
        long now = w.CurrentDate.TotalHours;
        Beside(w, s.Folk, tavern, "arcana-mug");
        s.Folk.SetHunger(90, now);
        s.Folk.TryDebitWallet(s.Folk.Wallet);
        s.Folk.CreditWallet(new Money(21));
        long held = tavern.Stock[Water];
        PlacePantry.Host(w, s.Ctx, s.Folk, tavern, keep: 20);
        Assert.Equal((21, held), (s.Folk.Wallet.Amount, tavern.Stock[Water]));

        s.Folk.CreditWallet(new Money(1));
        PlacePantry.Host(w, s.Ctx, s.Folk, tavern, keep: 20);
        Assert.Equal((20, held - 1), (s.Folk.Wallet.Amount, tavern.Stock[Water]));
        Assert.Equal("arcana-mug", s.Folk.BodyTask?.Use);

        s.Folk.SetBodyTask(null);
        s.Folk.CreditWallet(new Money(50));
        tavern.Withdraw(Water, tavern.Stock[Water]);
        PlacePantry.Host(w, s.Ctx, s.Folk, tavern, keep: 20);
        Assert.Equal(70, s.Folk.Wallet.Amount);
        Assert.Null(s.Folk.BodyTask);
    }

    [Fact]
    public void Only_who_was_called_and_arrived_is_a_guest()
    {
        var s = new Scene();
        var (w, tavern) = (s.World, Of(s.World, TavernType));
        var guest = w.Npcs.First(n => n.IsAlive && n.AgeYears(w.CurrentDate) >= 18 && n.ControllerId is null && !LivingWorld.Simulation.Careers.CareerWork.IsAway(w, n)); // no turno, não conta
        long now = w.CurrentDate.TotalHours;
        Beside(w, guest, tavern, "arcana-mug");
        Assert.False(StudyNights.Came(w, guest, tavern)); // está lá, mas ninguém o chamou
        guest.Invite(new Invitation(CustomKind.Lesson, tavern.Location.X, tavern.Location.Y, now, now + 2, 0));
        Assert.True(StudyNights.Came(w, guest, tavern));
        for (int step = 1; PlayerGround.InsideBuilding(w, guest) == tavern.Building!.Value.Value || step == 1; step++) Place(w, guest, new CellCoord(tavern.Location.X - step, tavern.Location.Y)); // chamado, parado na casa ao lado
        Assert.InRange(tavern.Location.X - guest.CurrentLocation.X, 1, 6); // perto o bastante para valer como presença na aula
        Assert.False(StudyNights.Came(w, guest, tavern));
    }

    [Fact]
    public void With_every_piece_taken_the_guest_is_served_standing_and_a_busy_one_is_not_served_again()
    {
        var s = new Scene();
        var (w, tavern) = (s.World, Of(s.World, TavernType));
        long now = w.CurrentDate.TotalHours;
        var crowd = w.Npcs.Where(n => n.IsAlive && n.Id != s.Folk.Id && n.ControllerId is null && n.AgeYears(w.CurrentDate) >= 18).Take(12).Prepend(s.Folk).ToList();
        foreach (var npc in crowd)
        {
            Beside(w, npc, tavern, "arcana-mug");
            npc.SetHunger(90, now);
            npc.CreditWallet(new Money(100));
        }

        tavern.Deposit(Water, 50, w.EconomyRules);
        long held = tavern.Stock[Water], till = tavern.Treasury.Amount;
        foreach (var npc in crowd) PlacePantry.Host(w, s.Ctx, npc, tavern, keep: 20);
        Assert.Equal((held - crowd.Count, till + 2 * crowd.Count), (tavern.Stock[Water], tavern.Treasury.Amount));
        Assert.Contains(crowd, n => n.BodyTask is null);
        Assert.Contains(crowd, n => n.BodyTask is not null);
        held = tavern.Stock[Water];
        PlacePantry.Host(w, s.Ctx, crowd.First(n => n.BodyTask is not null), tavern, keep: 20); // de corpo ocupado, não leva outra
        Assert.Equal(held, tavern.Stock[Water]);
    }

    [Fact]
    public void The_last_grown_up_stays_home_with_a_small_child()
    {
        var s = new Scene();
        var w = s.World;
        int minds = (w.FamilyRules.SmallChild ?? LivingWorld.Domain.Population.Family.SmallChildRules.Default).MinderFromAgeYears;
        long now = w.CurrentDate.TotalMilliseconds;
        var home = w.Households.First(h => h.Members.Any(m => w.FindNpc(m)!.AgeYears(w.CurrentDate) < minds) && h.Members.Count(m => w.FindNpc(m)!.AgeYears(w.CurrentDate) >= 18) >= 2);
        foreach (var id in home.Members) Place(w, w.FindNpc(id)!, home.Location);
        var grown = home.Members.Select(m => w.FindNpc(m)!).Where(n => n.AgeYears(w.CurrentDate) >= minds).ToList();
        Assert.False(StudyNights.LeavesSmall(w, grown[0], [], now, now));
        Assert.True(StudyNights.LeavesSmall(w, grown[0], grown[1..], now, now)); // os outros já vão
        foreach (var other in grown[1..]) Place(w, other, new CellCoord(1, 1));
        Assert.True(StudyNights.LeavesSmall(w, grown[0], [], now, now)); // os outros não estão em casa
    }

    [Theory]
    [InlineData("""{"Place": 19, "Days": [3], "FromAgeYears": 40, "ToAgeYears": 20}""", "ToAgeYears")]
    [InlineData("""{"Place": 19, "Days": [3], "Hour": 22, "Hours": 3}""", "Hours")]
    [InlineData("""{"Days": [3]}""", "Place")]
    public void A_night_written_wrong_is_refused_by_field(string night, string field)
    {
        var error = Assert.ThrowsAny<Exception>(() => PackFixtures.World(Period(), Pack(study => study["Society"]!["Night"] = JsonNode.Parse(night))));
        Assert.Contains($"Night.{field}", error.Message);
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
