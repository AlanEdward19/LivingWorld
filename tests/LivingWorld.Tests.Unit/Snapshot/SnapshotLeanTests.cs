using System.Text.Json.Nodes;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Snapshot;

/// <summary>#1338: o texto do save não escreve o que a leitura já sabe nas doenças, nos contágios e nas receitas.</summary>
public class SnapshotLeanTests
{
    private static readonly string[] Sections = ["Diseases", "Infections", "EconomyCatalog"];

    private static WorldState SickVillage()
    {
        var (world, _) = ScenarioRunner.Create(seed: 7);
        var fever = DiseasePresets.PreIndustrial.Diseases[0];
        // uma linhagem cheia de valores próprios e outra sem nenhum, nas duas pontas do que se pode calar
        world.RestoreDiseases(new DiseaseLedger(43, 2,
            [
                new DiseaseStrain(40, fever with { Id = 40, Name = "febre", BedriddenShare = 0, MildSeverity = 0.4, HealthPenalty = 0 }, DiseaseOrigin.Animal, fever.Id, fever.Id, 500, world.Cities[0].Id)
                    { Antigen = 0.4, Species = "lobo", Cases = 12, Deaths = 3, Seen = [new(world.Cities[0].Id, 9, 3, [4, 5])], LastCaseTick = 900, Reservoir = 0.2, Waves = 2, Recognized = true, Endemic = true },
                new DiseaseStrain(41, new DiseaseProfile(41, 0.02, 0, 20, 20), default, null, 41, 0, default),
            ],
            [
                new ExtinctDisease(39, "tosse", DiseaseOrigin.Mutation, 1, 1, 0.3, 10, 700, 8, 1, 1, true, true),
                new ExtinctDisease(38, "", default, null, 38, 0, 0, 0, 0, 0, 0, false, false),
            ]));
        world.AddInfection(new Infection(new NpcId(0), 41, 0));
        world.AddInfection(new Infection(new NpcId(3), 40, 900)
        {
            InfectedTick = 1,
            OnsetTick = 30,
            Symptomatic = true,
            Bedridden = true,
            DeathTick = 800,
            Caregiver = new NpcId(0),
            OutbreakTick = 0,
            OutbreakCity = world.Cities[0].Id,
            ClosedHouse = 2,
            ClosedUntilTick = 600,
        });
        return world;
    }

    [Fact]
    public void A_lean_save_opens_as_the_same_world()
    {
        var world = SickVillage();
        var opened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(opened));
        Assert.Equal(world.Infections, opened.Infections);
        Assert.Equal(world.Diseases!.Extinct, opened.Diseases!.Extinct);
    }

    [Fact]
    public void A_save_with_everything_written_still_opens()
    {
        var world = SickVillage();
        var full = JsonNode.Parse(WorldSnapshot.BuildPersistentTree(world).ToJsonString(WorldSnapshot.PersistedJson))!.AsObject();

        Assert.NotNull(full["Infections"]![0]!["OutbreakTick"]); // o texto de antes dizia até o que não havia
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(full.ToJsonString())));
    }

    [Fact]
    public void What_the_reader_already_knows_is_not_written()
    {
        var world = SickVillage();
        var full = WorldSnapshot.BuildPersistentTree(world);
        var lean = JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();

        Assert.All(Sections, name => Assert.True(lean[name]!.ToJsonString().Length < 0.8 * full[name]!.ToJsonString().Length,
            $"{name}: {lean[name]!.ToJsonString().Length} de {full[name]!.ToJsonString().Length} bytes"));
        Assert.Empty(lean["Infections"]![0]!.AsObject().Select(field => field.Key).Except(["Disease"])); // sem nada próprio, só diz a doença
        var heir = lean["Diseases"]!["Living"]![0]!["Profile"]!.AsObject();
        Assert.Equal(DiseasePresets.PreIndustrial.Diseases[0].Id, heir["Like"]!.GetValue<int>());
        Assert.Null(heir["LethalityByAge"]); // a da doença-mãe
        Assert.Equal(0, heir["BedriddenShare"]!.GetValue<double>()); // o que mudou fica escrito, mesmo zero
        Assert.Null(lean["Diseases"]!["Living"]![1]!["Profile"]!["Household"]); // conta de outros campos
    }
}
