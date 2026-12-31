using System.Text.Json;
using LivingWorld.Domain.Ecology;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Wildlife;

/// <summary>#1427: a aparência padrão dos bichos conhecidos e a flora de chão, como dado (<c>scenarios/catalog/nature.json</c>, embutido). O cenário
/// que declara a sua (<c>Wildlife.Species[].Look</c>, <c>Wildlife.Plants</c>) manda.</summary>
public static class NatureCatalog
{
    private sealed record KnownAnimal(IReadOnlyList<string> Species, AnimalLook Look);
    private sealed record Data(IReadOnlyList<KnownAnimal> Animals, IReadOnlyList<PlantLook> Plants);

    private static readonly Lazy<Data> Catalog = new(() =>
    {
        using var stream = typeof(NatureCatalog).Assembly.GetManifestResourceStream("catalog.nature.json")
            ?? throw new InvalidOperationException("catalog.nature.json não está embutido");
        return JsonSerializer.Deserialize<Data>(stream, new JsonSerializerOptions
        {
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        })!;
    });

    public static IReadOnlyList<PlantLook> DefaultPlants => Catalog.Value.Plants;

    /// <summary>A flora de chão deste mundo: a do cenário ou a padrão.</summary>
    public static IReadOnlyList<PlantLook> PlantsOf(WorldState world) => world.WildlifeRules?.Plants ?? DefaultPlants;

    /// <summary>A aparência da espécie: a do cenário, a do catálogo, ou um bicho de quatro patas do tamanho do peso dela.</summary>
    public static AnimalLook LookOf(string species, SpeciesBody? body)
    {
        if (body?.Look is { } own) return own;
        foreach (var known in Catalog.Value.Animals)
            foreach (string name in known.Species)
                if (string.Equals(name, species, StringComparison.OrdinalIgnoreCase)) return known.Look;
        double length = Math.Clamp(0.3 * Math.Cbrt((body?.AdultGrams ?? 20_000) / 1000.0), 0.05, 6);
        return new AnimalLook { LengthM = length, HeightM = length * 0.6 };
    }

    /// <summary>A aparência de toda espécie deste mundo: a do ciclo de vida, a do corpo e a de quem já está no mapa.</summary>
    public static IReadOnlyList<(string Species, AnimalLook Look)> AnimalsOf(WorldState world) =>
        world.AnimalSpeciesRules.Select(r => r.Species).Concat(world.Fauna.Select(a => a.Species)).Distinct(StringComparer.Ordinal)
            .OrderBy(s => s, StringComparer.Ordinal).Select(s => (s, LookOf(s, AnimalBody.BodyOf(world, s)))).ToList();
}
