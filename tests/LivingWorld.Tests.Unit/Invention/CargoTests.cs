using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#176: a carga como coisa física: a peça num lugar só, mãos e recipiente num inventário só, o que derrama e o que estraga
/// sem tampa, e as perdas que viram problema de quem inventa.</summary>
public class CargoTests
{
    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static readonly InventionRules On = new CargoRules().ApplyTo(ScenarioRunner.DefaultInventionRules);

    private static (WorldState World, TickContext Ctx, Sink Sink) NewWorld(InventionRules? rules = null)
    {
        var (world, _) = ScenarioRunner.Create(1, costWeights: ScenarioRunner.RegionalCostWeights, inventionRules: rules ?? On);
        var sink = new Sink();
        return (world, new TickContext(world, world.Rng, world.Scheduler, sink), sink);
    }

    private static Household HomeOf(WorldState world, Npc npc) => world.FindHousehold(npc.Household!.Value)!;

    private static List<Npc> Adults(WorldState world) => world.Npcs
        .Where(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 20).OrderBy(n => n.Id.Value).ToList();

    /// <summary>Uma caixa de couro de uns 8 litros, com ou sem tampa.</summary>
    private static List<DesignPart> Box(bool lid)
    {
        var leather = On.Materials.First(m => m.Formable && !m.CoatingOnly);
        var box = CarryInvention.NeedSized(leather, 8000)!.Value;
        List<DesignPart> parts = [box];
        if (lid)
            parts.Add(new DesignPart(PartShape.Box, box.LengthMm, box.WidthMm, (short)leather.MaxThicknessMm, 0, (short)leather.Id, 0,
                JointKind.Hinge, 0, 0, 0, (short)box.Top));
        return parts;
    }

    private static long Give(WorldState world, Npc owner, bool lid)
    {
        var ledger = world.Invention!;
        var design = Design.Create(Box(lid), owner.Id.Value, 1, 0, 0, DesignOrigin.Invented);
        ledger.AddDesign(design);
        ledger.MarkCarryDesign(design.Id);
        long id = ledger.NextItemId++;
        ledger.Items.Add(new CraftedItem(id, design.Id, owner.Household!.Value.Value, owner.City, 1, long.MaxValue, 1000));
        ledger.Touch();
        return id;
    }

    private static List<CellCoord> DryByDistance(WorldState world, CellCoord from) => world.Map.Cells.Where(c => !c.HasWater && c.Coord != from)
        .Select(c => c.Coord).OrderBy(c => Spill.OpenLoss(world, from, c)).ThenBy(c => c.Y).ThenBy(c => c.X).ToList();

    /// <summary>Unidades de água que chegam de 400 levadas de <paramref name="from"/> a <paramref name="to"/>.</summary>
    private static int Delivered(bool lid, Func<WorldState, CellCoord, CellCoord> pick)
    {
        var (world, ctx, _) = NewWorld();
        var npc = Adults(world)[0];
        world.Invention!.HoldAlso(npc.Id.Value, Give(world, npc, lid));
        int water = world.EconomyRules.WaterResourceId;
        world.Invention.Carry(npc.Id.Value, water, 4); // cabe no recipiente de 8 litros
        int left = 0;
        for (int k = 0; k < 100; k++) // cem viagens iguais: o arredondamento é sorteado
        {
            world.Invention.Carry(npc.Id.Value, water, 4 - world.Invention.CarriedQuantity(npc.Id.Value, water));
            world.CurrentDate = world.CurrentDate.AddHours(1);
            Spill.OnArrived(world, new TickContext(world, world.Rng, world.Scheduler, new Sink()), npc, pick(world, npc.CurrentLocation), npc.CurrentLocation);
            left += world.Invention.CarriedQuantity(npc.Id.Value, water);
        }
        return left;
    }

    [Fact]
    public void Spill_open_vessel_delivers_less_water_than_the_lidded_one_over_the_same_distance()
    {
        CellCoord Far(WorldState w, CellCoord home) => DryByDistance(w, home)[^1];
        int open = Delivered(lid: false, Far), lidded = Delivered(lid: true, Far);
        Assert.True(open < lidded, $"aberto {open}, com tampa {lidded}");
    }

    [Fact]
    public void Spill_loss_grows_with_the_distance_and_with_the_rough_ground()
    {
        var (world, _, _) = NewWorld();
        var home = HomeOf(world, Adults(world)[0]).Location;
        var cells = DryByDistance(world, home);
        Assert.True(Spill.OpenLoss(world, home, cells[^1]) > Spill.OpenLoss(world, home, cells[0]));

        var smooth = (On.Cargo! with { SoftGroundSpillPm = 1000 }).ApplyTo(ScenarioRunner.DefaultInventionRules);
        var (paved, _, _) = NewWorld(smooth);
        Assert.True(Spill.OpenLoss(world, home, cells[^1]) > Spill.OpenLoss(paved, home, cells[^1]), "sem calçamento derrama mais");
    }

    [Fact]
    public void Spill_what_leaked_is_recorded_as_lost_and_becomes_the_carrying_problem()
    {
        var (world, ctx, sink) = NewWorld();
        var npc = Adults(world)[0];
        int water = world.EconomyRules.WaterResourceId;
        world.Invention!.Carry(npc.Id.Value, water, 400);
        Spill.OnArrived(world, ctx, npc, DryByDistance(world, npc.CurrentLocation)[^1], npc.CurrentLocation);

        long lost = 400 - world.Invention.CarriedQuantity(npc.Id.Value, water);
        var logged = sink.Events.Single(e => e.Kind == WorldEventKind.ResourceLost).Payload!.Split('|');
        Assert.Equal(lost, long.Parse(logged[2], System.Globalization.CultureInfo.InvariantCulture));
        var mind = world.Invention.CarryMinds[world.Invention.CarryMindIndex(npc.Id.Value)];
        Assert.True(mind is { NeedsClosed: true, NeedsLiquid: true, FrustrationMinutes: > 0 });
    }

    [Fact]
    public void Contain_a_flat_part_that_opens_over_the_mouth_closes_the_box_and_a_nailed_or_small_one_does_not()
    {
        var lidded = Box(lid: true);
        long inner = PhysicsEvaluator.Contain(lidded, On).InnerMl;
        Assert.Equal(inner, PhysicsEvaluator.Contain(lidded, On).ClosedMl);
        Assert.Equal(0, PhysicsEvaluator.Contain(Box(lid: false), On).ClosedMl);
        Assert.Equal(0, PhysicsEvaluator.Contain([lidded[0], lidded[1] with { Joint = JointKind.Fixed }], On).ClosedMl);
        Assert.Equal(0, PhysicsEvaluator.Contain([lidded[0], lidded[1] with { LengthMm = (short)(lidded[1].LengthMm / 2) }], On).ClosedMl);
        Assert.Equal(0, PhysicsEvaluator.Contain(lidded, ScenarioRunner.DefaultInventionRules).ClosedMl); // regra desligada
    }

    [Fact]
    public void Pantry_closed_container_loses_less_and_the_loss_asks_for_one()
    {
        double Loss(bool lid)
        {
            var (world, _, _) = NewWorld();
            var npc = Adults(world)[0];
            var home = HomeOf(world, npc);
            Give(world, npc, lid);
            double loss = Spill.PantryLoss(world, home, new ResourceType(world.EconomyRules.FoodResourceId), 8, 0.01, 30, 2.0);
            Assert.Equal(!lid, home.Members.Any(m => world.Invention!.CarryMindIndex(m.Value) is >= 0 and var i && world.Invention.CarryMinds[i].NeedsClosed));
            return loss;
        }
        Assert.True(Loss(lid: true) < Loss(lid: false));
    }

    [Fact]
    public void Lunch_that_does_not_fit_becomes_the_carrying_problem()
    {
        var (world, _, _) = NewWorld();
        var npc = Adults(world)[0];
        var home = HomeOf(world, npc);
        foreach (int id in new[] { world.EconomyRules.FoodResourceId, world.EconomyRules.WaterResourceId }) home.Deposit(new ResourceType(id), 500);
        long now = world.CurrentDate.TotalHours;
        npc.SetHunger(40, now);
        npc.SetThirst(40, now);
        PersonalCarry.PackForTrip(world, npc, home, 60, 60, now, roundTripTicks: 8);
        var mind = world.Invention!.CarryMinds[world.Invention.CarryMindIndex(npc.Id.Value)];
        Assert.True(mind is { FrustrationMinutes: > 0, NeedMl: > 0, NeedsLiquid: true });
    }

    [Fact]
    public void Minds_who_lost_what_leaks_come_to_make_a_container_that_closes()
    {
        var eager = On with { BaseAttemptChancePm = 1000, FrustrationThresholdMinutes = 30, ManufacturingNoisePm = 0 };
        var (world, ctx, _) = NewWorld(eager);
        var npc = Adults(world)[0];
        bool closed = false;
        for (int month = 1; month <= 60 && !closed; month++)
        {
            long now = month * (long)world.Calendar.HoursPerMonth;
            int i = world.Invention!.CarryMindIndex(npc.Id.Value);
            var mind = i >= 0 ? world.Invention.CarryMinds[i] : new InventionMind(npc.Id.Value, 0, 0, 0, 0, FailureMode.None, null, 0);
            world.Invention.PutCarryMind(mind with { FrustrationMinutes = 100_000, NeedMl = 8000, NeedsLiquid = true, NeedsClosed = true, BusyUntilTick = 0 });
            CarryInvention.Month(world, ctx, now);
            var tried = world.Scheduler.Snapshot().Where(e => e.Payload is { } p && p.StartsWith("C|", StringComparison.Ordinal)).ToList();
            closed = tried.Any(e => PhysicsEvaluator.Contain(Design.Decode(e.Payload!.Split('|')[6])!, eager).ClosedMl > 0);
        }
        Assert.True(closed, "em cinco anos de perdas, ninguém pensou em fechar a boca");
    }

    [Fact]
    public void Hands_and_container_are_one_inventory_and_the_load_weighs_on_the_same_body()
    {
        var (world, _, _) = NewWorld();
        var npc = Adults(world)[0];
        var wood = new ResourceType(3);
        long alone = LivingWorld.Simulation.Cities.Works.WorkHaul.CapacityUnits(world, npc, wood);
        // água até faltar uma unidade de madeira para o peso que ainda deixa andar
        int water = world.EconomyRules.WaterResourceId, load = (world.StreetRules.CarryMaxKg * 1000 - On.UnitGramsOf(wood.Id)) / On.UnitGramsOf(water);
        world.Invention!.Carry(npc.Id.Value, water, load);
        Assert.True(LivingWorld.Simulation.Cities.Works.WorkHaul.CapacityUnits(world, npc, wood) < alone, "a água já ocupa parte do peso");

        Assert.True(Hands.PickUp(world, npc, wood, 2, 10).IsSuccess);
        Assert.False(npc.IsCarrying);
        Assert.Equal((wood.Id, 2L), Hands.Of(world, npc));
        Assert.Equal(2, world.Invention.CarriedTotal(wood.Id));
        Assert.Equal(load, world.Invention.CarriedTotal(water));
    }

    [Fact]
    public void Household_that_ends_leaves_its_pieces_with_someone_who_lives()
    {
        var (world, ctx, _) = NewWorld();
        var npc = Adults(world)[0];
        var home = HomeOf(world, npc);
        long item = Give(world, npc, lid: true);
        foreach (var member in home.Members.ToList())
        {
            home.RemoveMember(member);
            world.FindNpc(member)!.LeaveHousehold(world.CurrentDate);
        }
        LivingWorld.Simulation.Population.Family.HouseholdCleanup.DissolveIfEmpty(world, ctx, home);
        var piece = world.Invention!.Items.Single(i => i.Id == item);
        bool held = world.Invention.Held?.Any(h => h.ItemId == item && world.FindNpc(new(h.NpcId))!.IsAlive) == true;
        Assert.True(held || world.FindHousehold(new(piece.HouseholdId)) is not null);
    }

    /// <summary>O mesmo mundo e a mesma encomenda, com o material em casa, só na natureza ou em lugar nenhum: os minutos de trabalho que ela
    /// pede e se em um ano fica pronta.</summary>
    private static (long Minutes, bool Done) Build(string material)
    {
        const int wood = 1;
        var cargo = new CargoRules { Materials = [new CargoMaterial(wood, 3, 12_500, MaterialSource.Land, material == "natureza" ? 100_000 : 1, 0)] };
        var (world, ctx, _) = NewWorld(cargo.ApplyTo(ScenarioRunner.DefaultInventionRules with { ManufacturingNoisePm = 0 }));
        var npc = Adults(world).First(n => n.Employer is null);
        var home = HomeOf(world, npc);
        foreach (var w in world.Workplaces) w.Withdraw(new ResourceType(3), w.Stock.GetValueOrDefault(new ResourceType(3)));
        home.Withdraw(new ResourceType(3), home.Stock.GetValueOrDefault(new ResourceType(3)));
        Assert.Equal(material == "natureza", RawMaterials.Left(world, npc.City, cargo.Materials[0]) >= 12_500);

        var spec = world.InventionRules!.Material(wood)!;
        var design = Design.Create([CarryInvention.NeedSized(spec, 20_000)!.Value], npc.Id.Value, 1, 0, 0, DesignOrigin.Invented);
        Assert.True(PhysicsEvaluator.Contain(design.Parts, world.InventionRules).Works);
        world.Invention!.AddDesign(design);
        world.Invention.MarkCarryDesign(design.Id);
        if (material == "casa")
        {
            home.Deposit(new ResourceType(3), 100);
            world.RecordResourceProduced(new ResourceType(3), 100);
        }
        world.Invention.Learn(new KnownDesign(npc.Id.Value, design.Id, 1000, DesignOrigin.Invented, 0));
        long minutes = DesignWorkshop.Open(world, npc, design, 1000, null, world.CurrentDate.TotalHours);
        for (int day = 1; day <= 365; day++)
        {
            world.CurrentDate = world.CurrentDate.AddHours(world.Calendar.HoursPerDay);
            DesignWorkshop.Advance(world, new TickContext(world, world.Rng, world.Scheduler, new Sink()));
            if (world.Invention.Items.Any(i => i.DesignId == design.Id)) return (minutes, true);
        }
        return (minutes, false);
    }

    [Fact]
    public void Material_gathering_takes_time_and_without_it_the_piece_is_never_made()
    {
        var atHome = Build("casa");
        var gathered = Build("natureza");
        Assert.True(atHome.Done && gathered.Done);
        Assert.True(gathered.Minutes > atHome.Minutes, $"colhendo {gathered.Minutes} min, com o material em casa {atHome.Minutes}");
        Assert.False(Build("nenhum").Done);
    }

    [Fact]
    public void Material_nature_is_finite_and_grows_back_by_its_own_rate()
    {
        var reed = new CargoMaterial(2, 21, 5000, MaterialSource.Land, 100, 200);
        var (world, _, _) = NewWorld(new CargoRules { Materials = [reed] }.ApplyTo(ScenarioRunner.DefaultInventionRules));
        var npc = Adults(world)[0];
        var bundle = new List<DesignPart> { DesignSearch.NaturalPiece(world.InventionRules!.Material(2)!) };
        long full = RawMaterials.Left(world, npc.City, reed);
        int pieces = 0;
        while (pieces < 100_000 && RawMaterials.Collect(world, npc, bundle).Complete) pieces++;
        long left = RawMaterials.Left(world, npc.City, reed);
        Assert.True(pieces > 0 && left < reed.UnitGrams && full > left, $"{pieces} peças, {full} g → {left} g");
        RawMaterials.Regrow(world);
        Assert.True(RawMaterials.Left(world, npc.City, reed) > left);
        Assert.Equal(world.ResourceConsumed[new ResourceType(21)], world.ResourceProduced[new ResourceType(21)]);
    }

    [Fact]
    public void Material_wood_comes_out_of_the_trees_of_the_map()
    {
        var (world, _, _) = NewWorld();
        var npc = Adults(world)[0];
        var wood = new ResourceType(3);
        foreach (var w in world.Workplaces) w.Withdraw(wood, w.Stock.GetValueOrDefault(wood));
        HomeOf(world, npc).Withdraw(wood, HomeOf(world, npc).Stock.GetValueOrDefault(wood));
        var log = new List<DesignPart> { CarryInvention.NeedSized(On.Material(1)!, 20_000)!.Value };
        for (int day = 0; day < 3; day++) RawMaterials.Collect(world, npc, log); // o que a mata em volta tiver
        var cut = LivingWorld.Simulation.Players.PlayerNature.Touched(world);
        Assert.NotEmpty(cut);
        Assert.Equal(world.ResourceProduced[wood], cut.Sum(t => t.Capacity - t.Left));
    }

    private static string DefaultJson(Action<JsonObject> change)
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)!.FullName;
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "scenarios", "default.json")))!.AsObject();
        change(root);
        return root.ToJsonString();
    }

    [Theory]
    [InlineData("OpenSpillPmPerKm", -1)]
    [InlineData("LidCoverPm", 0)]
    [InlineData("MaterialWaitDays", 0)]
    [InlineData("CampoQueNaoExiste", 1)]
    public void Scenario_block_with_a_bad_field_is_refused_naming_the_field(string field, int value)
    {
        var result = ScenarioLoaderV2.LoadWorld(DefaultJson(r => r["Invention"] = new JsonObject { ["Cargo"] = new JsonObject { [field] = value } }));
        Assert.False(result.IsSuccess);
        Assert.Contains(field, result.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public void Scenario_block_turns_the_rule_on_and_without_it_the_snapshot_says_nothing_about_cargo()
    {
        var on = ScenarioLoaderV2.LoadWorld(DefaultJson(r => r["Invention"] = new JsonObject { ["Cargo"] = new JsonObject { ["OpenSpillPmPerKm"] = 70 } })).Value.World;
        var off = ScenarioLoaderV2.LoadWorld(DefaultJson(r => r.Remove("Invention"))).Value.World;
        Assert.Equal(70, on.InventionRules!.Cargo!.OpenSpillPmPerKm);
        Assert.DoesNotContain("\"Cargo\"", WorldSnapshot.Serialize(off), StringComparison.Ordinal);
        Assert.Contains("\"Cargo\"", WorldSnapshot.Serialize(on), StringComparison.Ordinal);
    }
}
