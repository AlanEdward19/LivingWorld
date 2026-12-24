using System.Security.Cryptography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Infrastructure;

/// <summary>#1167: o que se lê de um universo parado sem montar o mundo dele: os fatos de gente e quem é cada pessoa gravada ali.</summary>
public sealed record LinePast(IReadOnlyList<Fact> Facts, IReadOnlyDictionary<long, (string Name, WorldDate Birth)> People)
{
    internal static readonly LinePast Empty = new([], new Dictionary<long, (string, WorldDate)>());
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
