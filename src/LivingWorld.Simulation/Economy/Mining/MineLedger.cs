using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;

namespace LivingWorld.Simulation.Economy.Mining;

/// <summary>#308: uma célula aberta por uma mina: a profundidade do piso da lavra, o minério que se tira dali, quanto falta de trabalho
/// para chegar ao veio (milésimos de dia de trabalhador) e quantas unidades ele ainda guarda.</summary>
public sealed class MineCut
{
    public int X { get; set; }
    public int Y { get; set; }
    public int DepthCm { get; set; }
    public int Ore { get; set; }
    public long Left { get; set; }
    public long WorkLeft { get; set; }

    /// <summary>Trabalho total para chegar ao veio: com <see cref="WorkLeft"/>, a fração do poço já cavada.</summary>
    public long Work { get; set; }

    /// <summary>Poço aberto da superfície (a boca); falso = galeria que segue o veio a partir da célula vizinha.</summary>
    public bool Shaft { get; set; }

    [JsonIgnore] public CellCoord Cell => new(X, Y);
}

/// <summary>#308: a mina de um local de trabalho: as células abertas na ordem em que foram abertas (a última é a frente de lavra), o
/// trabalho que sobrou do último turno e se não há mais veio ao alcance.</summary>
public sealed class Mine
{
    public long Workplace { get; set; }
    public List<MineCut> Cuts { get; set; } = [];
    public long CarryWork { get; set; }
    public long CarryStone { get; set; }
    public bool Spent { get; set; }

    /// <summary>A boca em uso: o último poço aberto (é por ele que se entra); nula antes do primeiro.</summary>
    [JsonIgnore]
    public CellCoord? Mouth
    {
        get
        {
            for (int i = Cuts.Count - 1; i >= 0; i--) if (Cuts[i].Shaft) return Cuts[i].Cell;
            return null;
        }
    }

    [JsonIgnore] public MineCut? Face => Cuts.Count > 0 && Cuts[^1] is { Left: > 0 } last ? last : null;
}

/// <summary>#308: as minas do mundo por local de trabalho. O veio intocado vem da geologia do mapa e não ocupa nada aqui. Nulo no mundo
/// em que ninguém minerou: omitido do snapshot e do hash.</summary>
public sealed class MineLedger
{
    public List<Mine> Mines { get; set; } = [];

    private Dictionary<CellCoord, MineCut>? _cuts;

    /// <summary>A lavra que já abriu a célula, de qualquer mina; nulo no veio intocado.</summary>
    public MineCut? CutAt(CellCoord cell)
    {
        if (_cuts is null)
        {
            _cuts = [];
            foreach (var mine in Mines) foreach (var cut in mine.Cuts) _cuts[cut.Cell] = cut;
        }
        return _cuts.GetValueOrDefault(cell);
    }

    public Mine? Of(long workplace)
    {
        foreach (var mine in Mines) if (mine.Workplace == workplace) return mine;
        return null;
    }

    internal Mine Open(long workplace)
    {
        if (Of(workplace) is { } known) return known;
        var mine = new Mine { Workplace = workplace };
        int at = Mines.FindIndex(m => m.Workplace > workplace);
        Mines.Insert(at < 0 ? Mines.Count : at, mine);
        return mine;
    }

    internal void Add(Mine mine, MineCut cut)
    {
        _ = CutAt(cut.Cell);
        mine.Cuts.Add(cut);
        _cuts![cut.Cell] = cut;
    }
}
