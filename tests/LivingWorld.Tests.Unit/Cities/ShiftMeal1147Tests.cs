using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1147, segunda parte: o almoço do turno que não enchia, a saída em jejum com comida em casa, a consulta repetida a cada quatro horas, o doente atrás da parede de quem a vizinhança fugia, o herói de sentidos
/// aguçados que nunca dormia e o enjoo que deixava dias sem comer.</summary>
public class ShiftMeal1147Tests
{
    private static readonly ResourceType Food = new(1), Meal = new(3), Beans = new(4);

    /// <summary>O mundo de passo de uma hora, com a Marina (com emprego) e o Rafael em casa e em dia.</summary>
    private static (WorldState World, WorldClock Clock, Npc Marina, Npc Rafael, Household Home) Hourly(int hour, ulong seed = 275)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        root["StartHour"] = hour;
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        Assert.False(world.FineTime);
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        foreach (var npc in new[] { marina, rafael })
            foreach (var need in new[] { "hunger", "thirst", "sleep", "bladder", "hygiene", "fun", "social" }) Set(world, npc, need, 95);
        var home = world.FindHousehold(marina.Household!.Value)!;
        Assert.NotNull(FoodSpoilage.Open(world, home, Now(world)));
        return (world, clock, marina, rafael, home);
    }

    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    private static double Level(WorldState world, Npc npc, string need) => HomeLife.Value(world, npc, need, Now(world)) ?? 100;

    private static void Set(WorldState world, Npc npc, string need, double value) => HomeLife.Add(world, npc, need, value - Level(world, npc, need), Now(world));

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);

    private static long Pantry(Household home) => home.Stock.GetValueOrDefault(Food) + home.Stock.GetValueOrDefault(Meal) + home.Stock.GetValueOrDefault(Beans);

    private static void Empty(Household home)
    {
        foreach (var r in new[] { Food, Meal, Beans })
            if (home.Stock.GetValueOrDefault(r) is > 0 and var all) home.Withdraw(r, all);
    }

    private static readonly IReadOnlyList<ShiftBreak> Breaks = [new("Almoço", 4, [new("hunger", 30)])];

    [Fact]
    public void The_lunch_of_the_shift_is_a_whole_plate_from_the_pantry_or_paid()
    {
        var (world, _, marina, _, home) = Hourly(9);
        var job = new CareerJob();
        long now = Now(world);
        MealsOut.Pack(world, Ctx(world), marina, job, Breaks, now + 2 * WorldMillis.PerHour);
        Assert.True(job.Lunchbox > 0);
        Assert.InRange(MealsOut.LunchGain(world, marina, job, 30, now, now), 50, 60); // antes, 27 a 30

        Empty(home);
        long wallet = marina.Wallet.Amount;
        Assert.InRange(MealsOut.LunchGain(world, marina, job, 30, now + 3 * WorldMillis.PerHour, now), 45, 60); // o prato do lugar
        Assert.True(marina.Wallet.Amount < wallet);

        marina.TryDebitWallet(marina.Wallet);
        Assert.Equal(0, MealsOut.LunchGain(world, marina, job, 30, now + 3 * WorldMillis.PerHour, now)); // sem comida e sem dinheiro, nada
    }

    [Fact]
    public void Rice_and_beans_go_in_the_lunchbox()
    {
        var (world, _, marina, _, home) = Hourly(9);
        var job = new CareerJob();
        Empty(home);
        FoodSpoilage.Stash(world, home, Beans.Id, 5, 10, freshOnly: false, 3, Now(world));
        MealsOut.Pack(world, Ctx(world), marina, job, Breaks, Now(world) + 2 * WorldMillis.PerHour);
        Assert.True(job.Lunchbox > 0);
        Assert.Equal(4, home.Stock.GetValueOrDefault(Beans));
    }

    [Theory]
    [InlineData(20, 2)] // com fome: come na porta e leva a marmita
    [InlineData(80, 1)] // sem fome: só a marmita
    public void By_the_hour_who_leaves_hungry_eats_from_the_pantry_before_the_door(double hunger, int units)
    {
        var (world, _, marina, _, home) = Hourly(9);
        var job = new CareerJob();
        Set(world, marina, "hunger", hunger);
        long before = Pantry(home);
        MealsOut.Pack(world, Ctx(world), marina, job, Breaks, Now(world) + 2 * WorldMillis.PerHour);
        Assert.Equal(units, before - Pantry(home));
        Assert.True(Level(world, marina, "hunger") >= 65, $"{Level(world, marina, "hunger")}");
    }

    /// <summary>Quem está no limite atrás de uma parede não tira ninguém da cama, nem quem ouve longe troca a cama por conversa; na rua, à vista, o perigo segue sendo de onde se foge.</summary>
    [Fact]
    public void Danger_behind_a_wall_and_far_hearing_do_not_pull_anyone_out_of_bed()
    {
        var (world, _, marina, _, _) = Hourly(23);
        var tomas = world.Npcs.Single(n => n.Name == "Seu Tomás");
        tomas.SetHealth(1);
        Assert.NotEqual(tomas.Household, marina.Household);
        Assert.Equal(ActionType.Sleep, BehaviorDecisionSystem.ApplyPerceptionWithin(world, marina, ActionType.Sleep, 200));
        Assert.Equal(ActionType.Eat, BehaviorDecisionSystem.ApplyPerceptionWithin(world, marina, ActionType.Eat, 200));
        Assert.Equal(ActionType.Socialize, BehaviorDecisionSystem.ApplyPerceptionWithin(world, marina, ActionType.Idle, 200));

        // #164: quem acabou de agredir também não tira da cama quem está do outro lado da parede
        long until = world.CurrentDate.TotalHours + 2;
        world.Crime!.Aggressors = CrimeLedger.Until(null, tomas.Id.Value, until);
        Assert.Equal(ActionType.Sleep, BehaviorDecisionSystem.ApplyPerceptionWithin(world, marina, ActionType.Sleep, 200));
        var hisHome = tomas.CurrentLocation;
        tomas.MoveTo(marina.CurrentLocation, world.CurrentDate.TotalHours);
        Assert.Equal(ActionType.Travel, BehaviorDecisionSystem.ApplyPerceptionWithin(world, marina, ActionType.Sleep, 200)); // dentro da casa dela, foge
        tomas.MoveTo(hisHome, world.CurrentDate.TotalHours);

        var street = world.FindWorkplace(world.Workplaces[0].Id)!.Location;
        for (int d = 0; d < 60 && LivingWorld.Simulation.Players.PlayerGround.BuildingIdAt(world, street) is not null; d++) street = new(street.X + 1, street.Y);
        foreach (var npc in new[] { marina, tomas })
        {
            npc.ExitBuilding();
            npc.MoveTo(street, world.CurrentDate.TotalHours);
        }

        Assert.Equal(ActionType.Travel, BehaviorDecisionSystem.ApplyPerceptionWithin(world, marina, ActionType.Sleep, 1)); // #164: do agressor à vista, foge
        world.Crime.Aggressors = null;
        Assert.Equal(ActionType.Travel, BehaviorDecisionSystem.ApplyPerceptionWithin(world, marina, ActionType.Sleep, 1)); // do doente caído na rua também, se a cama é longe (#1214)
        Assert.Equal(ActionType.Eat, BehaviorDecisionSystem.ApplyPerceptionWithin(world, marina, ActionType.Eat, 1)); // mas quem come fica
    }

    /// <summary>A saúde no limite por três dias: uma consulta e os dias de cuidado, não uma ligação e 50 moedas a cada quatro horas.</summary>
    [Fact]
    public void Who_was_examined_follows_the_treatment_instead_of_paying_again_every_four_hours()
    {
        var (world, clock, marina, rafael, _) = Hourly(7);
        rafael.CreditWallet(new Money(5000));
        int seen = 0;
        long? last = null;
        for (int h = 0; h < 60; h++)
        {
            foreach (var need in new[] { "hunger", "thirst", "sleep", "bladder", "hygiene" }) Set(world, rafael, need, 90);
            rafael.SetHealth(1);
            clock.Tick(world);
            if (rafael.Symptoms?.SeenMs is { } at && at != last) { seen++; last = at; }
        }

        Assert.Equal(1, seen);
        var state = rafael.Symptoms!;
        Assert.True(Illness.UnderCare(world, rafael, state, last!.Value + WorldMillis.PerHour));
        Assert.False(Illness.UnderCare(world, rafael, state, last.Value + 5 * 24 * WorldMillis.PerHour)); // passados os dias do atestado, vale outra
        Assert.False(Illness.UnderCare(world, rafael, state with { Faints = [last.Value + 1] }, last.Value + WorldMillis.PerHour)); // desmaiou depois: vale outra
    }

    /// <summary>#166: a doença que começa depois da consulta é outro mal: chama-se o posto de novo. A que ele já tinha quando foi examinado, não.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void A_disease_that_starts_after_the_visit_is_worth_another_one(bool after, int visits)
    {
        var (world, clock, marina, rafael, _) = Hourly(7);
        rafael.CreditWallet(new Money(5000));
        int seen = 0;
        long? last = null;
        void Fall(long onset) => world.AddInfection(new LivingWorld.Domain.Health.Infection(rafael.Id, 1, onset + 24 * 10) { InfectedTick = onset, OnsetTick = onset, Symptomatic = true });
        if (!after) Fall(world.CurrentDate.TotalHours);
        for (int h = 0; h < 60; h++)
        {
            foreach (var need in new[] { "hunger", "thirst", "sleep", "bladder", "hygiene" }) Set(world, rafael, need, 90);
            rafael.SetHealth(1);
            clock.Tick(world);
            if (rafael.Symptoms?.SeenMs is not { } at || at == last) continue;
            last = at;
            if (++seen == 1 && after) Fall(world.CurrentDate.TotalHours + 1);
        }

        Assert.Equal(visits, seen);
    }

    [Theory]
    [InlineData(20, false)]
    [InlineData(70, true)]
    public void Who_is_hungry_with_food_at_home_eats_before_going_to_the_clinic(double hunger, bool goes)
    {
        var (world, clock, _, rafael, home) = Hourly(7);
        rafael.CreditWallet(new Money(500));
        bool went = false;
        for (int h = 0; h < 48 && !went; h++) // dois dias: o posto abre em ao menos um
        {
            clock.Tick(world);
            if (Pantry(home) < 20) home.Deposit(Food, 20);
            Set(world, rafael, "hunger", hunger);
            went = Illness.SeeDoctor(world, Ctx(world), rafael, Now(world));
        }

        Assert.Equal(goes, went);
    }

    [Theory]
    [InlineData(60, 60, true)]
    [InlineData(60, 30, false)] // a linha do dado (yields)
    [InlineData(60, 5, false)]
    [InlineData(85, 25, true)] // o enjoo forte recusa mesmo com fome
    [InlineData(85, 5, false)] // mas não de barriga vazia (#971, #837: o floor do dado)
    public void Hunger_beats_moderate_nausea_only(double nausea, double hunger, bool refuses)
    {
        var (world, _, _, rafael, _) = Hourly(10);
        Assert.True(BodySymptoms.Start(world, rafael, new SymptomCause("test-nausea", [new SymptomPeak("nausea", nausea)], RiseMin: 0, HoldMin: 600, FallMin: 60), Now(world)));
        Set(world, rafael, "hunger", hunger);
        Assert.True(BodySymptoms.Intensity(world, rafael, "nausea", Now(world)) >= 40);
        Assert.Equal(refuses, BodySymptoms.Refusing(world, rafael, "hunger", Now(world)) is not null);
    }
}
