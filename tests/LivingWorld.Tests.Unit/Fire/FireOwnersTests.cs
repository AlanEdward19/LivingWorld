using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Tenure;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#1338: de quem é a casa que o fogo levou, quem paga a obra, quem herda a conta, e a casa em chamas ou em ruína que ninguém oferece.</summary>
public sealed class FireOwnersTests
{
    private const int Day = 24;

    /// <summary>A vila com o livro das posses (#171) e o fogo ligado, sem causa sorteada.</summary>
    private static (WorldState World, WorldClock Clock, TickContext Ctx) Village(ulong seed = 5, int people = 40)
    {
        var (world, clock) = ScenarioRunner.Create(seed, initialPopulation: people, economyRules: ScenarioRunner.DefaultEconomyRules with { Tenure = TenureRules.Default });
        world.UseFire(FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0 });
        clock.Run(world, 2 * Day);
        return (world, clock, new TickContext(world, world.Rng, world.Scheduler, new FireWorlds.Sink()));
    }

    private static (HomeTitle Title, Building House, Household Home) Lived(WorldState world)
    {
        foreach (var t in world.Titles!.Homes)
            if (world.FindBuilding(new BuildingId(t.Building)) is { UnderWork: null, Position: not null } b && world.HouseholdsIn(b.Id) is { Count: 1 } homes && !homes[0].IsEmpty
                && BuildWorks.IsHouseType(world, b.BuildingTypeId)) return (t, b, homes[0]);
        throw new InvalidOperationException("sem casa habitada");
    }

    private static Npc Stranger(WorldState world, Household home) => world.AliveNpcIndex.Alive.First(n => n.City == home.City && n.Household != home.Id
        && n.AgeYears(world.CurrentDate) is >= 20 and < 50 && Deeds.TieOf(world, n.Id.Value, home).Length == 0);

    private static BuildWork Burn(WorldState world, WorldClock clock, TickContext ctx, Building house)
    {
        Assert.NotNull(Fires.IgniteBuilding(world, ctx, "cozinha", house, 900));
        for (int h = 0; h < 24 && world.Fire!.Burning; h++) clock.Tick(world);
        Assert.False(world.Fire!.Burning);
        return world.Ground!.Builds.Single(b => b.Building == house.Id.Value);
    }

    // ---------------------------------------------------------------- quem paga

    [Theory]
    [InlineData("dono")]
    [InlineData("comuna")]
    [InlineData("família")]
    public void The_registered_owner_pays_for_the_house_the_fire_took(string whose)
    {
        var (world, clock, ctx) = Village();
        var (title, house, home) = Lived(world);
        var landlord = Stranger(world, home);
        Deeds.Transfer(world, ctx, title, whose switch { "dono" => landlord.Id.Value, "comuna" => HomeTitle.Commune, _ => home.Head.Value }, "venda", 0);
        var work = Burn(world, clock, ctx, house);
        long payer = whose switch { "dono" => landlord.Household!.Value.Value, "comuna" => BuildWork.CityPays, _ => home.Id.Value };
        Assert.Equal(payer, work.Household);
        Assert.Equal(whose == "família" ? null : title.Owner, Assert.Single(world.Fire!.Displaced, d => d.Household == home.Id.Value).Landlord);

        BuildWorks.Finish(world, ctx, work);
        Assert.Equal(house.Id, home.Dwelling); // quem morava volta; o dono não se muda para a casa que aluga
        Assert.NotEqual(house.Id, world.FindHousehold(landlord.Household!.Value)!.Dwelling);
        Assert.Empty(world.Fire.Displaced);
    }

    /// <summary>#1426: o senhorio que muda de cidade, ou entra numa casa que vagou, larga a obra dele, não a da casa que outra família espera de volta.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_landlord_who_moves_away_still_rebuilds_the_house_of_the_tenant(bool toAnotherTown)
    {
        var (world, clock, ctx) = Village();
        var (title, house, home) = Lived(world);
        var landlord = Stranger(world, home);
        Deeds.Transfer(world, ctx, title, landlord.Id.Value, "venda", 0);
        var work = Burn(world, clock, ctx, house);
        var theirs = world.FindHousehold(landlord.Household!.Value)!;
        Assert.Equal(theirs.Id.Value, work.Household);

        BuildWorks.LeaveSites(world, ctx, theirs, toAnotherTown ? default(CityId) : null);

        Assert.Contains(work, world.Ground!.Builds);
        BuildWorks.Finish(world, ctx, work);
        Assert.Equal(house.Id, home.Dwelling);
    }

    /// <summary>A comuna refaz a casa dela com o tesouro: a obra anda sem a moeda de quem morava ali.</summary>
    [Fact]
    public void The_commune_rebuilds_its_house_out_of_the_treasury()
    {
        var (world, clock, ctx) = Village();
        var (title, house, home) = Lived(world);
        Deeds.Transfer(world, ctx, title, HomeTitle.Commune, "venda", 0);
        var work = Burn(world, clock, ctx, house);
        world.FindActiveCity(house.City)!.CreditTreasury(new Money(200_000));
        // e com ferramenta (#205) e a mata longe (duas árvores perto da vila) a obra desta vila vai a 420 dias; sem essa regra, 225
        // dois anos de folga (#1444): aqui importa quem paga, não a pressa; em 48 vilas a obra leva de 100 a 900 dias com ou sem os pedidos
        for (int d = 0; d < 720 && house.UnderWork is not null; d++) clock.Run(world, Day);
        Assert.Null(house.UnderWork);
        Assert.Equal(BuildWork.CityPays, work.Household);
        Assert.Equal(0, world.Fire!.DamageOf(house.Id.Value));
        Assert.True(home.IsEmpty || home.Dwelling is not null);
    }

    /// <summary>O id 0 é uma pessoa como as outras: a casa dela é dela.</summary>
    [Fact]
    public void A_landlord_whose_id_is_zero_is_still_the_landlord()
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 263;
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        world.UseFire(FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0 });
        clock.Run(world, 3 * Day);
        var zero = world.FindNpc(new NpcId(0))!;
        var tenant = world.Households.First(h => !h.IsEmpty && h.Dwelling is not null && h.Id != zero.Household && world.Careers!.TenancyOf(h.Id.Value) is null);
        world.Careers!.SetTenancy(tenant.Id.Value, 0);
        var house = world.FindBuilding(tenant.Dwelling!.Value)!;
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new FireWorlds.Sink());
        FireHomes.Unhouse(world, ctx, tenant, house);
        Assert.Equal(0, Assert.Single(world.Fire!.Displaced).Landlord);
        Assert.Equal((zero.Household!.Value.Value, 0L), FireHomes.Payer(world, tenant, house));

        tenant.Evict(world.CurrentDate.TotalHours);
        Assert.True(FireHomes.Rehouse(world, ctx, house)); // era de outro
        Assert.Equal(0, world.Careers.TenancyOf(tenant.Id.Value)?.Landlord);
    }

    // ---------------------------------------------------------------- o dono morre com a casa no chão

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void When_the_landlord_dies_during_the_works_the_new_owner_carries_on(bool heir)
    {
        var (world, clock, ctx) = Village();
        var (title, house, home) = Lived(world);
        var landlord = world.AliveNpcIndex.Alive.First(n => n.City == home.City && n.Household != home.Id && n.AgeYears(world.CurrentDate) >= 20 && Deeds.TieOf(world, n.Id.Value, home).Length == 0
            && (Heirs(world, n).Any(h => Deeds.TieOf(world, h.Id.Value, home).Length == 0)));
        Deeds.Transfer(world, ctx, title, landlord.Id.Value, "venda", 0);
        var work = Burn(world, clock, ctx, house);
        Assert.Equal(landlord.Household!.Value.Value, work.Household);
        if (!heir) foreach (var kin in Heirs(world, landlord)) NpcDeath.Apply(world, ctx, kin, LivingWorld.Domain.History.WorldEventKind.Accident, "queda");
        NpcDeath.Apply(world, ctx, landlord, LivingWorld.Domain.History.WorldEventKind.Accident, "queda");
        clock.Run(world, 2 * Day);

        Assert.NotEqual(landlord.Id.Value, title.Owner);
        var gone = Assert.Single(world.Fire!.Displaced, d => d.Household == home.Id.Value);
        Assert.NotEqual(landlord.Id.Value, gone.Landlord);
        if (world.Ground!.Builds.Find(b => b.Building == house.Id.Value) is not { } open) return; // a obra parou: a casa some e a família procura outra
        Assert.Equal((open.Household, open.Owner), FireHomes.Payer(world, home, house));
        Assert.NotEqual(landlord.Id.Value, open.Owner);
        if (heir) Assert.Equal(title.Owner, open.Owner);
    }

    private static List<Npc> Heirs(WorldState world, Npc npc) => EstateSystem.NormHeirs(world, npc).Where(h => h.IsAlive && h.Id != npc.Id).ToList();

    // ---------------------------------------------------------------- a casa em chamas ou em ruína

    private static void Ruin(WorldState world, TickContext ctx, Building house, bool burning)
    {
        if (burning) Assert.NotNull(Fires.IgniteBuilding(world, ctx, "cozinha", house, 300));
        else world.Fire!.SetDamage(house.Id.Value, 1000);
    }

    private static Building Vacate(WorldState world, HomeTitle title, Household home, Building house)
    {
        var other = world.Households.First(h => h.Id != home.Id && !h.IsEmpty && h.Dwelling is not null && h.City == home.City);
        world.MoveHousehold(home, other.Dwelling!.Value, other.Location);
        title.Owner = HomeTitle.Commune;
        return house;
    }

    [Theory]
    [InlineData(null)]
    [InlineData(true)]
    [InlineData(false)]
    public void Nobody_with_an_order_to_leave_is_sent_to_a_burning_or_ruined_house(bool? burning)
    {
        var (world, _, ctx) = Village(people: 60);
        var (title, house, home) = Lived(world);
        Vacate(world, title, home, house);
        foreach (var t in world.Titles!.Homes) // só esta está vazia
            if (t != title && world.HouseholdsIn(new BuildingId(t.Building)).All(h => h.IsEmpty)) t.LeaveBy = 1;
        if (burning is { } b) Ruin(world, ctx, house, b);
        var evicted = world.Titles.Homes.First(t => t != title && t.LeaveBy == 0 && world.FindHousehold(new HouseholdId(t.Occupant)) is { IsEmpty: false } h && h.Dwelling?.Value == t.Building
            && Deeds.TieOf(world, t.Owner, h).Length >= 0 && world.HouseholdsIn(new BuildingId(t.Building)).Count == 1 && !world.HouseholdsIn(h.Dwelling!.Value).Contains(home));
        var leaving = world.FindHousehold(new HouseholdId(evicted.Occupant))!;
        evicted.LeaveBy = 1;
        evicted.Rent = 0;
        HouseMarket.Rehouse(world, ctx);
        if (burning is null) Assert.Equal(house.Id, leaving.Dwelling);
        else Assert.NotEqual(house.Id, leaving.Dwelling);
    }

    // ---------------------------------------------------------------- quem ainda está lá dentro

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nobody_stays_inside_a_house_that_is_gone(bool lived)
    {
        var v = new FireWorlds(rules: FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0, GrowthPerStep = 0.3, HarmMin = 1, HarmMax = 1 });
        var home = v.World.Households.First(h => !h.IsEmpty && h.Dwelling is { } d && v.World.FindBuilding(d) is { UnderWork: null, Position: not null } b && BuildWorks.IsHouseType(v.World, b.BuildingTypeId));
        var house = v.World.FindBuilding(home.Dwelling!.Value)!;
        var guest = v.World.AliveNpcIndex.Alive.First(n => n.Household != home.Id && n.AgeYears(v.World.CurrentDate) is > 20 and < 60 && !FireCrew.Bound(v.World, n));
        if (!lived) foreach (var h in v.World.HouseholdsIn(house.Id).ToList()) h.Evict(v.World.CurrentDate.TotalHours);
        Assert.True(guest.Incarnate("p1").IsSuccess); // quem um jogador conduz fica enquanto ele não mandar sair
        guest.MarkPlayerCharacter("p1");
        guest.ChooseCare(false);
        guest.SetControlledAction(LivingWorld.Domain.Behavior.ActionType.Idle);
        var door = PlayerGround.DoorOf(house)!.Value;
        void Enter() => guest.EnterBuilding(house.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(0), new(door.Door.X - house.Position!.Value.X, door.Door.Y - house.Position.Value.Y));
        Enter();
        Assert.Equal(house.Id.Value, PlayerGround.InsideBuilding(v.World, guest));
        Assert.NotNull(Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 900));
        for (int i = 0; i < 12 * 20 && v.World.Fire!.Burning; i++)
        {
            if (guest.Interior is null) Enter(); // o jogador volta a entrar
            v.Clock.Tick(v.World, 300_000);
        }

        Assert.False(v.World.Fire!.Burning);
        Assert.Equal(lived, v.World.FindBuilding(house.Id) is not null);
        Assert.True(guest.IsAlive, $"{guest.Health}");
        Assert.Null(guest.Interior);
        Assert.NotEqual(house.Id.Value, PlayerGround.InsideBuilding(v.World, guest));
    }
}
