using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities;

/// <summary>#353 (custo): o prédio cuja planta do térreo cobre uma célula, sem varrer todos os prédios a cada pergunta (o alcance da conversa perguntava isto
/// por vizinho, e cada prédio passava pela planta em cache). Guarda, por célula, os prédios posicionados cuja planta a cobre, na ordem da lista do mundo; quem
/// pergunta confere cada candidato pela regra de sempre (posição, obra concluída, planta de agora), então a resposta é a da varredura. Refeito quando o conjunto
/// de prédios muda (<see cref="WorldState.BuildingsStamp"/>) ou a planta de algum muda (<see cref="Building.LayoutVersion"/>: posição gravada, obra concluída,
/// célula acrescentada pelo morador). Derivado, fora do hash.
/// #496 (custo): a resposta de agora fica pronta por célula (o primeiro prédio da lista, posicionado e concluído até a hora da foto, que cobre a célula) numa foto que não muda
/// depois de publicada: quem pergunta lê sem trava. A foto vale enquanto a lista, a marca dos prédios e a versão das plantas são as mesmas e a hora está entre a da foto e a
/// da próxima obra a concluir; a versão das plantas é do processo inteiro (outro mundo a muda), então com só ela diferente a foto se confere prédio a prédio (posição,
/// conclusão, versão da obra do morador: do que a planta depende) e segue valendo.</summary>
internal static class BuildingGroundIndex
{
    /// <summary>A foto do índice de um mundo (<see cref="WorldState.GroundCover"/>). O dicionário não muda depois de publicado.</summary>
    internal sealed class Snapshot
    {
        public required IReadOnlyList<Building> List;
        public long Stamp, Layout;
        /// <summary>A hora da foto e a primeira hora em que um prédio posicionado ainda por concluir passa a contar (<see cref="long.MaxValue"/>: nenhum).</summary>
        public long FromHour, UntilHour;
        public required Building[] Items;
        public required CellCoord?[] Positions;
        public required long[] Completed;
        public required int[] Edits;
        /// <summary>O primeiro prédio (na ordem da lista), posicionado e concluído até <see cref="FromHour"/>, cuja planta cobre a célula.</summary>
        public required Dictionary<CellCoord, Building> First;
        /// <summary>A porta de cada prédio (local) e para onde ela dá.</summary>
        public required (CellCoord Door, CellCoord Facing)[] Doors;
        /// <summary>#1367 (custo): a mesma instância enquanto as células cobertas e as portas são as mesmas. Um móvel novo troca a foto, e não o que se vê da rua: é a chave de quem só olha de fora.</summary>
        public required object Shape;
        /// <summary>As células de <see cref="First"/> num mapa de bits sobre a caixa que as contém (a pergunta "há prédio aqui?" sem a tabela); nulo se a caixa é grande demais.</summary>
        public ulong[]? Bits;
        /// <summary>#468 (custo): os passos já contados de uma soleira a outra nesta foto (<see cref="LivingWorld.Simulation.Careers.CareerWork.StepsBetween"/>; -1 sem caminho). Outra foto, outra conta.</summary>
        public System.Collections.Concurrent.ConcurrentDictionary<(CellCoord From, CellCoord To), int> Steps = new();
        /// <summary>#1367 (custo): o que a rua era quando <see cref="Steps"/> começou, e as paredes que o morador mudou: iguais, e com a mesma <see cref="Shape"/>, a conta vale na foto seguinte. Um móvel novo não muda a ida de ninguém.</summary>
        public (long Obstacles, int Surface, long Wells) Street;
        public required int[] Walls;
        public int MinX, MinY, Width, Height;

        public bool Covers(CellCoord cell)
        {
            if (Bits is not { } bits) return First.ContainsKey(cell);
            int x = cell.X - MinX, y = cell.Y - MinY;
            if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return false;
            int at = y * Width + x;
            return (bits[at >> 6] >> (at & 63) & 1UL) != 0;
        }
    }

    private const int MaxBitCells = 1 << 24;

    /// <summary>O primeiro prédio da lista do mundo, posicionado e concluído até agora, cuja planta de agora cobre <paramref name="cell"/> no térreo; nulo na rua.</summary>
    public static Building? Covering(WorldState world, CellCoord cell)
    {
        var buildings = world.Buildings;
        if (buildings.Count == 0) return null;
        long now = world.CurrentDate.TotalHours;
        var snapshot = world.GroundCover;
        if (snapshot is null || !ReferenceEquals(snapshot.List, buildings) || snapshot.Stamp != world.BuildingsStamp || snapshot.Layout != Building.LayoutVersion
            || now < snapshot.FromHour || now >= snapshot.UntilHour)
            snapshot = Refresh(world, snapshot, buildings, now);
        return snapshot.Covers(cell) ? snapshot.First.GetValueOrDefault(cell) : null;
    }

    /// <summary>Há prédio em <paramref name="cell"/> (<see cref="Covering"/> não é nulo), sem dizer qual.</summary>
    public static bool Covered(WorldState world, CellCoord cell)
    {
        return world.Buildings.Count > 0 && Snapped(world).Covers(cell);
    }

    /// <summary>#147 (custo): a foto do chão dos prédios em vigor: a mesma instância enquanto nada muda (nula sem prédio), a chave de quem guarda o que tirou dela.</summary>
    internal static object? Current(WorldState world) => world.Buildings.Count > 0 ? Snapped(world) : null;

    /// <summary>A forma dos prédios vista da rua (<see cref="Snapshot.Shape"/>); nula sem prédio.</summary>
    internal static object? CurrentShape(WorldState world) => world.Buildings.Count > 0 ? Snapped(world).Shape : null;

    private static Snapshot Snapped(WorldState world)
    {
        var buildings = world.Buildings;
        long now = world.CurrentDate.TotalHours;
        var snapshot = world.GroundCover;
        if (snapshot is null || !ReferenceEquals(snapshot.List, buildings) || snapshot.Stamp != world.BuildingsStamp || snapshot.Layout != Building.LayoutVersion
            || now < snapshot.FromHour || now >= snapshot.UntilHour)
            snapshot = Refresh(world, snapshot, buildings, now);
        return snapshot;
    }

    private static Snapshot Refresh(WorldState world, Snapshot? old, IReadOnlyList<Building> buildings, long now)
    {
        long stamp = world.BuildingsStamp, layout = Building.LayoutVersion; // lidas antes de conferir ou montar: a mudança no meio refaz na próxima pergunta
        if (old is not null && ReferenceEquals(old.List, buildings) && now >= old.FromHour && now < old.UntilHour && Unchanged(old, buildings))
        {
            (old.Stamp, old.Layout) = (stamp, layout);
            return old;
        }
        int count = buildings.Count;
        var items = new Building[count];
        var positions = new CellCoord?[count];
        var completed = new long[count];
        var edits = new int[count];
        var walls = new int[count];
        var doors = new (CellCoord Door, CellCoord Facing)[count];
        var first = new Dictionary<CellCoord, Building>(old?.First.Count ?? 0);
        long until = long.MaxValue;
        for (int i = 0; i < count; i++)
        {
            var building = buildings[i];
            (items[i], positions[i], completed[i], edits[i]) = (building, building.Position, building.CompletedAtTick, building.Edit?.Version ?? 0);
            walls[i] = building.Edit is { } edit && (edit.Edges.Count > 0 || edit.Cells.Count > 0 || edit.Kinds is not null || edit.Storeys != 0) ? edit.Version : 0;
            if (positions[i] is not { } origin) continue;
            doors[i] = BuildingLayoutCache.DoorOf(building);
            if (completed[i] > now) { until = Math.Min(until, completed[i]); continue; }
            foreach (var cell in BuildingLayoutCache.Of(building).GroundCells)
                first.TryAdd(new CellCoord(origin.X + cell.X, origin.Y + cell.Y), building);
        }
        bool same = old is not null && SameShape(old, items, positions, doors, first);
        var snapshot = new Snapshot
        {
            List = buildings,
            Stamp = stamp,
            Layout = layout,
            FromHour = now,
            UntilHour = until,
            Items = items,
            Positions = positions,
            Completed = completed,
            Edits = edits,
            First = first,
            Doors = doors,
            Shape = same ? old!.Shape : new object(),
            Street = (world.Ground?.ObstacleTick ?? 0, world.Ground?.SurfaceVersion ?? 0, world.Ground?.WellVersion ?? 0),
            Walls = walls,
        };
        if (same && old!.Street == snapshot.Street && old.Walls.AsSpan().SequenceEqual(walls)) snapshot.Steps = old.Steps;
        if (first.Count > 0)
        {
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            foreach (var cell in first.Keys)
            {
                minX = Math.Min(minX, cell.X); maxX = Math.Max(maxX, cell.X);
                minY = Math.Min(minY, cell.Y); maxY = Math.Max(maxY, cell.Y);
            }
            long width = (long)maxX - minX + 1, height = (long)maxY - minY + 1;
            if (width * height <= MaxBitCells)
            {
                var bits = new ulong[(width * height + 63) >> 6];
                foreach (var cell in first.Keys)
                {
                    int at = (cell.Y - minY) * (int)width + (cell.X - minX);
                    bits[at >> 6] |= 1UL << (at & 63);
                }
                (snapshot.Bits, snapshot.MinX, snapshot.MinY, snapshot.Width, snapshot.Height) = (bits, minX, minY, (int)width, (int)height);
            }
        }
        else (snapshot.Bits, snapshot.Width, snapshot.Height) = ([], 0, 0);
        world.GroundCover = snapshot;
        return snapshot;
    }

    /// <summary>Os mesmos prédios, nos mesmos lugares, com as mesmas portas e cobrindo as mesmas células?</summary>
    private static bool SameShape(Snapshot old, Building[] items, CellCoord?[] positions, (CellCoord Door, CellCoord Facing)[] doors, Dictionary<CellCoord, Building> first)
    {
        if (old.Items.Length != items.Length || old.First.Count != first.Count || !old.Positions.AsSpan().SequenceEqual(positions) || !old.Doors.AsSpan().SequenceEqual(doors)) return false;
        for (int i = 0; i < items.Length; i++) if (!ReferenceEquals(old.Items[i], items[i])) return false;
        foreach (var (cell, building) in first) if (!old.First.TryGetValue(cell, out var was) || !ReferenceEquals(was, building)) return false;
        return true;
    }

    /// <summary>Os prédios da lista são os da foto, com a mesma posição, conclusão e versão da obra do morador (a planta é função disso e do que é fixo no prédio).</summary>
    private static bool Unchanged(Snapshot old, IReadOnlyList<Building> buildings)
    {
        var items = old.Items;
        if (items.Length != buildings.Count) return false;
        for (int i = 0; i < items.Length; i++)
        {
            var building = buildings[i];
            if (!ReferenceEquals(building, items[i]) || building.Position != old.Positions[i] || building.CompletedAtTick != old.Completed[i]
                || (building.Edit?.Version ?? 0) != old.Edits[i]) return false;
        }
        return true;
    }
}
