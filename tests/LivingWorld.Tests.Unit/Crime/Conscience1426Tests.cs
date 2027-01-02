using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Emergencies;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Migration;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Emergencies;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Crime.CrimeTestWorld;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#1426: o caráter e os laços pesam de verdade no assalto, na força do golpe e em ir embora do mundo; a mesma conta para todo mundo.</summary>
public class Conscience1426Tests
{
    private static Personality Who(int altruism, int agreeable = 50, int conscientious = 50, int loyal = 50) =>
        Personality.Create(50, agreeable, conscientious, 20, 50, 50, loyal, altruism, 95, 20).Value!;

    private static Npc Mother(WorldState world, Npc child, Personality personality)
    {
        var mother = Add(world, personality, sex: Sex.Female, age: 30);
        typeof(Npc).GetProperty(nameof(Npc.MotherId))!.SetValue(child, mother.Id);
        return mother;
    }

    [Theory]
    [InlineData(95, 50, 50, 50, false, 0.0)] // muito altruísta
    [InlineData(50, 90, 90, 50, false, 0.0)] // honesto
    [InlineData(50, 50, 50, 90, true, 0.0)] // leal, com a família em casa
    [InlineData(50, 50, 50, 90, false, 1.0)] // leal a ninguém
    [InlineData(10, 90, 90, 90, true, 1.0)] // frio com os outros: a lealdade aos seus não protege o estranho
    [InlineData(50, 50, 50, 50, true, 1.0)] // uma pessoa comum fica como estava
    [InlineData(70, 50, 50, 50, false, 0.2)]
    public void Character_and_family_decide_who_refuses_to_take_from_others(int altruism, int agreeable, int conscientious, int loyal, bool family, double left)
    {
        var world = New();
        var child = Add(world, Average, age: 5);
        var npc = Mother(world, child, Who(altruism, agreeable, conscientious, loyal));
        if (family) Home(world, Here, npc, child);
        Assert.Equal(left, Conscience.Yields(world, npc, hungry: false, 0), 3);
    }

    [Theory]
    [InlineData(20, 1.0)] // frio: a inveja basta
    [InlineData(40, 0.4)]
    [InlineData(53, 0.0)] // gente comum, só mais pobre que a média
    public void Having_less_than_the_others_only_moves_who_is_cold(int altruism, double left)
    {
        var world = New();
        Assert.Equal(left, Conscience.Yields(world, Add(world, Who(altruism)), hungry: false, 0, lacksNothing: true), 3);
    }

    /// <summary>O dia inteiro pelo sistema de verdade: muitos dias de aperto comum, com a taxa dos mundos de herói.</summary>
    private static int Acts(Personality personality, out WorldState world, long motherCoin = 0)
    {
        world = New(crime: CrimeRules.Default, seed: 7);
        world.UseEmergencies(new EmergencyRules { HoldupPerYear = 240, RobberyPerYear = 80 });
        var npc = Add(world, personality);
        var mother = Add(world, Honest, motherCoin, sex: Sex.Female, age: 50);
        typeof(Npc).GetProperty(nameof(Npc.MotherId))!.SetValue(npc, mother.Id);
        var system = new EmergencySystem();
        int acts = 0;
        for (int day = 0; day < 360; day++)
        {
            int before = world.Scheduler.Snapshot().Count;
            system.Tick(world, Ctx(world));
            acts += world.Scheduler.Snapshot().Count - before;
            world.CurrentDate = world.CurrentDate.AddHours(24);
        }
        return acts;
    }

    [Fact]
    public void Only_who_is_cold_robs_out_of_ordinary_need_and_the_kind_one_asks_his_mother()
    {
        Assert.True(Acts(Who(5), out _) > 5, "o frio continua assaltando");
        Assert.Equal(0, Acts(Who(92, 82, 72, 90), out var world, motherCoin: 5000));
        Assert.True(world.Npcs[0].Wallet.Amount > 0, "pediu à mãe, e ela deu");
        Assert.Equal(5000, Coin(world)); // só mudou de bolso
    }

    [Fact]
    public void Only_a_starving_child_opens_the_door_and_just_a_little()
    {
        var world = New();
        var child = Add(world, Average, age: 5);
        var mother = Mother(world, child, Who(95));
        Home(world, Here, mother, child);
        Assert.Equal(0, Conscience.Yields(world, mother, hungry: true, 0)); // aperto em casa, e a criança ainda aguenta
        child.SetHunger(0, 0);
        Assert.Equal(0.02, Conscience.Yields(world, mother, hungry: true, 0), 3);
        Assert.Equal(0, Conscience.Yields(world, mother, hungry: false, 0));
        Assert.Equal(1, Conscience.Yields(world, Add(world, Who(5)), hungry: true, 0)); // o frio não muda
    }

    private const string Strong = "forte";

    private static double Blow(Personality personality, double full, double power = 30, int grudge = 0, bool player = false)
    {
        var a = PowerArena.Of(5, PowerArena.Power(Strong, $"\"attribute.strength:{power}\"", "Passive"), Strong, player: player);
        a.World.UseCrime(CrimeRules.Default);
        a.Hero.RewritePersonality(personality);
        long now = a.World.CurrentDate.TotalHours;
        if (grudge > 0) Violence.AddGrudge(a.World, a.Hero.Id.Value, a.Other.Id.Value, "vinganca", grudge, now);
        return Conscience.Measured(a.World, a.Hero, a.Other, full, now);
    }

    [Fact]
    public void Who_is_far_too_strong_holds_back_unless_cruel_or_full_of_hate()
    {
        Assert.Equal(1, Blow(Who(92, 82), 30), 3);
        Assert.Equal(30, Blow(Who(0, 20), 30), 3);
        Assert.InRange(Blow(Who(92, 82), 30, grudge: 90), 20, 30);
        Assert.Equal(0.6, Blow(Who(92, 82), 0.6), 3); // contra quem aguenta, vai com o que tem
        Assert.Equal(2, Blow(Who(92, 82), 2, power: 1), 3); // a força de todo mundo: nada muda
        Assert.Equal(30, Blow(Who(92, 82), 30, player: true), 3); // quem joga decide
    }

    [Fact]
    public void The_grown_child_a_home_sustains_does_not_vanish_from_the_world()
    {
        var root = Cities.SandboxFixtures.Parse();
        root["Seed"] = 263;
        var (world, clock) = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        clock.Run(world, 24);
        var worker = world.Npcs.First(n => n.IsAlive && world.HasWork(n) && n.Household is { } h && world.FindHousehold(h)!.Dwelling is not null
            && world.FindHousehold(h)!.Members.Any(m => m != n.Id && Conscience.HasFamily(world, world.FindNpc(m)!)));
        var home = world.FindHousehold(worker.Household!.Value)!;
        var other = home.Members.Select(m => world.FindNpc(m)!).First(n => n.Id != worker.Id && Conscience.HasFamily(world, n));
        other.RewritePersonality(Who(50, loyal: 90));
        other.CreditWallet(new Money(10_000));
        Assert.InRange(EmigrationSystem.Kept(world, other), 0.9, 1);
        foreach (var n in world.Npcs.Where(n => n.Household == home.Id && n.Id != other.Id)) { world.FindWorkplace(n.Employer ?? default)?.Fire(n.Id); n.Fire(); LivingWorld.Simulation.Careers.CareerWork.Quit(world, Ctx(world), n); }
        Assert.Equal(0, EmigrationSystem.Kept(world, other)); // ninguém da casa ganha: ela não o sustenta
    }
}
