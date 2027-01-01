using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#1050: quem é levado de dentro de casa sai do cômodo. Antes o corpo mudava de lugar e o prédio, o andar e a célula de dentro ficavam:
/// deitada, a vítima contava como "na própria casa" e a ocupação a deixava na própria cama o cativeiro inteiro.</summary>
public sealed class KidnappedPose1050Tests
{
    private static readonly CrimeRules Rules = CrimeRules.Default with
    {
        Justice = new JusticeRules { WitnessSeeChance = 0, SleepingSeeChance = 0 },
        Kidnapping = new KidnappingRules { EscapePerDay = 0, SearchFindPerDay = 0 },
    };

    private static (WorldState World, TickContext Ctx, Npc Captor, Npc Victim, Household Jail, Household Home) Scene(bool sameBuilding = false)
    {
        var (world, _) = ScenarioRunner.Create(17, crimeRules: Rules);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        long now = world.CurrentDate.TotalHours;
        var homes = world.Households.Where(h => !h.IsEmpty && h.Dwelling is { } d && world.FindBuilding(d) is { Position: not null }).OrderBy(h => h.Id.Value).ToList();
        Npc Grown(Household h) => h.Members.Select(m => world.FindNpc(m)!).Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 20).OrderBy(n => n.Id.Value).First();
        var home = homes[0];
        var victim = Grown(home);
        var jail = homes.First(h => h.Id != home.Id && h.City == home.City && h.Dwelling != home.Dwelling);
        var captor = Grown(jail);
        if (sameBuilding) jail = MoveIn(world, captor, home);

        victim.MoveTo(home.Location, now);
        victim.SetCurrentAction(ActionType.Sleep, now);
        new BuildingOccupancySystem().Tick(world, ctx);
        Assert.Equal(home.Dwelling, victim.Interior?.Building); // a cena: a vítima dorme no cômodo dela
        return (world, ctx, captor, victim, jail, home);
    }

    /// <summary>O sequestrador passa a morar noutra unidade do prédio da vítima.</summary>
    private static Household MoveIn(WorldState world, Npc captor, Household home)
    {
        var unit = new Household(new HouseholdId(world.Households.Max(h => h.Id.Value) + 1), home.Location, captor.Id, [captor.Id], city: home.City, dwelling: home.Dwelling);
        world.FindHousehold(captor.Household!.Value)!.RemoveMember(captor.Id);
        world.AddHousehold(unit);
        captor.JoinHousehold(unit.Id);
        return unit;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_kidnapped_leave_the_room_they_were_taken_from_and_stay_out_of_it_while_held(bool sameBuilding)
    {
        var (world, ctx, captor, victim, jail, _) = Scene(sameBuilding);
        var bed = victim.Interior;
        victim.SetFine(new FinePose(victim.CurrentLocation.X * 1000, victim.CurrentLocation.Y * 1000, 0, 0, 0));

        Kidnapping.Abduct(world, ctx, captor, victim, "posse", 0, world.Rng.OneShot("k"));

        var cell = CaptiveRoom.CellIn(world, jail); // #1123: o cativeiro é um cômodo da casa de quem sequestrou, não a célula dela
        Assert.NotEqual(bed, victim.Interior);
        Assert.Equal(jail.Dwelling, victim.Interior?.Building);
        Assert.Null(victim.Fine);
        Assert.Equal(cell, PlayerGround.PoseOf(world, victim));

        // a hora do cativeiro e a ocupação dos prédios, como na vila: ninguém volta para a cama de casa
        for (int hour = 0; hour < 3; hour++)
        {
            world.CurrentDate = world.CurrentDate.AddHours(1);
            Assert.True(Kidnapping.Hold(world, victim, world.CurrentDate.TotalHours));
            new BuildingOccupancySystem().Tick(world, ctx);
            Assert.Equal(jail.Dwelling, victim.Interior?.Building);
            Assert.Equal(cell, PlayerGround.PoseOf(world, victim));
        }
    }

    /// <summary>#165: a guarda também leva alguém de dentro de casa: ele sai do cômodo e a ocupação dos prédios não o põe de volta na cama. O banido
    /// escondido na própria casa pode ficar nela.</summary>
    [Fact]
    public void The_arrested_leave_the_room_and_who_hides_at_home_may_keep_it()
    {
        var (world, ctx, _, accused, _, home) = Scene();
        var room = accused.Interior!;
        var square = world.FindActiveCity(accused.City)!.Location;
        Assert.True(CourtCustody.Arrest(world, ctx, accused, 0, "furto", "guarda"));
        Assert.Null(accused.Interior);
        for (int hour = 0; hour < 3; hour++)
        {
            world.CurrentDate = world.CurrentDate.AddHours(1);
            if (hour == 1) accused.EnterBuilding(room.Building, room.Floor, room.LocalCell); // o save de antes
            Assert.True(CourtCustody.Hold(world, accused, world.CurrentDate.TotalHours));
            new BuildingOccupancySystem().Tick(world, ctx);
            Assert.Null(accused.Interior);
            Assert.Equal(square, PlayerGround.PoseOf(world, accused));
        }

        CourtCustody.Put(world, accused, CustodyKind.Hidden, 0, home.Location, null, world.CurrentDate.TotalHours);
        accused.EnterBuilding(room.Building, room.Floor, room.LocalCell);
        Assert.True(CourtCustody.Hold(world, accused, world.CurrentDate.TotalHours));
        Assert.Equal(room.Building, accused.Interior?.Building);
    }

    [Fact]
    public void A_world_saved_with_the_captive_still_in_the_old_room_is_put_right_in_the_next_hour()
    {
        var (world, ctx, captor, victim, jail, home) = Scene();
        var room = victim.Interior!;
        Kidnapping.Abduct(world, ctx, captor, victim, "posse", 0, world.Rng.OneShot("k"));
        victim.EnterBuilding(room.Building, room.Floor, room.LocalCell); // o save de antes da correção
        Assert.NotEqual(home.Location, jail.Location);

        Kidnapping.Hold(world, victim, world.CurrentDate.TotalHours);

        Assert.Equal(CaptiveRoom.CellIn(world, jail), PlayerGround.PoseOf(world, victim));
    }

    [Fact]
    public void Who_is_let_go_is_at_home_and_not_in_a_room_of_the_captor()
    {
        var (world, ctx, captor, victim, jail, home) = Scene();
        Kidnapping.Abduct(world, ctx, captor, victim, "posse", 0, world.Rng.OneShot("k"));
        var cell = BuildingLayoutCache.Of(world.FindBuilding(jail.Dwelling!.Value)!).WalkableByFloor[0][0].Cell;
        Assert.True(InteriorEntry.TryEnter(world, victim, jail.Dwelling!.Value, FloorLevel.Ground, cell).IsSuccess);

        captor.Die(world.CurrentDate); // sem sequestrador, o cativeiro acaba no dia seguinte
        world.CurrentDate = world.CurrentDate.AddHours(world.Calendar.HoursPerDay);
        Kidnapping.Daily(world, new TickContext(world, world.Rng, world.Scheduler), 1);

        Assert.Null(world.Crime!.CaptivityOf(victim.Id.Value));
        Assert.Equal(home.Location, PlayerGround.PoseOf(world, victim));
    }
}
