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

    /// <summary>O chão marcado para o monte de rejeito deste poço (<see cref="MineSpoil"/>): o centro, o raio em células (0 = sem monte) e
    /// quantos litros já se jogaram nele.</summary>
    public int SpoilX { get; set; }
    public int SpoilY { get; set; }
    public int SpoilCells { get; set; }
    public long SpoilLitres { get; set; }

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
    public CellCoord? Mouth => OpenShaft?.Cell;

    /// <summary>O último poço aberto; nulo antes do primeiro.</summary>
    [JsonIgnore]
    public MineCut? OpenShaft
    {
        get
        {
            for (int i = Cuts.Count - 1; i >= 0; i--) if (Cuts[i].Shaft) return Cuts[i];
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
    private HashSet<CellCoord>? _kept, _clear;

    /// <summary>Quantos poços há: o carimbo do que depende do chão tomado pelas minas (só cresce).</summary>
    [JsonIgnore] public int Shafts { get { _ = Kept; return _shafts; } }
    private int _shafts;

    /// <summary>As células de poço e as marcadas para os montes de rejeito.</summary>
    [JsonIgnore]
    public IReadOnlyCollection<CellCoord> Kept
    {
        get
        {
            if (_kept is not null) return _kept;
            var kept = new HashSet<CellCoord>();
            _shafts = 0;
            _clear = [];
            foreach (var mine in Mines) foreach (var cut in mine.Cuts) Keep(kept, cut);
            return _kept = kept;
        }
    }

    /// <summary>A célula é de um poço ou do chão de um monte: não se constrói, não se passa.</summary>
    public bool Keeps(CellCoord cell) => ((HashSet<CellCoord>)Kept).Contains(cell);

    /// <summary>A célula é da mina ou encosta nela: não se constrói, para sempre haver por onde dar a volta.</summary>
    public bool KeepsClear(CellCoord cell) { _ = Kept; return _clear!.Contains(cell); }

    private void Keep(HashSet<CellCoord> kept, MineCut cut)
    {
        if (!cut.Shaft) return;
        _shafts++;
        Take(cut.Cell);
        if (cut.SpoilCells > 0) foreach (var cell in MineSpoil.Disc(new CellCoord(cut.SpoilX, cut.SpoilY), cut.SpoilCells)) Take(cell);

        void Take(CellCoord cell)
        {
            kept.Add(cell);
            for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) _clear!.Add(new CellCoord(cell.X + dx, cell.Y + dy));
        }
    }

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
        Keep((HashSet<CellCoord>)Kept, cut);
        mine.Cuts.Add(cut);
        _cuts![cut.Cell] = cut;
    }
}
