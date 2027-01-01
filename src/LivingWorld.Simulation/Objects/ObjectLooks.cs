using System.Runtime.CompilerServices;
using System.Text.Json;
using LivingWorld.Domain.Objects;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1451: o nome e o modelo dos móveis que o cenário declara como um bloco só (<c>scenarios/catalog/object-looks.json</c>): eram caixas escuras sem
/// nome, e a casa mobiliada parecia vazia. Só para mostrar: nada disto entra no mundo, então o mundo antigo também os vê. O que o cenário nomeia ou modela vence.</summary>
public static class ObjectLooks
{
    private sealed record Look(string Name, ObjectModel Model);

    private static readonly Dictionary<string, Look> Looks = Read();
    private static readonly ConditionalWeakTable<ObjectDescriptor, ObjectDescriptor> Cache = new();

    public static IReadOnlyList<ObjectDescriptor> Dressed(IReadOnlyList<ObjectDescriptor> objects) => [.. objects.Select(Dressed)];

    public static ObjectDescriptor Dressed(ObjectDescriptor piece) => Cache.GetValue(piece, static p =>
        Looks.GetValueOrDefault(p.Id) is not { } look ? p
            : p with { Name = p.Name ?? look.Name, Model = p.Model ?? (p.Shape.Count == 1 && ObjectFootprint.SizeOf(p) == (1, 1) ? look.Model : null) });

    /// <summary>O nome para quem joga: o do cenário, senão o deste dado, senão o id.</summary>
    public static string NameOf(ObjectDescriptor piece) => piece.Name ?? Looks.GetValueOrDefault(piece.Id)?.Name ?? piece.Id;

    private static Dictionary<string, Look> Read()
    {
        var root = HomeLifeLoader.Embedded("object-looks") ?? throw new InvalidOperationException("o catálogo 'object-looks' não está embutido");
        return root["looks"].Deserialize<Dictionary<string, Look>>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }
}
