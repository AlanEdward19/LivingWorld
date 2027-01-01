using System.Text.Json;
using LivingWorld.Domain.Ecology;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Wildlife;

/// <summary>#1427: a aparência padrão dos bichos conhecidos e a flora de chão, como dado (<c>scenarios/catalog/nature.json</c>, embutido). O cenário
/// que declara a sua (<c>Wildlife.Species[].Look</c>, <c>Wildlife.Looks</c>, <c>Wildlife.Plants</c>) manda.</summary>
public static class NatureCatalog
{
    /// <summary>O catálogo tem a mesma forma do bloco do cenário: o que está nele, um pacote também escreve.</summary>
    private sealed record Block(IReadOnlyList<SpeciesLook> Looks, IReadOnlyList<PlantLook> Plants, bool PlantsEverywhere);
    private sealed record Data(Block Wildlife);

    private static readonly Lazy<Block> Catalog = new(() =>
    {
        using var stream = typeof(NatureCatalog).Assembly.GetManifestResourceStream("catalog.nature.json")
            ?? throw new InvalidOperationException("catalog.nature.json não está embutido");
        return JsonSerializer.Deserialize<Data>(stream, new JsonSerializerOptions
        {
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        })!.Wildlife;
    });

    public static IReadOnlyList<PlantLook> DefaultPlants => Catalog.Value.Plants;

    /// <summary>A flora de chão deste mundo: a do cenário; senão a padrão, no mundo que a pede (<c>Wildlife.CatalogPlants</c>) ou em todos, se o
    /// catálogo diz <c>PlantsEverywhere</c>. Vazia = só a cobertura de chão de sempre.</summary>
    public static IReadOnlyList<PlantLook> PlantsOf(WorldState world) =>
        world.WildlifeRules?.Plants ?? (world.WildlifeRules?.CatalogPlants ?? Catalog.Value.PlantsEverywhere ? DefaultPlants : []);

    /// <summary>A aparência da espécie: a do cenário, a do catálogo, ou um bicho de quatro patas do tamanho do peso dela.</summary>
    public static AnimalLook LookOf(string species, SpeciesBody? body, IReadOnlyList<SpeciesLook>? looks = null)
    {
        if (body?.Look is { } own) return own;
        if ((SpeciesLook.Find(looks, species) ?? SpeciesLook.Find(Catalog.Value.Looks, species)) is { } known) return known;
        double length = Math.Clamp(0.3 * DeterministicMath.Exp(DeterministicMath.Log(Math.Max(1, body?.AdultGrams ?? 20_000) / 1000.0) / 3), 0.05, 6);
        return new AnimalLook { LengthM = length, HeightM = length * 0.6 };
    }

    /// <summary>A aparência de toda espécie deste mundo: a do ciclo de vida, a do corpo e a de quem já está no mapa.</summary>
    public static IReadOnlyList<(string Species, AnimalLook Look)> AnimalsOf(WorldState world) =>
        world.AnimalSpeciesRules.Select(r => r.Species).Concat(world.Fauna.Select(a => a.Species)).Distinct(StringComparer.Ordinal)
            .OrderBy(s => s, StringComparer.Ordinal).Select(s => (s, LookOf(s, AnimalBody.BodyOf(world, s), world.WildlifeRules?.Looks))).ToList();
}
