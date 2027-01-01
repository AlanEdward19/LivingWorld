using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Fire;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#754: o prédio danificado deixa de ser usado a partir do limite do cenário e desaba com 1000 milésimos, seja qual for a causa.</summary>
public class UnsafeBuildingTests
{
    private const string Cause = "teste";

    private static FireWorlds Town(ulong seed = 3, bool on = true, bool burns = true, int hours = 27) => new(seed, hours: hours, burns: burns, layout: CityLayoutRules.Default with
    {
        Streets = CityLayoutRules.Default.Streets with { Unsafe = on ? new UnsafeBuildingRules() : null },
    });

    private static long Hit(FireWorlds v, Building building, int pm)
    {
        long hurt = StructureDamage.Hurt(v.World, v.Ctx, building, pm, StructureDamage.NoAuthor, Cause);
        v.Clock.Tick(v.World, 1_000);
        return hurt;
    }

    private static (Building House, Household Home) Lived(WorldState world)
    {
        var home = world.Households.First(h => !h.IsEmpty && h.Dwelling is { } d && world.FindBuilding(d) is { UnderWork: null, Position: not null } && world.Workplaces.All(w => w.Building != d));
        return (world.FindBuilding(home.Dwelling!.Value)!, home);
    }

    private static long Money(WorldState w) =>
        w.Npcs.Sum(n => n.Wallet.Amount) + w.Workplaces.Sum(p => p.Treasury.Amount) + w.Cities.Sum(c => c.Treasury.Amount) + w.Ground!.Builds.Sum(b => b.Escrow);

    private static long Goods(WorldState w) => w.Households.Sum(h => h.Stock.Values.Sum()) + w.Workplaces.Sum(p => p.Stock.Values.Sum());

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_house_past_the_limit_is_closed_with_its_cause_and_the_family_comes_back_when_the_paid_repair_ends(bool burns)
    {
        var v = Town(burns: burns);
        var world = v.World;
        var (house, home) = Lived(world);
        long money = Money(world), goods = Goods(world);

        StructureDamage.Hurt(world, v.Ctx, house, 499, StructureDamage.NoAuthor, Cause);
        Assert.Equal(0, world.Scheduler.Snapshot().Count(e => e.Payload?.StartsWith("unsafe|", StringComparison.Ordinal) == true)); // abaixo do limite nada se marca
        long hurt = StructureDamage.Hurt(world, v.Ctx, house, 1, StructureDamage.NoAuthor, Cause);
        UnsafeBuildings.Handle(world, v.Ctx, $"unsafe|{house.Id.Value}|{hurt}");

        var closed = Assert.Single(v.Log.Events, e => e.Kind == WorldEventKind.BuildingClosed);
        Assert.Equal(hurt, closed.CauseEventId);
        Assert.Equal($"{home.Id.Value}", closed.Payload.Split('|')[4]);
        Assert.NotEqual(house.Id, home.Dwelling);
        Assert.True(Fires.Uninhabitable(world, house.Id.Value));
        Assert.DoesNotContain(world.AliveNpcIndex.Alive, n => PlayerGround.InsideBuilding(world, n) == house.Id.Value);
        Assert.Equal((money, goods), (Money(world), Goods(world))); // sair de casa não custa nem perde nada

        RepairWorks.Start(world, v.Ctx);
        var work = Assert.Single(world.Ground!.Builds, w => w.Building == house.Id.Value);
        Assert.Equal((BuildKind.Repair, home.Id.Value), (work.Kind, work.Household)); // quem espera voltar é quem manda consertar
        BuildWorks.Finish(world, v.Ctx, work);
        Assert.Equal(house.Id, home.Dwelling);
        Assert.False(Fires.Uninhabitable(world, house.Id.Value));
        Assert.Null(world.Ground.Closed);
        Assert.True(world.Fire is null || world.Fire.Displaced.Count == 0);
        Assert.Equal(money, Money(world));
    }

    [Fact]
    public void A_collapse_hurts_who_is_inside_loses_part_of_the_goods_and_leaves_nobody_in_a_building_that_is_gone()
    {
        var v = Town();
        var world = v.World;
        var house = v.SleepingHouse();
        var homes = FireLosses.HomesOf(world, house);
        var inside = v.Sleepers(house.Id.Value).ToList();
        Assert.NotEmpty(inside);
        var health = inside.ToDictionary(n => n, n => n.Health);
        var stock = homes.ToDictionary(h => h, h => h.Stock.ToDictionary());

        long hurt = Hit(v, house, 1000);
        var fell = Assert.Single(v.Log.Events, e => e.Kind == WorldEventKind.HouseDestroyed);
        Assert.Equal((hurt, $"collapse|{house.Id.Value}|{house.City.Value}"), (fell.CauseEventId, fell.Payload));
        Assert.All(inside, n => Assert.True(!n.IsAlive || n.Health < health[n]));
        Assert.DoesNotContain(world.AliveNpcIndex.Alive, n => PlayerGround.InsideBuilding(world, n) == house.Id.Value);
        Assert.DoesNotContain(world.Households, h => h.Dwelling == house.Id);
        Assert.DoesNotContain(v.Log.Events, e => e.Kind == WorldEventKind.BuildingClosed); // caiu de uma vez: não passa pela interdição
        Assert.Null(world.Ground!.Closed);
        var work = Assert.Single(world.Ground.Builds, w => w.Building == house.Id.Value);
        Assert.Equal((BuildKind.House, work.Id), (work.Kind, house.UnderWork));

        // o que se perdeu é a parte que o dado diz, e cada unidade tem o seu fato
        foreach (var home in homes)
            foreach (var (resource, units) in stock[home])
            {
                long lost = units * 600 / 1000;
                Assert.Equal(lost, v.Log.Events.Where(e => e.Kind == WorldEventKind.ResourceLost && e.CauseEventId == hurt).Select(e => e.Payload.Split('|')).Where(p => p[0] == $"{home.Id.Value}" && p[1] == $"{resource.Id}").Sum(p => long.Parse(p[2])));
            }

        BuildWorks.Finish(world, v.Ctx, work);
        Assert.Contains(homes, h => h.IsEmpty || h.Dwelling == house.Id);
        Assert.Equal(0, house.DamagePm);
    }

    /// <summary>#1371 com #754: o feitiço que conserta também reabre, assim que o dano volta a menos do limite; sem isso não sobraria dano para a obra e a família nunca voltaria.</summary>
    [Fact]
    public void A_closed_house_mended_by_a_spell_opens_again_and_the_family_comes_back()
    {
        var v = Town();
        var (house, home) = Lived(v.World);
        Hit(v, house, 600);
        Assert.NotEqual(house.Id, home.Dwelling);

        LivingWorld.Simulation.Extraordinary.Study.SpellActs.Mend(v.World, v.Ctx, house, 100);
        Assert.NotNull(v.World.Ground!.Closed); // no limite ainda é perigoso
        LivingWorld.Simulation.Extraordinary.Study.SpellActs.Mend(v.World, v.Ctx, house, 1);

        Assert.Null(v.World.Ground.Closed);
        Assert.Equal(house.Id, home.Dwelling);
    }

    [Fact]
    public void A_closed_workshop_makes_nothing_and_keeps_its_people_home_until_it_is_repaired()
    {
        var v = Town();
        var world = v.World;
        var shop = world.Workplaces.First(w => !w.Closed && w.Employees.Count > 0 && w.Building is { } b && world.FindBuilding(b) is { UnderWork: null, Position: not null });
        var building = world.FindBuilding(shop.Building!.Value)!;
        var worker = world.FindNpc(shop.Employees.First())!;
        Assert.False(UnsafeBuildings.ShutOut(world, worker));

        Hit(v, building, 600);
        Assert.Equal(0, Fires.OutputFactor(world, shop));
        Assert.True(UnsafeBuildings.ShutOut(world, worker));
        Hit(v, building, 400); // a ruína do que não é casa fica de pé, fechada, até o reparo
        Assert.NotNull(world.FindBuilding(building.Id));
        Assert.True(UnsafeBuildings.Closed(world, building.Id.Value));

        RepairWorks.Start(world, v.Ctx);
        BuildWorks.Finish(world, v.Ctx, Assert.Single(world.Ground!.Builds, w => w.Building == building.Id.Value));
        Assert.Equal(1, Fires.OutputFactor(world, shop));
        Assert.False(UnsafeBuildings.ShutOut(world, worker));
    }

    [Fact]
    public void A_house_that_falls_while_it_burns_keeps_its_site_and_the_family_still_waits_for_it()
    {
        var v = Town();
        var world = v.World;
        var (house, home) = Lived(world);
        var fire = Fires.IgniteBuilding(world, v.Ctx, "cozinha", house, 500)!;
        fire.BurntPm = 460; // já passou de RuinPm
        Hit(v, house, 1000);
        for (int i = 0; i < 12 && world.Fire!.Burning; i++) v.Clock.Tick(world, 5 * 60_000);
        Assert.False(world.Fire!.Burning);

        var work = Assert.Single(world.Ground!.Builds, w => w.Building == house.Id.Value);
        Assert.NotNull(world.FindBuilding(house.Id));
        Assert.True(FireHomes.IsAwaiting(world, home.Id.Value));
        Assert.DoesNotContain(v.Log.Events, e => e.Kind == WorldEventKind.BuildingBurned);
        BuildWorks.Finish(world, v.Ctx, work);
        Assert.Equal(house.Id, home.Dwelling);
    }

    [Fact]
    public void A_closed_house_of_children_is_repaired_by_the_town()
    {
        var v = Town();
        var world = v.World;
        bool Child(NpcId id) => world.FindNpc(id) is { IsAlive: true } npc && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Child;
        var home = world.Households.First(h => h.Dwelling is { } d && world.Workplaces.All(w => w.Building != d) && h.Members.Any(Child) && FireLosses.HomesOf(world, world.FindBuilding(d)!).Count == 1);
        var house = world.FindBuilding(home.Dwelling!.Value)!;
        foreach (var id in home.Members.Where(m => !Child(m)).ToList()) home.RemoveMember(id);
        Assert.False(home.IsEmpty);
        Assert.False(BuildWorks.CanOrder(world, home, elders: true));
        Assert.Equal(house.Id, home.Dwelling);
        Hit(v, house, 600);
        RepairWorks.Start(world, v.Ctx);
        var work = Assert.Single(world.Ground!.Builds, w => w.Building == house.Id.Value);
        Assert.Equal(BuildWork.CityPays, work.Household);
        BuildWorks.Finish(world, v.Ctx, work);
        Assert.Equal(house.Id, home.Dwelling);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_family_of_a_player_who_lets_the_repair_lapse_does_not_wait_forever(bool family)
    {
        var v = Town();
        var world = v.World;
        bool Child(NpcId id) => world.FindNpc(id) is { IsAlive: true } npc && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Child;
        var home = world.Households.First(h => h.Dwelling is { } d && world.Workplaces.All(w => w.Building != d) && h.Members.Any(Child) && !Child(h.Head) && FireLosses.HomesOf(world, world.FindBuilding(d)!).Count == 1);
        var house = world.FindBuilding(home.Dwelling!.Value)!;
        var player = world.FindNpc(home.Head)!;
        foreach (var id in home.Members.Where(m => m != player.Id && !(family && Child(m))).ToList()) home.RemoveMember(id);
        Assert.True(player.Incarnate("p1").IsSuccess);
        player.MarkPlayerCharacter("p1");
        Hit(v, house, 600);
        RepairWorks.Start(world, v.Ctx);
        var offer = Assert.Single(world.LifeOffers!.Open, o => o.Kind == LifeOfferActs.Repair && o.Subject == house.Id.Value);
        Assert.DoesNotContain(world.Ground!.Builds, w => w.Building == house.Id.Value); // o prazo é de quem joga

        Assert.True(LifeOffers.Answer(world, v.Ctx, player, offer.Id, LifeOffers.DeclineVerb).IsSuccess); // o silêncio até o prazo vale o mesmo
        RepairWorks.Start(world, v.Ctx);
        var works = world.Ground.Builds.Where(w => w.Building == house.Id.Value).ToList();
        if (family) Assert.Equal(BuildWork.CityPays, Assert.Single(works).Household);
        else Assert.Empty(works); // sozinho, a casa fica como ele quis
    }

    /// <summary>Uma casa alugada de um jogador, interditada, com a proposta do conserto já feita. Com <paramref name="together"/>, a família dele mora no mesmo prédio.</summary>
    private static (Building House, Household Tenant, Npc Landlord) Rented(FireWorlds v, bool together = false)
    {
        var world = v.World;
        var (house, home) = Lived(world);
        var player = world.AliveNpcIndex.Alive.First(n => n.City == house.City && n.Household is { } h && h.Value > home.Id.Value && BuildWorks.IsAdult(world, n) && world.FindHousehold(h) is { } own && own.Dwelling != house.Id
            && (!together || own.Members.Count(m => world.FindNpc(m) is { IsAlive: true }) > 1));
        if (together) world.MoveHousehold(world.FindHousehold(player.Household!.Value)!, house.Id, house.Position!.Value);
        world.CareersLedger().SetTenancy(home.Id.Value, player.Id.Value);
        Assert.True(player.Incarnate("p1").IsSuccess);
        player.MarkPlayerCharacter("p1");
        Hit(v, house, 600);
        RepairWorks.Start(world, v.Ctx);
        return (house, home, player);
    }

    private static void Decline(FireWorlds v, Building house, Npc player)
    {
        var offer = Assert.Single(v.World.LifeOffers!.Open, o => o.Kind == LifeOfferActs.Repair && o.Subject == house.Id.Value);
        Assert.True(LifeOffers.Answer(v.World, v.Ctx, player, offer.Id, LifeOffers.DeclineVerb).IsSuccess);
        RepairWorks.Start(v.World, v.Ctx);
    }

    /// <summary>O dono mora no prédio que aluga: o inquilino, o primeiro a sair, não esconde a família dele, que não fica à espera sem prazo.</summary>
    [Fact]
    public void A_landlord_who_lives_in_the_same_building_still_has_his_family_looked_after()
    {
        var v = Town();
        var (house, tenant, player) = Rented(v, together: true);
        Assert.Equal(tenant.Id, FireHomes.AwaitingOf(v.World, house)!.Id);
        if (!v.World.Ground!.Builds.Any(w => w.Building == house.Id.Value)) Decline(v, house, player); // com outro adulto em casa, é ele quem encomenda
        Assert.Contains(v.World.Ground.Builds, w => w.Building == house.Id.Value);
    }

    /// <summary>Liberado, o inquilino já ergue a casa dele quando o dono resolve consertar: não volta para o aluguel, e o mundo salvo nesse estado reabre igual.</summary>
    [Fact]
    public void A_released_tenant_who_is_building_does_not_go_back_to_the_rented_house()
    {
        var v = Town();
        var (house, home, player) = Rented(v);
        Decline(v, house, player);
        string hash = WorldSnapshot.CanonicalHash(v.World);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(v.World))));
        Assert.Contains("\"Released\":true", WorldSnapshot.Serialize(v.World));

        v.World.Ground!.Builds.Add(new BuildWork { Id = 9_000, City = home.City.Value, Kind = BuildKind.House, Building = -1, Household = home.Id.Value, Owner = home.Head.Value, HoursTotal = 10, HoursLeft = 10 });
        Assert.Null(RepairWorks.Order(v.World, v.Ctx, player, house.Id.Value));
        BuildWorks.Finish(v.World, v.Ctx, Assert.Single(v.World.Ground.Builds, w => w.Building == house.Id.Value));
        Assert.NotEqual(house.Id, home.Dwelling);
        Assert.Null(v.World.Careers!.TenancyOf(home.Id.Value)); // nem volta a dever aluguel
    }

    /// <summary>O jogador é o senhorio: dizer não ao conserto é direito dele, mas o inquilino não espera para sempre.</summary>
    [Fact]
    public void The_tenant_of_a_player_who_refuses_the_repair_stops_waiting_and_finds_another_home()
    {
        var v = Town();
        var world = v.World;
        var (house, home, player) = Rented(v);
        Assert.True(FireHomes.IsAwaiting(world, home.Id.Value)); // enquanto o dono decide, a família espera
        var offer = Assert.Single(world.LifeOffers!.Open, o => o.Kind == LifeOfferActs.Repair && o.Subject == house.Id.Value);
        Assert.Equal(player.Id.Value, offer.To);

        Assert.True(LifeOffers.Answer(world, v.Ctx, player, offer.Id, LifeOffers.DeclineVerb).IsSuccess);
        for (int day = 0; day < 3; day++) RepairWorks.Start(world, v.Ctx);
        Assert.DoesNotContain(world.Ground!.Builds, w => w.Building == house.Id.Value); // a casa segue dele: nem a cidade conserta por ele, nos dias seguintes
        Assert.False(FireHomes.IsAwaiting(world, home.Id.Value));

        bool Housed() => home.IsEmpty || home.HostedSinceTick is null && home.Dwelling is not null || world.Ground.Builds.Any(w => w.Kind == BuildKind.House && w.Household == home.Id.Value);
        for (int day = 0; day < 60 && !Housed(); day++) v.Clock.Run(world, 24);
        Assert.True(Housed(), "sessenta dias e a família ainda está de favor, sem casa nem obra");
        Assert.NotEqual(house.Id, home.Dwelling);
    }

    [Fact]
    public void The_landlord_who_changes_his_mind_repairs_the_house_and_the_tenant_still_without_one_comes_back()
    {
        var v = Town();
        var world = v.World;
        var (house, home, player) = Rented(v);
        var offer = Assert.Single(world.LifeOffers!.Open, o => o.Kind == LifeOfferActs.Repair && o.Subject == house.Id.Value);
        Assert.True(LifeOffers.Answer(world, v.Ctx, player, offer.Id, LifeOffers.DeclineVerb).IsSuccess);
        RepairWorks.Start(world, v.Ctx);
        Assert.False(FireHomes.IsAwaiting(world, home.Id.Value));

        Assert.Null(RepairWorks.Order(world, v.Ctx, player, house.Id.Value));
        var work = Assert.Single(world.Ground!.Builds, w => w.Building == house.Id.Value);
        Assert.Equal(player.Household!.Value.Value, work.Household);
        BuildWorks.Finish(world, v.Ctx, work);
        Assert.Equal(house.Id, home.Dwelling);
        Assert.Equal(player.Id.Value, world.Careers!.TenancyOf(home.Id.Value)?.Landlord); // com o mesmo contrato
        Assert.Empty(world.Fire!.Displaced);
    }

    /// <summary>A interdição abre o livro dos desabrigados num mundo que não pega fogo: a pedra que cai do céu não pode tomá-lo por incêndio.</summary>
    [Fact]
    public void A_blast_from_the_sky_passes_over_a_world_without_fire_that_has_a_closed_house()
    {
        var v = Town(burns: false);
        var world = v.World;
        Hit(v, Lived(world).House, 600);
        Assert.NotNull(world.Fire);
        Assert.Null(world.FireRules);
        var shops = world.Workplaces.Where(w => w.Building is not null).Select(w => w.Building!.Value).ToList();
        Assert.NotEmpty(shops);

        LivingWorld.Simulation.Cosmos.SkyDamage.Ruin(world, v.Ctx, "pedra", 0, _ => (1, 1));
        Assert.All(shops, id => Assert.NotNull(world.FindBuilding(id))); // sem o bloco Fire, a oficina fica de pé
        Assert.Contains(v.Log.Events, e => e.Kind == WorldEventKind.HouseDestroyed);
        Assert.DoesNotContain(v.Log.Events, e => e.Kind == WorldEventKind.BuildingWrecked);
        v.Clock.Run(world, 48);
    }

    [Fact]
    public void Nobody_is_paid_or_counted_absent_for_a_shift_in_a_closed_shop()
    {
        var root = SandboxFixtures.Parse();
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        clock.Run(world, 24);
        var catalog = world.ObjectCatalog!.Careers!;
        var (job, shop) = world.Careers!.Jobs.Where(j => catalog.Find(j.Career) is { OnSite: true })
            .Select(j => (j, world.FindWorkplace(new WorkplaceId(j.Employer))!)).First(p => p.Item2.Building is not null);
        var building = world.FindBuilding(shop.Building!.Value)!;
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new FireWorlds.Sink());
        StructureDamage.Hurt(world, ctx, building, 600, StructureDamage.NoAuthor, Cause);
        clock.Tick(world, 1_000);
        Assert.True(UnsafeBuildings.Closed(world, building.Id.Value));
        world.Ground!.Builds.Clear();

        var worker = world.FindNpc(new NpcId(job.Npc))!;
        long day = job.ShiftDay;
        for (int h = 0; h < 24 * 4 && UnsafeBuildings.Closed(world, building.Id.Value); h++)
        {
            clock.Tick(world);
            Assert.False(worker.CurrentAction == ActionType.Work && worker.CurrentLocation == shop.Location, $"trabalhou na hora {h}");
            Assert.False(job.ArriveMs > 0 && job.ShiftDay > day + 1, $"abriu turno na hora {h}");
        }

        Assert.NotNull(world.Careers.JobOf(job.Npc)); // e ninguém é demitido por faltar a um lugar fechado
    }

    [Fact]
    public void What_was_left_in_a_closed_house_is_lost_when_it_falls()
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 263;
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        clock.Run(world, 24);
        var home = world.FindHousehold(world.Npcs.Single(n => n.Name == "Rafael").Household!.Value)!;
        var house = world.FindBuilding(home.Dwelling!.Value)!;
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new FireWorlds.Sink());
        StructureDamage.Hurt(world, ctx, house, 600, StructureDamage.NoAuthor, Cause);
        clock.Tick(world, 1_000);
        Assert.Null(house.Edit?.Burnt);
        StructureDamage.Hurt(world, ctx, house, 400, StructureDamage.NoAuthor, Cause);
        clock.Tick(world, 1_000);
        Assert.NotEmpty(house.Edit!.Burnt!);
        Assert.NotNull(house.UnderWork);
    }

    [Fact]
    public void Without_the_rule_a_damaged_house_stays_in_use_and_the_save_has_nothing_new()
    {
        var v = Town(on: false);
        var (house, home) = Lived(v.World);
        Hit(v, house, 1000);
        Assert.Equal(house.Id, home.Dwelling);
        string save = WorldSnapshot.Serialize(v.World);
        Assert.DoesNotContain("\"Unsafe\"", save);
        Assert.DoesNotContain("\"Closed\":[", save);
        Assert.NotEqual(WorldSnapshot.CanonicalHash(Town().World), WorldSnapshot.CanonicalHash(Town(on: false).World)); // a regra declarada entra no hash
    }

    [Fact]
    public void A_save_with_closed_houses_reopens_to_the_same_world()
    {
        FireWorlds a = Town(5, burns: false), b = Town(5, burns: false);
        foreach (var v in new[] { a, b }) Hit(v, Lived(v.World).House, 700);
        Assert.NotEmpty(a.World.Fire!.Displaced);
        b.Reload();
        for (int h = 0; h < 72; h++)
        {
            Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(b.World));
            foreach (var v in new[] { a, b }) v.Clock.Tick(v.World);
        }
    }

    [Theory]
    [InlineData("ClosedPm", 0)]
    [InlineData("ClosedPm", 1001)]
    [InlineData("LostPm", -1)]
    [InlineData("HurtPerFloor", 101)]
    public void A_limit_outside_its_range_is_refused_by_name(string field, int value)
    {
        var read = CityLayoutRanges.Read(JsonNode.Parse($"{{\"Streets\": {{\"Unsafe\": {{\"{field}\": {value}}}}}}}")!.AsObject());
        Assert.False(read.IsSuccess);
        Assert.Contains($"CityLayout.Streets.Unsafe.{field}", read.Error);
    }
}
