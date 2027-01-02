using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Periods;

namespace LivingWorld.Api.Periods;

/// <summary>#1585: a conferência de um período, feita uma vez por processo e guardada pelo conteúdo dele: o cartão do menu, <c>/periods/{id}/catalog</c> e os nomes das telas
/// usam o mesmo resultado. Conferir um período grande custa mais de um segundo, e cada um o refazia. Guarda só o que esses três leem, sem o mapa.</summary>
public static class CheckedPeriods
{
    /// <summary>O que um período válido declara, ou o erro dele.</summary>
    public sealed record Checked(string? Error, PeriodCatalog? Catalog, int Population, int Cities, bool VillageApart);

    private const int Most = 128; // um período do editor muda a cada gravação: cheia, a guarda se esvazia
    private static readonly ConcurrentDictionary<string, Lazy<Checked>> Known = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Lazy<Result<Checked>>> Joined = new(StringComparer.Ordinal);

    public static Checked Of(string json) => Once(Known, KeyOf(json), () =>
    {
        var validation = PeriodDefinitionValidator.Validate(json);
        if (!validation.IsSuccess) return new Checked(validation.Error, null, 0, 0, false);
        var definition = validation.Value!;
        return new Checked(null, PeriodCatalog.From(definition), definition.Population.InitialPopulation, definition.City.Cities.Count,
            definition.City.Cities.All(c => c.Location != definition.Population.Village));
    });

    /// <summary>O período com estes pacotes (nulo: os que ele pede), ou por que não se abre com eles. Só com pacotes do jogo, que vêm conferidos campo a campo, basta a soma valer, e
    /// ela é a que o cartão do menu já conferiu; com pacote do jogador, ou se a soma não vale, o caminho é o da criação do mundo.</summary>
    public static Result<Checked> Open(LivingWorld.Api.Packs.PackLibrary packs, string payloadJson, IReadOnlyList<string>? ids = null)
    {
        var asked = PeriodPacks.Split(payloadJson);
        if (!asked.IsSuccess) return Result<Checked>.Fail(asked.Error!);
        ids ??= asked.Value.Ids;
        var chosen = packs.Resolve(ids);
        if (!chosen.IsSuccess) return Result<Checked>.Fail(chosen.Error!);
        if (chosen.Value!.All(packs.IsBuiltIn) && (ids.Count == 0 ? asked.Value.Json : WorldPackMerger.Sum(asked.Value.Json, chosen.Value!)) is { } sum && Of(sum) is { Error: null } whole) return Result<Checked>.Ok(whole);

        string key = KeyOf(string.Join('\n', chosen.Value!.Select(p => $"{p.Id} {p.Version} {string.Join(',', p.Requires)} {string.Join(',', p.Replaces)} {p.Blocks.ToJsonString()}").Prepend(asked.Value.Json)));
        return Once(Joined, key, () =>
        {
            var opened = packs.Apply(payloadJson, ids);
            if (!opened.IsSuccess) return Result<Checked>.Fail(opened.Error!);
            var one = Of(opened.Value!.Json);
            return one.Error is null ? Result<Checked>.Ok(one) : Result<Checked>.Fail(one.Error);
        });
    }

    private static string KeyOf(string text) => Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(text.AsSpan())));

    private static T Once<T>(ConcurrentDictionary<string, Lazy<T>> known, string key, Func<T> make)
    {
        if (known.Count >= Most && !known.ContainsKey(key)) known.Clear();
        var one = known.GetOrAdd(key, _ => new(make)); // dois pedidos ao mesmo tempo esperam uma conta só
        try
        {
            return one.Value;
        }
        catch
        {
            known.TryRemove(KeyValuePair.Create(key, one)); // o Lazy guardaria a exceção para todo pedido seguinte
            throw;
        }
    }
}
