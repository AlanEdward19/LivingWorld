using System.Runtime.InteropServices;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Behavior.Decision;

/// <summary>AD-128: a amostra de quem está por perto de quem socializa: as pessoas da mesma cidade a até <c>radius</c> células com as menores (chave, id), a chave sendo o hash do id com o
/// sal da vez. Não depende da ordem de visita, então a multidão pode ser olhada por qualquer caminho.</summary>
internal ref struct NearbySample
{
    private readonly Npc _npc;
    private readonly Span<Npc?> _people;
    private readonly Span<ulong> _keys;
    private int _count, _worst;

    // a maior chave da amostra cheia: acima dela ninguém entra
    private ulong _worstKey = ulong.MaxValue;

    /// <summary>Quantos desconhecidos quem socializa considera.</summary>
    public const int Size = 8;

    [System.Runtime.CompilerServices.InlineArray(Size)]
    public struct People
    {
        private Npc? _first;
    }

    private NearbySample(Npc npc, Span<Npc?> people, Span<ulong> keys)
    {
        _npc = npc;
        _people = people;
        _keys = keys;
    }

    public static ulong KeyOf(long id, ulong salt) => StableHash.Mix(id ^ (long)salt);

    /// <summary>Preenche <paramref name="people"/> com até <see cref="Size"/> pessoas (sem ordem) e devolve quantas.</summary>
    public static int Of(WorldState world, Npc npc, ulong salt, int radius, Span<Npc?> people)
    {
        var sample = new NearbySample(npc, people, stackalloc ulong[people.Length]);
        var index = world.AliveNpcIndex;
        var here = npc.CurrentLocation;
        var everyone = index.Alive;
        int side = 2 * radius + 1;
        if (everyone.Count <= 2 * side * side)
        {
            // AD-167: com poucos vivos, varrer a lista deles custa menos que perguntar ao índice por célula (a vila padrão: ~130 vivos contra 49 células)
            for (int i = 0; i < everyone.Count; i++)
                if (Within(everyone[i].CurrentLocation, here, radius)) sample.Offer(everyone[i], KeyOf(everyone[i].Id.Value, salt));
        }
        else if (index.HasPoses)
        {
            for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                {
                    var bucket = index.At(new CellCoord(here.X + dx, here.Y + dy));
                    for (int i = 0; i < bucket.Count; i++) sample.Offer(bucket[i], KeyOf(bucket[i].Id.Value, salt));
                }
        }
        else
        {
            // #525 (custo): sem pose de viagem, as células com gente vêm dos blocos que a janela toca (não uma consulta por célula), e a multidão se resolve pelo id: só quem
            // ainda pode entrar na amostra é tocado
            for (int by = AliveNpcIndex.BlockOf(here.Y - radius), byEnd = AliveNpcIndex.BlockOf(here.Y + radius); by <= byEnd; by++)
                for (int bx = AliveNpcIndex.BlockOf(here.X - radius), bxEnd = AliveNpcIndex.BlockOf(here.X + radius); bx <= bxEnd; bx++)
                    foreach (var cell in index.OccupiedInBlock(bx, by))
                    {
                        if (!Within(cell.Cell, here, radius)) continue;
                        var crowd = CollectionsMarshal.AsSpan(cell.Ids);
                        for (int i = 0; i < crowd.Length; i++)
                        {
                            ulong key = KeyOf(crowd[i], salt);
                            if (key <= sample._worstKey) sample.Offer(cell.Bucket[i], key);
                        }
                    }
        }

        return sample._count;
    }

    private static bool Within(CellCoord cell, CellCoord here, int radius) => Math.Abs(cell.X - here.X) <= radius && Math.Abs(cell.Y - here.Y) <= radius;

    private void Offer(Npc other, ulong key)
    {
        if (other.Id == _npc.Id || other.City != _npc.City) return;
        if (_count < _people.Length)
        {
            _people[_count] = other;
            _keys[_count++] = key;
            if (_count < _people.Length) return;
        }
        else if (key < _worstKey || (key == _worstKey && other.Id.Value < _people[_worst]!.Id.Value))
        {
            _people[_worst] = other;
            _keys[_worst] = key;
        }
        else return;

        _worst = 0;
        for (int k = 1; k < _count; k++)
            if (_keys[k] > _keys[_worst] || (_keys[k] == _keys[_worst] && _people[k]!.Id.Value > _people[_worst]!.Id.Value)) _worst = k;
        _worstKey = _keys[_worst];
    }
}
