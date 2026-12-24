using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>ADR-0073: o prédio e a rua que um poder danifica entram no reparo que já existe: obra com material e jornal pagos por quem é
/// dono, sem criar moeda nem material.</summary>
public class StructureDamageTests
{
    private static readonly string Bang = Power("estouro", "\"combat.burst:fogo:6:200:90\"");

    private static PowerArena Streets(StreetRules? rules = null) =>
        Of(3, Bang, "estouro", player: false, layout: CityLayoutRules.Default with { Streets = rules ?? StreetRules.Default });

    private static long Money(WorldState w) =>
        w.Npcs.Sum(n => n.Wallet.Amount) + w.Workplaces.Sum(p => p.Treasury.Amount) + w.Cities.Sum(c => c.Treasury.Amount);

    private static void Blast(PowerArena a, CellCoord at)
    {
        var used = PowerCommands.Use(a.World, a.Ctx, a.Hero, "estouro", null, at);
        Assert.True(used.IsSuccess && used.Value!.Applied, used.Error ?? used.Value?.Reason);
    }

    [Fact]
    public void A_damaged_home_opens_a_repair_its_family_pays_and_stays_lived_in_while_money_is_conserved()
    {
        var a = Streets(StreetRules.Default with { HaulersWalk = false, HouseGatherHours = 0 });
        var world = a.World;
        var home = world.Households.First(h => !h.IsEmpty && h.Dwelling is not null && h.Members.Select(world.FindNpc).Any(n => n is { IsAlive: true } && n.AgeYears(world.CurrentDate) >= 18));
        var house = world.FindBuilding(home.Dwelling!.Value)!;
        var door = PlayerGround.DoorOf(house)!.Value.Door;
        Place(world, a.Hero, door);
        Blast(a, door);
        int damage = house.DamagePm;
        Assert.InRange(damage, 1, 1000);

        var member = home.Members.Select(world.FindNpc).First(n => n is { IsAlive: true } && n.AgeYears(world.CurrentDate) >= 18)!;
        member.CreditWallet(new Money(1000));
        var timber = new ResourceType(world.StreetRules.HouseMaterialResourceId);
        var shop = world.Workplaces.First(w => w.City == house.City && !w.Closed);
        shop.Deposit(timber, 100, world.EconomyRules);
        shop.SetPrice(timber, 2);
        long money = Money(world), stock = shop.Stock[timber];

        RepairWorks.Start(world, a.Ctx);
        RepairWorks.Start(world, a.Ctx); // a mesma obra: não abre outra
        var work = Assert.Single(world.Ground!.Builds, w => w.Building == house.Id.Value);
        Assert.Equal((BuildKind.Repair, damage, home.Id.Value), (work.Kind, work.RepairPm, work.Household));
        Assert.Equal((world.StreetRules.HouseHours * damage + 999) / 1000, work.HoursTotal);
        Assert.Null(house.UnderWork);
        Assert.Equal(house.Id, home.Dwelling);

        long now = world.CurrentDate.TotalHours;
        for (int day = 0; day < 200 && world.Ground.Builds.Contains(work); day++) BuildWorks.Progress(world, a.Ctx, work, member, 8, 0, now + day * 24);
        Assert.DoesNotContain(work, world.Ground.Builds);
        Assert.Equal(0, house.DamagePm);
        long used = stock - shop.Stock[timber];
        Assert.Equal((world.StreetRules.HouseMaterialUnits * damage + 999) / 1000, used);
        Assert.Equal(2 * used, work.Spent);
        Assert.Equal(money, Money(world));
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.BuildWorkDone && e.Payload.StartsWith($"{work.Id}|", StringComparison.Ordinal));
    }

    [Fact]
    public void A_building_without_an_owner_is_repaired_by_the_treasury()
    {
        var a = Streets();
        var world = a.World;
        var lived = world.Households.Where(h => !h.IsEmpty && h.Dwelling is not null).Select(h => h.Dwelling!.Value).ToHashSet();
        var building = world.Buildings.FirstOrDefault(b => b.Position is not null && b.UnderWork is null && !lived.Contains(b.Id)
            && world.Workplaces.All(w => w.Building != b.Id || w.Owner is null));
        if (building is null)
        {
            building = world.Buildings.First(b => b.Position is not null && lived.Contains(b.Id));
            foreach (var h in world.Households.Where(h => h.Dwelling == building.Id)) h.Evict(world.CurrentDate.TotalHours);
        }
        building.TakeDamage(500);
        RepairWorks.Start(world, a.Ctx);
        var work = Assert.Single(world.Ground!.Builds, w => w.Building == building.Id.Value);
        Assert.Equal(BuildWork.CityPays, work.Household);
        var city = world.FindActiveCity(building.City)!;
        Assert.Equal(city.Treasury.Amount, WorkMaterial.MeansOf(world, work));
        long money = Money(world), treasury = city.Treasury.Amount;
        if (treasury == 0) return;
        Assert.True(WorkMaterial.Pay(world, a.Ctx, city, work, 1));
        Assert.Equal((treasury - 1, money - 1), (city.Treasury.Amount, Money(world))); // quem recebe credita do outro lado
    }

    [Fact]
    public void A_burst_on_a_paved_street_wears_it_down_to_the_monthly_repair()
    {
        var a = Streets();
        var ground = a.World.Ground!;
        int cell = ground.IndexOf(PlayerGround.PoseOf(a.World, a.Hero));
        ground.SetPaving(cell, GroundSurface.Gravel, 1000);
        Blast(a, ground.CellOf(cell));
        Assert.InRange(ground.ConditionAt(cell), 0, a.World.StreetRules.RepairBelowPm - 1);
        Assert.Equal(GroundSurface.Gravel, ground.PavingAt(cell));
    }

    /// <summary>#317: o idoso que mora só responde pelo reparo da casa dele (a obra abria e era desfeita todo dia); casa nova, não encomenda, e sem ninguém na casa a obra fica sem dono.</summary>
    [Fact]
    public void An_elder_living_alone_answers_for_the_repair_of_the_house()
    {
        var world = Streets().World;
        bool Elder(NpcId id) => world.FindNpc(id) is { IsAlive: true } n && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LivingWorld.Domain.Population.Body.LifeStage.Elder;
        var home = world.Households.First(h => h.Dwelling is not null && h.Members.Any(Elder));
        var elder = home.Members.First(Elder);
        foreach (var other in home.Members.Where(m => m != elder).ToList()) home.RemoveMember(other);
        BuildWork Work(BuildKind kind) => new() { Kind = kind, Household = home.Id.Value, Building = home.Dwelling!.Value.Value };

        Assert.False(BuildWorks.OwnerGone(world, Work(BuildKind.Repair)));
        Assert.True(BuildWorks.OwnerGone(world, Work(BuildKind.House)));
        home.RemoveMember(elder);
        Assert.True(BuildWorks.OwnerGone(world, Work(BuildKind.Repair)));
    }

    [Fact]
    public void The_damage_survives_the_snapshot_and_an_unhurt_building_writes_nothing()
    {
        var a = Streets();
        string before = WorldSnapshot.Serialize(a.World);
        Assert.DoesNotContain("DamagePm", before, StringComparison.Ordinal);
        Assert.DoesNotContain("HeldUntilMs", before, StringComparison.Ordinal);
        var building = a.World.Buildings.First(b => b.Position is not null);
        building.TakeDamage(300);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(300, back.FindBuilding(building.Id)!.DamagePm);
    }
}
