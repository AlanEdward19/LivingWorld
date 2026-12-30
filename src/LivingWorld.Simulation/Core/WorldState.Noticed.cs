using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;

namespace LivingWorld.Simulation.Core;

/// <summary>#1361: como alguém reagiu, no corpo, a quem passou correndo: olhou, tomou um susto, teve medo ou se admirou.</summary>
public enum NoticeKind { Look, Startle, Fear, Awe }

/// <summary>#1361: a reação de quem viu a passagem, por um instante: o ponto para onde olha, quando foi, se o vento lhe levou o chapéu e o que estava solto, e se comenta com
/// quem está ao lado.</summary>
public sealed record Noticed(NoticeKind Kind, CellCoord At, long AtMs, bool Gust, bool Talks);

public sealed partial class WorldState
{
    /// <summary>Quanto dura a reação (ms de mundo).</summary>
    internal const long NoticeMs = 4000;

    private Dictionary<long, Noticed>? _noticed;

    /// <summary>A reação que o corpo de <paramref name="npc"/> ainda mostra; nula fora dela. Só o gesto: o que ele sentiu e lembra está na psique. Não vai para o arquivo salvo, e
    /// nenhuma decisão a lê.</summary>
    public Noticed? NoticeOf(Npc npc) =>
        _noticed is not null && _noticed.TryGetValue(npc.Id.Value, out var noticed) && CurrentDate.TotalMilliseconds - noticed.AtMs is >= 0 and < NoticeMs ? noticed : null;

    internal void Notice(Npc npc, Noticed noticed)
    {
        if (_noticed is { Count: >= 64 })
            foreach (var (id, old) in _noticed.ToArray())
                if (noticed.AtMs - old.AtMs >= NoticeMs) _noticed.Remove(id);
        (_noticed ??= [])[npc.Id.Value] = noticed;
    }
}
