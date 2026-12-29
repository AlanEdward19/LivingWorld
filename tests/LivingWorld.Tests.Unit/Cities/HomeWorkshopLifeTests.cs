using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition.Aspirations;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition.Aspirations;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#186 e #1311: quem tem a oficina dentro de casa tem a mesma semana dos outros. Folga na folga, vai à feira e à festa, e a oficina
/// aberta na própria casa é a que ele queria ter.</summary>
public class HomeWorkshopLifeTests
{
    private sealed record Life(int Hours, int Work, int Away);

    /// <summary>Meio ano de cada vila com a oficina da mesma pessoa em casa ou noutro prédio: por tipo de dia, as horas de trabalho e as de lazer longe de casa e do posto.</summary>
    private static Dictionary<string, Life> Live(ulong seed, bool inside)
    {
        var (world, clock, _) = OpenHouseTests.World(seed);
        clock.Run(world, 72);
        var (npc, shop) = Install(world, inside);
        var lived = new Dictionary<string, Life>();
        for (int h = 0; h < 24 * 210 && npc.IsAlive && npc.Employer == shop.Id; h++)
        {
            clock.Run(world, 1);
            long day = world.CurrentDate.TotalHours / 24;
            var today = world.ActionCatalog.Rhythm!.Calendar!.Days.Where(d => d.FallsOn(world.Calendar, day) && d.For(npc.Culture.Id)).ToList();
            string kind = today.Exists(d => d.Square >= 400) ? "festa" : today.Exists(d => !d.Works) ? "folga" : today.Exists(d => d.Market > 0) ? "feira" : "comum";
            var at = world.FindHousehold(npc.Household!.Value)!.Location;
            bool away = Far(npc.CurrentLocation, at) && Far(npc.CurrentLocation, shop.Location) && npc.CurrentAction != ActionType.Work;
            var had = lived.GetValueOrDefault(kind) ?? new Life(0, 0, 0);
            lived[kind] = new Life(had.Hours + 1, had.Work + (npc.CurrentAction == ActionType.Work ? 1 : 0), had.Away + (away ? 1 : 0));
        }
        return lived;
    }

    private static bool Far(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) > 3;

    /// <summary>Com a oficina em casa a semana é a de quem trabalha fora: sem turno na folga e na festa, e na folga, na feira e na festa a pessoa sai para ver gente
    /// mais do que num dia comum. A oficina ao lado da cama não a prende.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Who_works_at_home_rests_on_the_day_of_rest_and_goes_out_to_the_fair_and_the_feast()
    {
        ulong[] seeds = [.. Enumerable.Range(1, 40).Select(i => (ulong)i)];
        var inside = Week(seeds, inside: true);
        var outside = Week(seeds, inside: false);
        foreach (var (day, (work, away)) in inside)
        {
            var (theirs, out_) = outside[day];
            string told = $"{day}: em casa {work:F2} h de trabalho e {away:F2} h na rua; fora {theirs:F2} e {out_:F2}";
            if (day == "comum") { Assert.True(work > 6, told); continue; }
            if (day != "feira") Assert.True(work < inside["comum"].Work / 4, told);
            Assert.True(away > inside["comum"].Away, told);
            Assert.True(away > out_ * 0.8, told); // não menos do que a mesma pessoa com a oficina noutro prédio
        }
    }

    private static Dictionary<string, (double Work, double Away)> Week(ulong[] seeds, bool inside)
    {
        var all = LivingWorld.Tests.Shared.ParallelSeeds.Map(seeds, s => Live(s, inside));
        return new[] { "comum", "feira", "folga", "festa" }.ToDictionary(k => k, k =>
        {
            double days = all.Sum(x => x.GetValueOrDefault(k)?.Hours ?? 0) / 24.0;
            Assert.True(days > 20, $"{k}: {days} dias");
            return (all.Sum(x => x.GetValueOrDefault(k)?.Work ?? 0) / days, all.Sum(x => x.GetValueOrDefault(k)?.Away ?? 0) / days);
        });
    }

    /// <summary>#148: quem sonha com oficina própria a tem quando ela abre dentro de casa; parada, deixa de ter.</summary>
    [Fact]
    public void The_workshop_at_home_is_the_workshop_somebody_wished_for()
    {
        var (world, clock, _) = OpenHouseTests.World();
        clock.Run(world, 72);
        var wish = world.NeedsRules.Aspirations!.Types.First(t => t.Goal == AspirationGoal.Workshop);
        var dreamer = world.Npcs.First(n => n.IsAlive && n.Employer is not null && !world.Workplaces.Any(w => w.Owner == n.Id));
        Assert.False(Aspirations.Reached(world, wish, dreamer, null, null));
        var (npc, shop) = Install(world, inside: true);
        Assert.Equal(world.FindHousehold(npc.Household!.Value)!.Dwelling, shop.Building);
        Assert.True(Aspirations.Reached(world, wish, npc, null, null));
    }

    /// <summary>Um adulto que já trabalhava passa a ter a sua oficina no térreo de casa e a trabalhar nela.</summary>
    private static (Npc Npc, Workplace Shop) Install(WorldState world, bool inside)
    {
        var sample = world.Workplaces.Where(w => w.Employees.Count > 0 && !world.CropBatches.Any(c => c.Plot == w.Location)).OrderBy(w => w.Id.Value).First();
        var npc = world.Npcs.Where(n => n.IsAlive && n.Employer == sample.Id && n.Household is { } h && world.FindHousehold(h)!.Dwelling is not null).OrderBy(n => n.Id.Value).First();
        var home = world.FindHousehold(npc.Household!.Value)!;
        var building = world.FindBuilding(home.Dwelling!.Value)!;
        sample.Fire(npc.Id);
        npc.Fire();
        var shop = new Workplace(world.NextWorkplaceIdAndAdvance(), sample.LocationType, inside ? building.Position!.Value : sample.Location, 1, [], sample.Stock, new Money(100_000), sample.Prices, home.City, inside ? building.Id : sample.Building, npc.Id);
        world.AddWorkplace(shop);
        Assert.True(shop.Hire(npc.Id).IsSuccess);
        npc.Hire(shop.Id);
        return (npc, shop);
    }
}
