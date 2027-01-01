using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Migration;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1426: quem saía de casa sem ter para onde ir ganhava um domicílio sem moradia e sem despejo. A compra da lista pede uma porta de onde sair, a compra a pé era só de quem foi
/// despejado, e a vontade de comprar virava cama: dormia, descansado, até morrer de sede em quatro dias ou de fome em quarenta e seis, com dinheiro no bolso.</summary>
public sealed class LeavesHome1426Tests
{
    private const int Days = 6;

    private static (WorldState World, WorldClock Clock) Town()
    {
        string scenarios = Path.Combine(SandboxFixtures.RepoRoot(), "scenarios");
        var (json, ids) = PeriodPacks.Split(File.ReadAllText(Path.Combine(scenarios, "periods", "campina-do-poente.json"))).Value;
        json = WorldPackMerger.Apply(json, ids.Select(id => WorldPack.Parse(File.ReadAllText(Path.Combine(scenarios, "packs", id, "pack.json"))).Value!).ToList()).Value!.Json;
        return ScenarioLoaderV2.LoadWorld(json).Value;
    }

    /// <summary>Clarice e Edite separam-se e ficam na cidade; Rute (empregada, com dinheiro) e Glória abandonam a casa e vão para outra; a última muda-se por vontade própria.</summary>
    [Theory]
    [InlineData("Clarice", 97, UnionEndMode.Annulment)]
    [InlineData("Edite", 193, UnionEndMode.Separation)]
    [InlineData("Rute", 4425, UnionEndMode.Abandonment)]
    [InlineData("Glória", 118, UnionEndMode.Abandonment)]
    [InlineData("Edite", 193, null)]
    public void Who_leaves_home_gets_up_to_eat_and_drink(string name, long coins, UnionEndMode? mode)
    {
        var (world, clock) = Town();
        clock.Run(world, 30);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var npc = world.Npcs.First(n => n.Name == name && n.Spouse is not null);
        npc.TryDebitWallet(npc.Wallet);
        npc.CreditWallet(new Money(coins));
        if (mode is { } end) UnionDissolution.Separate(world, ctx, npc, world.FindNpc(npc.Spouse!.Value)!, end);
        else EmigrationSystem.MoveTo(world, ctx, npc, world.ActiveCities().First(c => c.Id != npc.City).Id);
        npc.SetHunger(30, world.CurrentDate.TotalHours);

        int asleep = 0, starving = 0;
        for (int hour = 0; hour < Days * 24; hour++)
        {
            clock.Tick(world);
            Assert.True(npc.IsAlive, $"{name} morreu na hora {hour}");
            if (npc.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Sleep) asleep++;
            if (npc.HungerAt(world.CurrentDate.TotalHours) <= 0) starving++;
        }

        string told = $"{name}: {asleep} h dormindo e {starving} h com a fome no limite, em {Days * 24} h";
        Assert.True(asleep < Days * 24 * 0.6, told);
        Assert.True(starving < Days * 24 * 0.5, told);
        Assert.True(npc.Household is { } id && world.FindHousehold(id) is { } home && (home.Dwelling is not null || home.LostHome || home.PendingRelocationCity is not null), "sem moradia, sem despejo e sem viagem: esquecida");
    }
}
