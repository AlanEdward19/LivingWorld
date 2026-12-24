using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Invention;

/// <summary>Busca local no espaço de composição (ADR-0045): parte do que a pessoa conhece (o protótipo que falhou, os designs que
/// sabe, a peça natural dos materiais que viu boiar) e aplica operadores genéricos (mudar medida, duplicar ao lado, escavar,
/// revestir, trocar material, acrescentar parte chata, juntar dois designs, tirar parte, trocar junção, trocar primitiva, pôr tampa). A falha
/// anterior puxa os operadores que a corrigiriam. Nenhum design pronto: toda parte nasce de um material ou de outra parte.</summary>
internal static class DesignSearch
{
    private enum Op { Scale, Duplicate, Hollow, Seal, SwapMaterial, AddFlat, Recombine, Remove, Joint, Reshape, Support, Brace }

    // AD-153: "pôr algo por baixo" só entra na busca de quem precisa levar por terra; a travessia e o recipiente sem isso seguem iguais
    private static readonly Op[] All = Enum.GetValues<Op>().Where(o => o is not (Op.Support or Op.Brace)).ToArray();
    private static readonly Op[] Ground = Enum.GetValues<Op>().Where(o => o != Op.Brace).ToArray();
    // #178: "atravessar uma vara" só entra na busca de quem quer erguer algo no ar
    private static readonly Op[] Aloft = Enum.GetValues<Op>().Where(o => o != Op.Support).ToArray();

    /// <summary>Peça natural de um material: o tronco, o feixe, a lâmina, o bloco, do tamanho que a natureza dá.</summary>
    internal static DesignPart NaturalPiece(MaterialSpec m)
    {
        short length = (short)m.MaxPieceMm, thick = (short)m.MaxThicknessMm;
        return m.NaturalShape switch
        {
            PartShape.Box => new DesignPart(PartShape.Box, length, (short)Math.Max(thick, m.MaxPieceMm / 2), thick, 0, (short)m.Id, 0, JointKind.Fixed, -1, 0, 0, 0),
            PartShape.Sphere => new DesignPart(PartShape.Sphere, thick, thick, thick, 0, (short)m.Id, 0, JointKind.Fixed, -1, 0, 0, 0),
            _ => new DesignPart(m.NaturalShape, length, thick, thick, 0, (short)m.Id, 0, JointKind.Fixed, -1, 0, 0, 0),
        };
    }

    /// <summary>Uma variante: a semente com 1 a 3 operadores sorteados (pesados pela última falha).</summary>
    /// <paramref name="ground"/> (AD-153): a busca também põe peças por baixo (apoio, patim, rolo, roda) para levar por terra.
    /// <paramref name="air"/> (#178): a busca também atravessa varas finas numa lâmina, para ela não dobrar no vento.
    internal static List<DesignPart> Variant(
        IReadOnlyList<DesignPart> seed, IReadOnlyList<IReadOnlyList<DesignPart>> known, IReadOnlyList<MaterialSpec> usable,
        FailureMode lastFailure, WorldRng rng, bool ground = false, bool cover = false, bool air = false)
    {
        var parts = seed.ToList();
        if (cover && rng.NextDouble() < 0.5) Cover(parts, usable, rng); // #176: quem perdeu o que derrama ou estraga pensa em fechar a boca
        int ops = 1 + (int)(rng.NextDouble() * 3);
        for (int k = 0; k < ops; k++) Apply(parts, Pick(lastFailure, rng, ground, air), known, usable, rng);
        return parts;
    }

    /// <summary>A peça feita de verdade: cada medida com o erro de quem fabrica (‰), arredondada a 10 mm.</summary>
    internal static List<DesignPart> AsBuilt(IReadOnlyList<DesignPart> parts, IReadOnlyList<MaterialSpec> materials, int noisePm, WorldRng rng)
    {
        var built = new List<DesignPart>(parts.Count);
        foreach (var p in parts)
        {
            short Jitter(short v, int min) => (short)Math.Clamp(Round10(v * (1000 + (int)((rng.NextDouble() * 2 - 1) * noisePm)) / 1000), min, short.MaxValue);
            var wall = p.WallMm == 0 ? (short)0 : (short)Math.Max(1, (int)(p.WallMm * (1000 + (rng.NextDouble() * 2 - 1) * noisePm) / 1000));
            var made = p with { LengthMm = Jitter(p.LengthMm, 10), WidthMm = Jitter(p.WidthMm, 1), HeightMm = Jitter(p.HeightMm, 1), WallMm = wall };
            built.Add(Find(materials, p.Material) is { } m ? FitTo(made, m) : made); // a peça não sai maior que a natureza dá
        }
        return built;
    }

    private static Op Pick(FailureMode failure, WorldRng rng, bool ground = false, bool air = false)
    {
        var all = air ? Aloft : ground ? Ground : All;
        Op[] favored = air
            ? failure switch
            {
                FailureMode.TooHeavy => [Op.Scale, Op.SwapMaterial, Op.Remove, Op.Brace],
                FailureMode.TooSmall => [Op.Scale, Op.Duplicate, Op.Brace],
                _ => [Op.Brace, Op.Brace, Op.Scale, Op.Joint],
            }
            : ground && failure is FailureMode.TooHeavy or FailureMode.TooSmall or FailureMode.None
            ? [Op.Support, Op.Scale, Op.Joint, Op.Reshape, Op.Duplicate] // AD-153: puxar pesa demais ou não cabe: por baixo, maior, eixo
            : failure switch
            {
                FailureMode.Sinks => [Op.Scale, Op.Duplicate, Op.Hollow, Op.Seal, Op.SwapMaterial],
                FailureMode.Capsizes => [Op.Duplicate, Op.Recombine, Op.Scale, Op.AddFlat],
                FailureMode.Breaks => [Op.Scale, Op.Joint, Op.SwapMaterial, Op.Duplicate],
                FailureMode.TooSlow => [Op.AddFlat, Op.Reshape, Op.Remove, Op.Scale],
                FailureMode.TooHeavy => [Op.Scale, Op.SwapMaterial, Op.Remove, Op.Hollow], // AD-147: pesa demais para levar
                FailureMode.TooSmall => [Op.Scale, Op.Hollow, Op.Duplicate],
                _ => all,
            };
        return rng.NextDouble() < 0.7 ? favored[(int)(rng.NextDouble() * favored.Length)] : all[(int)(rng.NextDouble() * all.Length)];
    }

    private static void Apply(List<DesignPart> parts, Op op, IReadOnlyList<IReadOnlyList<DesignPart>> known, IReadOnlyList<MaterialSpec> usable, WorldRng rng)
    {
        int i = (int)(rng.NextDouble() * parts.Count);
        var p = parts[i];
        var m = Find(usable, p.Material);
        switch (op)
        {
            case Op.Scale:
                {
                    double factor = 0.6 + rng.NextDouble();
                    int axis = (int)(rng.NextDouble() * 3);
                    parts[i] = axis switch
                    {
                        0 => p with { LengthMm = Scale(p.LengthMm, factor) },
                        1 => p with { WidthMm = Scale(p.WidthMm, factor) },
                        _ => p with { HeightMm = Scale(p.HeightMm, factor) },
                    };
                    break;
                }
            case Op.Duplicate when parts.Count < Design.MaxParts:
                {
                    int side = rng.NextDouble() < 0.5 ? 1 : -1;
                    int edge = parts.Max(q => side * q.OffsetYMm + q.SpanY / 2);
                    var joint = rng.NextDouble() < 0.6 ? JointKind.Flexible : JointKind.Fixed;
                    parts.Add(p with { Parent = (sbyte)i, Joint = joint, OffsetYMm = Clamp16(side * (edge + p.SpanY / 2)) });
                    break;
                }
            case Op.Hollow when m is not null:
                {
                    int span = Math.Min(p.SpanY, p.SpanZ);
                    int wall = p.IsHollow ? Scale(p.WallMm, 0.6 + rng.NextDouble()) : Math.Max(m.MinWallMm, span / (4 + (int)(rng.NextDouble() * 8)));
                    parts[i] = p with { WallMm = (short)Math.Clamp(wall, 0, Math.Max(0, span / 2 - 1)) };
                    break;
                }
            case Op.Seal:
                {
                    var sealers = usable.Where(s => s.CoatingOnly || (s.Formable && s.ImpermeabilityPm >= 600)).ToList();
                    parts[i] = p.Coating != 0 || sealers.Count == 0
                        ? p with { Coating = 0 }
                        : p with { Coating = (short)sealers[(int)(rng.NextDouble() * sealers.Count)].Id };
                    break;
                }
            case Op.SwapMaterial:
                {
                    var structural = usable.Where(s => !s.CoatingOnly && s.Id != p.Material).ToList();
                    if (structural.Count == 0) break;
                    var to = structural[(int)(rng.NextDouble() * structural.Count)];
                    parts[i] = FitTo(p with { Material = (short)to.Id }, to);
                    break;
                }
            case Op.AddFlat when parts.Count < Design.MaxParts:
                {
                    var structural = usable.Where(s => !s.CoatingOnly).ToList();
                    if (structural.Count == 0) break;
                    var mat = structural[(int)(rng.NextDouble() * structural.Count)];
                    short thick = (short)Math.Max(mat.MinWallMm, Math.Min(mat.MaxThicknessMm, Math.Max(1, p.SpanY / 8)));
                    short length = (short)Math.Clamp(p.LengthMm / (2 + (int)(rng.NextDouble() * 3)), 10, mat.MaxPieceMm);
                    short width = (short)Math.Clamp(Math.Max(thick * 8, p.SpanY / 2), thick, Math.Max(thick, Math.Min(mat.MaxPieceMm, (int)length)));
                    // a lâmina se prende pregada, por dobradiça ou amarrada (AD-149: a amarra faltava, e nenhuma tira nascia)
                    double pick = rng.NextDouble();
                    var joint = pick < 1 / 3.0 ? JointKind.Hinge : pick < 2 / 3.0 ? JointKind.Fixed : JointKind.Flexible;
                    parts.Add(new DesignPart(PartShape.Box, length, width, thick, 0, (short)mat.Id, 0, joint, (sbyte)i,
                        p.OffsetXMm, Clamp16(p.OffsetYMm + (rng.NextDouble() < 0.5 ? 1 : -1) * (p.SpanY / 2 + width / 2)), Clamp16(p.Top)));
                    break;
                }
            case Op.Recombine when known.Count > 0:
                {
                    var other = known[(int)(rng.NextDouble() * known.Count)];
                    int baseIndex = parts.Count;
                    int shift = parts.Max(q => q.OffsetYMm + q.SpanY / 2) + other.Max(q => q.SpanY / 2 - q.OffsetYMm);
                    for (int k = 0; k < other.Count && parts.Count < Design.MaxParts; k++)
                    {
                        var q = other[k];
                        parts.Add(q with
                        {
                            Parent = (sbyte)(k == 0 ? 0 : baseIndex + q.Parent),
                            Joint = k == 0 ? JointKind.Flexible : q.Joint,
                            OffsetYMm = Clamp16(q.OffsetYMm + shift),
                        });
                    }
                    break;
                }
            case Op.Remove when parts.Count > 1 && i > 0:
                {
                    parts.RemoveAt(i);
                    for (int k = 1; k < parts.Count; k++)
                    {
                        var q = parts[k];
                        int parent = q.Parent == i ? Math.Max(0, i - 1) : q.Parent > i ? q.Parent - 1 : q.Parent;
                        parts[k] = q with { Parent = (sbyte)Math.Min(parent, k - 1) };
                    }
                    break;
                }
            case Op.Joint when i > 0:
                parts[i] = p with { Joint = (JointKind)(int)(rng.NextDouble() * 5) };
                break;
            case Op.Support when parts.Count < Design.MaxParts:
                Support(parts, i, usable, rng);
                break;
            case Op.Brace when parts.Count < Design.MaxParts:
                Brace(parts, i, usable, rng);
                break;
            case Op.Reshape:
                {
                    var shape = (PartShape)(int)(rng.NextDouble() * 4);
                    parts[i] = shape == PartShape.Sphere ? p with { Shape = shape, LengthMm = (short)p.SpanY } : p with { Shape = shape };
                    break;
                }
        }
    }

    /// <summary>Põe por baixo da parte uma peça (ou um par simétrico) de um material conhecido: redonda (cilindro deitado ao longo de
    /// X, ou esfera) ou esguia (caixa comprida), presa por eixo, fixa, amarrada ou em corrediça (AD-153). Nenhuma roda escrita: a peça
    /// redonda com eixo só rola porque a sonda de terra assim mede.</summary>
    private static void Support(List<DesignPart> parts, int i, IReadOnlyList<MaterialSpec> usable, WorldRng rng)
    {
        var p = parts[i];
        var structural = usable.Where(s => !s.CoatingOnly).ToList();
        if (structural.Count == 0) return;
        var mat = structural[(int)(rng.NextDouble() * structural.Count)];
        double kind = rng.NextDouble();
        bool pair = rng.NextDouble() < 0.6 && parts.Count + 2 <= Design.MaxParts;
        DesignPart under;
        if (kind < 0.5)
        {
            bool round = kind < 0.45;
            short d = (short)Within(Round10((int)(p.SpanY * (0.2 + 0.6 * rng.NextDouble()))), 20, mat.MaxThicknessMm);
            short length = (short)Within(Round10((int)(p.LengthMm * (0.05 + 0.95 * rng.NextDouble()))), 10, mat.MaxPieceMm);
            var joint = rng.NextDouble() < 0.5 ? JointKind.Axle : (JointKind)(int)(rng.NextDouble() * 5);
            under = round
                ? new DesignPart(PartShape.Cylinder, length, d, d, 0, (short)mat.Id, 0, joint, (sbyte)i, p.OffsetXMm, p.OffsetYMm, 0)
                : new DesignPart(PartShape.Sphere, d, d, d, 0, (short)mat.Id, 0, joint, (sbyte)i, p.OffsetXMm, p.OffsetYMm, 0);
            if (pair) under = under with { OffsetXMm = Clamp16(p.OffsetXMm + p.LengthMm / 2 - under.LengthMm / 2) };
        }
        else
        {
            short height = (short)Within(Round10((int)(p.SpanY * (0.03 + 0.1 * rng.NextDouble()))), 10, mat.MaxThicknessMm);
            short width = (short)Within(Round10((int)(p.SpanY * (0.05 + 0.15 * rng.NextDouble()))), 10, mat.MaxThicknessMm);
            short length = (short)Within(p.LengthMm, 10, mat.MaxPieceMm);
            var joint = rng.NextDouble() < 0.5 ? JointKind.Fixed : (JointKind)(int)(rng.NextDouble() * 5);
            under = new DesignPart(PartShape.Box, length, width, height, 0, (short)mat.Id, 0, joint, (sbyte)i, p.OffsetXMm, p.OffsetYMm, 0);
            if (pair) under = under with { OffsetYMm = Clamp16(p.OffsetYMm + p.SpanY / 2 - width / 2) };
        }
        under = under with { OffsetZMm = Clamp16(p.OffsetZMm - under.SpanZ) };
        parts.Add(under);
        if (!pair) return;
        parts.Add(under.Shape == PartShape.Box
            ? under with { OffsetYMm = Clamp16(2 * p.OffsetYMm - under.OffsetYMm) }
            : under with { OffsetXMm = Clamp16(2 * p.OffsetXMm - under.OffsetXMm) });
    }

    /// <summary>#178: atravessa na parte uma vara fina de um material que não dobra, ao comprido ou de lado, ou as duas em cruz.</summary>
    private static void Brace(List<DesignPart> parts, int i, IReadOnlyList<MaterialSpec> usable, WorldRng rng)
    {
        var p = parts[i];
        var stiff = usable.Where(s => !s.CoatingOnly && !s.Formable).ToList();
        if (stiff.Count == 0) return;
        var mat = stiff[(int)(rng.NextDouble() * stiff.Count)];
        double slender = 0.004 + 0.026 * rng.NextDouble();
        bool cross = rng.NextDouble() < 0.6 && parts.Count + 2 <= Design.MaxParts, side = rng.NextDouble() < 0.5;
        var joint = rng.NextDouble() < 0.6 ? JointKind.Fixed : JointKind.Flexible;
        if (cross || !side) Add(p.LengthMm, alongY: false);
        if (cross || side) Add(p.SpanY, alongY: true);

        void Add(int span, bool alongY)
        {
            short length = (short)Math.Min(span, mat.MaxPieceMm);
            short thick = (short)Within((int)(length * slender), 5, mat.MaxThicknessMm);
            parts.Add(new DesignPart(PartShape.Box, alongY ? thick : length, alongY ? length : thick, thick, 0, (short)mat.Id, 0, joint, (sbyte)i,
                p.OffsetXMm, p.OffsetYMm, Clamp16(p.Top)));
        }
    }

    /// <summary>#176: põe uma peça chata de um material conhecido na boca de uma parte oca aberta em cima, presa por junção que abre.</summary>
    private static void Cover(List<DesignPart> parts, IReadOnlyList<MaterialSpec> usable, WorldRng rng)
    {
        if (parts.Count >= Design.MaxParts) return;
        int box = parts.FindIndex(p => p.IsHollow && p.Shape == PartShape.Box);
        var structural = usable.Where(s => !s.CoatingOnly).ToList();
        if (box < 0 || structural.Count == 0) return;
        var p = parts[box];
        var m = structural[(int)(rng.NextDouble() * structural.Count)];
        var joint = rng.NextDouble() switch { < 1 / 3.0 => JointKind.Hinge, < 2 / 3.0 => JointKind.Slider, _ => JointKind.Flexible };
        parts.Add(new DesignPart(PartShape.Box, (short)Math.Min(p.LengthMm, m.MaxPieceMm), (short)Math.Min(p.WidthMm, m.MaxPieceMm),
            (short)Math.Clamp(p.SpanY / 40, m.MinWallMm, m.MaxThicknessMm), 0, (short)m.Id, 0, joint, (sbyte)box, p.OffsetXMm, p.OffsetYMm, Clamp16(p.Top)));
    }

    /// <summary>Medidas cortadas ao que o novo material dá na natureza.</summary>
    private static DesignPart FitTo(DesignPart p, MaterialSpec m)
    {
        int crossLimit = p.IsHollow && m.Formable ? m.MaxPieceMm : m.MaxThicknessMm;
        short wall = p.IsHollow ? (short)Math.Clamp(p.WallMm, m.MinWallMm, m.MaxThicknessMm) : (short)0;
        return p with
        {
            LengthMm = (short)Math.Min(p.LengthMm, m.MaxPieceMm),
            WidthMm = (short)Math.Min(p.WidthMm, p.Shape == PartShape.Box && !p.IsHollow ? m.MaxPieceMm : crossLimit),
            HeightMm = (short)Math.Min(p.HeightMm, crossLimit),
            WallMm = wall,
        };
    }

    private static short Scale(short value, double factor) => (short)Math.Clamp(Round10((int)(value * factor)), 1, short.MaxValue);

    private static int Round10(int value) => value >= 20 ? (value + 5) / 10 * 10 : Math.Max(1, value);

    /// <summary>Entre o mínimo e o máximo que a natureza dá; se o material é mais fino que o mínimo, o máximo dele.</summary>
    private static int Within(int value, int min, int max) => Math.Clamp(value, Math.Min(min, max), max);

    private static short Clamp16(int value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);

    private static MaterialSpec? Find(IReadOnlyList<MaterialSpec> materials, int id)
    {
        foreach (var m in materials) if (m.Id == id) return m;
        return null;
    }
}
