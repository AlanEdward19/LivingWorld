using LivingWorld.Domain.Ecology;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Wildlife;

namespace LivingWorld.Api.World;

/// <summary>#1427: a aparência da natureza deste mundo (<c>GET /world/info</c>, <c>nature</c>): o cliente monta bicho e planta por estas medidas.</summary>
public sealed record NatureView(IReadOnlyList<NatureView.AnimalKind> Animals, IReadOnlyList<PlantLook> Plants)
{
    public sealed record AnimalKind(string Species, string Medium, AnimalLook Look);

    public static NatureView Of(WorldState world) => new(
        NatureCatalog.AnimalsOf(world).Select(a => new AnimalKind(a.Species,
            (AnimalBody.BodyOf(world, a.Species)?.Habitat?.Medium ?? (a.Look.Body == "bird" ? AnimalMedium.Air : AnimalMedium.Land)).ToString(), a.Look)).ToList(),
        NatureCatalog.PlantsOf(world));
}
