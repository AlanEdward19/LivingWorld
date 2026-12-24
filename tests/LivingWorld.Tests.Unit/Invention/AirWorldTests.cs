using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#178: ir pelo ar no mundo — a peça muda a travessia, a queda fere ou mata com causa, e sem a regra nada muda.</summary>
public class AirWorldTests
{
    private static readonly AirRules Air = new();
    private static readonly InventionRules Rules = InventionRules.Default with { Air = Air };

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static DesignPart Rod(short length, short width, short thick) => new(PartShape.Box, length, width, thick, 0, 1, 0, JointKind.Fixed, 0, 0, 0, 1);

    /// <summary>Lâmina de linho de 2 m com duas varas em cruz que aguentam a rajada: ergue a linha.</summary>
    private static readonly IReadOnlyList<DesignPart> Kite =
        [new(PartShape.Box, 2000, 2000, 1, 0, 6, 0, JointKind.Fixed, -1, 0, 0, 0), Rod(2000, 26, 26), Rod(26, 2000, 26)];

    private static IReadOnlyList<DesignPart> Bag(short diameter) => [new(PartShape.Sphere, diameter, diameter, diameter, 1, 6, 0, JointKind.Fixed, -1, 0, 0, 0)];

    private static Npc Give(WorldState world, IReadOnlyList<DesignPart> parts)
    {
        var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 20);
        var design = Design.Create(parts, npc.Id.Value, 1, 0, 0, DesignOrigin.Invented);
        world.Invention!.AddDesign(design);
        world.Invention.MarkAirDesign(design.Id);
        world.Invention.Learn(new KnownDesign(npc.Id.Value, design.Id, 1000, DesignOrigin.Invented, 1));
        InventionSystem.AddItem(world, npc, design, 100, world.CurrentDate.TotalHours);
        return npc;
    }

    private static (CellCoord From, CellCoord To, int Water) Trip(WorldState world, int minWater, int maxWater)
    {
        for (int y = 0; y < world.Map.Height; y++)
            for (int x = 0; x + 12 < world.Map.Width; x++)
                for (int span = 2; span <= 14 && x + span < world.Map.Width; span++)
                {
                    var (a, b) = (new CellCoord(x, y), new CellCoord(x + span, y));
                    if (WaterCrossing.CellsBetween(world.Map, a, b) is var w && w >= minWater && w <= maxWater) return (a, b, w);
                }
        throw new InvalidOperationException("sem água no mapa");
    }

    /// <summary>Mapa de região com vento de 5 m/s de oeste em toda parte.</summary>
    private static WorldState World(InventionRules? rules = null)
    {
        var (world, clock) = ScenarioRunner.Create(1, inventionRules: rules ?? Rules, costWeights: ScenarioRunner.RegionalCostWeights);
        clock.Run(world, 25); // o tempo do primeiro dia
        Assert.NotNull(LivingWorld.Simulation.Climate.WeatherNow.RowAt(world, new CellCoord(0, 0)));
        for (int y = 0; y < world.Map.Height; y++)
            for (int x = 0; x < world.Map.Width; x++) Blow(world, new CellCoord(x, y), 50, 270);
        return world;
    }

    private static void Blow(WorldState world, CellCoord cell, int decims, int from)
    {
        if (LivingWorld.Simulation.Climate.WeatherNow.RowAt(world, cell) is { } row) (row.WindDecims, row.WindFromDeg) = (decims, from);
    }

    [Fact]
    public void The_line_over_the_water_shortens_the_ford_and_the_craft_on_board_even_more()
    {
        var bare = World();
        var (from, to, water) = Trip(bare, 4, 5);
        double foot = WaterCrossing.ExtraCost(bare.Map, Rules, water, 0);
        var who = bare.Npcs.First(n => n.IsAlive && n.Household is not null);
        Assert.Null(AirCrossing.Of(bare, who, who.Household!.Value.Value, water, from, to));

        var withLine = World();
        var a = Give(withLine, Kite);
        var line = AirCrossing.Of(withLine, a, a.Household!.Value.Value, water, from, to);
        Assert.True(line is { Aboard: false } l && l.ExtraCost < foot, $"{line} a pé {foot}");

        var (nearFrom, nearTo, near) = Trip(bare, 1, 1); // num vau curto soltar a linha custa mais do que poupa
        Assert.True(AirCrossing.Of(withLine, a, a.Household!.Value.Value, near, nearFrom, nearTo)!.Value.ExtraCost > WaterCrossing.ExtraCost(bare.Map, Rules, near, 0));
        var (farFrom, farTo, far) = Trip(bare, 9, 12); // a linha de dois quilômetros e meio pesa mais do que esta lâmina ergue
        Assert.Null(AirCrossing.Of(withLine, a, a.Household!.Value.Value, far, farFrom, farTo));

        var light = Rules with { Air = Air with { Materials = [Air.Materials[0] with { DensityKgM3 = 20, TensileMPa = 100, ImpermeabilityPm = 1000 }] } };
        var aloft = World(light);
        var b = Give(aloft, Bag(11_000));
        var over = AirCrossing.Of(aloft, b, b.Household!.Value.Value, water, from, to);
        Assert.True(over is { Aboard: true } o && o.ExtraCost < line!.Value.ExtraCost, $"{over} linha {line}");
        Assert.True(Mobility.TravelMs(aloft, b, from, to, 1.0) < Mobility.TravelMs(bare, who, from, to, 1.0));

        Blow(aloft, from, 50, 90); // contra o vento ninguém deriva, e no vendaval ninguém sobe
        Assert.False(AirCrossing.Of(aloft, b, b.Household!.Value.Value, water, from, to) is { Aboard: true });
        Blow(aloft, from, 150, 270);
        Assert.False(AirCrossing.Of(aloft, b, b.Household!.Value.Value, water, from, to) is { Aboard: true });
        Blow(withLine, from, 10, 270); // sem vento a lâmina não sobe
        Assert.Null(AirCrossing.Of(withLine, a, a.Household!.Value.Value, water, from, to));
    }

    /// <summary>O dono ainda não decidiu se a ficha mostra o que a peça ergue: não sai leitura nenhuma, em vez da conta de quem flutua.</summary>
    [Fact]
    public void A_flying_piece_has_no_reading_on_its_sheet_even_for_its_owner()
    {
        var world = World(new CargoRules().ApplyTo(Rules) with { Haul = new HaulRules() });
        var owner = Give(world, Kite);
        Assert.Null(ItemReading.Of(world, world.Invention!.Items[^1], owner));
    }

    [Fact]
    public void The_wind_of_the_day_decides_where_one_drifts()
    {
        var row = new LivingWorld.Simulation.Climate.WeatherRegionRow { WindFromDeg = 270 };

        Assert.True(AirCrossing.BlowsTowards(row, new CellCoord(0, 0), new CellCoord(10, 3)));
        Assert.False(AirCrossing.BlowsTowards(row, new CellCoord(10, 0), new CellCoord(0, 0)));
        Assert.False(AirCrossing.BlowsTowards(row, new CellCoord(0, 0), new CellCoord(0, 10)));
        row.WindFromDeg = 0; // do norte: sopra para o sul, que é +y
        Assert.True(AirCrossing.BlowsTowards(row, new CellCoord(0, 0), new CellCoord(0, 10)));
    }

    [Fact]
    public void A_fall_hurts_or_kills_with_the_cause_told()
    {
        int hurt = 0, dead = 0;
        foreach (int height in (int[])[3000, 60_000])
        {
            var world = World();
            var sink = new Sink();
            var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
            var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null && n.Health > 60);
            int before = npc.Health;

            AirInvention.Fall(world, ctx, npc, Bag(3000), 7, height, new WorldRng(5));

            var fell = Assert.Single(sink.Events, e => e.Kind == WorldEventKind.FlightFell);
            Assert.StartsWith($"{npc.Id.Value}|7|{height}|", fell.Payload);
            if (npc.IsAlive) { hurt++; Assert.True(npc.Health < before); Assert.EndsWith("|ferido", fell.Payload); }
            else { dead++; Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.Accident && e.Payload.EndsWith("|" + AirInvention.FallCause)); }
        }
        Assert.Equal((1, 1), (hurt, dead));
    }

    [Fact]
    public void An_open_panel_brakes_the_fall()
    {
        int Harm(IReadOnlyList<DesignPart> parts)
        {
            var world = World();
            var sink = new Sink();
            AirInvention.Fall(world, new TickContext(world, world.Rng, world.Scheduler, sink), world.Npcs.First(n => n.IsAlive), parts, 1, 12_000, new WorldRng(5));
            return int.Parse(sink.Events.First(e => e.Kind == WorldEventKind.FlightFell).Payload.Split('|')[3]);
        }

        Assert.True(Harm([new(PartShape.Box, 8000, 8000, 1, 0, 6, 0, JointKind.Fixed, -1, 0, 0, 0)]) < Harm(Bag(3000)));
    }

    [Fact]
    public void Who_never_crossed_water_never_thinks_of_the_air_and_who_did_does()
    {
        var world = World(Rules with { Air = Air with { IdeaPm = 1000 } });
        var npc = world.Npcs.First(n => n.IsAlive);
        var water = new InventionMind(npc.Id.Value, 0, 0, 3, 0, FailureMode.None, null, 0);

        Assert.False(AirInvention.Thinks(world, npc, water, new WorldRng(1)));
        AirInvention.Crossed(world, npc, 4);
        Assert.True(AirInvention.Thinks(world, npc, water, new WorldRng(1)));
        Assert.Equal(AirCrossing.Metres(world, 4), world.Invention!.AirMindOf(npc.Id.Value)!.Value.NeedMl);
    }

    [Fact]
    public void Absent_the_block_the_world_keeps_its_hash_and_the_snapshot_brings_the_idea_back()
    {
        var plain = ScenarioRunner.Create(1, inventionRules: InventionRules.Default).World;
        Assert.DoesNotContain("AirDesigns", WorldSnapshot.Serialize(plain));
        Assert.DoesNotContain("\"Air\"", WorldSnapshot.Serialize(plain));

        var world = World();
        AirInvention.Crossed(world, Give(world, Kite), 4);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
        Assert.Equal(world.Invention!.AirDesigns, back.Invention!.AirDesigns);
    }

    /// <summary>#196: o protótipo do ar também só anda pelas horas de quem está na bancada, e quem passa e tem água a vencer guarda o que viu.</summary>
    [Fact]
    public void The_flying_piece_is_made_at_the_bench_and_who_saw_it_remembers()
    {
        var world = World(Rules with { PrototypeNeedsPresence = true });
        var ctx = new TickContext(world, world.Rng, world.Scheduler, null);
        var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null);
        npc.GainSkill(new LivingWorld.Domain.Population.Skills.SkillType(world.InventionRules!.CraftSkillId), 100, 100);
        var other = world.Npcs.First(n => n.IsAlive && n.Household != npc.Household && n.City == npc.City);
        world.Invention!.PutMind(new InventionMind(other.Id.Value, 500, 0, 0, 0, FailureMode.None, null, 0));
        var kite = Design.Create(Kite, 1, 0, 0, 0, DesignOrigin.Invented);

        AirInvention.StartCopy(world, ctx, npc, kite, DesignOrigin.Copied, Kite, world.CurrentDate.TotalHours);

        var work = PrototypeBench.Of(world, npc)!;
        Assert.DoesNotContain(world.Scheduler.Snapshot(), e => e.Payload?.StartsWith("A|", StringComparison.Ordinal) == true);
        work.Steps.RemoveRange(0, work.Steps.Count - 1);
        work.Steps[0] = work.Steps[0] with { MinutesLeft = 1, Indoors = true };
        long now = world.CurrentDate.TotalHours;
        var bench = new CellCoord(work.Steps[0].X, work.Steps[0].Y);
        npc.MoveTo(bench, now);
        other.MoveTo(bench, now);
        work.SessionTick = now - 2;
        PrototypeBench.Clock(world, ctx, npc, now - 2, now);

        Assert.Null(PrototypeBench.Of(world, npc));
        int seen = world.Invention.Minds[world.Invention.MindIndex(other.Id.Value)].SeenDesignId;
        Assert.True(world.Invention.IsAir(seen));
        Assert.Contains(world.Invention.KnownBy(npc.Id.Value), k => k.DesignId == seen);
    }
}
