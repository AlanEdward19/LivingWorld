using System.Text.Json;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Objects;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#47: a ponte da invenção para a descrição de objeto. Cada função medida (atravessar água, conter, puxar carga) dá um ponto de uso com pose do vocabulário do cliente, o efeito é o que a
/// sonda mediu, e a ponte só descreve: não muda nada no mundo.</summary>
public class DesignObject47Tests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly InventionRules Rules = InventionRules.Default;

    private static MaterialSpec Wood => Rules.Materials.First(m => !m.CoatingOnly && m.NaturalShape == PartShape.Cylinder && m.TensileMPa >= 30);

    private static MaterialSpec Formable => Rules.Materials.Where(m => !m.CoatingOnly && m.ImpermeabilityPm >= Rules.WatertightPm)
        .First(m => CarryInvention.NeedSized(m, 3000) is { } p && PhysicsEvaluator.Contain([p], Rules).Works);

    private static List<DesignPart> Container(bool strap)
    {
        var body = CarryInvention.NeedSized(Formable, 3000)!.Value;
        var parts = new List<DesignPart> { body };
        if (strap)
            parts.Add(body with
            {
                WallMm = 0,
                Parent = 0,
                Joint = JointKind.Flexible,
                LengthMm = (short)Math.Min(Formable.MaxPieceMm, 8 * body.LengthMm),
                WidthMm = (short)Math.Max(Formable.MinWallMm * 8, body.WidthMm / 4),
                HeightMm = (short)Formable.MinWallMm,
                OffsetZMm = (short)body.Top,
            });
        return parts;
    }

    private static List<DesignPart> Cart(int wheelMm = 300)
    {
        var deck = new DesignPart(PartShape.Box, 1000, 600, 40, 0, (short)Wood.Id, 0, JointKind.Fixed, -1, 0, 0, 0);
        var wheel = new DesignPart(PartShape.Cylinder, 60, (short)wheelMm, (short)wheelMm, 0, (short)Wood.Id, 0, JointKind.Axle, 0, 470, 0, (short)-wheelMm);
        return [deck, wheel, wheel with { OffsetXMm = -470 }];
    }

    private static DesignObject? Describe(IReadOnlyList<DesignPart> parts, byte function) =>
        DesignObjects.Describe(Design.Create(parts, 1, 1, 0, 0, DesignOrigin.Invented), function, Rules);

    private static double Effect(DesignObject o, string target) => o.Effects.Single(e => e.Target == target).Magnitude;

    private static void HasOneValidUse(DesignObject o, ActionType action = ActionType.Travel)
    {
        var point = Assert.Single(o.UsePoints);
        Assert.Contains(point.Pose!, ObjectPoses.Known);
        Assert.Equal((int)action, point.Action);
        Assert.Equal(3, point.Offset.Count);
        Assert.All(point.Offset, v => Assert.True(double.IsFinite(v) && Math.Abs(v) < 20, $"{v} m"));
        Assert.All(o.Effects, e => Assert.DoesNotContain(e.Target, ObjectEffectTargets.Known.Concat(ObjectEffectTargets.ResourceTargets)));
        Assert.NotEmpty(o.Materials);
    }

    [Fact]
    public void What_crosses_water_is_used_from_inside_with_the_speed_and_load_the_probe_measured()
    {
        var (world, _) = ScenarioRunner.Create(1, costWeights: ScenarioRunner.RegionalCostWeights);
        var design = InventionWorldTests.GiveCraft(world, world.Npcs.First(n => n.IsAlive && n.Household is not null));
        var described = DesignObjects.Of(world, design.Id)!;
        var measured = PhysicsEvaluator.Evaluate(design.Parts, world.InventionRules!, world.InventionRules!.ReferenceRiderKg);

        HasOneValidUse(described);
        Assert.Equal(("crossing", "ride"), (described.Category, described.UsePoints[0].Name));
        Assert.Equal(design.Parts.Count, described.Shape.Count);
        Assert.Equal(measured.SpeedMmS / 1000.0, Effect(described, DesignObjects.SpeedMps), 6);
        Assert.Equal(measured.PayloadG / 1000.0, Effect(described, DesignObjects.PayloadKg), 6);
        double x = described.UsePoints[0].Offset[0], half = design.Parts.Max(p => Math.Abs(p.OffsetXMm) + p.LengthMm / 2) / 1000.0;
        Assert.True(Math.Abs(x) <= half, $"o corpo a {x} m do meio, fora da peça de {half} m");
    }

    [Fact]
    public void What_holds_is_held_in_front_of_the_body_or_worn_on_the_back()
    {
        var held = Describe(Container(strap: false), CarryInvention.Function)!;
        var worn = Describe(Container(strap: true), CarryInvention.Function)!;

        HasOneValidUse(held);
        HasOneValidUse(worn);
        Assert.Equal(("carry", "hold", 90.0), (held.Category, held.UsePoints[0].Name, held.UsePoints[0].Facing)); // de frente para a peça
        Assert.Equal(("carry", "wear", 270.0), (worn.Category, worn.UsePoints[0].Name, worn.UsePoints[0].Facing)); // de costas para ela
        var measured = PhysicsEvaluator.Contain(Container(strap: false), Rules);
        Assert.Equal(measured.CapacityG / 1000.0, Effect(held, DesignObjects.PayloadKg), 6);
        Assert.Equal(measured.InnerMl / 1000.0, Effect(held, DesignObjects.VolumeL), 6);
        Assert.Equal(measured.WatertightMl / 1000.0, Effect(held, DesignObjects.WatertightL), 6);
    }

    /// <summary>As rodas do carrinho giram no eixo do comprimento: ele rola de lado, e quem puxa vai desse lado, à frente do tabuleiro; um patim comprido desliza de comprido.</summary>
    [Fact]
    public void What_hauls_is_pulled_from_the_side_it_resists_least()
    {
        var cart = Describe(Cart(), HaulInvention.Function)!;
        HasOneValidUse(cart);
        Assert.Equal(("haul", "pull", 0.0), (cart.Category, cart.UsePoints[0].Name, cart.UsePoints[0].Facing));
        Assert.True(cart.UsePoints[0].Offset[2] > 0.3 && cart.UsePoints[0].Offset[0] == 0, "à frente do tabuleiro de 0,6 m");
        Assert.Equal(PhysicsEvaluator.Haul(Cart(), Rules).CapacityG / 1000.0, Effect(cart, DesignObjects.PayloadKg), 6);

        var deck = Cart()[0];
        var runner = new DesignPart(PartShape.Box, 1000, 60, 60, 0, (short)Wood.Id, 0, JointKind.Fixed, 0, 0, 250, -60);
        var sled = Describe([deck, runner, runner with { OffsetYMm = -250 }], HaulInvention.Function)!;
        HasOneValidUse(sled);
        Assert.Equal(90.0, sled.UsePoints[0].Facing);
        Assert.True(sled.UsePoints[0].Offset[0] > 0.5, "à frente do comprimento de 1 m");
    }

    /// <summary>A sonda, quem puxa em qualquer piso (#179) e o ponto de uso leem o mesmo sentido: a resistência que <c>Pull</c> separa é a que <c>Haul</c> mediu.</summary>
    [Fact]
    public void Who_measures_who_pulls_and_the_use_point_agree_on_the_way()
    {
        var deck = Cart()[0];
        var runner = new DesignPart(PartShape.Box, 1000, 60, 60, 0, (short)Wood.Id, 0, JointKind.Fixed, 0, 0, 250, -60);
        foreach (var (parts, across) in new[] { (Cart(), true), (Cart(500), true), (new List<DesignPart> { deck, runner, runner with { OffsetYMm = -250 } }, false) })
        {
            var pull = PhysicsEvaluator.Pull(parts, Rules);
            Assert.Equal(across, PhysicsEvaluator.HaulsAcross(parts, Rules));
            Assert.InRange((pull.RollPpm + pull.AxlePpm + pull.SlidePpm) / 1000 - PhysicsEvaluator.Haul(parts, Rules).ResistancePm, -1, 1);
        }
    }

    /// <summary>#187: a peça que se ouve longe é batida por quem está ao lado dela; não é uma embarcação, mesmo quando também boia.</summary>
    [Fact]
    public void What_is_heard_far_is_struck_from_beside_it_and_is_never_told_as_a_craft()
    {
        var rules = Rules with { Signals = SignalRules.Default };
        var design = Design.Create(MessageTests.Hollow, 1, 1, 0, 0, DesignOrigin.Invented);
        var drum = DesignObjects.Describe(design, SignalInvention.Function, rules)!;

        HasOneValidUse(drum, ActionType.Socialize);
        Assert.Equal(("signal", "strike", 0.0, "work"), (drum.Category, drum.UsePoints[0].Name, drum.UsePoints[0].Facing, drum.UsePoints[0].Pose));
        Assert.True(drum.UsePoints[0].Offset[2] < -0.2, "ao lado da peça de 0,4 m, fora dela");
        Assert.Equal((DesignObjects.AudibleM, (double)PhysicsEvaluator.Sound(MessageTests.Hollow, rules, SignalRules.Default).RangeM), (Assert.Single(drum.Effects).Target, drum.Effects[0].Magnitude));

        Assert.Null(DesignObjects.Describe(design, SignalInvention.Function, Rules)); // mundo sem recado a distância
        Assert.Null(DesignObjects.Describe(Design.Create([MessageTests.Hollow[0] with { WallMm = 0 }], 1, 1, 0, 0, DesignOrigin.Invented), SignalInvention.Function, rules)); // maciça: não se ouve
        Assert.Null(DesignObjects.Describe(design, 200, rules)); // função que a ponte não conhece
    }

    /// <summary>#178: a peça que não ergue ninguém é segurada do chão pela linha; a que ergue leva a pessoa a bordo. Nenhuma é contada como embarcação.</summary>
    [Fact]
    public void What_flies_is_held_by_the_line_or_ridden_when_it_lifts_a_person()
    {
        var rules = Rules with { Air = new AirRules() };
        var light = rules with { Air = rules.Air with { Materials = [rules.Air.Materials[0] with { DensityKgM3 = 20, TensileMPa = 100, ImpermeabilityPm = 1000 }] } };
        DesignObject? Told(IReadOnlyList<DesignPart> parts, InventionRules by) => DesignObjects.Describe(Design.Create(parts, 1, 1, 0, 0, DesignOrigin.Invented), AirInvention.Function, by);

        var kite = Told(AirWorldTests.Kite, rules)!;
        HasOneValidUse(kite);
        Assert.Equal(("air", "line", 90.0), (kite.Category, kite.UsePoints[0].Name, kite.UsePoints[0].Facing));
        Assert.Equal(PhysicsEvaluator.Fly(AirWorldTests.Kite, rules, rules.AllMaterials).LineG(rules.Air, rules.Air.WindMmS) / 1000.0, Effect(kite, DesignObjects.LiftKg), 6);

        var bag = Told(AirWorldTests.Bag(11_000), light)!;
        HasOneValidUse(bag);
        Assert.Equal(("air", "ride"), (bag.Category, bag.UsePoints[0].Name));
        Assert.True(bag.UsePoints[0].Offset[1] < 0, "a pessoa vai sob o oco");
        Assert.True(Effect(bag, DesignObjects.LiftKg) >= rules.ReferenceRiderKg);

        Assert.Null(Told(AirWorldTests.Kite, Rules)); // mundo sem a regra do ar
        Assert.Null(Told(Cart(), rules)); // não sobe
    }

    [Fact]
    public void Two_inventions_have_two_descriptions_and_the_same_invention_always_the_same()
    {
        static string Json(DesignObject? o) => JsonSerializer.Serialize(o);
        Assert.Equal(Json(Describe(Cart(), HaulInvention.Function)), Json(Describe(Cart(), HaulInvention.Function)));
        Assert.NotEqual(Json(Describe(Cart(), HaulInvention.Function)), Json(Describe(Cart(wheelMm: 400), HaulInvention.Function)));
        Assert.NotEqual(Json(Describe(Container(false), CarryInvention.Function)), Json(Describe(Container(true), CarryInvention.Function)));
    }

    /// <summary>O que não funciona não vira objeto; e o design de que ninguém mais sabe segue descrito enquanto houver uma peça dele no mundo.</summary>
    [Fact]
    public void A_design_stays_described_while_an_item_of_it_exists()
    {
        Assert.Null(Describe([Cart()[0] with { LengthMm = 20, WidthMm = 20 }], HaulInvention.Function));

        var (world, _) = ScenarioRunner.Create(1, costWeights: ScenarioRunner.RegionalCostWeights);
        Assert.Empty(DesignObjects.All(world));
        var design = InventionWorldTests.GiveCraft(world, world.Npcs.First(n => n.IsAlive && n.Household is not null));
        var ledger = world.Invention!;
        ledger.Known.RemoveAll(k => k.DesignId == design.Id);
        ledger.Touch();
        InventionIntake.BuryIfLost(world, design.Id, 2);
        Assert.NotNull(DesignObjects.Of(world, design.Id));

        ledger.Items.RemoveAll(i => i.DesignId == design.Id);
        ledger.Touch();
        InventionIntake.BuryIfLost(world, design.Id, 3);
        Assert.Contains(ledger.Tombstones, t => t.DesignId == design.Id);
        Assert.Null(DesignObjects.Of(world, design.Id));
    }

    /// <summary>O par da mesma seed: num mundo a ponte descreve tudo a cada hora, no outro ela não existe. O deslocamento e a carga (e o resto do mundo) saem iguais em cada semente: nenhum efeito é
    /// aplicado de novo. Várias sementes, porque nem todo mundo inventa barco em seis meses: na soma tem de haver travessia e carga puxada.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Describing_every_hour_changes_neither_travel_nor_load_nor_anything_else()
    {
        var pairs = Enumerable.Range(1, 8).AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(seed => (Seed: seed, With: Run((ulong)seed, true), Without: Run((ulong)seed, false))).ToList();
        foreach (var (seed, with, without) in pairs)
        {
            Assert.True(with.Trips == without.Trips, $"semente {seed}: {with.Trips} travessias com a ponte, {without.Trips} sem");
            Assert.True(with.Grams == without.Grams, $"semente {seed}: {with.Grams} g puxados com a ponte, {without.Grams} g sem");
            Assert.Equal(without.Hash, with.Hash);
        }

        string table = string.Join("; ", pairs.Select(p => $"{p.Seed}: {p.With.Described} descrições, {p.With.Trips} travessias, {p.With.Grams} g"));
        output.WriteLine(table);
        Assert.True(pairs.Sum(p => p.With.Described) > 0 && pairs.Sum(p => p.With.Trips) > 0 && pairs.Sum(p => p.With.Grams) > 0, $"o teste não pode passar vazio ({table})");

        static (long Described, long Trips, long Grams, string Hash) Run(ulong seed, bool bridge)
        {
            var (world, clock) = ScenarioRunner.Create(seed, inventionRules: InventionWorldTests.Eager, costWeights: ScenarioRunner.RegionalCostWeights);
            // inventar uma embarcação em 180 dias é sorte (de 0 a 2 destas sementes, conforme a vila): os dois braços ganham a mesma e a usam toda semana
            var rower = world.Npcs.First(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 20);
            InventionWorldTests.GiveCraft(world, rower);
            var (from, to) = InventionWorldTests.WaterTrip(world);
            long described = 0;
            for (int hour = 0; hour < 180 * 24; hour++)
            {
                clock.Tick(world);
                if (hour % (7 * 24) == 0 && rower.IsAlive && rower.Household is not null) InventionIntake.OnTravelArrived(world, rower, from, to, world.CurrentDate.TotalHours);
                if (bridge) described += DesignObjects.All(world).Count;
            }

            return (described, world.InventionTally.CraftWaterTrips, world.InventionTally.HaulGramsBeyondBody, WorldSnapshot.CanonicalHash(world));
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_same_seed_gives_the_same_descriptions_in_two_processes()
    {
        const long Ticks = 3 * 360 * 24;
        string first = WorkersProcess.RunDigest($"design-objects-digest 1 {Ticks}"), second = WorkersProcess.RunDigest($"design-objects-digest 1 {Ticks}");
        Assert.Equal(first, second);
        Assert.True(int.Parse(first.Split(';')[0]) > 0, first);
    }
}
