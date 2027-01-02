using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Core;

/// <summary>#1256: cada mundo tem os próprios carimbos: mexer num não faz o outro refazer o que tirou dos prédios, das casas e da gente dele.</summary>
public class WorldStampsTests
{
    private static WorldState World(ulong seed = 11) => Playtest13Tests.Couple(body: false, 22, seed).World;

    private static (long, long, long, long, long, long) All(WorldState w) =>
        (w.Stamps.Layout, w.Stamps.Open, w.Stamps.Homes, w.Stamps.Residents, w.Stamps.Kin, w.Stamps.Names);

    [Fact]
    public void Touching_one_world_leaves_the_other_alone()
    {
        var (one, two) = (World(), World());
        var before = All(two);
        var start = All(one);

        one.AddBuilding(new Building(one.NextBuildingIdAndAdvance(), one.ActiveCities().First().Id, 1, 0, new CellCoord(2, 2)));
        var home = one.Households.First(h => !h.IsEmpty);
        home.RemoveMember(home.Members[^1]);
        one.Npcs[0].Rename("Outra Pessoa");
        one.RemoveNpc(one.Npcs[^1].Id);

        var after = All(one);
        Assert.Equal(start.Item1 + 1, after.Item1); // quem guarda a lista da cidade conta com um por prédio
        Assert.True(after.Item4 > start.Item4 && after.Item5 > start.Item5 && after.Item6 > start.Item6, $"{start} → {after}");
        Assert.Equal(before, All(two));
    }

    /// <summary>O mundo aberto de um arquivo prende os carimbos dele a cada pessoa, casa e prédio: a mudança depois de abrir ainda avisa.</summary>
    [Fact]
    public void A_world_opened_from_a_save_still_hears_its_own_changes()
    {
        var opened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(World()));
        var start = All(opened);

        opened.Npcs[0].Rename("Outra Pessoa");
        var home = opened.Households.First(h => !h.IsEmpty);
        home.RemoveMember(home.Members[^1]);

        var after = All(opened);
        Assert.True(after.Item6 > start.Item6 && after.Item4 > start.Item4, $"{start} → {after}");
    }

    /// <summary>#1017: o índice de filhos responde o mesmo que varrer o registro, também depois de um nascimento e de uma saída.</summary>
    [Fact]
    public void The_children_index_answers_what_the_scan_answered()
    {
        string json = File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "test-civilization.json"));
        var (world, clock) = ScenarioLoaderV2.LoadWorld(json).Value;
        int people = world.Npcs.Count, families = 0;
        for (int month = 0; month < 24; month++)
        {
            clock.Run(world, 24 * 30);
            foreach (var parent in world.Npcs)
            {
                var expected = world.Npcs.Where(n => n.MotherId == parent.Id || n.FatherId == parent.Id).OrderBy(n => n.Id.Value).ToList();
                Assert.Equal(expected, world.ChildrenOf(parent.Id));
                if (expected.Count > 0) families++;
            }
        }

        Assert.True(families > 0 && world.Npcs.Count != people, $"pouca prova: {families} famílias, {people} → {world.Npcs.Count} pessoas");
    }
}
