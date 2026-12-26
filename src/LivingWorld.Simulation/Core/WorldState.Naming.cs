using System.Text.Json.Serialization;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Naming;
using LivingWorld.Domain.Population.Lineages;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Core;

/// <summary>#61: as regras de dar nome ao que nasce no mundo e de dizer o que é novo. Os nomes dados ficam em <see cref="Denominations"/>.</summary>
public sealed partial class WorldState
{
    /// <summary>O bloco <c>EmergentNames</c>. Nulo = ninguém dá nome: omitido do snapshot e do hash (idênticos aos de antes).</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EmergentNameRules? EmergentNameRules { get; private set; }

    /// <summary>O bloco <c>Novelty</c>. Nulo = todo design é uma coisa nova.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NoveltyRules? NoveltyRules { get; private set; }

    /// <summary>O bloco <c>Lineages</c>. Nulo = ninguém tem esses genes nem se separa em linhagens.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LineageRules? LineageRules { get; private set; }

    /// <summary>As linhagens que se separaram e o isolamento de cada cidade. Nulo até a primeira conta.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LineageBook? LineageBook { get; private set; }

    public void UseLineages(LineageRules? rules, LineageBook? book = null)
    {
        LineageRules = rules is { Enabled: true } ? rules : null;
        LineageBook = book;
        CanonicalHashCache.MarkPropertyDirty(nameof(LineageRules));
        CanonicalHashCache.MarkPropertyDirty(nameof(LineageBook));
    }

    internal LineageBook LineagesToWrite()
    {
        CanonicalHashCache.MarkPropertyDirty(nameof(LineageBook));
        return LineageBook ??= new LineageBook();
    }

    public void UseEmergentNames(EmergentNameRules? names, NoveltyRules? novelty)
    {
        EmergentNameRules = names is { Enabled: true } ? names : null;
        NoveltyRules = novelty is { Enabled: true } ? novelty : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(EmergentNameRules));
        CanonicalHashCache.MarkPropertyDirty(nameof(NoveltyRules));
    }
}
