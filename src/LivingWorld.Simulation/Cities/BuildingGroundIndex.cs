using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities;

/// <summary>#353 (custo): o prédio cuja planta do térreo cobre uma célula, sem varrer todos os prédios a cada pergunta (o alcance da conversa perguntava isto
/// por vizinho, e cada prédio passava pela planta em cache). Guarda, por célula, os prédios posicionados cuja planta a cobre, na ordem da lista do mundo; quem
/// pergunta confere cada candidato pela regra de sempre (posição, obra concluída, planta de agora), então a resposta é a da varredura. Refeito quando o conjunto
/// de prédios muda (<see cref="WorldState.BuildingsStamp"/>) ou a planta de algum muda (<see cref="Building.LayoutVersion"/>: posição gravada, obra concluída,
/// célula acrescentada pelo morador). Derivado, fora do hash.</summary>
internal static class BuildingGroundIndex
{
    /// <summary>O índice de um mundo. Refeito no lugar (os dicionários guardam a capacidade: refazer não aloca); lido e refeito sob a trava (o reagendamento corre em paralelo).</summary>
    private sealed class Holder
    {
        public IReadOnlyList<Building>? List;
        public long Stamp = -1, Layout = -1;
        public int Count = -1;
        /// <summary>O primeiro prédio (na ordem da lista) cuja planta cobre a célula.</summary>
        public readonly Dictionary<CellCoord, Building> First = [];
        /// <summary>Os seguintes, na ordem da lista, só nas células que mais de um prédio cobre.</summary>
        public readonly Dictionary<CellCoord, List<Building>> More = [];
    }

    private static readonly ConditionalWeakTable<WorldState, Holder> Holders = new();

    // #496 (custo): o índice do último mundo perguntado nesta thread (a tabela fraca a cada pergunta custava mais que a pergunta); o mesmo da tabela
    // (fraco: a thread não segura o mundo)
    [ThreadStatic] private static WeakReference<WorldState>? lastWorld;
    [ThreadStatic] private static Holder? lastHolder;

    private static Holder HolderOf(WorldState world)
    {
        if (lastWorld is not null && lastWorld.TryGetTarget(out var last) && ReferenceEquals(last, world)) return lastHolder!;
        var holder = Holders.GetOrCreateValue(world);
        if (lastWorld is null) lastWorld = new WeakReference<WorldState>(world);
        else lastWorld.SetTarget(world);
        lastHolder = holder;
        return holder;
    }

    /// <summary>O primeiro prédio da lista do mundo, posicionado e concluído até agora, cuja planta de agora cobre <paramref name="cell"/> no térreo; nulo na rua.</summary>
    public static Building? Covering(WorldState world, CellCoord cell)
    {
        var buildings = world.Buildings;
        if (buildings.Count == 0) return null;
        var holder = HolderOf(world);
        lock (holder)
        {
            Refresh(world, holder, buildings);
            if (!holder.First.TryGetValue(cell, out var first)) return null;
            long now = world.CurrentDate.TotalHours;
            if (Covers(first, cell, now)) return first;
            if (!holder.More.TryGetValue(cell, out var more)) return null;
            foreach (var building in more)
                if (Covers(building, cell, now)) return building;
            return null;
        }
    }

    private static bool Covers(Building building, CellCoord cell, long now) =>
        building.Position is { } origin && building.CompletedAtTick <= now
        && BuildingLayoutCache.Of(building).CoversGround(new CellCoord(cell.X - origin.X, cell.Y - origin.Y));

    private static void Refresh(WorldState world, Holder holder, IReadOnlyList<Building> buildings)
    {
        long stamp = world.BuildingsStamp, layout = Building.LayoutVersion;
        if (ReferenceEquals(holder.List, buildings) && holder.Stamp == stamp && holder.Layout == layout && holder.Count == buildings.Count) return;
        holder.First.Clear();
        holder.More.Clear();
        for (int i = 0; i < buildings.Count; i++)
        {
            var building = buildings[i];
            if (building.Position is not { } origin) continue;
            foreach (var cell in BuildingLayoutCache.Of(building).GroundCells)
            {
                var at = new CellCoord(origin.X + cell.X, origin.Y + cell.Y);
                if (holder.First.TryAdd(at, building)) continue;
                if (!holder.More.TryGetValue(at, out var more)) holder.More[at] = more = new List<Building>(1);
                more.Add(building);
            }
        }
        (holder.List, holder.Stamp, holder.Layout, holder.Count) = (buildings, stamp, layout, buildings.Count);
    }
}
