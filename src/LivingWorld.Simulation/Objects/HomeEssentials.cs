using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Objects;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1234: a peça sem a qual não se mora bem (<c>Home.build.essentials</c>) que ficou sem lugar vai para um cômodo de reserva do dado
/// (<c>elsewhere</c>) ou passa à frente de uma que não faz falta. Só há troca se tudo o que já tinha lugar, menos quem cedeu, continua com lugar. Quem cede tenta por último no que sobrou. Função pura; a casa em que tudo coube não muda.</summary>
internal static class HomeEssentials
{
    internal static IReadOnlyList<FurnitureSpot?> Yield(ObjectCatalog catalog, string[] ids, IReadOnlyList<FurnitureSpot?> spots, IReadOnlyList<IReadOnlyList<int>?>? near,
        Func<string[], IReadOnlyList<IReadOnlyList<int>?>?, IReadOnlyList<string>?, IReadOnlyList<bool>, IReadOnlyList<FurnitureSpot?>> plan)
    {
        if (catalog.Home?.Build.Essentials is not { Count: > 0 } essentials) return spots;
        foreach (var essential in essentials) // o que não tem solução não impede o seguinte de tentar
            if (Missing(essential, ids, spots) is >= 0 and var missing && Trade(essentials, ids, spots, near, missing, plan) is { } better) spots = better;

        return spots;
    }

    /// <summary>A primeira peça sem lugar do essencial que nenhuma outra peça posta atende; -1 = nada falta.</summary>
    private static int Missing(HomeEssential essential, string[] ids, IReadOnlyList<FurnitureSpot?> spots)
    {
        int without = -1;
        for (int i = 0; i < ids.Length; i++)
        {
            if (!essential.Objects.Contains(ids[i])) continue;
            if (spots[i] is not null) return -1;
            if (without < 0) without = i;
        }

        return without;
    }

    private static IReadOnlyList<FurnitureSpot?>? Trade(IReadOnlyList<HomeEssential> essentials, string[] ids, IReadOnlyList<FurnitureSpot?> spots, IReadOnlyList<IReadOnlyList<int>?>? near, int missing,
        Func<string[], IReadOnlyList<IReadOnlyList<int>?>?, IReadOnlyList<string>?, IReadOnlyList<bool>, IReadOnlyList<FurnitureSpot?>> plan)
    {
        if (essentials.First(e => e.Objects.Contains(ids[missing])).Elsewhere is { } rooms)
        {
            // por último e noutro cômodo: ninguém perde o lugar que tinha
            int[] order = [.. Enumerable.Range(0, ids.Length).Where(i => i != missing), missing];
            if (Try(order, missing, -1, rooms) is { } moved) return moved;
        }

        for (int gives = ids.Length - 1; gives >= 0; gives--)
        {
            if (spots[gives] is null || essentials.Any(e => e.Objects.Contains(ids[gives]))) continue;
            // a vez de quem cede vai para o fim e os essenciais vêm antes do resto; a peça que faltava tenta cada vez entre eles (na frente de todos ela pode tomar o lugar do vaso)
            var first = Enumerable.Range(0, ids.Length).Where(i => i != missing && essentials.Any(e => e.Objects.Contains(ids[i]))).ToList();
            var rest = Enumerable.Range(0, ids.Length).Where(i => i != missing && i != gives && !first.Contains(i)).ToList();
            for (int turn = 0; turn <= first.Count; turn++)
            {
                int[] order = [.. first.Take(turn), missing, .. first.Skip(turn), .. rest, gives];
                if (Try(order, missing, gives, null) is { } better) return better;
            }
        }

        return null;

        IReadOnlyList<FurnitureSpot?>? Try(int[] order, int needed, int gives, IReadOnlyList<string>? lastIn)
        {
            var turnOf = new int[ids.Length];
            for (int t = 0; t < order.Length; t++) turnOf[order[t]] = t;
            var tried = plan([.. order.Select(i => ids[i])], near is null ? null : [.. order.Select(i => i < near.Count && near[i] is { } close ? close.Select(o => turnOf[o]).ToList() : null)], lastIn,
                [.. order.Select(i => i == needed || i != gives && spots[i] is not null)]); // a troca que deixa uma delas sem lugar não serve: o plano para ali
            if (tried[turnOf[needed]] is null || Enumerable.Range(0, ids.Length).Any(i => i != gives && spots[i] is not null && tried[turnOf[i]] is null)) return null;
            var better = new FurnitureSpot?[ids.Length];
            for (int i = 0; i < ids.Length; i++) better[i] = tried[turnOf[i]];
            return better;
        }
    }
}
