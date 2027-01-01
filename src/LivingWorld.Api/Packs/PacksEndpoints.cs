using System.Text.Json.Serialization;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Packs.Presentation;

namespace LivingWorld.Api.Packs;

/// <summary>Um pacote na tela de criar mundo. <see cref="Blocks"/>: o que ele mexe; <see cref="Replaces"/>: o que ele troca; <see cref="Error"/>:
/// por que não pode ser escolhido (nulo quando pode); <see cref="Texts"/>: as traduções que ele traz (#1373);
/// <see cref="Menu"/>: <c>era</c> = é uma época, não um conteúdo a mais (#1435).</summary>
public sealed record PackResponse(
    string Id, int Version, string Name, string Description, bool BuiltIn,
    IReadOnlyList<string> Requires, IReadOnlyList<string> Replaces, IReadOnlyList<string> Blocks, string? Error,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? Texts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Menu = null);

/// <summary>#106 (ADR-0070), só leitura: a lista de pacotes e o catálogo de efeitos do mundo aberto. Escolher é em
/// <c>packIds</c> de <c>/worlds/create</c>, <c>/worlds/create/async</c> e <c>/worlds/preview</c>.</summary>
public static class PacksEndpoints
{
    public static void MapPacksEndpoints(this WebApplication app, WorldHost host, PackLibrary packs, object gate)
    {
        app.MapGet("/packs", () => packs.All().Select(Describe).ToList());

        // #1371: `playerNpcId` = o corpo com que se olha; menos que zero = só assistindo, e vê tudo; sem dizer, vem sem o que está escondido
        app.MapGet("/extraordinary/presentation", (long? playerNpcId) =>
        {
            lock (gate) return Shown(host.Current, LivingWorld.Api.Visual.Scope.PresentationVeil.For(host.Current, playerNpcId));
        });
    }

    /// <summary>#1369: a pedra aparece onde o motor a tem; o tipo sem lugar fixo (a que alguém carrega) fica só com a aparência.</summary>
    private static WorldPresentation Shown(WorldState world, WorldPresentation shown) => Stones(world, shown) with { Trains = Trains(world) };

    /// <summary>#1505: as linhas de trem, com os pilares fora das ruas.</summary>
    private static IReadOnlyList<LivingWorld.Domain.Railways.RailLine>? Trains(WorldState world)
    {
        if (world.RailRules is not { Lines.Count: > 0 } rules) return null;
        var roads = world.Map.Settlements.SelectMany(s => s.Streets).Select(c => (c.X, c.Y)).ToHashSet();
        return [.. rules.Lines.Select(l => l with { Pillars = new LivingWorld.Domain.Railways.RailTimes(l, LivingWorld.Domain.Geography.WorldScale.CellMeters).Pillars((x, y) => roads.Contains((x, y))) })];
    }


    private static WorldPresentation Stones(WorldState world, WorldPresentation shown) => shown.Stones is not { } stones ? shown
        : shown with { Stones = [.. stones.Select(s => PowerEmissions.StonesOf(world, s.Type) is { Count: > 0 } at ? s with { At = at } : s)] };

    private static PackResponse Describe(PackEntry entry) => entry.Pack is { } pack
        ? new PackResponse(pack.Id, pack.Version, pack.Name, pack.Description, entry.BuiltIn, pack.Requires, pack.Replaces, [.. pack.Blocks.Select(b => b.Key)], null, pack.Translated, pack.Menu)
        : new PackResponse(entry.Id, 0, entry.Id[(entry.Id.IndexOf(':') + 1)..], "", entry.BuiltIn, [], [], [], entry.Error);
}
