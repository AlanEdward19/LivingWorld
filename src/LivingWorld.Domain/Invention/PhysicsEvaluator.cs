namespace LivingWorld.Domain.Invention;

/// <summary>Por que um design não cumpre a sonda: inválido (a natureza não dá a peça), afunda, vira, quebra ou não anda (travessia);
/// pesado demais para levar ou oco pequeno demais para guardar uma unidade de nada (conter e carregar, AD-147).</summary>
public enum FailureMode : byte
{
    None = 0, Invalid = 1, Sinks = 2, Capsizes = 3, Breaks = 4, TooSlow = 5, TooHeavy = 6, TooSmall = 7, NoEffect = 8, Poisons = 9,
    /// <summary>#187: não se ouve além da voz.</summary>
    Faint = 10
}

/// <summary>O que o avaliador mediu de um design com uma pessoa a bordo (volátil: recomputável do design).</summary>
public readonly record struct Performance(
    FailureMode Failure, long MassG, long PayloadG, int DraftMm, int MetacentricMm, int SpeedMmS, int BuildMinutes)
{
    public bool Works => Failure == FailureMode.None;
}

/// <summary>O que o avaliador mediu de um design como coisa que se leva consigo (AD-147, volátil): volume oco (ml), a parte dele
/// que segura líquido, massa própria, a carga que aguenta levar (g, limitada pela resistência e pelo que a pessoa carrega) e se
/// se prende ao corpo (tira de amarração: as mãos ficam livres).</summary>
public readonly record struct Containment(
    FailureMode Failure, long InnerMl, long WatertightMl, long MassG, long CapacityG, bool Worn, int BuildMinutes,
    long ClosedMl = 0)
{
    public bool Works => Failure == FailureMode.None;
}

/// <summary>Leis físicas simples em aritmética inteira (mm, g, mN; só + − × ÷, raiz e cúbica por busca binária de passos fixos),
/// iguais em toda CPU (AD-108). Nenhum artefato aqui: só massa, empuxo (Arquimedes), estabilidade (altura metacêntrica
/// KB + BM − KG), resistência (viga com carga no meio, M = P·L/8, contra módulo de seção × tensão admissível), arrasto
/// (pressão ½ρCdAv² + atrito de superfície) e propulsão humana (v³ = 2·P·η / (ρ·CdA)). Ordem fixa: partes na ordem do design.</summary>
public static partial class PhysicsEvaluator
{
    private const long Million = 1_000_000;

    public static Performance Evaluate(IReadOnlyList<DesignPart> parts, InventionRules rules, int riderKg) =>
        Evaluate(parts, rules, rules.Materials, riderKg);

    /// <summary><paramref name="materials"/> permite julgar com a crença (propriedades com erro) em vez da natureza.</summary>
    public static Performance Evaluate(IReadOnlyList<DesignPart> parts, InventionRules rules, IReadOnlyList<MaterialSpec> materials, int riderKg)
    {
        if (!IsBuildable(parts, materials)) return new Performance(FailureMode.Invalid, 0, 0, 0, 0, 0, 0);

        int n = parts.Count;
        var displace = new long[n];
        var mass = new long[n];
        var watertight = new bool[n];
        long structureG = 0;
        int buildMinutes = 0;
        int zMin = int.MaxValue, zMax = int.MinValue;
        for (int i = 0; i < n; i++)
        {
            var p = parts[i];
            var m = Find(materials, p.Material)!;
            var coat = p.Coating > 0 ? Find(materials, p.Coating) : null;
            long outer = OuterVolume(p);
            long cavity = p.IsHollow ? CavityVolume(p) : 0;
            long materialVol = outer - cavity;
            long coatVol = coat is null ? 0 : Surface(p) * rules.CoatingMm;
            long partG = materialVol * m.DensityKgM3 / Million + (coat is null ? 0 : coatVol * coat.DensityKgM3 / Million);
            watertight[i] = !p.IsHollow || m.ImpermeabilityPm >= rules.WatertightPm || (coat?.ImpermeabilityPm ?? 0) >= rules.WatertightPm;
            displace[i] = p.IsHollow && watertight[i] ? outer : materialVol + coatVol;
            mass[i] = partG;
            structureG += partG;
            buildMinutes += (int)Math.Min(int.MaxValue / 4, (materialVol * m.DensityKgM3 / Million) * (m.GatherMinutesPerKg + m.WorkMinutesPerKg) / 1000
                + cavity * m.DensityKgM3 / Million * m.WorkMinutesPerKg / 1000
                + (coat is null ? 0 : coatVol * coat.DensityKgM3 / Million * (coat.GatherMinutesPerKg + coat.WorkMinutesPerKg) / 1000)
                + (i == 0 ? 0 : rules.JointMinutes[(int)p.Joint]));
            zMin = Math.Min(zMin, p.OffsetZMm);
            zMax = Math.Max(zMax, p.Top);
        }

        long riderG = riderKg * 1000L;
        long totalG = structureG + riderG;
        long required = totalG * Million / rules.WaterDensityKgM3; // mm³ de água a deslocar
        int zLimit = zMax;
        for (int i = 0; i < n; i++)
            if (parts[i].IsHollow && watertight[i]) zLimit = Math.Min(zLimit, parts[i].Top - rules.MinFreeboardMm);
        long capacity = Submerged(parts, displace, zLimit);
        long payloadG = capacity * rules.WaterDensityKgM3 / Million - totalG;
        if (capacity < required || zLimit <= zMin) return new Performance(FailureMode.Sinks, structureG, payloadG, 0, 0, 0, buildMinutes);

        int lo = zMin, hi = zLimit;
        for (int step = 0; step < 20 && lo < hi; step++)
        {
            int mid = lo + (hi - lo) / 2;
            if (Submerged(parts, displace, mid) >= required) hi = mid; else lo = mid + 1;
        }
        int waterline = hi;

        int gm = MetacentricHeight(parts, displace, mass, watertight, rules, waterline, riderG, totalG, zMax);
        if (gm < rules.MinMetacentricHeightMm)
            return new Performance(FailureMode.Capsizes, structureG, payloadG, waterline - zMin, gm, 0, buildMinutes);

        if (!Strong(parts, materials, rules, riderG))
            return new Performance(FailureMode.Breaks, structureG, payloadG, waterline - zMin, gm, 0, buildMinutes);

        int speed = Speed(parts, materials, rules, waterline);
        var failure = speed < rules.MinUsefulPaceMmS ? FailureMode.TooSlow : FailureMode.None;
        return new Performance(failure, structureG, payloadG, waterline - zMin, gm, speed, buildMinutes);
    }

    public static Containment Contain(IReadOnlyList<DesignPart> parts, InventionRules rules) => Contain(parts, rules, rules.Materials);

    /// <summary>Sonda "conter e carregar" (AD-147), só inteiros: o oco das partes ocas é o volume que guarda (o de parede estanque,
    /// por material ou revestimento, segura líquido); a carga que aguenta é a maior massa de conteúdo (até o oco cheio d'água) que a
    /// mesma viga do avaliador sustenta com a carga no meio; a pessoa leva no máximo <see cref="InventionRules.FootCarryKg"/>, peça
    /// incluída. Parte chata e fina presa por junção flexível é tira: a coisa se prende ao corpo e as mãos ficam livres.
    /// <paramref name="materials"/> permite julgar com a crença.</summary>
    public static Containment Contain(IReadOnlyList<DesignPart> parts, InventionRules rules, IReadOnlyList<MaterialSpec> materials)
    {
        if (!IsBuildable(parts, materials)) return new Containment(FailureMode.Invalid, 0, 0, 0, 0, false, 0);
        long cavityMm3 = 0, tightMm3 = 0, massG = 0;
        int buildMinutes = 0;
        bool worn = false;
        long closedMm3 = 0; // #176: a parte estanque que tem tampa (ou boca estreita)
        bool Lid(int i) => rules.Cargo is not null && i > 0 && LidOf(parts, i, rules.Cargo.LidCoverPm) >= 0;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            var m = Find(materials, p.Material)!;
            var coat = p.Coating > 0 ? Find(materials, p.Coating) : null;
            long outer = OuterVolume(p);
            long cavity = p.IsHollow ? CavityVolume(p) : 0;
            long materialVol = outer - cavity;
            long coatVol = coat is null ? 0 : Surface(p) * rules.CoatingMm;
            massG += materialVol * m.DensityKgM3 / Million + (coat is null ? 0 : coatVol * coat.DensityKgM3 / Million);
            buildMinutes += (int)Math.Min(int.MaxValue / 4, (materialVol * m.DensityKgM3 / Million) * (m.GatherMinutesPerKg + m.WorkMinutesPerKg) / 1000
                + cavity * m.DensityKgM3 / Million * m.WorkMinutesPerKg / 1000
                + (coat is null ? 0 : coatVol * coat.DensityKgM3 / Million * (coat.GatherMinutesPerKg + coat.WorkMinutesPerKg) / 1000)
                + (i == 0 ? 0 : rules.JointMinutes[(int)p.Joint]));
            cavityMm3 += cavity;
            if (cavity > 0 && (m.ImpermeabilityPm >= rules.WatertightPm || (coat?.ImpermeabilityPm ?? 0) >= rules.WatertightPm))
            {
                tightMm3 += cavity;
                if (rules.Cargo is { } cargo && IsClosed(parts, i, cargo.LidCoverPm)) closedMm3 += cavity;
            }
            if (IsStrap(parts, i) && !Lid(i)) worn = true;
        }

        long innerMl = cavityMm3 / 1000, tightMl = tightMm3 / 1000;
        // a tira puxa, não faz viga: a resistência é a do corpo do recipiente (as partes que não são tira)
        var body = new List<DesignPart>(parts.Count);
        for (int i = 0; i < parts.Count; i++)
            if (!IsStrap(parts, i) && !Lid(i)) body.Add(parts[i]);
        long carryG = rules.FootCarryKg * 1000L;
        if (innerMl < rules.SmallestUnitMl()) return new Containment(FailureMode.TooSmall, innerMl, tightMl, massG, 0, worn, buildMinutes);
        if (massG >= carryG) return new Containment(FailureMode.TooHeavy, innerMl, tightMl, massG, 0, worn, buildMinutes);

        long fullG = Math.Min(innerMl * rules.WaterDensityKgM3 / 1000, carryG - massG);
        long lo = 0, hi = fullG;
        for (int step = 0; step < 24 && lo < hi; step++)
        {
            long mid = lo + (hi - lo + 1) / 2;
            if (Strong(body, materials, rules, mid)) lo = mid; else hi = mid - 1;
        }
        var failure = lo * 1000 < (long)rules.SmallestUnitMl() * rules.WaterDensityKgM3 ? FailureMode.Breaks : FailureMode.None;
        return new Containment(failure, innerMl, tightMl, massG, lo, worn, buildMinutes, closedMm3 / 1000);
    }

    /// <summary>#1155: a parte oca <paramref name="i"/> fecha o que está dentro dela? Com a tampa de costume: a resposta não depende do cenário.</summary>
    public static bool Closes(IReadOnlyList<DesignPart> parts, int i) => parts[i].IsHollow && IsClosed(parts, i, UsualLidCoverPm);

    private static readonly int UsualLidCoverPm = new CargoRules().LidCoverPm;

    /// <summary>#176: o oco da parte <paramref name="i"/> fica fechado? O redondo (cabaça, odre, ânfora) já nasce de boca estreita; a caixa
    /// é aberta em cima e só fecha com uma tampa.</summary>
    private static bool IsClosed(IReadOnlyList<DesignPart> parts, int i, int coverPm)
    {
        if (parts[i].Shape != PartShape.Box) return true;
        for (int j = 1; j < parts.Count; j++) if (LidOf(parts, j, coverPm) == i) return true;
        return false;
    }

    /// <summary>#176: a parte <paramref name="j"/> é tampa? Chata e maciça, pousada na boca de uma caixa oca, cobrindo ao menos
    /// <paramref name="coverPm"/> da abertura e presa por junção que abre (dobradiça, corrediça ou amarra). Devolve a caixa ou −1.</summary>
    private static int LidOf(IReadOnlyList<DesignPart> parts, int j, int coverPm)
    {
        var lid = parts[j];
        if (lid.Shape != PartShape.Box || lid.IsHollow || lid.Joint is not (JointKind.Hinge or JointKind.Slider or JointKind.Flexible)
            || lid.Parent < 0) return -1;
        var p = parts[lid.Parent];
        if (p.Shape != PartShape.Box || !p.IsHollow || Math.Abs(lid.OffsetZMm - p.Top) > Math.Max((int)p.WallMm, 10)) return -1;
        long length = p.LengthMm - 2 * p.WallMm, width = p.WidthMm - 2 * p.WallMm;
        long Overlap(int a, int sizeA, int b, long sizeB) =>
            Math.Max(0, Math.Min(a + sizeA / 2, b + sizeB / 2) - Math.Max(a - sizeA / 2, b - sizeB / 2));
        long covered = Overlap(lid.OffsetXMm, lid.LengthMm, p.OffsetXMm, length) * Overlap(lid.OffsetYMm, lid.WidthMm, p.OffsetYMm, width);
        return covered * 1000 >= length * width * coverPm ? lid.Parent : -1;
    }

    /// <summary>Tira: parte chata e fina, maciça, presa à mãe por junção flexível (amarração).</summary>
    private static bool IsStrap(IReadOnlyList<DesignPart> parts, int i)
    {
        var p = parts[i];
        return i > 0 && p.Joint == JointKind.Flexible && p.Shape == PartShape.Box && !p.IsHollow
            && 8 * Math.Min(p.WidthMm, p.HeightMm) <= Math.Max(p.LengthMm, Math.Max(p.WidthMm, p.HeightMm));
    }

    /// <summary>Material bruto por id que a construção consome (g): a receita gerada do design, sem tabela.</summary>
    public static IReadOnlyList<(int MaterialId, long Grams)> Recipe(IReadOnlyList<DesignPart> parts, InventionRules rules)
    {
        var grams = new SortedDictionary<int, long>();
        foreach (var p in parts)
        {
            if (rules.Material(p.Material) is not { } m) continue;
            long outer = OuterVolume(p) - (rules.Air?.IsSheet(m.Id) == true && p.IsHollow ? CavityVolume(p) : 0); // #178: a lâmina leve não se escava
            grams[m.Id] = grams.GetValueOrDefault(m.Id) + outer * m.DensityKgM3 / Million; // a cavidade sai do tronco inteiro
            if (p.Coating > 0 && rules.Material(p.Coating) is { } c)
                grams[c.Id] = grams.GetValueOrDefault(c.Id) + Surface(p) * rules.CoatingMm * c.DensityKgM3 / Million;
        }
        return grams.Select(kv => (kv.Key, kv.Value)).ToList();
    }

    /// <summary>Minutos de coleta que a construção gasta por material (a parte de <see cref="Performance.BuildMinutes"/> que vem de
    /// ir buscar a matéria na natureza), na ordem do id: o que o estoque da casa poupa quando já tem o material (AD-143).</summary>
    public static IReadOnlyList<(int MaterialId, long Minutes)> GatherMinutes(IReadOnlyList<DesignPart> parts, InventionRules rules)
    {
        var minutes = new SortedDictionary<int, long>();
        foreach (var p in parts)
        {
            if (rules.Material(p.Material) is not { } m) continue;
            long materialG = (OuterVolume(p) - (p.IsHollow ? CavityVolume(p) : 0)) * m.DensityKgM3 / Million;
            minutes[m.Id] = minutes.GetValueOrDefault(m.Id) + materialG * m.GatherMinutesPerKg / 1000;
            if (p.Coating > 0 && rules.Material(p.Coating) is { } c)
                minutes[c.Id] = minutes.GetValueOrDefault(c.Id) + Surface(p) * rules.CoatingMm * c.DensityKgM3 / Million * c.GatherMinutesPerKg / 1000;
        }
        return minutes.Select(kv => (kv.Key, kv.Value)).ToList();
    }

    /// <summary>A natureza dá a peça? Medidas positivas, material que existe, dentro do tamanho natural (tronco, feixe, lâmina),
    /// parede possível; mãe sempre antes da filha.</summary>
    public static bool IsBuildable(IReadOnlyList<DesignPart> parts, IReadOnlyList<MaterialSpec> materials)
    {
        if (parts.Count is 0 or > Design.MaxParts) return false;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            if (Find(materials, p.Material) is not { CoatingOnly: false } m) return false;
            if (p.Coating != 0 && Find(materials, p.Coating) is null) return false;
            if (p.LengthMm <= 0 || p.WidthMm <= 0 || p.HeightMm <= 0 || p.WallMm < 0) return false;
            if (i == 0 ? p.Parent != -1 : p.Parent < 0 || p.Parent >= i) return false;
            if (p.LengthMm > m.MaxPieceMm) return false;
            int cross = Math.Max(p.SpanY, p.SpanZ);
            if (p.IsHollow)
            {
                if (p.WallMm < m.MinWallMm || p.WallMm > m.MaxThicknessMm || 2 * p.WallMm >= Math.Min(p.SpanY, p.SpanZ)) return false;
                if (cross > (m.Formable ? m.MaxPieceMm : m.MaxThicknessMm)) return false;
            }
            else if (Math.Min(p.SpanY, p.SpanZ) > m.MaxThicknessMm || cross > m.MaxPieceMm) return false;
        }
        return true;
    }

    internal static long OuterVolume(DesignPart p) => p.Shape switch
    {
        PartShape.Box => (long)p.LengthMm * p.WidthMm * p.HeightMm,
        PartShape.Cylinder => Cylinder(p.WidthMm, p.LengthMm),
        PartShape.Sphere => Sphere(p.LengthMm),
        _ => p.LengthMm <= p.WidthMm ? Sphere(p.WidthMm) : Cylinder(p.WidthMm, p.LengthMm - p.WidthMm) + Sphere(p.WidthMm),
    };

    private static long CavityVolume(DesignPart p)
    {
        int w = p.WallMm;
        return p.Shape switch
        {
            PartShape.Box => (long)(p.LengthMm - 2 * w) * (p.WidthMm - 2 * w) * (p.HeightMm - w),
            PartShape.Sphere => Sphere(p.LengthMm - 2 * w),
            PartShape.Cylinder => Cylinder(p.WidthMm - 2 * w, Math.Max(0, p.LengthMm - 2 * w)),
            _ => OuterVolume(p with { LengthMm = (short)Math.Max(0, p.LengthMm - 2 * w), WidthMm = (short)(p.WidthMm - 2 * w) }), // #178: as pontas redondas também por dentro
        };
    }

    private static long Surface(DesignPart p) => p.Shape switch
    {
        PartShape.Box => 2L * ((long)p.LengthMm * p.WidthMm + (long)p.LengthMm * p.HeightMm + (long)p.WidthMm * p.HeightMm),
        PartShape.Sphere => 355L * p.LengthMm * p.LengthMm / 113,
        _ => 355L * p.WidthMm * p.LengthMm / 113 + 355L * p.WidthMm * p.WidthMm / 226,
    };

    private static long Cylinder(long diameter, long length) => 355 * diameter * diameter * length / 452;

    private static long Sphere(long diameter) => 355 * diameter * diameter * diameter / 678;

    /// <summary>Volume deslocado abaixo da cota <paramref name="z"/>: caixa linear; redondas pela fração da calota s²(3 − 2s).</summary>
    private static long Submerged(IReadOnlyList<DesignPart> parts, long[] displace, int z)
    {
        long sum = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            int h = p.SpanZ;
            long t = Math.Clamp(z - p.OffsetZMm, 0, h);
            if (t == 0) continue;
            if (t == h) { sum += displace[i]; continue; }
            sum += p.Shape == PartShape.Box
                ? displace[i] * t / h
                : (long)((Int128)displace[i] * t * t * (3L * h - 2 * t) / ((Int128)h * h * h));
        }
        return sum;
    }

    private static int MetacentricHeight(
        IReadOnlyList<DesignPart> parts, long[] displace, long[] mass, bool[] watertight, InventionRules rules,
        int z, long riderG, long totalG, int zMax)
    {
        Int128 inertia = 0;
        long volume = 0;
        Int128 buoyancyMoment = 0;
        Int128 massMoment = 0;
        int seat = zMax + rules.SeatedCenterOfMassMm;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            int h = p.SpanZ;
            massMoment += (Int128)mass[i] * (p.OffsetZMm + h / 2);
            if (p.IsHollow && watertight[i]) seat = Math.Min(seat, p.OffsetZMm + p.WallMm + rules.SeatedCenterOfMassMm);
            long t = Math.Clamp(z - p.OffsetZMm, 0, h);
            if (t == 0) continue;
            long v = p.Shape == PartShape.Box || t == h
                ? displace[i] * t / h
                : (long)((Int128)displace[i] * t * t * (3L * h - 2 * t) / ((Int128)h * h * h));
            volume += v;
            buoyancyMoment += (Int128)v * (p.OffsetZMm + t / 2);
            if (t >= h) continue; // inteira submersa: não corta a linha d'água
            long chord = p.Shape == PartShape.Box ? p.WidthMm : 2 * ISqrt(t * (h - t));
            long y = p.OffsetYMm;
            if (p.Shape == PartShape.Sphere)
                inertia += (Int128)355 * chord * chord * chord * chord / (113 * 64) + (Int128)355 * chord * chord / 452 * y * y;
            else
                inertia += (Int128)p.LengthMm * chord * chord * chord / 12 + (Int128)p.LengthMm * chord * y * y;
        }
        if (volume <= 0) return int.MinValue;
        massMoment += (Int128)riderG * seat;
        long kb = (long)(buoyancyMoment / volume);
        long bm = (long)(inertia / volume);
        long kg = (long)(massMoment / totalG);
        return (int)Math.Clamp(kb + bm - kg, int.MinValue / 2, int.MaxValue / 2);
    }

    private static bool Strong(IReadOnlyList<DesignPart> parts, IReadOnlyList<MaterialSpec> materials, InventionRules rules, long riderG)
    {
        int xMin = int.MaxValue, xMax = int.MinValue;
        foreach (var p in parts)
        {
            xMin = Math.Min(xMin, p.OffsetXMm - p.LengthMm / 2);
            xMax = Math.Max(xMax, p.OffsetXMm + p.LengthMm / 2);
        }
        long span = xMax - xMin;
        Int128 moment = (Int128)riderG * rules.GravityMmS2 / 1000 * span / 8; // mN·mm
        Int128 capacity = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            if (2L * p.LengthMm < span) continue; // parte curta não vence o vão
            var m = Find(materials, p.Material)!;
            Int128 modulus = SectionModulus(p);
            int joint = i == 0 ? 1000 : rules.JointEfficiencyPm[(int)p.Joint];
            capacity += modulus * m.TensileMPa * 1000 * 1000 / rules.SafetyFactorPm * joint / 1000;
        }
        return capacity >= moment;
    }

    private static Int128 SectionModulus(DesignPart p)
    {
        long w = p.WallMm;
        if (p.Shape == PartShape.Box)
        {
            Int128 b = p.WidthMm, h = p.HeightMm;
            if (!p.IsHollow) return b * h * h / 6;
            Int128 bi = b - 2 * w, hi = h - w;
            return (b * h * h * h - bi * hi * hi * hi) / (6 * h);
        }
        Int128 d = p.Shape == PartShape.Sphere ? p.LengthMm : p.WidthMm;
        if (!p.IsHollow) return 355 * d * d * d / (113 * 32);
        Int128 di = d - 2 * w;
        return 355 * (d * d * d * d - di * di * di * di) / (113 * 32 * d);
    }

    private static int Speed(IReadOnlyList<DesignPart> parts, IReadOnlyList<MaterialSpec> materials, InventionRules rules, int z)
    {
        Int128 dragArea = 0; // mm² × ppm
        bool pusher = false;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            if (i > 0 && p.Shape == PartShape.Box && (p.Joint is JointKind.Hinge or JointKind.Flexible)
                && 8 * Math.Min(p.WidthMm, p.HeightMm) <= Math.Max(p.LengthMm, Math.Max(p.WidthMm, p.HeightMm)))
                pusher = true;
            int h = p.SpanZ;
            long t = Math.Clamp(z - p.OffsetZMm, 0, h);
            if (t == 0) continue;
            long frontal = p.Shape == PartShape.Box
                ? (long)p.WidthMm * t
                : (long)((Int128)355 * p.SpanY * p.SpanY / 452 * t * t * (3L * h - 2 * t) / ((Int128)h * h * h));
            int cd = p.Shape switch
            {
                PartShape.Box => rules.BoxDragPm,
                PartShape.Cylinder => rules.CylinderDragPm,
                PartShape.Sphere => rules.SphereDragPm,
                _ => rules.CapsuleDragPm,
            };
            long wetted = (long)p.LengthMm * (p.SpanY + 2 * t);
            dragArea += (Int128)cd * 1000 * frontal + (Int128)rules.SkinFrictionPpm * wetted;
        }
        if (dragArea <= 0) return 0;
        int efficiency = pusher ? rules.PlateEfficiencyPm : rules.HandEfficiencyPm;
        Int128 cube = (Int128)2 * rules.HumanPowerW * efficiency * 1_000_000_000_000_000 * 1000 / (dragArea * rules.WaterDensityKgM3);
        return (int)Math.Min(int.MaxValue, ICbrt(cube));
    }

    private static MaterialSpec? Find(IReadOnlyList<MaterialSpec> materials, int id)
    {
        foreach (var m in materials) if (m.Id == id) return m;
        return null;
    }

    public static long ISqrt(long value)
    {
        if (value <= 0) return 0;
        long lo = 0, hi = Math.Min(value, 3_037_000_499);
        while (lo < hi)
        {
            long mid = lo + (hi - lo + 1) / 2;
            if (mid * mid <= value) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    public static long ICbrt(Int128 value)
    {
        if (value <= 0) return 0;
        long lo = 0, hi = 2_000_000;
        while (lo < hi)
        {
            long mid = lo + (hi - lo + 1) / 2;
            if ((Int128)mid * mid * mid <= value) lo = mid; else hi = mid - 1;
        }
        return lo;
    }
}
