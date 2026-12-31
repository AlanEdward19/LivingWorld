using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Geography.Relief;

/// <summary>#1427: o mar do mapa local como dado do cenário (bloco opcional <c>Relief.Sea</c>; ausente = nenhum mar, byte a byte). O vale da
/// vila desce até ele: onde o vale chega é praia; onde a serra chega é costão. Medidas em metros.</summary>
public sealed record SeaRules
{
    /// <summary>Da primeira vila à linha da água, vale abaixo.</summary>
    public double DistanceM { get; init; } = 100;

    /// <summary>Quanto o nível do mar fica abaixo do terraço da vila.</summary>
    public double LevelBelowVillageM { get; init; } = 6;

    /// <summary>Quanto a linha da costa avança e recua (enseadas e pontas).</summary>
    public double WiggleM { get; init; } = 18;

    /// <summary>Declive da areia e do fundo raso (m por m): praia de areia média tem de 1:30 a 1:10.</summary>
    public double BeachSlope { get; init; } = 0.07;

    /// <summary>Largura da faixa em que o vale vira praia.</summary>
    public double BeachWidthM { get; init; } = 24;

    /// <summary>A terra que chega à costa mais alta que isto cai em costão, sem praia.</summary>
    public double CliffHeightM { get; init; } = 9;

    /// <summary>A parte mais funda dentro do mapa.</summary>
    public double MaxDepthM { get; init; } = 9;

    /// <summary>Ilhas: quanto para fora da costa, quanto para o lado (ao longo dela), o raio e a altura.</summary>
    public IReadOnlyList<IsletRule> Islets { get; init; } = [];

    public static string? Validate(SeaRules r)
    {
        foreach (var (name, v, lo, hi) in new[]
                 {
                     ("DistanceM", r.DistanceM, 5.0, 20_000.0), ("LevelBelowVillageM", r.LevelBelowVillageM, 1, 500), ("WiggleM", r.WiggleM, 0, 2000),
                     ("BeachSlope", r.BeachSlope, 0.005, 1), ("BeachWidthM", r.BeachWidthM, 1, 1000), ("CliffHeightM", r.CliffHeightM, 1, 500), ("MaxDepthM", r.MaxDepthM, 0.5, 500),
                 })
            if (!(v >= lo && v <= hi)) return $"{name}: fora de [{lo}, {hi}]";
        if (r.Islets is not { Count: <= 16 }) return "Islets: até 16 ilhas";
        for (int i = 0; i < r.Islets.Count; i++)
        {
            var o = r.Islets[i];
            if (!double.IsFinite(o.AlongM) || !double.IsFinite(o.OffshoreM)) return $"Islets[{i}]: AlongM e OffshoreM devem ser números";
            if (!(o.RadiusM is >= 2 and <= 2000)) return $"Islets[{i}].RadiusM: fora de [2, 2000]";
            if (!(o.HeightM is >= 0.5 and <= 500)) return $"Islets[{i}].HeightM: fora de [0.5, 500]";
        }
        return null;
    }
}

/// <summary>#1427: uma ilha do mar do mapa.</summary>
public sealed record IsletRule
{
    public double AlongM { get; init; }
    public double OffshoreM { get; init; } = 40;
    public double RadiusM { get; init; } = 12;
    public double HeightM { get; init; } = 5;
}

/// <summary>#1427: a conta do mar sobre as alturas do vale: a praia, o costão, o fundo que desce e as ilhas.</summary>
internal static class SeaShaper
{
    /// <summary>O costão cede em pelo menos esta faixa (m): a encosta não acaba num degrau de uma célula só.</summary>
    private const double CliffWidthM = 3;

    /// <summary>A altura do ponto com o mar. <paramref name="offshore"/>: metros da linha da costa para fora (negativo em terra);
    /// <paramref name="along"/>: metros ao longo dela, a partir do vale da vila.</summary>
    public static double Shape(SeaRules sea, double level, double height, double offshore, double along, double rough)
    {
        double high = ReliefGenerator.SmoothStep((height - level - 2.5) / sea.CliffHeightM); // 0 = o vale chega em praia, 1 = a serra em costão
        double shaped;
        if (offshore <= 0)
        {
            double wide = sea.BeachWidthM + (CliffWidthM - sea.BeachWidthM) * high, back = -offshore;
            double shore = level + 0.05 + back * sea.BeachSlope * (1 + 6 * high);
            shaped = shore + (height - shore) * ReliefGenerator.SmoothStep(back / wide);
        }
        else
        {
            double fall = offshore * sea.BeachSlope * (1 + 4 * high) + 0.25;
            double depth = sea.MaxDepthM * (1 - DeterministicMath.Exp(-fall / sea.MaxDepthM * 1.4));
            shaped = level - depth * (1 + 0.18 * rough) + high * Math.Max(0, 3.4 * rough - 1.1) * DeterministicMath.Exp(-offshore / 9); // pedras soltas ao pé do costão
        }
        foreach (var isle in sea.Islets)
        {
            double dx = along - isle.AlongM, dy = offshore - isle.OffshoreM, d = Math.Sqrt(dx * dx + dy * dy) * (1 + 0.35 * rough);
            double rise = 1 - d / isle.RadiusM;
            if (rise > -0.8) shaped = Math.Max(shaped, level + isle.HeightM * (rise > 0 ? ReliefGenerator.SmoothStep(Math.Min(1, rise * 1.6)) : rise * 2));
        }
        return shaped;
    }

    /// <summary>A distância (m) de cada célula seca à água do mar mais perto; 0 no mar. Duas passadas de vizinho a vizinho (erro até 8%).</summary>
    public static double[] Distances(bool[] sea, int w, int h)
    {
        const double cell = WorldScale.CellMeters, diagonal = cell * 1.4142135623730951;
        var d = new double[sea.Length];
        for (int i = 0; i < d.Length; i++) d[i] = sea[i] ? 0 : double.PositiveInfinity;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) Near(x, y, -1);
        for (int y = h - 1; y >= 0; y--)
            for (int x = w - 1; x >= 0; x--) Near(x, y, 1);
        return d;

        void Near(int x, int y, int way)
        {
            int i = y * w + x;
            Take(i, x + way, y, cell);
            Take(i, x - 1, y + way, diagonal);
            Take(i, x, y + way, cell);
            Take(i, x + 1, y + way, diagonal);
        }

        void Take(int i, int x, int y, double step)
        {
            if (x >= 0 && y >= 0 && x < w && y < h) d[i] = Math.Min(d[i], d[y * w + x] + step);
        }
    }
}
