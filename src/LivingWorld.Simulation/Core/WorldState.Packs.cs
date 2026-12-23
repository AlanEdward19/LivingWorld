using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Packs.Presentation;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — os pacotes de dado do mundo e o catálogo de efeitos visuais (#106, ADR-0070).
public sealed partial class WorldState
{
    /// <summary>Os pacotes que entraram na criação, em ordem: só rótulo. As regras e os catálogos deles já estão no próprio mundo, que não depende dos arquivos.
    /// Nulo sem pacote: omitido do mundo salvo (o de antes fica idêntico).</summary>
    [Volatile, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AppliedPack>? Packs { get; private set; }

    /// <summary>Os efeitos e formas que o cenário declara em <c>Presentation</c>. Aparência: nenhum sistema decide por eles, por isso volátil. Nulo sem o bloco.</summary>
    [Volatile, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorldPresentation? Presentation { get; private set; }

    /// <summary>Único ponto de mutação de <see cref="Packs"/>: na criação e ao reidratar.</summary>
    public void AssignPacks(IReadOnlyList<AppliedPack>? packs) => Packs = packs is { Count: > 0 } ? packs : null;

    /// <summary>Único ponto de mutação de <see cref="Presentation"/>: na carga do cenário e ao reidratar.</summary>
    internal void UsePresentation(WorldPresentation? presentation) => Presentation = presentation;
}
