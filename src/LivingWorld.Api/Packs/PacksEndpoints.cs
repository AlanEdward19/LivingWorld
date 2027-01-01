using System.Text.Json.Serialization;
using LivingWorld.Simulation.Hosting;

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
            lock (gate) return LivingWorld.Api.Visual.Scope.PresentationVeil.For(host.Current, playerNpcId);
        });
    }

    private static PackResponse Describe(PackEntry entry) => entry.Pack is { } pack
        ? new PackResponse(pack.Id, pack.Version, pack.Name, pack.Description, entry.BuiltIn, pack.Requires, pack.Replaces, [.. pack.Blocks.Select(b => b.Key)], null, pack.Translated, pack.Menu)
        : new PackResponse(entry.Id, 0, entry.Id[(entry.Id.IndexOf(':') + 1)..], "", entry.BuiltIn, [], [], [], entry.Error);
}
