using LivingWorld.Domain.Shared;
using LivingWorld.Domain.Tectonics;

namespace LivingWorld.Domain.Geography.Relief;

/// <summary>#308: uma camada da coluna de uma célula, da superfície para baixo: <c>soil</c>, a rocha, <c>ore</c> (com o recurso) ou <c>cave</c>.</summary>
public readonly record struct GroundLayer(string Kind, RockKind Rock, int ResourceId, double TopM, double BottomM);

/// <summary>#308 (ADR-0072): o relevo e o subsolo do mapa, por célula. Imutável e recomputável de <see cref="Spec"/> (o que o snapshot
/// guarda); as leituras são O(1). Alturas em metros sobre o terraço da primeira vila (o zero do mapa); a altitude sobre o mar é
/// <c>Spec.Site.ElevationM</c> + altura.</summary>
public sealed class MapGeology
{
    /// <summary>Até esta profundidade o veio aparece no corte da encosta ou no leito: quem passa vê.</summary>
    public const double OutcropDepthM = 1.5;

    /// <summary>Quanto a subida alonga a caminhada: 1 h a mais por 600 m de subida a 5 km/h (regra de Naismith) = 8,33 × o declive.</summary>
    public const double ClimbEffort = 5000.0 / 600.0;

    public ReliefSpec Spec { get; }
    private readonly float[] _height, _slope, _moisture, _waterTable;
    private readonly bool[] _water, _buildable, _terrace;
    private readonly double[] _fold, _along;
    private readonly double _reliefM;
    private readonly int[] _receiver;
    private readonly SubsoilGenerator.Fields? _subsoil;
    private readonly ReliefGenerator.Fields _fields;

    public MapGeology(ReliefSpec spec)
    {
        if (spec.Generator != ReliefSpec.CurrentGenerator)
            throw new NotSupportedException($"Relief: o chão deste mundo foi feito pelo gerador {spec.Generator}, e este motor só tem o {ReliefSpec.CurrentGenerator}");
        Spec = spec;
        var f = ReliefGenerator.Generate(spec);
        _fields = f;
        int n = f.Height.Length;
        _height = new float[n]; _slope = new float[n]; _moisture = new float[n]; _waterTable = new float[n]; _buildable = new bool[n];
        _water = f.Water; _terrace = f.Terrace; _fold = f.Fold; _along = f.Along; _reliefM = f.ReliefM; _receiver = f.Receiver;
        for (int i = 0; i < n; i++) _height[i] = (float)f.Height[i];
        for (int i = 0; i < n; i++)
        {
            double slope = SlopeAt(i);
            _slope[i] = (float)slope;
            _buildable[i] = !_water[i] && slope <= spec.Rules.MaxBuildSlope;
            // índice topográfico de umidade: ln(bacia por metro de contorno ÷ declive); encosta ~2, baixada ~9
            double wetness = DeterministicMath.Log(f.AreaM2[i] / WorldScale.CellMeters / Math.Max(0.01, slope));
            double gather = Math.Clamp((wetness - 4) / 8, -0.5, 1);
            _moisture[i] = _water[i] ? 1 : (float)Math.Clamp(spec.Rules.Humidity + (_terrace[i] ? 0 : 0.4 * gather), 0, 1);
            _waterTable[i] = _water[i] ? 0 : (float)Math.Max(0.2, f.AboveWaterM[i] * 0.7);
        }
        _subsoil = spec.Rules.Subsoil is { } subsoil ? SubsoilGenerator.Generate(spec, subsoil, f, _slope, _moisture) : null;
    }

    public int Width => Spec.Width;
    public int Height => Spec.Height;
    public bool HasSubsoil => _subsoil is not null;

    /// <summary>Índice da célula, ou −1 fora do mapa.</summary>
    public int IndexOf(CellCoord c) => c.X >= 0 && c.Y >= 0 && c.X < Width && c.Y < Height ? c.Y * Width + c.X : -1;

    public double HeightM(CellCoord c) => _height[IndexOf(c)];
    public float HeightAt(int i) => _height[i];
    public double ElevationM(CellCoord c) => Spec.Site.ElevationM + _height[IndexOf(c)];
    public double Slope(CellCoord c) => _slope[IndexOf(c)];
    public double Moisture(CellCoord c) => _moisture[IndexOf(c)];
    public double WaterTableM(CellCoord c) => _waterTable[IndexOf(c)];
    public bool IsWater(CellCoord c) => _water[IndexOf(c)];

    /// <summary>#1427: o mapa tem mar; o nível dele em metros sobre o terraço da vila (a altura de uma célula de mar é a do fundo).</summary>
    public bool HasSea => _fields.Sea is not null;
    public double SeaLevelM => _fields.SeaLevelM;

    /// <summary>A célula é mar: água que não se bebe. Fora do mapa, falso.</summary>
    public bool IsSea(CellCoord c) => _fields.Sea is { } sea && IndexOf(c) is >= 0 and var i && sea[i];

    /// <summary>Até onde se entra a pé na água do mar: dali em diante não se passa (nadar ainda não existe).</summary>
    public const double WadeM = 1.0;

    /// <summary>Mar mais fundo do que se anda.</summary>
    public bool IsDeepSea(CellCoord c) => IsSea(c) && _fields.SeaLevelM - _height[IndexOf(c)] > WadeM;

    /// <summary>Profundidade do mar na célula, em metros (0 fora dele).</summary>
    public double SeaDepthM(CellCoord c) => IsSea(c) ? Math.Max(0, _fields.SeaLevelM - _height[IndexOf(c)]) : 0;

    private double[]? _ashoreM; // de cada célula funda até a rasa ou seca mais perto; só o mundo com mar pergunta, e só quando alguém cai
    private int[]? _landOf;

    /// <summary>A regra única do mar para quem anda, de uma célula à vizinha: ninguém entra no fundo, nem passa em diagonal entre dois fundos; quem
    /// está nele só vai para mais perto da beira.</summary>
    public bool CanWade(CellCoord from, CellCoord to)
    {
        if (!HasSea) return true;
        if (IsDeepSea(from)) return !IsDeepSea(to) || AshoreM(to) < AshoreM(from);
        return !IsDeepSea(to) && (from.X == to.X || from.Y == to.Y || !IsDeepSea(new(from.X, to.Y)) || !IsDeepSea(new(to.X, from.Y)));
    }

    private double AshoreM(CellCoord c)
    {
        if (_ashoreM is null)
        {
            var shallow = new bool[_height.Length];
            for (int i = 0; i < shallow.Length; i++) shallow[i] = !IsDeepSea(new CellCoord(i % Width, i / Width));
            _ashoreM = SeaShaper.Distances(shallow, Width, Height);
        }
        return IndexOf(c) is >= 0 and var at ? _ashoreM[at] : double.PositiveInfinity;
    }

    /// <summary>De uma célula de mar fundo até a beira mais perto, célula a célula, sem a primeira.</summary>
    public IReadOnlyList<CellCoord> WayAshore(CellCoord from)
    {
        var way = new List<CellCoord>();
        for (var at = from; IsDeepSea(at);)
        {
            var best = at;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (new CellCoord(at.X + dx, at.Y + dy) is var next && IndexOf(next) >= 0 && AshoreM(next) < AshoreM(best)) best = next;
            if (best == at) break; // mapa todo fundo
            way.Add(at = best);
        }
        return way;
    }

    /// <summary>Dá para ir de uma à outra sem passar pelo mar fundo (a ilha não se alcança a pé).</summary>
    public bool SameShore(CellCoord a, CellCoord b)
    {
        if (!HasSea) return true;
        if (_landOf is null)
        {
            var land = new int[_height.Length];
            var open = new Stack<int>();
            for (int i = 0, next = 1; i < land.Length; i++)
            {
                if (land[i] != 0 || IsDeepSea(new CellCoord(i % Width, i / Width))) continue;
                land[i] = next;
                open.Push(i);
                while (open.TryPop(out int at))
                    foreach (var side in new CellCoord[] { new(at % Width + 1, at / Width), new(at % Width - 1, at / Width), new(at % Width, at / Width + 1), new(at % Width, at / Width - 1) })
                        if (IndexOf(side) is >= 0 and var s && land[s] == 0 && !IsDeepSea(side)) { land[s] = next; open.Push(s); }
                next++;
            }
            _landOf = land;
        }
        return IndexOf(a) is >= 0 and var ia && IndexOf(b) is >= 0 and var ib && _landOf[ia] != 0 && _landOf[ia] == _landOf[ib];
    }

    /// <summary>No mundo com mar, árvore não nasce na pedra à mostra, no costão nem onde a onda chega.</summary>
    public bool HoldsTree(CellCoord c) =>
        !HasSea || !(HasBareRock(c) || HeightM(c) - SeaLevelM < TreeAboveSeaM || (SeaDistanceM(c) < CliffBandM && Slope(c) > CliffSlope));

    private const double TreeAboveSeaM = 1.2;
    private const double CliffBandM = 40;
    private const double CliffSlope = 0.55;

    /// <summary>Metros até o mar (0 dentro dele; infinito sem mar).</summary>
    public double SeaDistanceM(CellCoord c) => _fields.SeaDistanceM is { } d ? d[IndexOf(c)] : double.PositiveInfinity;

    /// <summary>O terraço plano da vila (altura constante).</summary>
    public bool IsTerrace(CellCoord c) => _terrace[IndexOf(c)];

    /// <summary>Seco e com declive em que se constrói; fora do mapa, falso.</summary>
    public bool IsBuildable(CellCoord c) => IndexOf(c) is >= 0 and var i && _buildable[i];

    /// <summary>Para onde a água da célula escoa (a própria, na saída).</summary>
    public CellCoord DrainsTo(CellCoord c) => new(_receiver[IndexOf(c)] % Width, _receiver[IndexOf(c)] / Width);

    /// <summary>Temperatura média do lugar pela altura (6,5 °C por km).</summary>
    public double MeanTemperatureC(CellCoord c) => Spec.Rules.MeanTemperatureC - 0.0065 * _height[IndexOf(c)];

    public double SoilDepthM(CellCoord c) => _subsoil?.SoilDepthM[IndexOf(c)] ?? 0;

    /// <summary>Fertilidade do solo, 0 a 1 (1 sem subsolo declarado: a lavoura rende o de sempre).</summary>
    public double Fertility(CellCoord c) => _subsoil?.Fertility[IndexOf(c)] ?? 1;

    /// <summary>Quanto a terra em volta rende sobre o que a receita promete: a fertilidade média do campo (até
    /// <paramref name="radiusCells"/> células, sem a água) sobre <see cref="SubsoilRules.ReferenceFertility"/>. 1 sem subsolo.</summary>
    public double YieldFactor(CellCoord c, int radiusCells)
    {
        if (_subsoil is not { } sub) return 1;
        if (_yields.TryGetValue((c, radiusCells), out double known)) return known;
        double sum = 0;
        int count = 0;
        for (int y = Math.Max(0, c.Y - radiusCells); y <= Math.Min(Height - 1, c.Y + radiusCells); y++)
            for (int x = Math.Max(0, c.X - radiusCells); x <= Math.Min(Width - 1, c.X + radiusCells); x++)
            {
                int i = y * Width + x;
                if (_water[i]) continue;
                sum += sub.Fertility[i];
                count++;
            }
        return _yields[(c, radiusCells)] = count == 0 ? 0 : sum / count / Spec.Rules.Subsoil!.ReferenceFertility;
    }

    /// <summary>A rocha a <paramref name="depthM"/> metros de profundidade (nenhuma dentro do solo ou sem subsolo).</summary>
    public RockKind RockAt(CellCoord c, double depthM)
    {
        int i = IndexOf(c);
        if (_subsoil is not { } sub || i < 0 || depthM < sub.SoilDepthM[i]) return RockKind.None;
        return RockOf(Spec, Spec.Rules.Subsoil!, _fold[i], _along[i], _reliefM, _height[i] - depthM, sub.Granite[i]);
    }

    /// <summary>O veio da célula: o minério, a profundidade do topo e as unidades que guarda; nulo sem veio.</summary>
    public (OreRule Ore, double DepthM, int Units)? VeinAt(CellCoord c)
    {
        int i = IndexOf(c);
        if (_subsoil is not { } sub || i < 0 || sub.Ore[i] == 0) return null;
        return (Spec.Rules.Subsoil!.Ores[sub.Ore[i] - 1], sub.OreDepthM[i], sub.OreUnits[i]);
    }

    /// <summary>O veio aflora: está à vista de quem passa.</summary>
    public bool Outcrops(CellCoord c) => VeinAt(c) is { DepthM: <= OutcropDepthM } && !IsWater(c);

    /// <summary>A pedra está à flor da terra: solo raso demais para cobrir a rocha.</summary>
    public bool HasBareRock(CellCoord c) => _subsoil is { } sub && IndexOf(c) is >= 0 and var i && !_water[i] && sub.SoilDepthM[i] < BareSoilM;

    /// <summary>Solo mais raso que isto deixa a rocha à mostra (m).</summary>
    public const double BareSoilM = 0.35;

    /// <summary>Quanto a célula está perto da falha do pé da serra (0 a 1).</summary>
    public double FaultProximity(CellCoord c) => Spec.Rules.Subsoil is { } rules ? SubsoilGenerator.FaultProximity(rules, _fields, IndexOf(c)) : 0;

    /// <summary>0 no fundo do vale, 1 na crista da dobra.</summary>
    public double Fold(CellCoord c) => _fold[IndexOf(c)];

    /// <summary>Há gruta embaixo da célula: o piso e o teto em metros de altura (o mesmo zero de <see cref="HeightM"/>); nulo sem gruta.</summary>
    public (double FloorM, double CeilingM)? CaveAt(CellCoord c)
    {
        int i = IndexOf(c);
        if (_subsoil is not { } sub || i < 0 || !sub.Cave[i]) return null;
        double floor = SubsoilGenerator.CaveFloorM + Spec.Rules.ValleyGradient * _along[i];
        return (floor, floor + SubsoilGenerator.CaveHeightM);
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<(CellCoord, int), double> _yields = new(); // por lavoura: a terra não muda
    private Cave[]? _caves;
    private CellCoord[]? _mouths;
    private Dictionary<CellCoord, (Cave Cave, int Bed)>? _beds;

    /// <summary>A altura do vão da gruta (m).</summary>
    public const double CaveHeightM = SubsoilGenerator.CaveHeightM;

    /// <summary>As bocas de gruta, uma por galeria ligada: a célula da gruta com o teto mais fino (onde a encosta a corta), por linha e
    /// coluna. Galeria de menos de quatro células não tem boca que se note.</summary>
    public IReadOnlyList<CellCoord> CaveMouths => _mouths ??= [.. FindMouths()];

    /// <summary>As grutas com boca, na ordem de <see cref="CaveMouths"/>, com os lugares de dormir de cada uma.</summary>
    public Cave[] Caves => _caves ??= CaveMouths.Select(m => Cave.Of(this, m)).ToArray();

    /// <summary>A gruta de que a célula é lugar de dormir, e qual; nulo se não é.</summary>
    public (Cave Cave, int Bed)? BedAt(CellCoord c)
    {
        if (_subsoil is null) return null;
        if (_beds is null)
        {
            var beds = new Dictionary<CellCoord, (Cave, int)>();
            foreach (var cave in Caves)
                for (int i = 0; i < cave.Beds.Length; i++) beds[cave.Beds[i]] = (cave, i);
            _beds = beds;
        }
        return _beds.TryGetValue(c, out var found) ? found : null;
    }

    private List<CellCoord> FindMouths()
    {
        var found = new List<CellCoord>();
        if (_subsoil is not { } sub) return found;
        var seen = new bool[sub.Cave.Length];
        var stack = new Stack<int>();
        for (int start = 0; start < seen.Length; start++)
        {
            if (!sub.Cave[start] || seen[start]) continue;
            int size = 0, mouth = -1;
            double thinnest = double.MaxValue;
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int c = stack.Pop(), x = c % Width, y = c / Width;
                size++;
                double roof = _height[c] - Spec.Rules.ValleyGradient * _along[c];
                if (roof < thinnest || (roof == thinnest && c < mouth)) { thinnest = roof; mouth = c; }
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= Width || ny >= Height) continue;
                    int j = ny * Width + nx;
                    if (!sub.Cave[j] || seen[j]) continue;
                    seen[j] = true;
                    stack.Push(j);
                }
            }
            if (size >= 4 && thinnest < SubsoilGenerator.CaveFloorM + SubsoilGenerator.CaveHeightM + 2.5) found.Add(new CellCoord(mouth % Width, mouth / Width));
        }
        found.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
        return found;
    }

    /// <summary>A coluna da célula da superfície até <paramref name="maxDepthM"/>, em camadas contíguas.</summary>
    public IReadOnlyList<GroundLayer> Column(CellCoord c, double maxDepthM = 30)
    {
        var layers = new List<GroundLayer>();
        int i = IndexOf(c);
        if (_subsoil is not { } sub || i < 0) return layers;
        double soil = sub.SoilDepthM[i];
        if (soil > 0) layers.Add(new GroundLayer("soil", RockKind.None, 0, 0, soil));
        var vein = VeinAt(c);
        double oreTop = vein is { } v ? Math.Max(soil, v.DepthM) : double.MaxValue, oreBottom = oreTop + VeinThicknessM;
        var cave = CaveAt(c);
        double caveTop = cave is { } k ? _height[i] - k.CeilingM : double.MaxValue, caveBottom = cave is { } g ? _height[i] - g.FloorM : double.MaxValue;
        const double step = 0.25;
        for (double d = soil; d < maxDepthM; d += step)
        {
            double mid = d + step / 2;
            var rock = RockAt(c, mid);
            var next = mid >= caveTop && mid < caveBottom ? new GroundLayer("cave", RockKind.None, 0, d, d + step)
                : mid >= oreTop && mid < oreBottom ? new GroundLayer("ore", rock, vein!.Value.Ore.ResourceId, d, d + step)
                : new GroundLayer("rock", rock, 0, d, d + step);
            if (layers.Count > 0 && layers[^1] is var last && last.Kind == next.Kind && last.Rock == next.Rock && last.ResourceId == next.ResourceId)
                layers[^1] = last with { BottomM = next.BottomM };
            else layers.Add(next);
        }
        return layers;
    }

    /// <summary>Espessura do veio na coluna (m): a altura de uma frente de lavra.</summary>
    public const double VeinThicknessM = 2.0;

    /// <summary>O terraço da vila é drenado: para a cobertura conta como lençol fundo, nunca como brejo (m).</summary>
    private const double DryTerraceM = 10;

    /// <summary>A cobertura (terreno e bioma) da célula pela primeira regra que a aceita.</summary>
    public CoverRule CoverOf(CellCoord c) => Spec.Rules.Covers[CoverIndexOf(c)];

    internal int CoverIndexOf(CellCoord c)
    {
        int i = IndexOf(c);
        double temperature = MeanTemperatureC(c);
        var covers = Spec.Rules.Covers;
        for (int k = 0; k < covers.Count; k++)
            if (covers[k].Accepts(_slope[i], _height[i], _moisture[i], temperature, _terrace[i] ? DryTerraceM : _waterTable[i],
                _fields.SeaDistanceM?[i] ?? double.PositiveInfinity)) return k;
        return covers.Count - 1;
    }

    /// <summary>A posição na pilha de camadas (m) do ponto à altura <paramref name="z"/>: a dobra ergue as camadas junto com a serra.</summary>
    internal static double Stratum(ReliefSpec spec, SubsoilRules rules, double fold, double along, double reliefM, double z) =>
        z - 0.55 * reliefM * fold - 0.05 * along + 1000 * rules.LayerThicknessM;

    /// <summary>A rocha no ponto: granito no miolo da serra; fora dele, a pilha de camadas da família do lugar.</summary>
    internal static RockKind RockOf(ReliefSpec spec, SubsoilRules rules, double fold, double along, double reliefM, double z, bool granite)
    {
        if (granite) return RockKind.Granite;
        long layer = (long)Math.Floor(Stratum(spec, rules, fold, along, reliefM, z) / rules.LayerThicknessM);
        int phase = (int)(((layer % 6) + 6) % 6);
        return spec.Site.Rock switch
        {
            RockType.Igneous => spec.Site.Volcanic || phase % 2 == 0 ? RockKind.Basalt : RockKind.Granite,
            RockType.Metamorphic => phase switch { 0 or 3 => RockKind.Slate, 5 => RockKind.Limestone, _ => RockKind.Gneiss },
            _ => (phase % 3) switch { 0 => RockKind.Limestone, 1 => RockKind.Shale, _ => RockKind.Sandstone },
        };
    }

    private double SlopeAt(int i)
    {
        int x = i % Width, y = i / Width;
        int l = x > 0 ? i - 1 : i, r = x + 1 < Width ? i + 1 : i, u = y > 0 ? i - Width : i, d = y + 1 < Height ? i + Width : i;
        double sx = r == l ? 0 : (_height[r] - _height[l]) / ((r - l) * WorldScale.CellMeters);
        double sy = d == u ? 0 : (_height[d] - _height[u]) / ((d - u) / Width * WorldScale.CellMeters);
        return Math.Sqrt(sx * sx + sy * sy);
    }

    /// <summary>Hash FNV-1a de tudo o que o mapa guarda por célula (determinismo).</summary>
    public ulong ContentHash()
    {
        ulong h = 14695981039346656037UL;
        void Mix(ulong v) { for (int b = 0; b < 8; b++) { h ^= (v >> (8 * b)) & 0xFF; h *= 1099511628211UL; } }
        for (int i = 0; i < _height.Length; i++)
        {
            Mix(((ulong)(uint)BitConverter.SingleToInt32Bits(_height[i]) << 32) | (uint)BitConverter.SingleToInt32Bits(_moisture[i]));
            Mix((ulong)_receiver[i] << 1 | (_water[i] ? 1UL : 0));
            if (_subsoil is not { } s) continue;
            Mix(((ulong)(uint)BitConverter.SingleToInt32Bits(s.SoilDepthM[i]) << 32) | (uint)BitConverter.SingleToInt32Bits(s.OreDepthM[i]));
            Mix(((ulong)s.Ore[i] << 40) | ((ulong)(uint)s.OreUnits[i] << 2) | (s.Cave[i] ? 1UL : 0) | (s.Granite[i] ? 2UL : 0));
        }
        return h;
    }
}
