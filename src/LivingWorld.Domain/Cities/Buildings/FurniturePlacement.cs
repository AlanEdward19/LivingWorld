using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;

namespace LivingWorld.Domain.Cities.Buildings;

/// <summary>#266: onde uma peça está de fato: as células da pegada (<see cref="ObjectFootprint"/>), o giro e o tamanho. Serve ao planejador, à validação do modo comprar e aos testes.</summary>
public readonly record struct FurnitureBody(CellCoord Origin, int Width, int Depth, int Facing)
{
    public IEnumerable<CellCoord> Cells => ObjectFootprint.Cells(Origin.X, Origin.Y, Width, Depth, Facing).Select(c => new CellCoord(c.X, c.Y));

    /// <summary>A célula (<paramref name="i"/> à direita, <paramref name="j"/> à frente) da pegada; a fileira do fundo é <c>j = 0</c>.</summary>
    internal CellCoord At(int i, int j)
    {
        var (dx, dy) = ObjectFootprint.Turn(i, j, Facing);
        return new CellCoord(Origin.X + (int)dx, Origin.Y + (int)dy);
    }

    /// <summary>A pegada é um retângulo: a célula está dentro se fica entre os dois cantos (#304: sem montar conjunto, a busca de lugar pergunta isto em cada célula da casa).</summary>
    internal bool Covers(CellCoord cell)
    {
        var far = At(Width - 1, Depth - 1);
        return cell.X >= Math.Min(Origin.X, far.X) && cell.X <= Math.Max(Origin.X, far.X) && cell.Y >= Math.Min(Origin.Y, far.Y) && cell.Y <= Math.Max(Origin.Y, far.Y);
    }

    /// <summary>As células da pegada de <paramref name="descriptor"/> (1×1 sem declaração) no lugar dado.</summary>
    public static FurnitureBody Of(ObjectDescriptor? descriptor, CellCoord origin, int facing)
    {
        var (w, d) = ObjectFootprint.SizeOf(descriptor);
        return new FurnitureBody(origin, w, d, facing);
    }
}

/// <summary>#266: as regras de geometria de uma peça no piso, as mesmas para o planejador inicial e para o comprar/mover: toda a pegada em piso (nem porta, nem escada), nenhuma célula de
/// outra peça, fora da passagem das portas, sem aresta de parede entre as células da pegada (nada atravessa parede), o fundo encostado na parede quando o móvel pede, e um lado livre
/// para usar (frente ou lados, nunca só o fundo). Funções puras.</summary>
public static class FurniturePlacement
{
    private static readonly CellCoord[] Around = [new(0, -1), new(-1, 0), new(1, 0), new(0, 1)];

    /// <summary>Por que a peça não pode ficar ali (ou nulo). <paramref name="floorCells"/> são as células de piso do andar; <paramref name="blocked"/> as de outras peças;
    /// <paramref name="doorways"/> as de passagem; <paramref name="walls"/> as arestas fechadas; <paramref name="walkable"/> as andáveis (para o lado livre).</summary>
    public static string? Refusal(FurnitureBody body, IReadOnlySet<CellCoord> floorCells, IReadOnlySet<CellCoord> blocked, IReadOnlySet<CellCoord> doorways,
        IReadOnlySet<WallEdge> walls, IReadOnlySet<CellCoord> walkable, bool needWall)
    {
        int count = body.Width * body.Depth;
        if (AnyCell(body, floorCells, inside: false)) return count > 1 ? "não cabe: a peça ocupa " + count + " células de piso" : "aqui não é piso da casa";
        if (AnyCell(body, blocked, inside: true)) return "já tem um móvel aqui";
        if (AnyCell(body, doorways, inside: true)) return "bloquearia a passagem da porta";
        for (int y = 0; y < body.Depth; y++)
            for (int x = 0; x < body.Width; x++)
            {
                var cell = body.At(x, y);
                if (x + 1 < body.Width && walls.Contains(WallEdge.Between(cell, body.At(x + 1, y)))) return "atravessaria uma parede";
                if (y + 1 < body.Depth && walls.Contains(WallEdge.Between(cell, body.At(x, y + 1)))) return "atravessaria uma parede";
            }

        if (needWall && !BackOnWall(body, walls)) return "precisa ficar encostado na parede (gire para o fundo ficar na parede)";
        if (!HasAccess(body, blocked, walls, walkable)) return "ficaria sem lado livre para usar";
        return null;
    }

    private static bool AnyCell(FurnitureBody body, IReadOnlySet<CellCoord> set, bool inside)
    {
        for (int y = 0; y < body.Depth; y++)
            for (int x = 0; x < body.Width; x++)
                if (set.Contains(body.At(x, y)) == inside) return true;
        return false;
    }

    /// <summary>Toda célula do fundo da peça tem parede (de fora ou de dentro) logo atrás.</summary>
    public static bool BackOnWall(FurnitureBody body, IReadOnlySet<WallEdge> walls)
    {
        var (bx, by) = ObjectFootprint.Back(body.Facing);
        for (int x = 0; x < body.Width; x++)
        {
            var cell = body.At(x, 0);
            if (!walls.Contains(WallEdge.Between(cell, new CellCoord(cell.X + bx, cell.Y + by)))) return false;
        }

        return true;
    }

    /// <summary>Alguma célula vizinha da pegada (fora dela e fora do fundo) é andável, está livre de outras peças e não tem parede no meio.</summary>
    public static bool HasAccess(FurnitureBody body, IReadOnlySet<CellCoord> blocked, IReadOnlySet<WallEdge> walls, IReadOnlySet<CellCoord> walkable)
    {
        var (bx, by) = ObjectFootprint.Back(body.Facing);
        for (int y = 0; y < body.Depth; y++)
            for (int x = 0; x < body.Width; x++)
            {
                var cell = body.At(x, y);
                foreach (var d in Around)
                {
                    if (y == 0 && d.X == bx && d.Y == by) continue; // só o fundo não conta
                    var next = new CellCoord(cell.X + d.X, cell.Y + d.Y);
                    if (!body.Covers(next) && walkable.Contains(next) && !blocked.Contains(next) && !walls.Contains(WallEdge.Between(cell, next))) return true;
                }
            }

        return false;
    }
}
