using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Packs;

/// <summary>#106 (ADR-0070): um bloco do cenário que um pacote pode mexer. Bloco novo = uma classe com construtor sem parâmetros em qualquer pasta
/// de <c>LivingWorld.Simulation</c>: o <see cref="PackBlockRegistry"/> a acha sozinho. O pacote só ajusta o que o cenário comum já aceita: o
/// <see cref="Validate"/> é o validador do próprio cenário, rodado sobre o resultado da mescla.</summary>
public interface IPackBlock
{
    /// <summary>O nome do bloco na raiz do cenário (e em <c>blocks</c> do pacote).</summary>
    string Id { get; }

    /// <summary>Como as listas do bloco se juntam. O padrão serve para listas com <c>id</c> ou <c>Id</c>.</summary>
    PackShape Shape => PackShape.Default;

    /// <summary>Se o bloco lê o mapa autorado (<c>Cells</c>). Os outros recebem o cenário sem ele: é o maior pedaço de um cenário, e a conferência relê tudo a cada tentativa (#812).</summary>
    bool ReadsMap => false;

    /// <summary>O bloco que só lê a si mesmo. A conferência de campos entrega a ele só o que ele lê, e não o cenário inteiro a cada tentativa (#1371).</summary>
    bool ReadsItself => false;

    /// <summary>Confere o cenário já mesclado. O erro começa pelo caminho do campo (<c>Bloco.campo: motivo</c>).</summary>
    Result<Unit> Validate(JsonObject scenario);

    /// <summary>O que o motor leu do cenário já aceito, para achar no pacote o campo que ninguém lê (<see cref="PackProbe"/>). Nulo: o próprio
    /// <see cref="Validate"/> já recusa campo desconhecido.</summary>
    object? Read(JsonObject scenario) => null;
}

/// <summary>As regras de mescla de um bloco, por caminho (<c>Dynamics.ProfessionBiases</c>). <c>.*</c> no fim vale para toda chave daquele objeto.
/// <paramref name="Keys"/>: o campo que identifica cada item da lista. <paramref name="Append"/>: lista que só cresce e aceita repetição.
/// <paramref name="Sets"/>: lista de ids soltos, sem repetição. <paramref name="Replaceable"/> falso: nada do bloco pode ser trocado, só acrescentado.
/// <paramref name="Kind"/>: o tipo do valor do bloco. <paramref name="Atomic"/>: entrada de tabela que é um item só (uma receita): acrescentar um campo a uma que já existe é trocá-la.
/// <paramref name="Defaults"/>: campos da raiz que o bloco exige e o cenário sem ele não tem.
/// <paramref name="AnyCase"/>: o motor lê <c>Systems</c> e <c>systems</c> como o mesmo campo; o pacote tem de usar a grafia do cenário.
/// <paramref name="IndexedErrors"/>: o número entre colchetes no erro do validador é sempre a posição na lista, nunca um id.</summary>
public sealed record PackShape(
    IReadOnlyDictionary<string, string>? Keys = null,
    IReadOnlyList<string>? Append = null,
    IReadOnlyList<string>? Sets = null,
    bool Replaceable = true,
    PackValue Kind = PackValue.Object,
    IReadOnlyList<string>? Atomic = null,
    IReadOnlyDictionary<string, int>? Defaults = null,
    bool AnyCase = false,
    bool IndexedErrors = false)
{
    public static PackShape Default { get; } = new();

    internal static bool Matches(IReadOnlyList<string>? paths, string path) =>
        paths is not null && paths.Any(p => p == path || (p.EndsWith(".*", StringComparison.Ordinal)
            && path.StartsWith(p[..^1], StringComparison.Ordinal) && path.IndexOf('.', p.Length - 1) < 0));
}

/// <summary>O tipo do valor de um bloco. O pacote com outro tipo é recusado aqui: parte dos loaders do cenário ignora calado o tipo errado.</summary>
public enum PackValue { Object, List, Number, Boolean, Text }
