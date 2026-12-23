using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Invention;

/// <summary>Como se mede o quanto dois designs diferem.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<NoveltyMeasure>))]
public enum NoveltyMeasure : byte
{
    /// <summary>O quanto as partes diferem em tipo e medida, em média (‰: 0 = igual, 1000 = nada em comum).</summary>
    Distance = 0,

    /// <summary>Quantas partes um tem e o outro não, sem olhar medida.</summary>
    Parts = 1,
}

/// <summary>#61, dado de cenário (bloco opcional <c>Novelty</c>): quando um design é outra invenção e quando é variação de uma que já existe
/// para a mesma função. Uma regra só para toda função. Sem o bloco todo design é uma coisa nova, como antes.</summary>
public sealed record NoveltyRules
{
    public bool Enabled { get; init; } = true;

    public NoveltyMeasure Measure { get; init; } = NoveltyMeasure.Distance;

    /// <summary>A partir desta distância (‰) é outra invenção (com <see cref="NoveltyMeasure.Distance"/>).</summary>
    public int MinDistancePm { get; init; } = 300;

    /// <summary>A partir deste número de partes diferentes é outra invenção (com <see cref="NoveltyMeasure.Parts"/>).</summary>
    public int MinParts { get; init; } = 2;

    /// <summary>O primeiro campo fora do limite (nulo = válido).</summary>
    public string? Validate()
    {
        if (!Enum.IsDefined(Measure)) return $"{nameof(Measure)}: Distance ou Parts";
        if (MinDistancePm is < 1 or > 1000) return $"{nameof(MinDistancePm)}: de 1 a 1000";
        if (MinParts is < 1 or > Design.MaxParts) return $"{nameof(MinParts)}: de 1 a {Design.MaxParts}";
        return null;
    }

    public int Threshold => Measure == NoveltyMeasure.Parts ? MinParts : MinDistancePm;

    /// <summary>O quanto dois designs diferem, na medida escolhida. Simétrica; zero para partes iguais em qualquer ordem.</summary>
    public int Between(IReadOnlyList<DesignPart> a, IReadOnlyList<DesignPart> b)
    {
        var left = Ordered(a);
        var right = Ordered(b);
        int i = 0, j = 0, onlyLeft = 0, onlyRight = 0, matched = 0;
        long pairs = 0;
        while (i < left.Count && j < right.Count)
        {
            int order = Kind(left[i]).CompareTo(Kind(right[j]));
            if (order < 0) { i++; onlyLeft++; }
            else if (order > 0) { j++; onlyRight++; }
            else { pairs += SizeGapPm(left[i++], right[j++]); matched++; }
        }
        onlyLeft += left.Count - i;
        onlyRight += right.Count - j;
        int different = Math.Max(onlyLeft, onlyRight); // trocar uma parte conta uma vez, como pôr ou tirar
        if (Measure == NoveltyMeasure.Parts) return different;
        return matched + different == 0 ? 0 : (int)((pairs + 1000L * different) / (matched + different));
    }

    /// <summary>O tipo da parte: forma, maciça ou oca, de que é feita, com que se reveste e como se prende.</summary>
    private static long Kind(DesignPart p) =>
        ((((long)p.Shape * 2 + (p.IsHollow ? 1 : 0)) * 8 + (long)p.Joint) << 32) + ((long)(ushort)p.Material << 16) + (ushort)p.Coating;

    private static List<DesignPart> Ordered(IReadOnlyList<DesignPart> parts) =>
        [.. parts.OrderBy(Kind).ThenBy(p => p.LengthMm).ThenBy(p => p.WidthMm).ThenBy(p => p.HeightMm)];

    private static int SizeGapPm(DesignPart a, DesignPart b)
    {
        int gap = Math.Abs(a.LengthMm - b.LengthMm) + Math.Abs(a.WidthMm - b.WidthMm) + Math.Abs(a.HeightMm - b.HeightMm) + Math.Abs(a.WallMm - b.WallMm);
        int size = Math.Max(a.LengthMm, b.LengthMm) + Math.Max(a.WidthMm, b.WidthMm) + Math.Max(a.HeightMm, b.HeightMm) + Math.Max(a.WallMm, b.WallMm);
        return size == 0 ? 0 : (int)(1000L * gap / size);
    }
}

/// <summary>Um design que é variação de outro: <paramref name="RootId"/> é a primeira invenção da linhagem (nunca outra variação) e
/// <paramref name="Difference"/> o quanto difere da mais parecida, na medida do cenário.</summary>
public readonly record struct DesignVariation(int DesignId, int RootId, int Difference);
