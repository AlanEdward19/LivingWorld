using LivingWorld.Domain.Geography;

namespace LivingWorld.Simulation.Invention;

/// <summary>A grade que <see cref="Puddles.Wade"/> lê: água e célula livre para o passo de lado (no mapa, sem prédio).</summary>
internal interface IPuddleGrid
{
    bool Water(int x, int y);
    bool Free(int x, int y);
}

/// <summary>#469 (AD-344): a poça que se contorna. Na célula de 1,5 m, a água pequena (até <see cref="MaxPuddleCells"/> células ligadas,
/// ~9 m²) cercada de chão seco e livre (sem prédio, dentro do mapa) é poça: quem anda pela reta dá a volta nela com um ou dois passos de lado
/// (uns segundos) e segue, sem vadear. Ela não conta como água no caminho; o córrego, o rio, o charco grande e a poça encostada numa parede ou
/// na borda continuam contando. Na célula grande (o mapa de região, ~250 m) a água de uma célula é um lago e contornar é rota, não passo:
/// lá a conta fica a de antes.</summary>
internal static class Puddles
{
    /// <summary>A maior célula (m) em que a água de uma célula ainda é poça de contornar com um passo.</summary>
    internal const double SidestepMaxCellMeters = 2.0;

    /// <summary>A célula do mapa cabe num passo de lado (pela régua do custo: horas por célula no passo de referência).</summary>
    internal static bool SidestepScale(double baseHoursPerCell) =>
        baseHoursPerCell > 0 && baseHoursPerCell * WorldScale.ReferenceWalkMps * 3600.0 <= SidestepMaxCellMeters + 1e-9;

    /// <summary>A maior poça (células d'água ligadas pelos oito lados) que se contorna a passo.</summary>
    internal const int MaxPuddleCells = 4;

    /// <summary>Copia a água do mapa (<paramref name="water"/>, <paramref name="width"/> de largura) para <paramref name="wade"/> sem as
    /// poças: cada mancha d'água (ligada pelos oito lados) de até <see cref="MaxPuddleCells"/> células cuja volta é toda livre.</summary>
    internal static void Wade<T>(in T grid, bool[] water, int width, bool[] wade) where T : struct, IPuddleGrid
    {
        Array.Copy(water, wade, water.Length);
        var seen = new bool[water.Length];
        var blob = new List<int>();
        for (int start = 0; start < water.Length; start++)
        {
            if (!water[start] || seen[start]) continue;
            blob.Clear();
            blob.Add(start);
            seen[start] = true;
            bool ringFree = true;
            for (int k = 0; k < blob.Count; k++)
            {
                int x = blob[k] % width, y = blob[k] / width;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = x + dx, ny = y + dy;
                        if (!grid.Water(nx, ny)) { if (!grid.Free(nx, ny)) ringFree = false; continue; }
                        int n = ny * width + nx;
                        if (seen[n]) continue;
                        seen[n] = true;
                        blob.Add(n);
                    }
            }
            if (ringFree && blob.Count <= MaxPuddleCells)
                foreach (int c in blob) wade[c] = false;
        }
    }
}
