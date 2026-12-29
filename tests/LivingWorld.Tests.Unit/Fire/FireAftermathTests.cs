using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#210 (revisão): o que o incêndio mexe nos outros sistemas — o aluguel, a conta de estoque, o cativeiro, a moradia, a porta de casa, o cansaço e o conserto.</summary>
public class FireAftermathTests
{
    private const int Step = 300_000;
    private static readonly FireRules Alone = FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0 };

    private static bool Adult(WorldState world, Npc npc) => npc.AgeYears(world.CurrentDate) is >= 16 and <= 60;

    // ---------------------------------------------------------------- 7: pela porta

    [Fact]
    public void Who_runs_from_or_to_a_fire_leaves_by_the_door_and_never_crosses_a_wall()
    {
        int indoors = 0;
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var v = new FireWorlds(seed);
            Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", v.SleepingHouse(), 300);
            for (int i = 0; i < 12 * 6 && v.World.Fire!.Burning; i++)
            {
                v.Clock.Tick(v.World, Step / 6);
                foreach (var npc in v.World.AliveNpcIndex.Alive)
                {
                    if (!Fires.Holds(npc) || npc.CurrentAction != ActionType.Travel || npc.TravelLegTo is not { } to) continue;
                    var from = npc.CurrentLocation;
                    if (BuildingGroundIndex.Covering(v.World, from) is not { } house) continue;
                    var path = FireExit.RouteOf(v.World, npc, to)!;
                    var door = PlayerGround.DoorOf(house)!.Value;
                    Assert.Equal(from, path[0]);
                    Assert.Equal(to, path[^1]);
                    if (BuildingGroundIndex.Covering(v.World, to) == house) continue; // foi ao quarto de um filho: FirePeopleTests olha as paredes dessa ida
                    int sill = path.ToList().IndexOf(door.Doorstep);
                    Assert.True(sill > 0 && path[sill - 1] == door.Door, "não passou da porta para a soleira");
                    for (int s = 0; s < sill; s++)
                        Assert.Null(PlayerGround.TerrainRefusal(v.World, 0, null, path[s], path[s + 1], c => PlayerGround.At(v.World, c)));
                    Assert.All(path.Skip(sill + 1), c => Assert.Null(BuildingGroundIndex.Covering(v.World, c)));
                    Assert.Contains(TravelPose.OnLeg(v.World, npc, v.World.CurrentDate.TotalMilliseconds), path); // a pose do motor anda na mesma rota
                    indoors++;
                }
            }
        }

        Assert.True(indoors > 10, $"só {indoors} saídas de dentro de casa vistas");
    }

    // ---------------------------------------------------------------- 4: o cativo

    [Fact]
    public void A_captive_gets_out_with_the_others_and_the_captivity_ends()
    {
        var v = new FireWorlds(7, FireWorlds.Quiet with { HelpWillAltruism = 1 });
        var captor = v.World.AliveNpcIndex.Alive.First(n => Adult(v.World, n) && n.Household is { } h && v.World.FindHousehold(h)!.Dwelling is not null);
        var jail = v.World.FindHousehold(captor.Household!.Value)!;
        foreach (var id in jail.Members) v.World.FindNpc(id)!.RewritePersonality(Personality.Create(50, 50, 50, 50, 50, 50, 50, 100, 50, 50).Value!); // #1338: a casa que o prende decide se o solta
        var victim = v.World.AliveNpcIndex.Alive.First(n => Adult(v.World, n) && n.City == captor.City && n.Household != captor.Household && n.CurrentAction != ActionType.Travel);
        victim.ExitBuilding();
        Kidnapping.Abduct(v.World, v.Ctx, captor, victim, "posse", 0, v.World.Rng.OneShot("k"));
        Assert.NotNull(v.World.Crime!.CaptivityOf(victim.Id.Value));
        var house = v.World.FindBuilding(jail.Dwelling!.Value)!;
        Assert.Equal(house.Id.Value, PlayerGround.InsideBuilding(v.World, victim));

        Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 300);
        for (int i = 0; i < 40 && v.World.Fire!.Burning; i++)
        {
            v.Clock.Tick(v.World, Step);
            if (v.World.Crime.CaptivityOf(victim.Id.Value) is null && victim.CurrentAction != ActionType.Travel && v.World.Fire.OfBuilding(house.Id.Value) is not null)
                Assert.NotEqual(house.Id.Value, PlayerGround.InsideBuilding(v.World, victim)); // ninguém o põe de volta no fogo
        }

        Assert.Null(v.World.Crime.CaptivityOf(victim.Id.Value));
        Assert.Equal("incendio", Assert.Single(v.Of(WorldEventKind.KidnappingEnded))[2]);
    }

    // ---------------------------------------------------------------- 3: a conta de estoque

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(9)]
    public void Every_resource_is_conserved_at_every_step_while_houses_shops_barns_and_fields_burn(int seed)
    {
        var v = new FireWorlds((ulong)seed);
        v.Weather(true);
        var resources = new[] { 1, 2, 3, 4, 5 }.Select(id => new ResourceType(id)).ToList();
        long Stocked(ResourceType r) => v.World.Workplaces.Sum(w => w.Stock.GetValueOrDefault(r)) + v.World.Households.Sum(h => h.Stock.GetValueOrDefault(r))
            + v.World.Cities.Sum(c => c.Stock.GetValueOrDefault(r)) + v.World.CropBatches.Where(c => c.CropResourceId == r.Id).Sum(c => c.Barn + c.SeedReserve)
            + (v.World.Invention?.CarriedTotal(r.Id) ?? 0) + (v.World.Invention?.GroundTotal(r.Id) ?? 0);
        long Lost(ResourceType r) => v.Of(WorldEventKind.ResourceLost).Where(p => p[1] == r.Id.ToString()).Sum(p => long.Parse(p[2]));
        long Balance(ResourceType r) => Stocked(r) + Lost(r) + v.World.ResourceConsumed.GetValueOrDefault(r) - v.World.ResourceProduced.GetValueOrDefault(r);

        var before = resources.ToDictionary(r => r, Balance);
        var crop = v.World.CropBatches.First();
        crop.Ripen(v.World.CurrentDate.TotalHours, 1000);
        crop.StoreBarn(0);
        Assert.NotNull(Fires.Start(v.World, v.Ctx, FireTarget.Crop, crop.Id.Value, crop.Plot, "raio", 400, null, null));
        Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", v.SleepingHouse(), 500);
        foreach (var shop in v.World.Workplaces.Where(w => w.Building is not null).Take(3).ToList())
            Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", v.World.FindBuilding(shop.Building!.Value)!, 800);
        for (int i = 0; i < 12 * 8; i++)
        {
            v.Clock.Tick(v.World, Step);
            foreach (var r in resources) Assert.True(before[r] == Balance(r), $"passo {i}, recurso {r.Id}: {before[r]} != {Balance(r)}");
        }

        Assert.Contains(v.Log.Events, e => e is { Kind: WorldEventKind.ResourceLost, SourceSystem: FireSystem.SystemName });
        Assert.True(crop.Standing < 1000);
    }

    // ---------------------------------------------------------------- 5: ninguém mora na ruína

    [Fact]
    public void Who_lives_over_a_ruined_workshop_leaves_nobody_is_sent_there_and_they_return_when_it_is_repaired()
    {
        var v = new FireWorlds(rules: Alone with { RepairHours = 60 });
        var shop = v.World.Workplaces.First(w => w.Building is not null && w.Employees.Count > 0);
        var building = v.World.FindBuilding(shop.Building!.Value)!;
        var family = v.World.Households.First(h => !h.IsEmpty && h.City == building.City && h.Dwelling is not null);
        family.MoveIn(building.Id, DwellingCapacity.InteriorCellOf(building, building.Position!.Value));
        Assert.False(Fires.Uninhabitable(v.World, building.Id.Value));

        Fires.IgniteBuilding(v.World, v.Ctx, "oficina", building, 900);
        Assert.True(Fires.Uninhabitable(v.World, building.Id.Value));
        v.Clock.Run(v.World, 8);

        Assert.False(v.World.Fire!.Burning);
        Assert.True(Fires.Uninhabitable(v.World, building.Id.Value));
        Assert.NotEqual(building.Id, family.Dwelling);
        Assert.NotEqual(building, BuildingGroundIndex.Covering(v.World, family.Location)); // nem dorme lá dentro sem teto
        for (int day = 0; day < 90 && v.World.Fire.DamageOf(building.Id.Value) > 0; day++)
        {
            Assert.DoesNotContain(v.World.Households, h => h.Dwelling == building.Id);
            v.Clock.Run(v.World, 24);
        }

        Assert.Equal(0, v.World.Fire.DamageOf(building.Id.Value));
        Assert.Empty(v.World.Fire.Displaced);
        Assert.NotNull(family.Dwelling);
    }

    [Fact]
    public void An_empty_building_lost_in_the_same_step_does_not_break_the_spread_of_the_others()
    {
        var v = new FireWorlds(rules: FireWorlds.Quiet with { MaxCrew = 0 });
        v.Weather(true);
        foreach (var home in v.World.Households.Where((_, i) => i % 2 == 0).ToList()) home.Evict(v.World.CurrentDate.TotalHours); // metade das casas vazia: sai do mapa ao se perder
        int before = v.World.Buildings.Count;
        foreach (var building in v.World.Buildings.Where(b => b.Position is not null).ToList()) Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", building, 900);
        v.Clock.Run(v.World, 12);
        Assert.False(v.World.Fire!.Burning);
        Assert.True(v.World.Buildings.Count < before);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_family_without_kin_is_taken_in_only_by_who_likes_it_and_comes_back_when_the_house_stands(bool liked)
    {
        var v = new FireWorlds(rules: Alone);
        var family = v.World.Households.First(h => !h.IsEmpty && h.Dwelling is not null && v.World.Workplaces.All(w => w.Building != h.Dwelling)
            && !h.Members.Any(m => v.World.FindNpc(m) is { } npc && Violence.KinOf(v.World, npc).Any(k => k.IsAlive && k.Household != h.Id)));
        var house = v.World.FindBuilding(family.Dwelling!.Value)!;
        foreach (var member in family.Members) // sem laço nenhum com ela além do que o teste põe
            foreach (var key in v.World.Relationships.Keys.Where(k => k.To == member && !family.Members.Contains(k.From)).ToList()) v.World.RemoveRelationship(key);
        if (liked) FireWorlds.Liked(v.World, family);
        Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 900);
        for (int h = 0; h < 12 && v.World.Fire!.Burning; h++) v.Clock.Run(v.World, 1);

        if (!liked) // ninguém a quer: fica na rua, e na noite seguinte tem o abrigo que levantou à porta do que queimou
        {
            Assert.True(family.LostHome);
            v.Clock.Run(v.World, 48);
            Assert.True(family.LostHome);
            Assert.False(family.IsHomeless);
            Assert.NotEqual(house.Id, BuildingGroundIndex.Covering(v.World, family.Location)?.Id);
            return;
        }

        Assert.NotNull(family.Dwelling);
        Assert.NotEqual(house.Id, family.Dwelling);
        Assert.Contains(family.Id.Value, v.World.Ground!.Lodgers);
        Assert.Contains(v.World.Households, h => h.Id != family.Id && !h.IsEmpty && h.Dwelling == family.Dwelling);
        for (int day = 0; day < 360 && family.Dwelling != house.Id && !family.IsEmpty; day++) v.Clock.Run(v.World, 24);
        Assert.Equal(house.Id, family.Dwelling);
        Assert.DoesNotContain(family.Id.Value, v.World.Ground.Lodgers);
    }

    // ---------------------------------------------------------------- 8: cansaço, prédio sem adulto, retrato no meio do combate

    [Fact]
    public void Who_fought_to_exhaustion_is_not_called_again_to_the_same_fire()
    {
        // fogo que nem cresce nem apaga: a turma cansa várias vezes antes do fim
        var v = new FireWorlds(rules: FireWorlds.Quiet with { MaxHoldMinutes = 30, BeatPm = 0, BucketLitres = 0.001, SpreadPerStep = 0, BurnPmPerStep = 1 });
        Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", v.SleepingHouse(), 300);
        var spent = new HashSet<long>();
        for (int i = 0; i < 24 && v.World.Fire!.Burning; i++)
        {
            v.Clock.Tick(v.World, Step);
            spent.UnionWith(v.World.Fire.Spent);
            Assert.Equal(v.World.Fire.Spent.Count, v.World.Fire.Spent.Distinct().Count());
            foreach (var fire in v.World.Fire.Active) Assert.DoesNotContain(fire.Crew, h => spent.Contains(h.Npc));
        }

        Assert.NotEmpty(spent);
    }

    [Fact]
    public void A_damaged_building_without_an_able_adult_is_repaired_with_the_help_of_a_neighbour()
    {
        var v = new FireWorlds();
        var empty = v.World.Buildings.First(b => b.UnderWork is null && b.Position is not null);
        foreach (var home in v.World.Households.Where(h => h.Dwelling == empty.Id).ToList()) home.Evict(v.World.CurrentDate.TotalHours);
        foreach (var shop in v.World.Workplaces.Where(w => w.Building == empty.Id)) foreach (var e in shop.Employees.ToList()) shop.Fire(e);
        v.World.Fire!.SetDamage(empty.Id.Value, 200);
        FireLosses.Repair(v.World, v.Ctx, v.World.FireRules!);
        Assert.InRange(v.World.Fire.DamageOf(empty.Id.Value), 1, 199);
    }

    [Fact]
    public void A_snapshot_taken_with_neighbours_fighting_the_fire_reopens_to_the_same_world()
    {
        FireWorlds a = new(5), b = new(5);
        foreach (var v in new[] { a, b })
        {
            v.Weather(true);
            Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", v.SleepingHouse(), 400);
            for (int i = 0; i < 3; i++) v.Clock.Tick(v.World, Step);
            v.Clock.Tick(v.World, 5_000); // no meio de uma corrida
        }

        Assert.Contains(a.World.AliveNpcIndex.Alive, n => n.BodyTask is { Action: FireCrew.Action, Use: FireCrew.Fight });
        b.Reload();
        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(b.World));
        for (int i = 0; i < 12 * 8; i++)
        {
            foreach (var v in new[] { a, b }) v.Clock.Tick(v.World, Step);
            Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(b.World));
        }
    }

    // ---------------------------------------------------------------- 2: aluguel e contas

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_rent_and_the_bills_of_a_burnt_house_stop_until_the_family_is_back_and_the_owner_answers_for_the_works(bool rented)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 263;
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        world.UseFire(Alone with { RepairHours = 40 });
        clock.Run(world, 24 * 3);
        var tenant = world.FindHousehold(world.Npcs.Single(n => n.Name == (rented ? "Helena" : "Rafael")).Household!.Value)!;
        var landlord = world.Npcs.Single(n => n.Name == "Seu Joaquim");
        long id = tenant.Id.Value;
        var house = world.FindBuilding(tenant.Dwelling!.Value)!;
        Assert.Equal(rented, world.Careers!.TenancyOf(id) is not null);
        var bills = world.Careers.Bills.Where(b => b.Household == id).Select(b => b.Bill).ToList();
        Assert.Equal(rented, bills.Contains("aluguel"));
        Assert.NotEmpty(bills);
        long rentPaid = world.Careers.BillOf(id, "aluguel")?.Paid ?? 0;

        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        Fires.IgniteBuilding(world, ctx, "cozinha", house, 900);
        for (int h = 0; h < 12 && world.Fire!.Burning; h++) clock.Tick(world);
        Assert.False(world.Fire!.Burning);
        Assert.NotEqual(house.Id, tenant.Dwelling);
        Assert.Null(world.Careers.TenancyOf(id));
        Assert.Null(world.Careers.BillOf(id, "aluguel"));
        var gone = Assert.Single(world.Fire.Displaced);
        Assert.Equal(rented ? landlord.Id.Value : null, gone.Landlord);
        Assert.Equal((rented ? landlord.Household!.Value : tenant.Id).Value, FireHomes.Payer(world, tenant, house).Household);
        if (house.UnderWork is { } workId)
            Assert.Equal(FireHomes.Payer(world, tenant, house).Household, world.Ground!.Builds.Single(b => b.Id == workId).Household);

        for (int h = 0; h < 24 * 20; h++)
        {
            clock.Tick(world);
            if (tenant.Dwelling == house.Id) break;
            Assert.Null(world.Careers.BillOf(id, "aluguel")); // nada vence nem despeja enquanto a casa não existe
        }

        if (tenant.Dwelling != house.Id) // a obra demora: o fim dela é o mesmo gancho
        {
            if (house.UnderWork is { } open) LivingWorld.Simulation.Cities.Works.BuildWorks.Finish(world, ctx, world.Ground!.Builds.Single(b => b.Id == open));
            else FireHomes.Rehouse(world, ctx, house);
        }

        Assert.Equal(house.Id, tenant.Dwelling);
        if (rented) Assert.NotEqual(house.Id, world.FindHousehold(landlord.Household!.Value)!.Dwelling); // o dono não se muda para a casa que aluga
        Assert.Equal(rented, world.Careers.TenancyOf(id)?.Landlord == landlord.Id.Value);
        Assert.Equal(bills.Order(), world.Careers.Bills.Where(b => b.Household == id).Select(b => b.Bill).Order());
        if (rented) Assert.True(world.Careers.BillOf(id, "aluguel")!.Paid <= rentPaid + 280);
        Assert.Empty(world.Fire.Displaced);
    }

    [Fact]
    public void The_suburb_of_today_burns_with_piped_water_and_a_fire_brigade()
    {
        var fire = WorldRulesScenarioLoader.LoadFire(SandboxFixtures.Parse().ToJsonString()).Value!;
        Assert.NotNull(fire.Brigade);
        Assert.True(fire.PipedLitresPerMinute > 0);
        Assert.Equal(0.002, fire.Causes.Single(c => c.Kind == FireCause.Hearth).Rate);
    }
}
