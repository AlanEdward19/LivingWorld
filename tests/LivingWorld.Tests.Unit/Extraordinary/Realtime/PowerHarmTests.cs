using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>ADR-0073: todo dano de poder passa pelo mesmo caminho: alcance, linha de visão, guarda, mágoa, testemunha, caso e morte. Vale para o dano
/// direto, para o disparo e para o prédio, e a vontade de quem é conduzido pesa todos os que o uso machucaria.</summary>
public class PowerHarmTests
{
    private static readonly string Bolt = Power("dardo", "\"combat.projectile:fogo:24:40:20\"");
    private static readonly string Bang = Power("estouro", "\"combat.burst:fogo:6:200:90\"");

    private static PowerUseResult Use(PowerArena a, string power, Npc? at = null, CellCoord? cell = null)
    {
        a.Fast(0);
        var used = PowerCommands.Use(a.World, a.Ctx, a.Hero, power, at?.Id, cell);
        Assert.True(used.IsSuccess, used.Error);
        return used.Value!;
    }

    private static Npc[] Bystanders(PowerArena a, int count) =>
        a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.AgeYears(a.World.CurrentDate) >= 18).Take(count).ToArray();

    [Theory]
    [InlineData("combat.strike:30")]
    [InlineData("npc.health:-30")]
    [InlineData("npc.health:fogo:-30")]
    [InlineData("transfer.health:30:from-target")]
    public void Direct_harm_leaves_the_same_trace_as_a_blow(string effect)
    {
        var a = Of(3, Power("toque", $"\"{effect}\""), "toque", apart: 1);
        Assert.True(Use(a, "toque", a.Other).Applied);
        Assert.True(a.Other.Health < 100);
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.Assault && e.Payload.StartsWith($"{a.Hero.Id.Value}|{a.Other.Id.Value}|poder|", StringComparison.Ordinal));
        Assert.NotNull(a.World.Crime!.GrudgeOf(a.Other.Id.Value, a.Hero.Id.Value));
        Assert.Contains(a.World.Crime.Cases, c => c.Kind == CrimeKind.Assault && c.Offender == a.Hero.Id.Value && c.Victim == a.Other.Id.Value);
        Assert.Equal(a.Hero.Id.Value, a.Other.Combat!.LastIncomingBy);
    }

    [Theory]
    [InlineData("npc.health:-30")]
    [InlineData("transfer.health:20:from-target")]
    public void Direct_harm_that_kills_is_a_homicide(string effect)
    {
        var a = Of(3, Power("toque", $"\"{effect}\""), "toque", apart: 1);
        a.Other.SetHealth(20);
        Assert.True(Use(a, "toque", a.Other).Applied);
        Assert.False(a.Other.IsAlive);
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.Homicide);
    }

    [Theory]
    [InlineData("combat.strike:30")]
    [InlineData("npc.health:-30")]
    [InlineData("transfer.hunger:5:from-target")]
    public void Direct_harm_needs_reach_and_sight_and_the_refusal_costs_nothing(string effect)
    {
        var a = Of(3, Power("toque", $"\"{effect}\"", costs: "\"energy.spend:10\"", extra: "\"Energy\": { \"Max\": 50, \"Start\": 1 }"), "toque", apart: 6);
        var far = Use(a, "toque", a.Other);
        Assert.False(far.Applied);
        Assert.Contains("longe demais", far.Reason);

        var (_, before, _, _) = PowerMobilityTests.Crossing(a);
        Place(a.World, a.Hero, before);
        Place(a.World, a.Other, new CellCoord(before.X + 2, before.Y)); // a célula seguinte já é o prédio
        var hidden = Use(a, "toque", a.Other);
        Assert.False(hidden.Applied);
        Assert.True(hidden.Reason!.Contains("parede", StringComparison.Ordinal) || hidden.Reason.Contains("longe", StringComparison.Ordinal), hidden.Reason);
        Place(a.World, a.Hero, new CellCoord(before.X + 1, before.Y));
        Assert.Contains("parede", Use(a, "toque", a.Other).Reason);
        Assert.Equal((100, 50.0), (a.Other.Health, a.Energy));
        Assert.Empty(a.World.Crime!.Cases);
    }

    [Fact]
    public void What_is_taken_from_someone_is_what_the_other_gets()
    {
        var a = Of(3, Power("toque", "\"transfer.health:30:from-target\"") + "," + Power("couro", "\"combat.resist:all:50\"", mode: "Passive"), "toque", apart: 1);
        Assert.True(LivingWorld.Simulation.Extraordinary.Systems.ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, "couro").IsSuccess);
        a.Hero.SetHealth(40);
        Assert.True(Use(a, "toque", a.Other).Applied);
        Assert.Equal((85, 55), (a.Other.Health, a.Hero.Health)); // a resistência segurou metade
    }

    [Fact]
    public void Harm_around_the_carrier_spares_who_is_behind_a_wall()
    {
        var a = Of(3, Power("calor", "\"area:radius:3\", \"npc.health:-20\""), "calor");
        var (_, before, _, _) = PowerMobilityTests.Crossing(a, margin: 2);
        Place(a.World, a.Hero, new CellCoord(before.X + 1, before.Y));
        Place(a.World, a.Other, new CellCoord(before.X, before.Y));
        var inside = Bystanders(a, 1)[0];
        Place(a.World, inside, new CellCoord(before.X + 3, before.Y));
        inside.SetHealth(100);
        Assert.True(Use(a, "calor").Applied);
        Assert.Equal(80, a.Other.Health);
        Assert.Equal(100, inside.Health);
    }

    [Fact]
    public void A_shot_already_out_arrives_after_the_shooter_dies()
    {
        var a = Of(3, Bolt, "dardo", apart: 8, player: false);
        Assert.True(Use(a, "dardo", a.Other).Applied);
        NpcDeath.Apply(a.World, a.Ctx, a.Hero, WorldEventKind.Death, "teste");
        a.Fast(700);
        Assert.True(a.Other.Health < 100);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_falls_asleep_or_is_held_during_the_windup_loses_the_throw(bool held)
    {
        var a = Of(3, Power("dardo", "\"combat.projectile:fogo:24:40:20\"", extra: "\"Cast\": { \"EffectId\": \"risco\", \"WindupMs\": 600 }")
            + "," + Power("laço", "\"combat.grab:20:4000\""), "dardo", apart: 6, player: false);
        Assert.True(Use(a, "dardo", a.Other).Applied);
        if (held)
        {
            Assert.True(LivingWorld.Simulation.Extraordinary.Systems.ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, "laço").IsSuccess);
            Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Other, "laço", a.Hero.Id, null).Value!.Applied);
        }
        else a.Hero.SetCurrentActionAtMs(ActionType.Sleep, a.World.CurrentDate.TotalMilliseconds);
        a.Fast(1500);
        Assert.Equal(100, a.Other.Health);
    }

    [Fact]
    public void A_wall_shelters_from_a_burst()
    {
        var a = Of(3, Bang, "estouro");
        var (building, before, _, _) = PowerMobilityTests.Crossing(a, margin: 2);
        var inside = Bystanders(a, 1)[0];
        Place(a.World, a.Hero, before);
        Place(a.World, a.Other, new CellCoord(before.X + 1, before.Y));
        Place(a.World, inside, new CellCoord(before.X + 3, before.Y));
        inside.SetHealth(100);
        Assert.True(Use(a, "estouro", null, before).Applied);
        Assert.True(!a.Other.IsAlive || a.Other.Health < 100);
        Assert.Equal(100, inside.Health);
        Assert.True(building.DamagePm > 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_projectile_stops_in_whoever_is_in_its_way_and_goes_on_if_they_leave(bool stays)
    {
        var a = Of(3, Bolt, "dardo", apart: 8);
        var start = PlayerGround.PoseOf(a.World, a.Hero);
        var between = Bystanders(a, 1)[0];
        Place(a.World, between, new CellCoord(start.X + 5, start.Y));
        between.SetHealth(100);
        Assert.True(Use(a, "dardo", a.Other).Applied);
        a.Fast(100);
        if (!stays) Place(a.World, between, new CellCoord(start.X + 5, start.Y + 3));
        a.Fast(500);
        Assert.Equal(stays, between.Health < 100);
        Assert.Equal(!stays, a.Other.Health < 100);
    }

    [Fact]
    public void An_npc_does_not_shoot_through_a_third_person()
    {
        var a = Of(3, Bolt, "dardo", apart: 6, player: false);
        var start = PlayerGround.PoseOf(a.World, a.Hero);
        a.Hero.ImprintPersonality(a.Hero.Personality with { Agreeableness = 10 });
        var between = Bystanders(a, 1)[0];
        Place(a.World, between, new CellCoord(start.X + 3, start.Y));
        Assert.False(PowerConduct.Answer(a.World, a.Ctx, a.Hero, a.Other));
        Place(a.World, between, new CellCoord(start.X + 3, start.Y + 3));
        Assert.True(PowerConduct.Answer(a.World, a.Ctx, a.Hero, a.Other));
    }

    // --- a vontade de quem é conduzido ---

    [Theory]
    [InlineData("estouro", false)]
    [InlineData("estouro", true)]
    [InlineData("dardo", true)]
    [InlineData("calor", null)]
    public void The_will_weighs_everyone_the_use_would_hurt_wherever_it_aims(string power, bool? ground)
    {
        var a = Of(3, $"{Bang}, {Bolt}, " + Power("calor", "\"area:radius:3\", \"npc.health:-20\""), power, apart: 3, player: false);
        a.Hero.ImprintPersonality(a.Hero.Personality with { EmotionalStability = 70, Conscientiousness = 70, Impulsivity = 30, Altruism = 95, Loyalty = 50 });
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        Assert.True(a.Service.Incarnate(a.World, a.Hero.Id, "alan", PossessionMode.Common).IsSuccess);
        Place(a.World, a.Hero, at);
        a.Fast(0);
        var there = PlayerGround.PoseOf(a.World, a.Other);
        a.ClearOutdoors(there, 9); // só o alvo pesa: a gente da lavoura ali perto também contaria
        string hash = a.Hash();
        var used = ground switch
        {
            true => a.Service.UsePower(a.World, "alan", power, null, there.X, there.Y),
            false => a.Service.UsePower(a.World, "alan", power, a.Other.Id.Value, null, null),
            _ => a.Service.UsePower(a.World, "alan", power, null, null, null),
        };
        Assert.StartsWith(PlayerCommands.Refused, used.Error);
        Assert.Equal(hash, a.Hash());
        Assert.True(a.Service.Log.Records[^1].Refused);

        Place(a.World, a.Other, new CellCoord(at.X + 30, at.Y)); // sem ninguém ali, o mesmo uso sai
        if (ground == true) Assert.True(a.Service.UsePower(a.World, "alan", power, null, there.X, there.Y).IsSuccess);
    }

    // --- dano a prédio ---

    private static (PowerArena A, Building House, Npc Owner) Home(bool own = false)
    {
        var a = Of(3, Bang, "estouro", player: false, layout: LivingWorld.Domain.Cities.CityLayoutRules.Default with { Streets = LivingWorld.Domain.Cities.StreetRules.Default });
        var world = a.World;
        var home = world.Households.First(h => !h.IsEmpty && h.Dwelling is { } d && world.FindBuilding(d) is { Position: not null } b && PlayerGround.DoorOf(b) is not null
            && h.Members.Contains(a.Hero.Id) == own && world.FindNpc(h.Head) is { IsAlive: true });
        var house = world.FindBuilding(home.Dwelling!.Value)!;
        foreach (var npc in world.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.CurrentLocation == house.Position)) Place(world, npc, new CellCoord(1, 1));
        a.ClearOutdoors(PlayerGround.DoorOf(house)!.Value.Doorstep, 9); // a lavoura encosta na frente da casa: quem trabalha nela seria ferido, e o caso seria outro
        return (a, house, world.FindNpc(new NpcId(RepairWorks.OwnerOf(world, house).Owner))!);
    }

    private static void Blast(PowerArena a, Building house)
    {
        var door = PlayerGround.DoorOf(house)!.Value;
        Place(a.World, a.Hero, door.Doorstep); // da rua: quem está dentro fica abrigado
        Assert.True(Use(a, "estouro", null, door.Door).Applied);
    }

    [Fact]
    public void Breaking_a_house_is_a_case_against_the_author_worth_the_repair()
    {
        var (a, house, owner) = Home();
        var world = a.World;
        owner.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        owner.EnterBuilding(house.Id, new FloorLevel(0), InsideCell(house));
        owner.SetHealth(100);
        Blast(a, house);
        var open = Assert.Single(world.Crime!.Cases, c => c.Kind == CrimeKind.Damage && c.Victim == owner.Id.Value);
        Assert.Equal((a.Hero.Id.Value, a.Hero.Id.Value), (open.Offender, open.Accused));
        Assert.Equal(RepairWorks.CostOf(world, house.DamagePm), open.Value);
        Assert.Equal("dano", world.Crime.GrudgeOf(owner.Id.Value, a.Hero.Id.Value)!.Motive);
        Assert.Equal(0, Justice.InfamyOf(world, a.Hero.Id.Value, world.CurrentDate.TotalHours).Violent);
        Assert.Equal("dano", Justice.KindName(open.Kind));

        long first = open.Value;
        Blast(a, house); // no mesmo dia, o mesmo caso cresce
        Assert.Same(open, Assert.Single(world.Crime.Cases, c => c.Kind == CrimeKind.Damage && c.Victim == owner.Id.Value));
        Assert.True(open.Value > first);
    }

    [Fact]
    public void The_sentence_for_a_broken_house_gives_the_value_back_to_the_owner_and_no_coin_is_made()
    {
        var (a, house, owner) = Home();
        var world = a.World;
        long Money() => world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(p => p.Treasury.Amount) + world.Cities.Sum(c => c.Treasury.Amount);
        a.Hero.CreditWallet(new Money(1000));
        long total = Money(), had = owner.Wallet.Amount;
        world.Crime!.Cases.Clear();
        for (int day = 0; day < 200 && owner.Wallet.Amount == had; day++)
        {
            if (world.Crime.Cases.Count == 0)
                world.Crime.Cases.Add(new CrimeCase
                {
                    Id = world.Crime.NextCaseId++,
                    Kind = CrimeKind.Damage,
                    Offender = a.Hero.Id.Value,
                    Accused = a.Hero.Id.Value,
                    Victim = owner.Id.Value,
                    City = house.City.Value,
                    Tick = world.CurrentDate.TotalHours,
                    Value = 40,
                    Good = "predio",
                    Motive = "poder",
                    Witnesses = 9,
                    ReportedBy = owner.Id.Value,
                });
            Justice.Daily(world, a.Ctx, day);
        }
        Assert.Equal((had + 40, total), (owner.Wallet.Amount, Money()));
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.Verdict && e.Payload.Contains("|dano|culpado|", StringComparison.Ordinal));
    }

    private static CellCoord InsideCell(Building house) => LivingWorld.Simulation.Cities.BuildingLayoutCache.Of(house).GroundCells.First();

    [Fact]
    public void Breaking_the_own_house_is_nobody_elses_business()
    {
        var (a, house, _) = Home(own: true);
        Blast(a, house);
        Assert.True(house.DamagePm > 0);
        Assert.DoesNotContain(a.World.Crime!.Cases, c => c.Kind == CrimeKind.Damage && c.Victim == RepairWorks.OwnerOf(a.World, house).Owner);
    }
}
