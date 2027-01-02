using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Emergencies;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergencies;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1369: a emergência tem causa no mundo, quem está perto pode ajudar, e ninguém ajudando ela segue o curso dela.</summary>
public class Emergencies1369Tests
{
    private static readonly string Might = Power("forca", "\"attribute.lift:400\",\"movement.flight:40\"", "Passive");

    /// <summary>Quem joga, quem assalta e a vítima, num descampado sem mais ninguém por perto.</summary>
    private static (PowerArena A, Npc Robber, Npc Victim, CellCoord At) Street(EmergencyRules? rules = null)
    {
        var a = Of(3, Might, "forca", 2, rules: r => r with { Impact = new BodyImpactRules() });
        a.World.UseEmergencies(rules ?? new EmergencyRules { HoldupSeconds = 30, HelpCells = 0 });
        var o = Clearing(a, 23, 15);
        var at = new CellCoord(o.X + 8, o.Y + 7);
        var victim = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.AgeYears(a.World.CurrentDate) >= 18 && n.Household != a.Other.Household && n.Health > 40
            && !a.World.Relationships.ContainsKey(new(a.Other.Id, n.Id))); // não se assalta amigo
        a.ClearOutdoors(at, 40, victim);
        Place(a.World, a.Hero, new CellCoord(at.X + 6, at.Y));
        Place(a.World, a.Other, at);
        Place(a.World, victim, new CellCoord(at.X + 1, at.Y));
        a.Hero.TryDebitWallet(a.Hero.Wallet);
        victim.TryDebitWallet(victim.Wallet);
        victim.CreditWallet(new Money(100));
        return (a, a.Other, victim, at);
    }

    private static EmergencyScene Begin(PowerArena a, Npc who, string kind, int ms = 6000)
    {
        a.Ctx.ScheduleEventAtMs(a.World.CurrentDate.TotalMilliseconds + 1, EmergencySystem.SystemName, $"{EmergencySystem.Go}|{kind}|{who.Id.Value}|{EmergencySystem.Debt}");
        for (int i = 0; i < ms / 500 && a.World.Emergencies!.Scenes.All(s => s.Stage != EmergencyScene.On); i++) a.Fast(500);
        return Assert.Single(a.World.Emergencies!.Scenes);
    }

    private static string? Do(PowerArena a, string verb)
    {
        var offer = PlayerInteractions.Offers(a.World, a.Hero).Single(o => o.Kind == EmergencyOffers.Kind);
        var done = PlayerInteractions.Interact(a.World, a.Ctx, a.Hero, offer.Kind, offer.Id, verb);
        Assert.True(done.IsSuccess, done.Error);
        return done.Value!.Note;
    }

    [Fact]
    public void A_holdup_nobody_stops_moves_the_coin_and_leaves_a_memory()
    {
        var (a, robber, victim, _) = Street();
        long before = robber.Wallet.Amount;
        var scene = Begin(a, robber, EmergencyScene.Holdup);
        Assert.Equal(EmergencyScene.On, scene.Stage);
        Assert.True(Scenes.Holds(robber), "quem assalta");
        Assert.True(Scenes.Holds(victim), $"a vítima {victim.BodyTask} {victim.CurrentAction}");
        Assert.Contains(EmergencyOffers.Alerts(a.World, a.Hero)!, alert => alert.Id == scene.Id && alert.Meters > 0);

        a.Fast(40_000);
        Assert.Empty(a.World.Emergencies!.Scenes);
        Assert.Equal((30, before + 70), (victim.Wallet.Amount, robber.Wallet.Amount));
        Assert.False(Scenes.Holds(robber) || Scenes.Holds(victim));
        var end = Assert.Single(a.World.Emergencies.Ends);
        Assert.False(end.Good);
        Assert.DoesNotContain(robber.Name, end.Text); // a rua sabe do assalto, não de quem nem por quê
        Assert.Contains(a.World.CanonicalMemories.Concat(a.World.VolatileMemories), m => m.OwnerId == robber.Id && m.Content.Contains(EmergencySystem.Debt));
        Assert.DoesNotContain(a.World.CanonicalMemories.Concat(a.World.VolatileMemories), m => m.OwnerId != robber.Id && m.Content.Contains(EmergencySystem.Debt));
    }

    [Fact]
    public void A_whole_hour_at_once_goes_straight_to_the_end_of_the_scene()
    {
        var (a, robber, victim, _) = Street(new EmergencyRules { HoldupSeconds = 3000, HelpCells = 0 });
        Begin(a, robber, EmergencyScene.Holdup);
        a.Clock.Run(a.World, 2); // um passo por segundo estouraria o limite de eventos do tick
        Assert.Single(a.World.Emergencies!.Ends);
        Assert.Equal(30, victim.Wallet.Amount);
    }

    [Fact]
    public void Knocking_the_robber_down_saves_the_coin_and_the_victim_is_grateful()
    {
        var (a, robber, victim, _) = Street();
        Begin(a, robber, EmergencyScene.Holdup);
        Impacts.Push(a.World, a.Ctx, robber, 1, 0, 600, "golpe", a.Hero, defended: false);
        a.Fast(12_000);
        var end = Assert.Single(a.World.Emergencies!.Ends);
        Assert.True(end.Good, end.Text);
        Assert.Equal(100, victim.Wallet.Amount);
        Assert.Contains(a.Hero.Name, end.Text);
        Assert.True(a.World.Relationships[new(victim.Id, a.Hero.Id)].Trust > 0);
    }

    [Fact]
    public void A_robber_somebody_starts_to_play_takes_nothing_from_afar()
    {
        var (a, robber, victim, at) = Street();
        Begin(a, robber, EmergencyScene.Holdup);
        Place(a.World, robber, new CellCoord(at.X - 7, at.Y - 6)); // levado dali
        a.Fast(40_000);
        Assert.Equal(100, victim.Wallet.Amount);
        Assert.Empty(a.World.Emergencies!.Scenes);
        Assert.False(Scenes.Holds(victim));
    }

    [Fact]
    public void Someone_taken_off_the_roof_is_not_pulled_back_to_the_door()
    {
        var (a, who, _, at) = Street(new EmergencyRules { LedgeMinutes = 2, HelpCells = 0 });
        Raise(a, new CellCoord(at.X, at.Y - 6), 4, 4, 6);
        Begin(a, who, EmergencyScene.Ledge, 400_000);
        var away = new CellCoord(at.X + 9, at.Y + 5);
        Place(a.World, who, away);
        for (int i = 0; i < 180 && a.World.Emergencies!.Scenes.Count > 0; i++) a.Fast(1000);
        Assert.Empty(a.World.Emergencies!.Scenes);
        Assert.Empty(a.World.Emergencies.Ends);
        Assert.Equal(away, PlayerGround.PoseOf(a.World, who));
    }

    [Fact]
    public void Someone_on_a_roof_is_talked_down_step_by_step()
    {
        var (a, who, _, at) = Street(new EmergencyRules { LedgeMinutes = 25, HelpCells = 0 });
        Raise(a, new CellCoord(at.X, at.Y - 6), 4, 4, 6);
        var scene = Begin(a, who, EmergencyScene.Ledge, 400_000);
        Assert.Equal(6 * WorldScale.FloorMeters, PowerMobility.HeightM(a.World, who));
        Place(a.World, a.Hero, new CellCoord(scene.X, scene.Y + 1)); // da calçada

        for (int i = 0; i < 12 && a.World.Emergencies!.Scenes.Count > 0; i++)
        {
            Do(a, "talk");
            Assert.DoesNotContain(PlayerInteractions.Offers(a.World, a.Hero), o => o.Kind == EmergencyOffers.Kind); // uma fala de cada vez
            a.Fast((int)Ledges.TalkEveryMs + 100);
        }
        var end = Assert.Single(a.World.Emergencies!.Ends);
        Assert.True(end.Good, end.Text);
        Assert.Equal(0, PowerMobility.HeightM(a.World, who));
        Assert.True(who.IsAlive && a.World.Relationships[new(who.Id, a.Hero.Id)].Trust > 0);
    }

    /// <summary>Um avião no fim da vida, voo após voo, até o motor parar no caminho.</summary>
    private static (PowerArena A, EmergencyScene Falling, FlightLine Line) Failing()
    {
        var a = Of(3, Might, "forca", 2);
        var line = new FlightLine("ponte", "O avião da ponte aérea", [2, 2], [30, 30]) { FailsFromPm = 1, WearPm = 1000, MassKg = 9000, HeightM = 60, Mps = 10 };
        a.World.UseEmergencies(new EmergencyRules { Flights = [line] });
        for (int i = 0; i < 60 && a.World.Emergencies!.Scenes.All(s => s.Kind != EmergencyScene.Plane); i++)
        {
            if (a.World.Emergencies.Scenes.Count == 0) a.Ctx.ScheduleEventAtMs(a.World.CurrentDate.TotalMilliseconds + 1, EmergencySystem.SystemName, $"{EmergencySystem.Plane}|{line.Id}");
            a.Fast(1000);
        }
        return (a, Assert.Single(a.World.Emergencies!.Scenes), line);
    }

    [Fact]
    public void A_worn_plane_fails_and_comes_down_where_the_pilot_finds_room()
    {
        var (a, scene, _) = Failing();
        Assert.Contains("sem revisão", scene.Cause);
        a.Fast(200_000); // ninguém segurou
        var end = Assert.Single(a.World.Emergencies!.Ends);
        Assert.Contains("sem revisão", end.Text);
        Assert.False(end.Good);
        Assert.Equal(0, a.World.Emergencies.Planes.Single().WearPm); // outro avião entra na linha
    }

    [Fact]
    public void Who_flies_and_has_the_strength_holds_the_plane_and_sets_it_down()
    {
        var (a, scene, _) = Failing();
        void At(double x, double y, double meters)
        {
            long now = a.World.CurrentDate.TotalMilliseconds;
            int cm = (int)(meters * 100);
            Place(a.World, a.Hero, new CellCoord((int)x, (int)y));
            a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { Air = cm == 0 ? null : new LivingWorld.Domain.Extraordinary.PowerAir("forca", LivingWorld.Domain.Extraordinary.PowerAir.Flight, now, now, cm, cm) } });
        }
        Assert.DoesNotContain(PlayerInteractions.Offers(a.World, a.Hero), o => o.Kind == EmergencyOffers.Kind); // do chão, não alcança
        var (x, y, h) = scene.At(a.World.CurrentDate.TotalMilliseconds);
        At(x, y, h);
        Assert.True(CarLift.MostKg(a.World, a.Hero) >= 9000 * 0.15, $"força {CarLift.MostKg(a.World, a.Hero):0} kg");
        Assert.Equal(h, PowerMobility.HeightM(a.World, a.Hero), 1);
        Assert.Contains("pouse", Do(a, "hold"));
        a.Fast(2000);
        Assert.Equal(a.Hero.Id.Value, Assert.Single(a.World.Emergencies!.Scenes).Helper);
        At(x, y, 0);
        a.Fast(2000);
        var end = Assert.Single(a.World.Emergencies!.Ends);
        Assert.True(end.Good, end.Text);
        Assert.Contains(a.Hero.Name, end.Text);
    }

    [Fact]
    public void The_daily_draw_only_reaches_who_is_pressed_and_the_same_seed_gives_the_same_scenes()
    {
        string Run()
        {
            var a = Of(5, Might, "forca", 2);
            a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
            a.World.UseEmergencies(new EmergencyRules { HoldupPerYear = 100_000, RobberyPerYear = 0, LedgePerYear = 0 });
            foreach (var npc in a.World.Npcs.Where(n => n.IsAlive)) npc.CreditWallet(new Money(5000)); // ninguém pobre
            foreach (var home in a.World.Households) home.Deposit(new ResourceType(a.World.EconomyRules.FoodResourceId), 500);
            a.Clock.Run(a.World, 24 * 3);
            Assert.Empty(a.World.Emergencies!.Ends);
            foreach (var npc in a.World.Npcs.Where(n => n.IsAlive).Skip(10)) npc.TryDebitWallet(npc.Wallet);
            a.Clock.Run(a.World, 24 * 10);
            return a.Hash();
        }
        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void The_block_is_read_from_data_and_a_world_without_it_has_nothing()
    {
        Assert.Null(WorldRulesScenarioLoader.LoadEmergencies("{}").Value);
        Assert.Null(WorldRulesScenarioLoader.LoadEmergencies("""{"Emergencies": {"Enabled": false}}""").Value);
        Assert.Equal(7, WorldRulesScenarioLoader.LoadEmergencies("""{"Emergencies": {"RobberyMinutes": 7}}""").Value!.RobberyMinutes);
        Assert.False(WorldRulesScenarioLoader.LoadEmergencies("""{"Emergencies": {"HoldupPerYear": -1}}""").IsSuccess);
        Assert.Null(Of(3, Might, "forca", 2).World.Emergencies);
    }

    [Fact]
    public void A_scene_survives_the_save()
    {
        var (a, robber, _, _) = Street();
        Begin(a, robber, EmergencyScene.Holdup);
        var again = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(again));
        Assert.Equal(a.World.Emergencies!.Scenes[0].Id, again.Emergencies!.Scenes[0].Id);
    }

    [Fact]
    public void Who_was_taken_over_with_the_mask_on_takes_it_off_when_left_alone_again()
    {
        var (a, robber, _, _) = Street();
        DoubleLife.Begin(a.World, robber, HiddenLife.Outlaw, "Vulto");
        Begin(a, robber, EmergencyScene.Holdup);
        a.Fast(40_000);
        robber.Incarnate("outro");
        a.Clock.Run(a.World, 2);
        Assert.True(DoubleLife.Masked(a.World, robber)); // a máscara de quem joga é de quem joga
        robber.ReleaseController();
        a.Clock.Run(a.World, 2);
        Assert.False(DoubleLife.Masked(a.World, robber));
    }

    /// <summary>#1505: o vilão com identidade dupla assalta por ofício, sem fome nem dívida, e mascarado; longe dali tira a máscara.</summary>
    [Fact]
    public void An_outlaw_robs_by_trade_with_the_mask_on_and_takes_it_off_afterwards()
    {
        var (a, robber, victim, _) = Street();
        DoubleLife.Begin(a.World, robber, HiddenLife.Outlaw, "Vulto");
        Assert.False(DoubleLife.Masked(a.World, robber));

        Begin(a, robber, EmergencyScene.Holdup);
        Assert.True(DoubleLife.Masked(a.World, robber));
        a.Fast(40_000);
        Assert.Equal(30, victim.Wallet.Amount);
        a.Clock.Run(a.World, 2);
        Assert.False(DoubleLife.Masked(a.World, robber));
    }

    [Fact]
    public void Who_has_enough_only_robs_if_robbing_is_the_trade()
    {
        int Scenes(bool outlaw)
        {
            var a = Of(5, Might, "forca", 2);
            a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
            a.World.UseEmergencies(new EmergencyRules { HoldupPerYear = 100_000, RobberyPerYear = 100_000, LedgePerYear = 0 });
            foreach (var npc in a.World.Npcs.Where(n => n.IsAlive)) npc.CreditWallet(new Money(5000)); // ninguém pobre
            foreach (var home in a.World.Households) home.Deposit(new ResourceType(a.World.EconomyRules.FoodResourceId), 500);
            if (outlaw)
                foreach (var npc in a.World.Npcs.Where(n => n.IsAlive && n.ControllerId is null && n.AgeYears(a.World.CurrentDate) >= 18).ToList()) DoubleLife.Begin(a.World, npc, HiddenLife.Outlaw, null);
            a.Clock.Run(a.World, 24 * 3);
            return a.World.Emergencies!.Ends.Count;
        }

        Assert.Equal(0, Scenes(false));
        Assert.True(Scenes(true) > 0);
    }

    /// <summary>Uma loja de balcão e uma fábrica com a mesma gente e o mesmo dinheiro, na cidade de quem assalta.</summary>
    private static (PowerArena A, Npc Robber, Workplace Shop, Workplace Factory) Businesses(long coins, EmergencyRules rules)
    {
        var a = Of(8, Might, "forca", 2);
        a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        a.World.UseEmergencies(rules);
        var robber = a.Other;
        Workplace Open(int type, bool counter)
        {
            var building = a.World.Buildings.First(b => b.Position is not null && a.World.Workplaces.All(w => w.Building != b.Id)); // um prédio só dele
            var place = new Workplace(a.World.NextWorkplaceIdAndAdvance(), new LocationType(type), building.Position!.Value, 5, employees: [], stock: new Dictionary<ResourceType, long>(), treasury: new Money(coins),
                prices: counter ? new Dictionary<ResourceType, long> { [new ResourceType(1)] = 1 } : new Dictionary<ResourceType, long>(), city: robber.City, building: building.Id);
            a.World.AddWorkplace(place);
            foreach (var npc in a.World.Npcs.Where(n => n.IsAlive && n.Id != robber.Id && n.Id != a.Hero.Id).Take(3)) Assert.True(place.Hire(npc.Id).IsSuccess);
            return place;
        }

        foreach (var other in a.World.Workplaces) foreach (var hand in other.Employees.ToList()) other.Fire(hand); // ninguém mais tem movimento
        return (a, robber, Open(9001, counter: true), Open(9002, counter: false));
    }

    private static EmergencyRules Vaults(TillRules tills, long shop, long factory) =>
        new() { RobberyTill = 1, HelpCells = 0, RobberyMinutes = 1, Tills = tills with { Types = [new TillType(9001) { Days = 0, Coins = shop }, new TillType(9002) { Days = 0, Coins = factory }] } };

    /// <summary>#1426: o assalto alcança a gaveta, não o banco: o balcão junta mais que a fábrica, e nenhum dos dois guarda ali o que tem.</summary>
    [Fact]
    public void The_till_holds_a_few_days_of_takings_and_never_the_fortune_of_the_business()
    {
        var rules = new EmergencyRules();
        var (a, _, shop, factory) = Businesses(5_000_000, rules);
        long counter = Tills.OnPremises(a.World, rules, shop), back = Tills.OnPremises(a.World, rules, factory);

        Assert.True(counter > back && counter < 5_000, $"balcão {counter}, fábrica {back}");
        shop.TryDebitTreasury(new Money(5_000_000 - 2));
        Assert.Equal(2, Tills.OnPremises(a.World, rules, shop)); // ninguém leva o que não há
        Assert.Equal(40_000, Tills.OnPremises(a.World, Vaults(TillRules.Default, 0, 40_000), factory)); // o dado faz o banco
    }

    /// <summary>Quem escolhe onde roubar não sabe o saldo: o dinheiro no banco não muda a escolha. A vigilância afasta, mas não proíbe.</summary>
    [Fact]
    public void Who_robs_chooses_by_what_shows_and_by_the_risk_not_by_the_balance()
    {
        var rules = Vaults(new TillRules { StakeDays = 0 }, 1_000, 1_000);
        var (a, robber, shop, factory) = Businesses(1_000, rules);
        List<long> Picks(EmergencyRules r) => Enumerable.Range(0, 200).Select(i => Tills.Choose(a.World, r, robber, i / 200.0)!.Id.Value).ToList();

        var before = Picks(rules);
        Assert.Contains(shop.Id.Value, before);
        Assert.Contains(factory.Id.Value, before);
        Assert.All(Enumerable.Range(0, 20), i => Assert.Equal(shop.Id, Tills.Choose(a.World, rules, robber, i / 20.0, w => w.Id == shop.Id)!.Id)); // só os que ele tem por abertos
        factory.CreditTreasury(new Money(9_000_000));
        Assert.Equal(before, Picks(rules));

        var guarded = Picks(rules with { Tills = rules.Tills! with { Types = [new TillType(9001) { Days = 0, Coins = 1_000 }, new TillType(9002) { Days = 0, Coins = 1_000, Risk = 10 }] } });
        Assert.InRange(guarded.Count(id => id == factory.Id.Value), 1, before.Count(id => id == factory.Id.Value) / 2);
    }

    /// <summary>A gente da loja, o posto da guarda ao lado e o que se tem a perder pesam contra o roubo; a rua não depende da loja.</summary>
    [Fact]
    public void Risk_and_what_there_is_to_lose_weigh_against_the_robbery()
    {
        var rules = Vaults(new TillRules { StakeDays = 0, StaffRisk = 0 }, 1_000, 0);
        var (a, robber, shop, _) = Businesses(1_000, rules);
        double Till(Func<TillRules, TillRules> change) => Tills.Hopes(a.World, rules with { Tills = change(rules.Tills!) }, robber).Till;

        double free = Till(t => t);
        Assert.Equal(600, free);
        Assert.True(Till(t => t with { StaffRisk = 1 }) < free);
        Assert.Equal(free / 2, Till(t => t with { Types = [t.Types![0], t.Types[1] with { Guard = true }] }));
        shop.Hire(robber.Id);
        Assert.Equal(0, Till(t => t)); // quem trabalha ali não rouba ali
        shop.Fire(robber.Id);

        Assert.True(robber.Household is { } home && a.World.FindHousehold(home)!.Members.Count > 1, "o assaltante do teste tem família");
        Assert.True(Till(t => t with { StaffRisk = 1, StakeDays = 3_650 }) == 0, "o ganho pequeno não compensa a pena de quem tem família");
    }

    /// <summary>O roubo de ponta a ponta: a moeda sai da gaveta para o bolso, a empresa segue rica, e a gaveta vazia e o alerta tiram a graça de voltar.</summary>
    [Fact]
    public void A_robbery_moves_the_till_leaves_the_rest_in_the_bank_and_puts_the_shop_on_alert()
    {
        var rules = Vaults(new TillRules { StakeDays = 0 }, 1_000, 0);
        var (a, robber, shop, _) = Businesses(5_000_000, rules);
        long wallet = robber.Wallet.Amount;
        double risk = Tills.RiskOf(a.World, rules.Tills!, shop);
        var scene = new EmergencyScene(1, EmergencyScene.Robbery, robber.Id.Value, robber.CurrentLocation.X, robber.CurrentLocation.Y, a.World.CurrentDate.TotalMilliseconds, a.World.CurrentDate.TotalMilliseconds, EmergencySystem.Debt)
        { Building = shop.Building!.Value.Value, Held = [], Stage = EmergencyScene.On };
        a.World.SetEmergencies(a.World.Emergencies!.Put(scene));
        Place(a.World, robber, robber.CurrentLocation);
        Holdups.Step(a.World, a.Ctx, rules, scene, a.World.CurrentDate.TotalMilliseconds);

        Assert.Equal((5_000_000 - 600, wallet + 600), (shop.Treasury.Amount, robber.Wallet.Amount));
        Assert.Equal(0, Tills.OnPremises(a.World, rules, shop));
        Assert.Equal(risk + rules.Tills!.AlertRisk, Tills.RiskOf(a.World, rules.Tills, shop));
        Assert.Null(Tills.Choose(a.World, rules, robber, 0.5));

        long month = a.World.CurrentDate.TotalMilliseconds - 45L * a.World.Calendar.HoursPerDay * WorldMillis.PerHour;
        a.World.SetEmergencies(a.World.Emergencies! with { Robbed = [new RobbedTill(shop.Id.Value, month)] });
        Assert.Equal(500, Tills.OnPremises(a.World, rules, shop)); // metade do alerta passou: metade do cofre voltou
        Assert.Equal(risk + rules.Tills.AlertRisk / 2, Tills.RiskOf(a.World, rules.Tills, shop), 6);
    }

    /// <summary>Quem vive do crime faz a conta do ganho e da pena também onde não há caixa: a chance da rua por fome não é a dele, e a rua que não compensa fica em paz.</summary>
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(100_000, 0, true)]
    [InlineData(100_000, 1_000_000, false)]
    public void Without_a_till_in_town_who_robs_by_trade_still_weighs_the_street(double perYear, double streetRisk, bool robs)
    {
        var a = Of(5, Might, "forca", 2);
        a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        a.World.UseEmergencies(new EmergencyRules { HoldupPerYear = 100_000, RobberyPerYear = perYear, LedgePerYear = 0, Tills = new TillRules { CounterDays = 0, BackDays = 0, StreetRisk = streetRisk, StakeDays = 5 } });
        foreach (var npc in a.World.Npcs.Where(n => n.IsAlive)) npc.CreditWallet(new Money(5000)); // ninguém pobre
        foreach (var home in a.World.Households) home.Deposit(new ResourceType(a.World.EconomyRules.FoodResourceId), 500);
        foreach (var npc in a.World.Npcs.Where(n => n.IsAlive && n.ControllerId is null && n.AgeYears(a.World.CurrentDate) >= 18).ToList()) DoubleLife.Begin(a.World, npc, HiddenLife.Outlaw, null);
        a.Clock.Run(a.World, 24 * 3);
        Assert.Equal(robs, a.World.Emergencies!.Ends.Count > 0);
    }

    /// <summary>Ninguém anda com a poupança no bolso: o assalto leva uns dias de ganho, um pouco mais de quem é rico, e nunca mais do que a pessoa tem.</summary>
    [Fact]
    public void A_holdup_takes_what_a_person_carries_and_not_their_savings()
    {
        var (a, _, victim, _) = Street();
        var rules = new EmergencyRules { Tills = new TillRules { PocketDays = 5 } };
        void Has(long coins) { victim.TryDebitWallet(victim.Wallet); victim.CreditWallet(new Money(coins)); }

        Has(2);
        Assert.InRange(Tills.Carried(a.World, rules, victim), 1, 2);
        Has(1_000);
        Assert.Equal(700, Tills.Carried(a.World, new EmergencyRules(), victim)); // sem o dado, como antes
        Has(100);
        long common = Tills.Carried(a.World, rules, victim);
        Assert.InRange(common, 1, 50);
        Has(1_000_000);
        Assert.Equal(2 * common, Tills.Carried(a.World, rules, victim));
    }

    /// <summary>A loja que impediu um assalto fica em alerta com a gaveta cheia; se já a tinham levado antes, a gaveta continua enchendo desde aquele dia.</summary>
    [Fact]
    public void A_shop_that_foiled_a_robbery_is_on_alert_and_keeps_its_till()
    {
        var rules = new EmergencyRules { HelpCells = 0, RobberyTill = 1, Tills = new TillRules { AlertDays = 90 } };
        var (a, robber, shop, _) = Businesses(5_000_000, rules);
        double risk = Tills.RiskOf(a.World, rules.Tills!, shop);
        long full = Tills.OnPremises(a.World, rules, shop), now = a.World.CurrentDate.TotalMilliseconds;
        var scene = new EmergencyScene(1, EmergencyScene.Robbery, robber.Id.Value, robber.CurrentLocation.X, robber.CurrentLocation.Y, now, now, EmergencySystem.Debt) { Building = shop.Building!.Value.Value, Held = [], Stage = EmergencyScene.On };
        a.World.SetEmergencies(a.World.Emergencies!.Put(scene));
        Holdups.Foil(a.World, a.Ctx, scene, robber, null, now);

        Assert.Equal(risk + rules.Tills!.AlertRisk, Tills.RiskOf(a.World, rules.Tills, shop));
        Assert.InRange(Tills.OnPremises(a.World, rules, shop), full / 2 - 1, full / 2 + 1); // o dono leva ao banco mais vezes

        a.World.SetEmergencies(a.World.Emergencies! with { Robbed = [new RobbedTill(shop.Id.Value, now)] });
        Tills.Alert(a.World, scene.Building, now);
        Assert.Equal(0, Tills.OnPremises(a.World, rules, shop));
    }

    [Theory]
    [InlineData("""{"CounterDays": -1}""")]
    [InlineData("""{"StreetRisk": -1}""")]
    [InlineData("""{"PocketDays": -1}""")]
    [InlineData("""{"Types": [{"LocationType": 5, "Coins": -3}]}""")]
    [InlineData("""{"Types": [{"LocationType": 5}, {"LocationType": 5}]}""")]
    public void The_till_data_is_checked(string tills) => Assert.False(WorldRulesScenarioLoader.LoadEmergencies("{\"Emergencies\": {\"Tills\": " + tills + "}}").IsSuccess);
}
