using System.Text.Json.Nodes;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#583: escolher com quem conversar olha o par uma vez (a visão, a ocupação), não uma vez por interação do catálogo, e não monta o texto da recusa que ninguém lê.</summary>
public class SocialPickCostTests
{
    [Fact]
    public void Choosing_whom_to_talk_to_does_not_allocate_per_interaction_of_the_catalog()
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", "medieval.json")))!.AsObject();
        root["InitialPopulation"] = 120;
        root["Seed"] = 262;
        root["CatalogExtends"] = new JsonArray("home-life", "social", "moods");
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        clock.Run(world, 43); // o fim da tarde do segundo dia: gente à toa, junta e com desejos abertos
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var all = world.ObjectCatalog!.Social!;
        var social = all with { Interactions = all.Interactions.Where(d => d.Joint is null).ToList() }; // a atividade a dois procura o móvel de cada uma: essa conta é da interação mesmo
        var fourfold = social with { Interactions = Enumerable.Repeat(social.Interactions, 4).SelectMany(x => x).ToList() };
        long now = world.CurrentDate.TotalMilliseconds;
        var people = world.Npcs.Where(n => n.IsAlive).ToList();
        int able = people.Count(n => SocialInteractions.Pick(world, ctx, n, social, now) is not null);
        Assert.True(able > 0, "ninguém tem com quem conversar: o teste não mede nada");

        long Allocated(LivingWorld.Domain.Objects.SocialCatalog catalog)
        {
            long least = long.MaxValue;
            for (int round = 0; round < 3; round++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                foreach (var npc in people) SocialInteractions.Pick(world, ctx, npc, catalog, now);
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            }

            return least;
        }

        long once = Allocated(social), four = Allocated(fourfold);
        Assert.True(four < once * 1.5, $"{able} de {people.Count} com quem conversar; {once} bytes com o catálogo e {four} com ele quatro vezes maior ({four / (double)once:0.00}×)");
    }
}
