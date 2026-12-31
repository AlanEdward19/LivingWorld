namespace LivingWorld.Domain.Cosmos;

/// <summary>#688: um fim de mundo declarado precisa de causa física que valha para o alvo. Erro no formato <c>campo: motivo</c>.</summary>
public static class WorldEnds
{
    /// <summary>O que o dado sozinho não mostra (precisa do universo montado): alvos que existem e causas possíveis. Nulo = tudo certo.</summary>
    public static string? Error(CosmosWorld world)
    {
        var events = world.Rules.Events;
        for (int i = 0; i < events.Ends.Declared.Count; i++)
            if (Error(world, events.Ends, events.Ends.Declared[i]) is { } bad) return $"Events.Ends.Declared[{i}].{bad}";
        for (int i = 0; i < events.Voyages.Count; i++)
        {
            string at = $"Events.Voyages[{i}]";
            var v = events.Voyages[i];
            if (world.Events.Target(v.From) is null) return $"{at}.From: '{v.From}' não existe neste universo";
            if (v.To.Length > 0 && world.Events.Target(v.To) is not { Body: not null }) return $"{at}.To: '{v.To}' não é um corpo deste universo";
        }
        return null;
    }

    private static string? Error(CosmosWorld world, WorldEndRules rules, WorldEndSpec end)
    {
        if (world.Events.Target(end.Target) is not { } found) return $"Target: '{end.Target}' não existe neste universo";
        var (system, body) = found;
        if (end.AtDay < 0 && system.Id == world.Home.Id && (body is null || body.Id == world.World.Id)) return "AtDay: o mundo daqui não pode ter acabado antes do primeiro dia";
        var star = system.Star;
        var stars = world.Rules.Stars;
        switch (end.Cause)
        {
            case WorldEndCause.Supernova:
                {
                    double least = 0;
                    foreach (var r in stars.Remnants) if (r.Kind == StarKind.WhiteDwarf) least = r.UpToMass;
                    return star.Kind == StarKind.Star && star.MassSolar >= least ? null
                        : FormattableString.Invariant($"Cause: só estrela com {least} massas solares ou mais explode; esta tem {star.MassSolar:0.##}");
                }
            case WorldEndCause.StellarExpansion:
                {
                    if (star.Kind != StarKind.Star) return "Cause: a estrela já morreu, não incha mais";
                    double cool = stars.GiantMinTempK / CosmosMath.SunTempK;
                    double swollen = Math.Sqrt(star.LuminositySolar * (star.Giant ? 1 : stars.GiantMaxBrightening)) / (cool * cool) * CosmosMath.SunRadiusKm;
                    if (star.AgeGyr < 0.9 * stars.SunLifetimeGyr * star.MassSolar / star.LuminositySolar && !star.Giant) return "Cause: a estrela é jovem demais para inchar";
                    return body is null || system.PlanetOf(body).Orbit.PeriapsisKm < swollen ? null
                        : FormattableString.Invariant($"Cause: a estrela incha até {swollen:0} km e o corpo passa mais longe");
                }
            case WorldEndCause.GiantImpact:
                {
                    if (body is null) return "Target: impacto gigante precisa de um corpo, não de um sistema";
                    double speed = ImpactPhysics.EntryVelocityKmS(end.ImpactorVelocityKmS, body.EscapeKmS) * 1000;
                    double perArea = 0.5 * end.ImpactorMassKg * speed * speed / (2 * CosmosMath.TwoPi * body.RadiusKm * body.RadiusKm * 1e6);
                    return perArea >= rules.SterilizingJPerM2 ? null
                        : FormattableString.Invariant($"ImpactorMassKg: {perArea:0.##E+0} J/m² não acaba com este mundo (mínimo {rules.SterilizingJPerM2:0.##E+0})");
                }
            default:
                {
                    if (body?.ParentId is not { } parentId || system.Find(parentId) is not { } parent) return "Target: maré só despedaça uma lua";
                    double Density(CelestialBody b) => b.MassKg / (b.RadiusKm * b.RadiusKm * b.RadiusKm);
                    double roche = 2.44 * parent.RadiusKm * CosmosMath.Pow(Density(parent) / Density(body), 1.0 / 3);
                    return body.Orbit.PeriapsisKm <= roche * 1.1 ? null
                        : FormattableString.Invariant($"Cause: a lua passa a {body.Orbit.PeriapsisKm:0} km e só se despedaça abaixo de {roche:0} km");
                }
        }
    }
}
