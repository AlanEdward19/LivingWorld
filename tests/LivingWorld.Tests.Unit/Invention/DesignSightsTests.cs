using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#176: a peça exposta ou em uso é vista, lembrada e copiada, e a lembrança conta quando o design se perde.</summary>
public class DesignSightsTests
{
    private static readonly InventionRules On = new CargoRules().ApplyTo(ScenarioRunner.DefaultInventionRules);

    private static List<Npc> Adults(WorldState world) => world.Npcs
        .Where(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 20).OrderBy(n => n.Id.Value).ToList();

    /// <summary>Uma caixa de madeira no mundo, exposta no mercado da cidade de quem a fez.</summary>
    private static (Design Design, CellCoord Market) Place(WorldState world, Npc maker)
    {
        var ledger = world.Invention!;
        var wood = world.InventionRules!.Material(1)!;
        var design = Design.Create([CarryInvention.NeedSized(wood, 8000)!.Value], maker.Id.Value, 1, 0, 0, DesignOrigin.Invented);
        ledger.AddDesign(design);
        ledger.MarkCarryDesign(design.Id);
        var market = InventionMarket.MarketFor(world, maker)!;
        ledger.Items.Add(new CraftedItem(ledger.NextItemId++, design.Id, maker.Household!.Value.Value, maker.City, 1, long.MaxValue, 1000,
            maker.Id.Value, market.Id.Value, 1_000_000)); // cara demais para alguém comprar: só se vê
        ledger.Touch();
        return (design, market.Location);
    }

    [Fact]
    public void Who_arrives_where_a_piece_is_shown_remembers_the_design()
    {
        var (world, _) = ScenarioRunner.Create(1, inventionRules: On);
        var adults = Adults(world);
        var viewer = adults.First(a => a.Household != adults[0].Household && a.City == adults[0].City);
        var (design, market) = Place(world, adults[0]);
        DesignSights.OnArrived(world, viewer, market);
        Assert.Contains(viewer.Psyche!.Memories, m => m.Kind == LifeEventKind.SawDesign && m.Other == -design.Id);
        Assert.Equal(design, DesignSights.InMind(world, viewer, 0, carry: true)); // sem ter o problema ainda: fica para quando tiver
        Assert.Null(DesignSights.InMind(world, viewer, 0, carry: false));
        DesignSights.OnArrived(world, viewer, market);
        Assert.Single(viewer.Psyche.Memories, m => m.Kind == LifeEventKind.SawDesign);
    }

    [Fact]
    public void Who_comes_to_the_water_sees_the_craft_of_who_is_fishing()
    {
        var (world, _) = ScenarioRunner.Create(1, inventionRules: On);
        var adults = Adults(world);
        var npc = adults.First(a => a.Employer is null);
        var design = InventionWorldTests.GiveCraft(world, npc);
        FishingOuting.Assign(world, npc, world.FindHousehold(npc.Household!.Value)!);
        var fisher = world.Invention!.Fishers!.Single();
        var shore = new CellCoord(fisher.X, fisher.Y);
        world.Invention.HoldAlso(npc.Id.Value, world.Invention.Items[0].Id);
        var viewer = adults.First(a => a.Household != npc.Household && a.City == npc.City);
        DesignSights.OnArrived(world, viewer, shore);
        Assert.Null(DesignSights.InMind(world, viewer, 0, carry: false)); // ninguém pescando ainda
        npc.MoveTo(shore, world.CurrentDate.TotalHours);
        npc.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Work, world.CurrentDate.TotalHours);
        DesignSights.OnArrived(world, viewer, shore);
        Assert.Equal(design.Id, DesignSights.InMind(world, viewer, 0, carry: false)?.Id);
    }

    [Fact]
    public void Lost_design_keeps_the_accounts_of_who_saw_it_without_any_recorded_history()
    {
        int Accounts(bool seen)
        {
            var (world, _) = ScenarioRunner.Create(1, inventionRules: On);
            var adults = Adults(world);
            var (design, market) = Place(world, adults[0]);
            if (seen) foreach (var a in adults.Where(a => a.Household != adults[0].Household && a.City == adults[0].City).Take(3)) DesignSights.OnArrived(world, a, market);
            Assert.Empty(world.Facts);
            world.Invention!.Items.Clear();
            InventionIntake.BuryIfLost(world, design.Id, world.CurrentDate.TotalHours);
            return world.Invention.Tombstones.Single(t => t.DesignId == design.Id).Accounts;
        }
        Assert.Equal(3, Accounts(seen: true));
        Assert.Equal(0, Accounts(seen: false));
    }

    private sealed class CopySink : IWorldEventSink
    {
        public int Copies { get; private set; }

        public void Record(WorldEvent evt)
        {
            if (evt.Kind != WorldEventKind.DesignPrototyped) return;
            var origin = (DesignOrigin)int.Parse(evt.Payload.Split('|')[2], System.Globalization.CultureInfo.InvariantCulture);
            if (origin is DesignOrigin.Copied or DesignOrigin.ReverseEngineered) Copies++;
        }
    }

    /// <summary>Cópias que ficaram prontas em dois anos na cidade, de qualquer peça vista, com uma peça exposta no mercado ou sem ela. A
    /// falta de com que levar é a mesma nos dois mundos. (A peça guardada em casa não serve de controle: a casa sai com ela e a rua a vê.)</summary>
    private static int Copies(ulong seed, bool exposed, int? salience = null)
    {
        var rules = salience is { } mark ? On with { Cargo = On.Cargo! with { SightSalience = mark } } : On;
        var (world, clock) = ScenarioRunner.Create(seed, inventionRules: rules);
        var sink = new CopySink();
        clock = new WorldClock(ScenarioRunner.DefaultSystems(), clock.MaxIterationsPerTick, sink);
        var adults = Adults(world);
        if (exposed) Place(world, adults[0]);
        long ticks = 2L * world.Calendar.HoursPerYear;
        for (long t = 0; t < ticks; t++)
        {
            if (t % world.Calendar.HoursPerMonth == 0)
                foreach (var a in adults.Where(a => a.IsAlive && a.Household is not null)) PersonalCarry.Frustrate(world, a, 3000, 8000, false);
            clock.Tick(world);
        }
        return sink.Copies;
    }

    /// <summary>Quantas cópias a mais a peça exposta rende por cidade em dois anos: a média dos pares da mesma semente e o meio do intervalo de 95%.
    /// (#1118: contar vitórias em 20 pares reprovava por sorte. São poucas cópias por cidade, o empate é comum, e a cidade com a peça vence em
    /// ~90% dos pares, que era o próprio limite.)</summary>
    private static (double Mean, double Half, string Pairs) MoreCopies(int seeds, int? salience = null)
    {
        var pairs = new (int Shown, int Hidden)[seeds];
        Parallel.For(0, seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 },
            i => pairs[i] = (Copies((ulong)i + 1, true, salience), Copies((ulong)i + 1, false, salience)));
        double mean = pairs.Average(p => p.Shown - p.Hidden);
        double sd = Math.Sqrt(pairs.Sum(p => Math.Pow(p.Shown - p.Hidden - mean, 2)) / (seeds - 1));
        return (mean, 2 * sd / Math.Sqrt(seeds), string.Join(" ", pairs.Select(p => $"{p.Shown}:{p.Hidden}")));
    }

    /// <summary>Com 95% de confiança, ao menos uma cópia a mais por cidade.</summary>
    [Trait("Category", "Scenario")]
    [Fact]
    public void City_where_a_piece_is_exposed_copies_more_than_the_same_city_without_it()
    {
        var (mean, half, pairs) = MoreCopies(seeds: 40);
        Assert.True(mean - half >= 1, $"{mean:F2} ± {half:F2} cópias a mais: {pairs}");
    }

    /// <summary>O controle da medida: sem a lembrança do que se viu, expor a peça não rende cópia, e o teste de cima reprovaria.</summary>
    [Trait("Category", "Scenario")]
    [Fact]
    public void Without_the_memory_of_what_was_seen_an_exposed_piece_brings_no_copies()
    {
        var (mean, half, pairs) = MoreCopies(seeds: 20, salience: 0);
        Assert.True(mean + half < 1, $"{mean:F2} ± {half:F2} cópias a mais: {pairs}");
    }
}
