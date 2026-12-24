using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning.Cities;

/// <summary>#169 (#205): por dez anos, hora a hora, nenhum prédio novo existe sem obra concluída, e todo dia a moeda do mundo é a inicial mais a
/// cunhada menos a destruída.</summary>
public class WorksInvariantTests
{
    private sealed class DoneWorks : IWorldEventSink
    {
        public HashSet<string> Buildings { get; } = [];
        public void Record(WorldEvent evt)
        {
            if (evt.Kind == WorldEventKind.BuildWorkDone) Buildings.Add(evt.Payload.Split('|')[5]);
        }
    }

    [Theory]
    [InlineData("padrao", 1UL)]
    [InlineData("vila-pequena", 2UL)]
    [Trait("Speed", "Slow")]
    public void Ten_years_hour_by_hour_no_building_without_a_finished_work_and_no_coin_out_of_nowhere(string period, ulong seed)
    {
        var (world, menu) = MenuWorlds.Load(period, seed);
        var done = new DoneWorks();
        var clock = new WorldClock(menu.Systems, menu.MaxIterationsPerTick, done);
        var known = world.Buildings.Select(b => b.Id.Value).ToHashSet();
        long initial = Coins(world) - world.MoneyMinted.Amount + world.MoneyDestroyed.Amount;
        long hours = 10L * world.Calendar.HoursPerYear;
        int built = 0;
        for (long h = 0; h < hours; h++)
        {
            clock.Run(world, 1);
            foreach (var building in world.Buildings)
            {
                if (building.UnderWork is not null || !known.Add(building.Id.Value)) continue;
                built++;
                Assert.True(done.Buildings.Contains(building.Id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    $"hora {h}: o prédio {building.Id.Value} existe sem obra concluída");
            }
            if (h % world.Calendar.HoursPerDay == 0)
                Assert.True(Coins(world) == initial + world.MoneyMinted.Amount - world.MoneyDestroyed.Amount, $"hora {h}: moeda fora da conta");
        }
        Assert.True(built > 0, "nenhuma obra em dez anos: o teste não mede nada");
    }

    private static long Coins(WorldState world) => world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount)
        + world.Cities.Sum(c => c.Treasury.Amount) + (world.Ground?.Builds.Sum(b => b.Escrow) ?? 0);
}
