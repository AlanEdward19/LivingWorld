using System.Text.Json.Nodes;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs.Arcana;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#1371: o mundo mágico tem gente que só vive nele, com casa e posto, e feras que não saem da reserva.</summary>
public partial class ArcanaTests
{
    [Theory]
    [MemberData(nameof(Periods))]
    public void Every_magic_world_has_residents_with_a_home_a_post_and_beasts_of_its_own(string period)
    {
        var world = World(period, null);
        var study = world.Extraordinary.Study!;
        bool hills = world.Map.Geology is not null;
        var homes = world.Buildings.Where(b => b.Position is { } at && b.Shape?.Plan is not null && study.Hidden.Any(h => h.Has(at))).ToList();
        Assert.True(homes.Count >= (hills ? 1 : 7), $"{period}: {homes.Count} casas");
        Assert.All(homes, home =>
        {
            Assert.Null(DrawnPlanRules.InteriorError(home.Shape!.Value.Plan!, world.ObjectCatalog));
            Assert.DoesNotContain(HomeFurniture.Of(home, world.ObjectCatalog!), p => p.Spot is null);
            var family = world.Npcs.Where(n => LivingWorld.Simulation.Objects.HomeLife.HomeOf(world, n)?.Id == home.Id).ToList();
            Assert.NotEmpty(family);
            Assert.All(family, n => Assert.Contains(study.Folk.Power, world.CarrierOf(n.Id)!.PowerIds));
            Assert.Contains(family, n => n.Employer is { } job && world.Workplaces.Any(w => w.Id == job));
        });

        var beasts = ArcanaGenesis.Recipe()["Beasts"]!["Species"]!.AsArray().Select(b => (string)b!["Species"]!).ToHashSet();
        var alive = world.Fauna.Where(a => beasts.Contains(a.Species)).ToList();
        Assert.True(alive.Select(a => a.Species).Distinct().Count() >= beasts.Count - (hills ? 1 : 0), $"{period}: {string.Join(',', alive.Select(a => a.Species).Distinct())}");
        Assert.All(alive, a => Assert.Contains(study.Hidden, h => h.Has(a.Position)));
    }

    [Fact]
    public void The_creator_says_how_many_families_live_only_in_the_magic_world()
    {
        Assert.Equal(2, Families(2));
        Assert.Equal(0, Families(0));
        Assert.Contains("Arcana.Families", ArcanaOptions.ErrorOf(JsonNode.Parse("""{"Enabled": true, "Families": 40}""")!.AsObject()));

        static int Families(int count)
        {
            var root = JsonNode.Parse(Packed("campina-do-poente", 3))!;
            int before = root["AuthoredHouseholds"]!.AsArray().Count;
            root["Arcana"]!["Families"] = count;
            return JsonNode.Parse(ArcanaGenesis.Expand(root.ToJsonString()).Value!)!["AuthoredHouseholds"]!.AsArray().Count - before;
        }
    }

    [Fact]
    public void Without_beasts_in_the_world_the_wand_shop_works_with_wood_alone()
    {
        Assert.Contains(Parts(true), p => p > 0);
        Assert.All(Parts(false), p => Assert.Equal(0, p)); // antes a oficina esperava para sempre a parte de um bicho que não existe

        static List<int> Parts(bool fauna)
        {
            var root = JsonNode.Parse(Packed("campina-do-poente", 3))!;
            if (!fauna) root["Wildlife"] = new JsonObject { ["Enabled"] = false };
            var made = JsonNode.Parse(ArcanaGenesis.Expand(root.ToJsonString()).Value!)!;
            return [.. made["Extraordinary"]!["Study"]!["Society"]!["Crafts"]!.AsArray().Select(c => c!["Parts"]!.AsArray().Count)];
        }
    }
}
