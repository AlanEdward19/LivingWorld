using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Wells;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#746: quem joga age no incêndio por escolha: entra na fila dos baldes, enche e joga um balde, tira gente de dentro. Quem ajudou fica na lembrança da casa.</summary>
public class FirePlayerTests
{
    private const int Step = 300_000;
    private static readonly FireRules Rules = FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0, GrowthPerStep = 0.05, HelperHurtPerStep = 0, HelpWill = 0, HelpWillAltruism = 0 };

    private static (FireWorlds V, Building House, ActiveFire Fire, Npc Player) Scene(FireRules? rules = null, int heat = 150)
    {
        var v = new FireWorlds(3, rules ?? Rules);
        v.Weather(true);
        var house = v.SleepingHouse();
        var homes = v.World.Households.Where(h => h.Dwelling == house.Id).Select(h => h.Id).ToHashSet();
        var player = v.World.AliveNpcIndex.Alive.First(n => n.Household is { } h && !homes.Contains(h) && n.City == house.City && FireCrew.CanFight(v.World, v.World.FireRules!, n) && n.AgeYears(v.World.CurrentDate) is >= 20 and <= 50);
        Assert.True(player.Incarnate("p1").IsSuccess);
        player.MarkPlayerCharacter("p1");
        player.ChooseCare(false);
        var fire = Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, heat)!;
        var box = Fires.BoxOf(v.World, fire);
        Put(v, player, FireCrew.SpotsAround(v.World, fire, house).First(c => Fires.Gap(box, (c.X, c.Y, c.X, c.Y)) is > 0 and <= 4));
        return (v, house, fire, player);
    }

    private static void Put(FireWorlds v, Npc npc, CellCoord at)
    {
        npc.ExitBuilding();
        npc.SetFine(null);
        Kidnapping.Put(npc, at, v.World.CurrentDate.TotalHours);
        npc.SetControlledAction(ActionType.Idle);
    }

    private static InteractionOffer? Offered(FireWorlds v, Npc npc, string verb) => PlayerInteractions.Offers(v.World, npc).FirstOrDefault(o => o.Verbs.Contains(verb));

    [Fact]
    public void Standing_by_the_fire_does_nothing_until_the_player_chooses_to_fight_it()
    {
        int Heat(bool joins)
        {
            var (v, _, fire, player) = Scene();
            if (joins)
            {
                var offer = Offered(v, player, "douse")!;
                Assert.Equal("fire", offer.Kind);
                Assert.True(PlayerInteractions.Interact(v.World, v.Ctx, player, "fire", offer.Id, "douse").IsSuccess);
                var busy = PlayerTasks.Of(v.World, player)!;
                Assert.Equal(("douse", "Apagando o incêndio"), (busy.Pose, busy.Label));
                Assert.Null(Offered(v, player, "douse")); // já está na fila
            }

            for (int i = 0; i < 3; i++) v.Clock.Tick(v.World, Step);
            return v.World.Fire!.Active.Contains(fire) ? fire.HeatPm : 0;
        }

        Assert.True(Heat(true) < Heat(false));
    }

    [Fact]
    public void Letting_go_of_the_bucket_frees_the_body_and_the_house_still_thanks_for_it()
    {
        var (v, house, fire, player) = Scene();
        var home = v.World.Households.First(h => h.Dwelling == house.Id && !h.IsEmpty);
        var bond = v.World.GetOrCreateRelationship(new RelationshipKey(home.Head, player.Id), v.Ctx.CurrentTick);
        double before = bond.Affection + bond.Trust;
        Assert.True(PlayerInteractions.Interact(v.World, v.Ctx, player, "fire", fire.Id, "douse").IsSuccess);
        v.Clock.Tick(v.World, Step);
        Assert.True(PlayerTasks.Interrupt(v.World, v.Ctx, player).IsSuccess);
        Assert.Null(player.BodyTask);
        v.Clock.Tick(v.World, Step);
        Assert.DoesNotContain(fire.Crew, h => h.Npc == player.Id.Value);
        for (int i = 0; i < 400 && v.World.Fire!.Burning; i++) v.Clock.Tick(v.World, Step);
        Assert.False(v.World.Fire!.Burning);
        Assert.True(bond.Affection + bond.Trust > before);
    }

    [Fact]
    public void Who_only_watched_is_not_thanked()
    {
        var (v, house, _, player) = Scene();
        var home = v.World.Households.First(h => h.Dwelling == house.Id && !h.IsEmpty);
        var bond = v.World.GetOrCreateRelationship(new RelationshipKey(home.Head, player.Id), v.Ctx.CurrentTick);
        double before = bond.Affection + bond.Trust;
        for (int i = 0; i < 400 && v.World.Fire!.Burning; i++) v.Clock.Tick(v.World, Step);
        Assert.True(bond.Affection + bond.Trust <= before);
    }

    [Fact]
    public void The_bucket_filled_at_the_water_is_thrown_on_the_fire_and_the_water_is_counted()
    {
        var (v, _, fire, player) = Scene();
        var beside = player.CurrentLocation;
        Assert.Null(Offered(v, player, "pour")); // de mãos vazias não há o que jogar
        var spring = v.World.Map.Cells.Where(c => c.HasWater).Select(c => c.Coord).Where(c => Fires.Gap(v.World, fire, c) <= Rules.WaterCells).OrderBy(c => Fires.Gap(v.World, fire, c)).ThenBy(c => c.Y).ThenBy(c => c.X).First();
        Put(v, player, spring);
        var water = new ResourceType(v.World.EconomyRules.WaterResourceId);
        long made = v.World.ResourceProduced.GetValueOrDefault(water), used = v.World.ResourceConsumed.GetValueOrDefault(water);

        var fill = PlayerInteractions.Interact(v.World, v.Ctx, player, "fire", fire.Id, "bucket");
        Assert.True(fill.IsSuccess, fill.Error);
        long units = fill.Value!.Quantity;
        Assert.True(units > 0);
        Assert.Equal(units, v.World.ResourceProduced.GetValueOrDefault(water) - made);
        Assert.Null(Offered(v, player, "bucket")); // cheio

        Put(v, player, beside);
        int heat = fire.HeatPm;
        var pour = PlayerInteractions.Interact(v.World, v.Ctx, player, "fire", fire.Id, "pour");
        Assert.True(pour.IsSuccess, pour.Error);
        Assert.Equal(units, pour.Value!.Quantity);
        Assert.Equal(units, v.World.ResourceConsumed.GetValueOrDefault(water) - used);
        Assert.Equal(0, v.World.Invention!.CarriedQuantity(player.Id.Value, water.Id));
        Assert.True(fire.HeatPm < heat);
        Assert.False(PlayerInteractions.Interact(v.World, v.Ctx, player, "fire", fire.Id, "pour").IsSuccess);
    }

    [Fact]
    public void The_bucket_filled_at_a_paid_well_lowers_it_and_pays_the_owner_like_any_jar()
    {
        var (v, house, fire, player) = Scene();
        var world = v.World;
        var owner = world.Households.First(h => !h.IsEmpty && h.Id != player.Household && h.Dwelling is { } d && d != house.Id && world.FindNpc(h.Head) is { IsAlive: true });
        var at = player.CurrentLocation;
        var well = new Well { Id = 9_999, City = house.City.Value, X = at.X, Y = at.Y, Building = owner.Dwelling!.Value.Value, Access = WellAccess.Paid, Price = 2, Level = 500, BuiltTick = world.CurrentDate.TotalHours };
        (world.Ground!.Wells ??= []).Add(well);
        world.Ground.WellVersion++;
        player.CreditWallet(new Money(50));
        var head = world.FindNpc(WellSources.Owner(world, well)!.Head)!;
        long purse = player.Wallet.Amount, theirs = head.Wallet.Amount;

        var fill = PlayerInteractions.Interact(world, v.Ctx, player, "fire", fire.Id, "bucket");
        Assert.True(fill.IsSuccess, fill.Error);
        Assert.Equal((500 - fill.Value!.Quantity, fill.Value.Quantity), (well.Level, well.Drawn));
        Assert.Equal((purse - 2, theirs + 2), (player.Wallet.Amount, head.Wallet.Amount));

        world.Invention!.Carry(player.Id.Value, world.EconomyRules.WaterResourceId, -(int)fill.Value.Quantity);
        well.Dry = true; // seco, não há de onde encher
        Assert.Null(Offered(v, player, "bucket"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_player_takes_out_who_sleeps_or_has_fainted_and_comes_out_free(bool fainted)
    {
        var (v, house, fire, player) = Scene(Rules with { DangerPm = 1000, NoticeCells = 0, WakePerStep = 0 });
        var who = v.Sleepers(house.Id.Value).First(n => n.AgeYears(v.World.CurrentDate) >= 18);
        var bond = v.World.GetOrCreateRelationship(new RelationshipKey(who.Id, player.Id), v.Ctx.CurrentTick);
        double before = bond.Affection + bond.Trust;
        if (fainted)
        {
            who.SetControlledAction(ActionType.Idle);
            who.SetBodyTask(new BodyTask(Simulation.Objects.Fainting.FaintAction, v.Ctx.CurrentMs, v.Ctx.CurrentMs + 20 * Step));
        }

        Put(v, player, PlayerGround.PoseOf(v.World, who));
        Assert.Equal(house.Id.Value, PlayerGround.InsideBuilding(v.World, player));
        var offer = Offered(v, player, "rescue");
        Assert.NotNull(offer);
        var done = PlayerInteractions.Interact(v.World, v.Ctx, player, "person", who.Id.Value, "rescue");
        Assert.True(done.IsSuccess, done.Error);
        for (int i = 0; i < 40; i++) v.Clock.Tick(v.World, 15_000);
        Assert.NotEqual(house.Id.Value, PlayerGround.InsideBuilding(v.World, who));
        Assert.True(bond.Affection + bond.Trust > before);
        if (fainted) Assert.NotEqual(house.Id.Value, PlayerGround.InsideBuilding(v.World, player));
        Assert.False(Fires.Holds(player));
        Assert.Equal("p1", player.ControllerId);
        Assert.NotEqual(ActionType.Travel, player.CurrentAction);
        Assert.True(v.World.Fire!.Active.Contains(fire) || !v.World.Fire.Burning);
    }

    [Fact]
    public void Without_a_fire_nothing_is_offered_and_a_save_in_the_middle_keeps_who_helped()
    {
        var (v, _, fire, player) = Scene();
        Assert.True(PlayerInteractions.Interact(v.World, v.Ctx, player, "fire", fire.Id, "douse").IsSuccess);
        string before = WorldSnapshot.Serialize(v.World);
        v.Reload();
        Assert.Equal(before, WorldSnapshot.Serialize(v.World));
        Assert.Equal([player.Id.Value], v.World.Fire!.Active.Single().Helped);

        var calm = new FireWorlds(3, Rules);
        var other = calm.World.FindNpc(player.Id)!;
        Assert.DoesNotContain(PlayerInteractions.Offers(calm.World, other), o => o.Kind == "fire" || o.Verbs.Contains("rescue"));
    }
}
