using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Hearth;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#1338: a casa aquecida (#189) e o celeiro (#167) com o incêndio (#210): sem lenha nem luz não há fagulha, a lenha guardada alimenta o fogo, a safra
/// do celeiro queima com a fazenda e quem mora de favor se aquece ao fogo de quem o acolheu.</summary>
public class FireHearthCrossingTests
{
    private const int Step = 300_000;
    private static readonly FireCause Cooking = new("cozinha", FireCause.Hearth, 0.007), Heating = new("lareira", FireCause.Heating, 0.005) { BelowC = 100 }, Lamp = new("candeia", FireCause.Lamp, 0.002);

    private static ResourceType Wood(WorldState world) => new(world.HearthRules!.FuelResourceId);

    /// <summary>Tira a lenha e a luz das casas de <paramref name="homes"/>, com a brasa do dia.</summary>
    private static void Strip(WorldState world, IEnumerable<long> homes)
    {
        var bare = homes.ToHashSet();
        foreach (var household in world.Households)
        {
            if (household.Dwelling is not { } roof || !bare.Contains(roof.Value)) continue;
            if (household.Stock.GetValueOrDefault(Wood(world)) is > 0 and var units) household.Withdraw(Wood(world), units);
            if (world.Hearth!.House(household.Id.Value) is { } house) (house.BurnedMilli, house.EmberMilli, house.LampOn) = (0, 0, false);
        }
    }

    private static List<long> Drawn(FireWorlds v, FireCause cause, int draws = 400) =>
        [.. Enumerable.Range(0, draws).Select(i => FireSystem.TendedHome(v.World, v.Ctx, v.World.FireRules!, cause, i)).OfType<long>()];

    /// <summary>Uma noite de inverno, todos acordados em casa.</summary>
    private static FireWorlds Evening()
    {
        var v = new FireWorlds(hours: 24 + 21);
        foreach (var npc in v.World.AliveNpcIndex.Alive)
            if (npc.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Sleep) npc.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, v.Ctx.CurrentMs);
        return v;
    }

    [Theory]
    [InlineData(FireCause.Hearth)]
    [InlineData(FireCause.Heating)]
    [InlineData(FireCause.Lamp)]
    public void A_house_without_firewood_or_light_starts_no_fire_and_its_risk_does_not_move_to_the_neighbour(string kind)
    {
        var cause = kind switch { FireCause.Hearth => Cooking, FireCause.Heating => Heating, _ => Lamp };
        var v = Evening();
        foreach (var house in v.World.Hearth!.Houses) (house.BurnedMilli, house.LampOn) = (1000, true); // controle: todas acesas
        var all = Drawn(v, cause);
        var homes = all.Distinct().Order().ToList();
        Assert.Equal(400, all.Count);
        Assert.True(homes.Count >= 3, $"só {homes.Count} casas com gente");

        var bare = homes.Take(homes.Count / 2).ToList();
        Strip(v.World, bare);
        var half = Drawn(v, cause);
        Assert.Equal(all.Where(h => !bare.Contains(h)), half); // as mesmas fagulhas nas casas acesas, nem uma a mais

        Strip(v.World, homes);
        Assert.Empty(Drawn(v, cause));

        v.World.UseHearth(null); // sem a regra da lenha não se sabe quem tem: vale a conta de antes
        Assert.Equal(all, Drawn(v, cause));
    }

    [Fact]
    public void The_lamp_cause_draws_nothing_in_a_world_without_the_hearth_rule()
    {
        static int Fires(bool hearth)
        {
            var v = new FireWorlds(rules: FireWorlds.Quiet with { Causes = [Lamp with { Rate = 100 }] });
            if (!hearth) v.World.UseHearth(null);
            v.Clock.Run(v.World, 24); // a fagulha já marcada antes de a regra sair
            v.Log.Events.Clear();
            v.Clock.Run(v.World, 24 * 10);
            return v.Of(WorldEventKind.FireStarted).Count();
        }

        Assert.True(Fires(true) > 0);
        Assert.Equal(0, Fires(false));
    }

    [Fact]
    public void Stored_firewood_makes_the_house_burn_faster_and_burns_with_it()
    {
        static (int Burnt, long Wood) Burn(long units)
        {
            var v = new FireWorlds(rules: FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0, RuinPm = 1000 });
            v.Weather(true);
            var building = v.SleepingHouse();
            var homes = v.World.Households.Where(h => h.Dwelling == building.Id).ToList();
            foreach (var home in homes)
                if (home.Stock.GetValueOrDefault(Wood(v.World)) is > 0 and var had) home.Withdraw(Wood(v.World), had);
            if (units > 0) homes[0].Deposit(Wood(v.World), units);
            var fire = LivingWorld.Simulation.Fire.Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", building, 120)!;
            for (int i = 0; i < 8; i++) v.Clock.Tick(v.World, Step);
            return (fire.BurntPm, homes[0].Stock.GetValueOrDefault(Wood(v.World)));
        }

        var (bare, _) = Burn(0);
        var (stocked, left) = Burn(100);
        Assert.True(stocked > bare, $"com lenha {stocked}, sem {bare}");
        Assert.True(left < 100, $"sobraram {left}");
    }

    [Fact]
    public void The_barn_burns_with_the_farm_and_the_loss_is_told()
    {
        var v = new FireWorlds(rules: FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0 });
        v.Weather(true);
        var farm = v.World.Workplaces.First(w => v.World.FindCropAt(w.Location) is not null && w.Building is not null);
        var field = v.World.FindCropAt(farm.Location)!;
        field.Ripen(v.World.CurrentDate.TotalHours, 1000);
        field.StoreBarn(5000);
        long barn = field.Barn + field.SeedReserve;
        Assert.NotNull(Fires.IgniteBuilding(v.World, v.Ctx, "raio", v.World.FindBuilding(farm.Building!.Value)!, 700));
        for (int i = 0; i < 12 * 6 && v.World.Fire!.Burning; i++) v.Clock.Tick(v.World, Step);
        long lost = v.Of(WorldEventKind.ResourceLost).Where(p => p[0] == farm.Id.Value.ToString() && p[1] == field.CropResourceId.ToString()).Sum(p => long.Parse(p[2]));
        Assert.True(field.Barn + field.SeedReserve < barn / 2, $"sobraram {field.Barn + field.SeedReserve} de {barn}");
        Assert.True(lost >= barn / 2, $"perda contada {lost}");
    }

    [Fact]
    public void Who_lives_by_favour_warms_at_the_fire_of_the_host_and_goes_cold_with_it()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242);
        var ground = world.Ground!;
        ground.Lodgers.Clear();
        var families = world.Households.Where(h => !h.IsEmpty && h.Dwelling is not null).Take(2).ToList();
        var (host, guest) = (families[0], families[1]);
        world.MoveHousehold(guest, host.Dwelling!.Value, host.Location);
        world.Weather!.Day = 0;
        foreach (var region in world.Weather.Regions) region.MeanCenti = -500;
        foreach (var npc in guest.Members.Concat(host.Members).Select(m => world.FindNpc(m)!)) npc.TryDebitWallet(npc.Wallet);
        foreach (var family in families)
            if (family.Stock.GetValueOrDefault(Wood(world)) is > 0 and var had) family.Withdraw(Wood(world), had);
        foreach (var woods in world.Hearth!.Cities) woods.StandingMilli = 0; // nem na mata há o que catar

        (int Host, int Guest) Day(long hostWood, bool lodger)
        {
            if (hostWood > 0) host.Deposit(Wood(world), hostWood);
            ground.Lodgers.Clear();
            if (lodger) ground.Lodgers.Add(guest.Id.Value);
            foreach (var family in families) world.Hearth!.HouseOrNew(family.Id.Value).EmberMilli = 0;
            for (int i = 0; i < 2; i++) // a linha de quem acolhe pode ser a da véspera
            {
                world.Hearth!.Day = -1;
                new HearthSystem().Tick(world, new TickContext(world, world.Rng, world.Scheduler, new FireWorlds.Sink()));
            }

            return (world.Hearth!.House(host.Id.Value)!.ChillCenti, world.Hearth.House(guest.Id.Value)!.ChillCenti);
        }

        Assert.Equal((0, 0), Day(1000, lodger: true));
        var apart = Day(0, lodger: false); // controle: a mesma família sem a relação de favor não tem fogo nenhum
        Assert.Equal(0, apart.Host);
        Assert.True(apart.Guest > 0);
        host.Withdraw(Wood(world), host.Stock.GetValueOrDefault(Wood(world)));
        var both = Day(0, lodger: true);
        Assert.True(both.Host > 0 && both.Guest > 0, $"{both}");
    }
}
