using System.Security.Cryptography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Multiverse;

namespace LivingWorld.Infrastructure;

/// <summary>#1167: o que se lê de um universo parado sem montar o mundo dele: os fatos de gente, quem é cada pessoa gravada ali, onde ela mora
/// (<paramref name="Homes"/>), o que cada cidade conta (<paramref name="Told"/>) e quem veio de outra linha (<paramref name="Travelers"/>).</summary>
public sealed record LinePast(
    IReadOnlyList<Fact> Facts, IReadOnlyDictionary<long, (string Name, WorldDate Birth)> People, IReadOnlyDictionary<long, CityId> Homes,
    IReadOnlyDictionary<CityId, IReadOnlySet<FactId>> Told, IReadOnlyList<TravelerLink> Travelers)
{
    internal static readonly LinePast Empty = new([], new Dictionary<long, (string, WorldDate)>(), new Dictionary<long, CityId>(), new Dictionary<CityId, IReadOnlySet<FactId>>(), []);

    /// <summary>O número que tem aqui, na linha de <paramref name="seed"/>, a pessoa <paramref name="who"/>; nulo se nunca esteve nela.</summary>
    public NpcId? BodyOf((ulong HomeSeed, NpcId Home, ulong? SplitAt) who, ulong seed) =>
        who.HomeSeed == seed && who.SplitAt is null ? who.Home
            : Travelers.FirstOrDefault(t => (t.HomeSeed, t.Home, t.SplitAt) == who)?.Body;

    /// <summary>O que a cidade de <paramref name="who"/> conta aqui.</summary>
    public IReadOnlySet<FactId> ToldTo(NpcId? who) =>
        who is { } id && Homes.TryGetValue(id.Value, out var city) && Told.TryGetValue(city, out var told) ? told : new HashSet<FactId>();
}

/// <summary>Os últimos instantes lidos. A chave é o próprio conteúdo gravado: linha que viveu mais, ou foi regravada, é outra leitura, e nada precisa ser
/// invalidado. Só leitura para a tela: nada daqui volta ao motor.</summary>
public sealed class LinePastCache
{
    private const int Kept = 4;
    private readonly Lock _lock = new();
    private readonly LinkedList<(string Key, LinePast Past)> _recent = [];

    public LinePast Of(SnapshotBlocks blocks)
    {
        if (blocks.Record.Binary is not { } block) return LinePast.Empty;
        string key = $"{blocks.Record.Tick}|{blocks.Record.BaseTick}|{blocks.Record.CanonicalHash}|{Convert.ToHexString(SHA256.HashData(block))}";
        lock (_lock)
        {
            for (var node = _recent.First; node is not null; node = node.Next)
            {
                if (node.Value.Key != key) continue;
                _recent.Remove(node);
                _recent.AddFirst(node);
                return node.Value.Past;
            }
        }
        var past = PersistentWorldRunner.PastOf(blocks); // fora da trava: é o que demora
        lock (_lock)
        {
            if (_recent.All(r => r.Key != key)) _recent.AddFirst((key, past));
            while (_recent.Count > Kept) _recent.RemoveLast();
        }
        return past;
    }
}
