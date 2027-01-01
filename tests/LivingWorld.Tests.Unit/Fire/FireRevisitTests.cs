using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#210 (segunda revisão): a parede levantada entre dois fogos, a casa que acolheu e sumiu, o prédio que não é casa e quem põe fogo indo até lá.</summary>
public class FireRevisitTests
{
    private const int Step = 300_000;

    [Fact]
    public void A_wall_raised_between_two_fires_changes_the_way_out_and_the_reopened_world_is_the_same()
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 263;
        WorldState Open(out WorldClock clock)
        {
            (var world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
            world.UseFire(FireWorlds.Quiet with { SpreadPerStep = 0, RuinPm = 1000, BurnPmPerStep = 1, Brigade = new FireBrigade(10, 2000) }); // a família continua na casa
            clock.Run(world, 24 * 2);
            return world;
        }

        var a = Open(out var clockA);
        var b = Open(out var clockB);
        TickContext Ctx(WorldState w) => new(w, w.Rng, w.Scheduler, new FireWorlds.Sink());
        var owner = a.Npcs.Single(n => n.Name == "Rafael");
        var house = a.FindBuilding(a.FindHousehold(owner.Household!.Value)!.Dwelling!.Value)!;
        var at = house.Position!.Value;
        var rooms = BuildingLayoutCache.Of(house).WalkableByFloor[0].Select(c => new CellCoord(at.X + c.Cell.X, at.Y + c.Cell.Y)).ToList();
        var street = PlayerGround.DoorOf(house)!.Value.Doorstep;

        foreach (var (w, clock) in new[] { (a, clockA), (b, clockB) }) // o primeiro fogo guarda as rotas de fuga
        {
            Assert.NotNull(Fires.IgniteBuilding(w, Ctx(w), "cozinha", w.FindBuilding(house.Id)!, 60));
            foreach (var cell in rooms) FireExit.Path(w, owner, cell, street);
            for (int i = 0; i < 12 * 6 && w.Fire!.Burning; i++) clock.Tick(w, Step);
            Assert.False(w.Fire!.Burning);
        }

        // a primeira parede que o dono pode levantar e que muda o caminho de alguma célula
        var refusals = new HashSet<string>();
        string? wall = null;
        CellCoord behind = default;
        foreach (var cell in rooms)
            foreach (var (dx, dy) in new[] { (1, 0), (0, 1) })
            {
                if (wall is not null || !rooms.Contains(new CellCoord(cell.X + dx, cell.Y + dy))) continue;
                int x = cell.X - at.X, y = cell.Y - at.Y;
                var old = rooms.ToDictionary(c => c, c => FireExit.Path(a, owner, c, street));
                var done = HomeCommands.Apply(a, null!, owner, house.Id.Value, $"wall:0:{x}:{y}:{x + dx}:{y + dy}");
                if (!done.IsSuccess) { refusals.Add(done.Error!); continue; }
                Assert.True(HomeCommands.Apply(b, null!, b.FindNpc(owner.Id)!, house.Id.Value, $"wall:0:{x}:{y}:{x + dx}:{y + dy}").IsSuccess);
                foreach (var c in rooms)
                    if (Crosses(old[c], cell, new CellCoord(cell.X + dx, cell.Y + dy))) (wall, behind) = ($"{x},{y}", c);
            }

        Assert.True(wall is not null, $"nenhuma parede muda a saída: {string.Join("; ", refusals)}");
        foreach (var cell in rooms.Append(behind))
        {
            var path = FireExit.Path(a, owner, cell, street);
            int walls = Enumerable.Range(1, path.Count - 1).Count(i => PlayerGround.TerrainRefusal(a, 0, null, path[i - 1], path[i], c => PlayerGround.At(a, c)) is not null);
            Assert.All(path.Zip(path.Skip(1)), p => Assert.True(Math.Abs(p.First.X - p.Second.X) <= 1 && Math.Abs(p.First.Y - p.Second.Y) <= 1, $"salto de {p.First} a {p.Second}"));
            // #1018: só quem ficou sem passagem até a porta atravessa uma parede, e uma só: a janela, ou a que arromba
            bool shut = PlayerWalk.Route(a, owner, 0, cell, street, c => PlayerGround.At(a, c), blocked: null, hops: false) is null;
            Assert.Equal(shut ? 1 : 0, walls);
        }

        while (a.CurrentDate.TotalMilliseconds % WorldMillis.PerHour != 0) // na hora cheia: o livro de trocas guarda os contatos da hora fora do snapshot
        {
            clockA.Tick(a, Step);
            clockB.Tick(b, Step);
        }
        b = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(b));
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(b));
        foreach (var w in new[] { a, b }) Assert.NotNull(Fires.IgniteBuilding(w, Ctx(w), "cozinha", w.FindBuilding(house.Id)!, 300));
        for (int i = 0; i < 12 * 3; i++)
        {
            clockA.Tick(a, Step);
            clockB.Tick(b, Step);
            Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(b));
        }
    }

    private static bool Crosses(IReadOnlyList<CellCoord> path, CellCoord one, CellCoord other) =>
        path.Zip(path.Skip(1)).Any(p => p.First == one && p.Second == other || p.First == other && p.Second == one);

    [Fact]
    public void A_tenant_goes_back_with_the_rent_even_when_the_family_that_took_them_in_is_gone()
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 263;
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        world.UseFire(FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0 });
        clock.Run(world, 24 * 3);
        var tenant = world.FindHousehold(world.Npcs.Single(n => n.Name == "Helena").Household!.Value)!;
        long id = tenant.Id.Value;
        var house = world.FindBuilding(tenant.Dwelling!.Value)!;
        long landlord = world.Careers!.TenancyOf(id)!.Landlord;
        var bills = world.Careers.Bills.Where(b => b.Household == id).Select(b => b.Bill).Order().ToList();
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new FireWorlds.Sink());

        FireWorlds.Liked(world, tenant);
        FireHomes.Unhouse(world, ctx, tenant, house);
        Assert.Contains(id, world.Ground!.Lodgers);
        Assert.Null(world.Careers.TenancyOf(id));
        world.Ground.Lodgers.Remove(id); // o que o livro da cidade faz no dia em que quem acolhia deixa a casa
        FireHomes.Rehouse(world, ctx, house);

        Assert.Equal(house.Id, tenant.Dwelling);
        Assert.Equal(landlord, world.Careers.TenancyOf(id)?.Landlord);
        Assert.Equal(bills, world.Careers.Bills.Where(b => b.Household == id).Select(b => b.Bill).Order());
        Assert.Empty(world.Fire!.Displaced);
    }

    [Fact]
    public void An_empty_ruin_that_is_not_a_house_stays_on_the_map_and_is_repaired_while_an_empty_house_goes()
    {
        var v = new FireWorlds(rules: FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0, RepairHours = 100 });
        int temple = v.World.CityCatalog.BuildingRecipes.Keys.Append(900).First(id => !BuildWorks.IsHouseType(v.World, id));
        var like = v.World.Buildings.First(b => b.Position is not null && b.UnderWork is null && !v.World.Workplaces.Any(w => w.Building == b.Id));
        foreach (var home in v.World.Households.Where(h => h.Dwelling == like.Id).ToList()) home.Evict(v.World.CurrentDate.TotalHours);
        foreach (var (type, stays) in new[] { (temple, true), (like.BuildingTypeId, false) })
        {
            var building = new Building(v.World.NextBuildingIdAndAdvance(), like.City, type, v.World.CurrentDate.TotalHours, like.Position);
            v.World.AddBuilding(building);
            var fire = new ActiveFire { Id = 900 + type, Kind = FireTarget.Building, Target = building.Id.Value, BurntPm = 1000, Cause = "raio" };
            FireLosses.Settle(v.World, v.Ctx, fire, 0, v.World.CurrentDate.TotalMilliseconds);
            Assert.Equal(stays, v.World.FindBuilding(building.Id) is not null);
            if (!stays) continue;
            Assert.True(Fires.Uninhabitable(v.World, building.Id.Value));
            for (int day = 0; day < 60 && v.World.Fire!.Damage.Count > 0; day++) FireLosses.Repair(v.World, v.Ctx, v.World.FireRules!);
            Assert.Equal(0, v.World.Fire!.DamageOf(building.Id.Value));
            v.World.RemoveBuilding(building);
        }
    }

    /// <summary>ADR-0073: o reparo que estava aberto na casa não sobra ao lado da obra dela, nem leva o canteiro embora meses depois.</summary>
    [Fact]
    public void A_repair_already_open_on_a_house_that_burns_down_gives_way_to_the_rebuilding()
    {
        var v = new FireWorlds(rules: FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0 });
        var house = v.World.Buildings.First(b => b.UnderWork is null && BuildWorks.IsHouseType(v.World, b.BuildingTypeId) && v.World.Households.Any(h => h.Dwelling == b.Id && !h.IsEmpty));
        house.TakeDamage(300);
        RepairWorks.Start(v.World, v.Ctx);
        Assert.Equal(BuildKind.Repair, Assert.Single(v.World.Ground!.Builds, w => w.Building == house.Id.Value).Kind);

        Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 900);
        for (int i = 0; i < 12 * 12 && v.World.Fire!.Burning; i++) v.Clock.Tick(v.World, Step);

        var work = Assert.Single(v.World.Ground.Builds, w => w.Building == house.Id.Value);
        Assert.Equal(BuildKind.House, work.Kind);
        Assert.Equal(work.Id, house.UnderWork);
        Assert.Equal(0, house.DamagePm);
        BuildWorks.Finish(v.World, v.Ctx, work);
        Assert.Null(house.UnderWork);
        Assert.Contains(v.World.Households, h => h.Dwelling == house.Id && !h.IsEmpty);
        v.Clock.Run(v.World, 48);
        Assert.NotNull(v.World.FindBuilding(house.Id));
    }

    /// <summary>#317: o dano que o vento já tinha feito na casa também se paga ao refazê-la, até a casa inteira.</summary>
    [Theory]
    [InlineData(700, 0, 700)]
    [InlineData(700, 200, 900)]
    [InlineData(700, 500, 1000)]
    public void Rebuilding_a_ruin_charges_the_damage_it_already_had_besides_what_burnt(int burnt, int wind, int charged)
    {
        var v = new FireWorlds();
        var home = v.World.Households.First(h => !h.IsEmpty && h.Dwelling is { } d && v.World.FindBuilding(d) is { UnderWork: null } b && BuildWorks.IsHouseType(v.World, b.BuildingTypeId));
        var house = v.World.FindBuilding(home.Dwelling!.Value)!;
        if (wind > 0) house.TakeDamage(wind);
        var work = BuildWorks.Rebuild(v.World, v.Ctx, v.World.FindActiveCity(house.City)!, house, (home.Id.Value, home.Head.Value), burnt, 0);
        Assert.Equal(v.World.StreetRules.HouseHours * (long)charged / 1000, work.HoursTotal);
        Assert.Equal(0, house.DamagePm);
    }

    /// <summary>#894: a família desabrigada de id menor não toma a cama de quem a acolheu; de volta à casa dela, é a dona de novo.</summary>
    [Fact]
    public void An_older_family_taken_in_after_the_fire_does_not_take_the_bed_of_the_hosts()
    {
        int older = 0;
        foreach (ulong seed in (ulong[])[7, 42, 11, 99, 1, 2, 3, 275])
        {
            var (world, _) = MenuWorlds.Load("vila-pequena", seed);
            world.UseFire(FireWorlds.Quiet);
            var ctx = new TickContext(world, world.Rng, world.Scheduler, new FireWorlds.Sink());
            var guest = world.Households.Where(h => !h.IsEmpty && h.Dwelling is not null).OrderBy(h => h.Id.Value).First();
            var burnt = world.FindBuilding(guest.Dwelling!.Value)!;
            var beds = world.Households.Where(h => h != guest && h.Dwelling is not null).SelectMany(h => h.Members)
                .ToDictionary(m => m, m => FamilyBeds.SpotOf(world, world.FindNpc(m)!, world.FindBuilding(world.FindHousehold(world.FindNpc(m)!.Household!.Value)!.Dwelling!.Value)!));

            FireWorlds.Liked(world, guest);
            FireHomes.Unhouse(world, ctx, guest, burnt);
            var home = world.FindBuilding(guest.Dwelling!.Value)!;
            var host = world.HouseholdsIn(home.Id)[0];
            Assert.NotEqual(guest.Id, host.Id);
            Assert.True(guest.Id.Value < host.Id.Value);
            Assert.Equal(world.CurrentDate.TotalHours, guest.JoinedHomeAtTick);
            foreach (var id in host.Members) Assert.Equal(beds[id], FamilyBeds.SpotOf(world, world.FindNpc(id)!, home));
            older++;

            FireHomes.Rehouse(world, ctx, burnt);
            Assert.Equal(burnt.Id, guest.Dwelling);
            Assert.Null(guest.JoinedHomeAtTick);
        }

        Assert.Equal(8, older);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_sets_the_fire_walks_to_the_door_first_and_who_does_not_get_there_sets_nothing(bool stopped)
    {
        var v = new FireWorlds(4);
        var victim = v.World.AliveNpcIndex.Alive.First(n => n.Household is { } h && v.World.FindHousehold(h)!.Dwelling is not null);
        var home = v.World.FindBuilding(v.World.FindHousehold(victim.Household!.Value)!.Dwelling!.Value)!;
        var author = v.World.AliveNpcIndex.Alive.First(n => n.AgeYears(v.World.CurrentDate) > 20 && !FireCrew.Bound(v.World, n)
            && v.World.FindHousehold(n.Household!.Value)!.Dwelling is { } own && own != home.Id && n.City == home.City);
        Arson.Set(v.World, v.Ctx, v.World.FireRules!, "criminoso", author.Id.Value, victim.Id.Value, 200);
        Assert.False(v.World.Fire!.Burning);
        Assert.True(Fires.Holds(author));
        if (stopped) author.SetBodyTask(null);
        for (int i = 0; i < 12 * 60 * 2 && v.World.Fire.Total == 0; i++) v.Clock.Tick(v.World, 5_000);

        Assert.Equal(stopped ? 0 : 1, v.World.Fire.Total);
        if (stopped) return;
        var door = PlayerGround.DoorOf(home)!.Value.Doorstep;
        var body = TravelPose.OnLeg(v.World, author, v.World.CurrentDate.TotalMilliseconds);
        Assert.True(Math.Max(Math.Abs(body.X - door.X), Math.Abs(body.Y - door.Y)) <= 20, "quem pôs fogo não estava lá");
        for (int i = 0; i < 12 && v.World.Fire.Burning; i++)
        {
            v.Clock.Tick(v.World, Step);
            Assert.DoesNotContain(v.World.Fire.Active, f => f.Crew.Exists(h => h.Npc == author.Id.Value));
        }
    }
}
