using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cities;

/// <summary>#257 (ADR-0095): quem mora na cidade e o motor não simula um a um. Onde cada um está a cada instante é conta fechada da seed, do id e da hora; aqui fica só o que a conta não diz: quantos
/// são, quem já saiu dela (virou pessoa inteira) e a bolsa de todos. Fora do <see cref="AggregatePopulationPool"/> de propósito: ele alimenta o tamanho da cidade, a obra e a mudança, e cheio
/// mudava o que as pessoas inteiras fazem. Nula na cidade sem o bloco: fora do snapshot e do hash.</summary>
public sealed class BackgroundPeople
{
    /// <summary>O primeiro id da faixa reservada, e quantos ela tem.</summary>
    public long FirstId { get; }
    public int Count { get; }

    /// <summary>Carros por hora que cruzam a cidade no pico (gente de passagem, que não mora nela); 0: nenhum.</summary>
    public int CarsPerHour { get; }

    /// <summary>Os tipos de prédio em que essa gente mora; vazio: as moradias que o catálogo já conhece.</summary>
    public IReadOnlyList<int> Homes { get; }

    /// <summary>A moeda de todos eles juntos.</summary>
    public long Purse { get; private set; }

    /// <summary>Quanto os locais de trabalho já guardaram do que eles gastaram (o capital de giro): passado o teto, tudo volta em salário.</summary>
    public long Lent { get; private set; }

    private readonly List<long> _left;
    /// <summary>Os ids que viraram pessoa inteira, em ordem. Não voltam: quem o jogador conheceu continua existindo.</summary>
    public IReadOnlyList<long> Left => _left;

    [JsonConstructor]
    public BackgroundPeople(long firstId, int count, int carsPerHour, IReadOnlyList<int>? homes, long purse, long lent = 0, IReadOnlyList<long>? left = null)
    {
        (FirstId, Count, CarsPerHour, Homes, Purse, Lent) = (firstId, count, carsPerHour, homes ?? [], purse, lent);
        _left = [.. left ?? []];
    }

    [JsonIgnore] public int Alive => Count - _left.Count;

    public bool Has(NpcId id) => id.Value >= FirstId && id.Value < FirstId + Count && _left.BinarySearch(id.Value) < 0;

    /// <summary>O que um deles leva no bolso agora.</summary>
    [JsonIgnore] public long Share => Alive > 0 ? Purse / Alive : 0;

    /// <summary>Um deles vira pessoa inteira: sai da conta com a parte dele da bolsa.</summary>
    public long Leave(NpcId id)
    {
        if (!Has(id)) throw new InvalidOperationException($"morador de fundo: {id.Value} não está na conta");
        long share = Share;
        _left.Insert(~_left.BinarySearch(id.Value), id.Value);
        Purse -= share;
        return share;
    }

    /// <summary>Tira até <paramref name="coins"/> da bolsa e diz quanto saiu.</summary>
    public long Take(long coins)
    {
        long taken = Math.Clamp(coins, 0, Purse);
        Purse -= taken;
        return taken;
    }

    public void Give(long coins) => Purse += Math.Max(0, coins);

    public void Lend(long coins) => Lent += coins;
}
