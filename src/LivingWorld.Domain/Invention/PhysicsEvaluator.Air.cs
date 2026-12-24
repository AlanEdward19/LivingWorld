namespace LivingWorld.Domain.Invention;

/// <summary>O que a sonda de ar mediu (#178, volátil). Tudo em gramas: a peça inteira, o que o vento de referência ergue nas lâminas, o que
/// o ar quente ergue nos ocos, o que a força de uma pessoa sustenta sem linha, e o que a armação e o pano aguentam.</summary>
public readonly record struct Flight(
    FailureMode Failure, long MassG, long WindLiftG, long GasLiftG, long OwnLiftG, long FrameHoldsG, long BagHoldsG, long FuelGPerHour,
    int OwnSpeedMmS, long PanelMm2, int BuildMinutes, bool Tilts = false)
{
    public bool Works => Failure == FailureMode.None;

    /// <summary>O que sobe preso por uma linha com este vento, além da peça: a lâmina no vento ou o oco com ar quente. A lâmina torta vira, e a
    /// armação tem de aguentar o que a rajada ergue, não só o vento médio.</summary>
    public long LineG(AirRules air, int windMmS)
    {
        Int128 lift = (Int128)WindLiftG * windMmS * windMmS / ((long)air.WindMmS * air.WindMmS);
        long wind = Tilts || lift * air.GustPm * air.GustPm / 1_000_000 > FrameHoldsG ? 0 : (long)lift - MassG;
        return Math.Max(0, Math.Max(wind, windMmS <= air.SafeWindMmS ? GasG(air, 0) : 0));
    }

    /// <summary>O que sobe solto, além da peça e da lenha de <paramref name="seconds"/> de fogo.</summary>
    public long FreeG(AirRules air, long seconds) => Math.Max(0, Math.Max(GasG(air, seconds), Math.Min(FrameHoldsG, OwnLiftG) - MassG));

    /// <summary>Solta, a peça anda com a força de quem vai nela (e não com o vento).</summary>
    public bool ByOwnForce(AirRules air, long seconds) => Math.Min(FrameHoldsG, OwnLiftG) - MassG > GasG(air, seconds);

    private long GasG(AirRules air, long seconds) =>
        GasLiftG == 0 ? 0 : Math.Min(BagHoldsG, GasLiftG - MassG - FuelGPerHour * Math.Max(seconds, air.MinFireMinutes * 60L) / 3600);
}

public static partial class PhysicsEvaluator
{
    /// <summary>Sonda de ar (#178), só inteiros. Lâmina: parte chata no plano do chão; o vento ergue ½ρv²·C·A. Oco que segura o ar: o ar
    /// quente ergue ρ·V·ΔT/(T+ΔT) (Arquimedes com o gás à mesma pressão) e perde calor pela área, que a lenha repõe. Sem linha, a pessoa a
    /// bordo sustenta o peso W tal que W·v/(L/D) cabe na potência dela, com v da sustentação: W³ = P²·(L/D)²·ρ·C·A/2. A armação é a das peças
    /// que não dobram (o pano só puxa), por eixo, com o peso erguido espalhado (M = P·L/8); o oco aguenta o que o pano puxa no contorno.</summary>
    public static Flight Fly(IReadOnlyList<DesignPart> parts, InventionRules rules, IReadOnlyList<MaterialSpec> materials)
    {
        var air = rules.Air ?? throw new ArgumentException("Air: regra ausente", nameof(rules));
        if (!IsBuildable(parts, materials)) return new Flight(FailureMode.Invalid, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        long massG = 0, momentG = 0, momentA = 0, gasG = 0, bagMm2 = 0, bagHoldsG = 0, panelMm2 = 0, minutes = 0;
        int xMin = int.MaxValue, xMax = int.MinValue, yMin = int.MaxValue, yMax = int.MinValue;
        bool moved = false;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            var m = Find(materials, p.Material)!;
            var coat = p.Coating > 0 ? Find(materials, p.Coating) : null;
            long outer = OuterVolume(p), cavity = p.IsHollow ? CavityVolume(p) : 0;
            long bodyG = (outer - cavity) * m.DensityKgM3 / Million;
            long coatG = coat is null ? 0 : Surface(p) * rules.CoatingMm * coat.DensityKgM3 / Million;
            massG += bodyG + coatG;
            momentG += (bodyG + coatG) * p.OffsetYMm;
            // a lâmina que se molda não se escava: o oco dela não custa trabalho
            minutes += bodyG * (m.GatherMinutesPerKg + m.WorkMinutesPerKg) / 1000
                + (m.Formable ? 0 : cavity * m.DensityKgM3 / Million * m.WorkMinutesPerKg / 1000)
                + (coat is null ? 0 : coatG * (coat.GatherMinutesPerKg + coat.WorkMinutesPerKg) / 1000)
                + (i == 0 ? 0 : rules.JointMinutes[(int)p.Joint]);
            if (p.IsHollow)
            {
                if (m.ImpermeabilityPm < air.GasTightPm && (coat?.ImpermeabilityPm ?? 0) < air.GasTightPm) continue;
                gasG += (long)((Int128)cavity * air.DensityGM3 * air.FireHeatK / (air.AmbientK + air.FireHeatK) / 1_000_000_000);
                bagMm2 += Surface(p);
                long rim = 355L * Math.Min(p.LengthMm, Math.Min(p.SpanY, p.SpanZ)) / 113; // mm de contorno onde o peso puxa
                bagHoldsG += (long)((Int128)rim * p.WallMm * m.TensileMPa * 1_000_000_000 / rules.SafetyFactorPm / rules.GravityMmS2);
                continue;
            }
            if (p.Shape != PartShape.Box || (long)p.HeightMm * air.PanelThinness > Math.Min(p.LengthMm, p.WidthMm)) continue;
            panelMm2 += (long)p.LengthMm * p.WidthMm;
            momentA += (long)p.LengthMm * p.WidthMm * p.OffsetYMm;
            moved |= i > 0 && p.Joint is JointKind.Hinge or JointKind.Flexible;
            xMin = Math.Min(xMin, p.OffsetXMm - p.LengthMm / 2);
            xMax = Math.Max(xMax, p.OffsetXMm + p.LengthMm / 2);
            yMin = Math.Min(yMin, p.OffsetYMm - p.WidthMm / 2);
            yMax = Math.Max(yMax, p.OffsetYMm + p.WidthMm / 2);
        }

        long windG = 0, ownG = 0, frameG = 0;
        int ownSpeed = 0;
        bool tilts = false;
        if (panelMm2 > 0)
        {
            Int128 lift = (Int128)air.DensityGM3 * air.LiftPm * panelMm2;
            windG = (long)(lift * air.WindMmS * air.WindMmS / 2 / 1_000_000_000_000 / rules.GravityMmS2);
            frameG = Math.Min(FrameHoldsG(parts, materials, rules, xMax - xMin, alongY: false), FrameHoldsG(parts, materials, rules, yMax - yMin, alongY: true));
            // o vento puxa pelo meio das lâminas e o peso pelo meio da massa: se um fica ao lado do outro, a peça deita para esse lado
            tilts = windG > massG && massG > 0
                && Int128.Abs((Int128)momentA / panelMm2 * massG - momentG) * 2000 > (Int128)(yMax - yMin) * air.TiltPm * (windG - massG);
            if (moved) // sem parte que se mexa contra o ar, a força da pessoa não vira empuxo
            {
                Int128 power = (Int128)rules.HumanPowerW * rules.PlateEfficiencyPm; // mW
                long ownMn = ICbrt(power * power * air.LiftToDragPm * air.LiftToDragPm / 1_000_000 * lift / 2_000_000_000);
                ownG = ownMn * 1000 / rules.GravityMmS2;
                ownSpeed = (int)Math.Min(int.MaxValue, ISqrt((long)((Int128)2 * ownMn * 1_000_000_000_000_000 / Int128.Max(1, lift))));
            }
        }
        long fuel = (long)((Int128)bagMm2 * air.LossWm2K * air.FireHeatK * 3600 / 1000 / ((long)air.FuelKJPerKg * air.FuelEfficiencyPm));
        var flight = new Flight(FailureMode.None, massG, windG, gasG, ownG, frameG, bagHoldsG, gasG > 0 ? fuel : 0, ownSpeed, panelMm2,
            (int)Math.Min(int.MaxValue / 4, minutes), tilts);
        if (flight.LineG(air, air.WindMmS) > 0 || flight.FreeG(air, 0) > 0) return flight;
        // ergueria a si mesma se não fosse torta (vira) ou se a armação aguentasse (quebra); senão, pesa mais do que o ar leva
        return flight with { Failure = tilts ? FailureMode.Capsizes : Math.Max(windG, ownG) > massG ? FailureMode.Breaks : FailureMode.TooHeavy };
    }

    /// <summary>Quanto peso (g) espalhado as peças que não dobram aguentam num eixo do vão das lâminas.</summary>
    private static long FrameHoldsG(IReadOnlyList<DesignPart> parts, IReadOnlyList<MaterialSpec> materials, InventionRules rules, long span, bool alongY)
    {
        Int128 capacity = 0; // mN·mm
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            var m = Find(materials, p.Material)!;
            if (m.Formable || 2L * (alongY ? p.SpanY : p.LengthMm) < span) continue; // pano não faz viga; parte curta não vence o vão
            if (alongY && p.Shape != PartShape.Box) continue; // redonda deitada em X não atravessa Y
            var across = alongY ? p with { LengthMm = p.WidthMm, WidthMm = p.LengthMm } : p;
            capacity += SectionModulus(across) * m.TensileMPa * 1000 * 1000 / rules.SafetyFactorPm * (i == 0 ? 1000 : rules.JointEfficiencyPm[(int)p.Joint]) / 1000;
        }
        return (long)Int128.Min(long.MaxValue / 8, capacity * 8 * 1000 / Math.Max(1, span) / rules.GravityMmS2);
    }
}
