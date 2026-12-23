using System.Globalization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cosmos;

/// <summary>Setor cúbico da galáxia; o centro da galáxia é o canto comum dos setores (0,0,0) e (−1,−1,−1).</summary>
public readonly record struct SectorCoord(int X, int Y, int Z)
{
    public static SectorCoord Of(Vec3 posLy, double side) =>
        new((int)Math.Floor(posLy.X / side), (int)Math.Floor(posLy.Y / side), (int)Math.Floor(posLy.Z / side));
}

/// <summary>Endereço de uma estrela. Gerada: <c>sx.sy.sz.n</c> (a n-ésima do setor). Declarada no cenário: o próprio id, que começa por letra
/// (<c>home</c>, <c>core</c>). Nada é guardado: o endereço basta para refazer a estrela.</summary>
public readonly record struct StarAddress(SectorCoord Sector, int Index, string? Declared = null)
{
    public override string ToString() =>
        Declared ?? string.Create(CultureInfo.InvariantCulture, $"{Sector.X}.{Sector.Y}.{Sector.Z}.{Index}");

    public static StarAddress? Parse(string id)
    {
        if (id.Length == 0 || id.Length > 64) return null;
        if (char.IsAsciiLetter(id[0])) return new StarAddress(default, -1, id);
        var parts = id.Split('.');
        var n = new int[4];
        if (parts.Length != 4) return null;
        for (int i = 0; i < 4; i++)
            if (!int.TryParse(parts[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n[i])) return null;
        var parsed = new StarAddress(new SectorCoord(n[0], n[1], n[2]), n[3]);
        return n[3] >= 0 && parsed.ToString() == id ? parsed : null; // uma estrela, um endereço ("1.0.0.01" não é outro)
    }
}

/// <summary>#688 (ADR-0067): a galáxia por setores gerados sob demanda pela semente. Cada estrela tem o próprio sorteio, então a
/// n-ésima sai sem gerar as anteriores e nenhuma fica guardada.</summary>
public static class Galaxy
{
    /// <summary>Densidade (estrelas por ano-luz cúbico) no ponto.</summary>
    public static double Density(GalaxyRules g, Vec3 p)
    {
        double r = Math.Sqrt(p.X * p.X + p.Y * p.Y);
        if (r > g.RadiusLy) return 0;
        double disk = g.StarsPerCubicLy * CosmosMath.Exp((g.ReferenceRadiusLy - r) / g.DiskScaleLy - Math.Abs(p.Z) / g.DiskHeightLy);
        if (g.Arms > 0 && g.ArmContrast > 0 && r > g.BulgeRadiusLy && r > 1)
        {
            double tan = DeterministicMath.SinTurns(g.ArmPitchDeg / 360) / DeterministicMath.CosTurns(g.ArmPitchDeg / 360);
            double spiral = CosmosMath.Atan2Turns(p.Y, p.X) - CosmosMath.Log(r / g.ReferenceRadiusLy) / tan / CosmosMath.TwoPi;
            disk *= 1 + g.ArmContrast * DeterministicMath.CosTurns(CosmosMath.Wrap(spiral * g.Arms));
        }
        double bulge = g.BulgeRadiusLy > 0 ? g.BulgeStarsPerCubicLy * CosmosMath.Exp(-p.Length / g.BulgeRadiusLy) : 0;
        return disk + bulge;
    }

    public static Vec3 Center(GalaxyRules g, SectorCoord s) =>
        new((s.X + 0.5) * g.SectorLy, (s.Y + 0.5) * g.SectorLy, (s.Z + 0.5) * g.SectorLy);

    private static ulong SectorSeed(ulong seed, SectorCoord s) =>
        CosmosMath.Mix(CosmosMath.Mix(CosmosMath.Mix(CosmosMath.Mix(seed, 0x5EC7), s.X), s.Y), s.Z);

    /// <summary>Quantas estrelas geradas o setor tem.</summary>
    public static int Count(GalaxyRules g, ulong seed, SectorCoord s)
    {
        ulong rng = SectorSeed(seed, s);
        return Math.Min(g.MaxStarsPerSector, CosmosMath.Poisson(ref rng, Density(g, Center(g, s)) * g.SectorLy * g.SectorLy * g.SectorLy));
    }

    /// <summary>A estrela <paramref name="index"/> do setor, sem conferir a contagem (<see cref="Count"/>).</summary>
    public static Star StarAt(CosmosRules rules, MassLaw law, ulong seed, SectorCoord s, int index)
    {
        ulong rng = CosmosMath.Mix(SectorSeed(seed, s), index + 1L);
        double side = rules.Galaxy.SectorLy;
        double x = WorldRng.NextDouble(ref rng), y = WorldRng.NextDouble(ref rng), z = WorldRng.NextDouble(ref rng);
        var pos = new Vec3((s.X + x) * side, (s.Y + y) * side, (s.Z + z) * side);
        return Stars.Generate(rules.Stars, law, new StarAddress(s, index), pos, rng);
    }

    /// <summary>Estimativa do total de estrelas da galáxia (integral do disco e do bojo).</summary>
    public static double EstimatedStars(GalaxyRules g) =>
        2 * CosmosMath.TwoPi * g.DiskScaleLy * g.DiskScaleLy * g.DiskHeightLy * g.StarsPerCubicLy
            * CosmosMath.Exp(g.ReferenceRadiusLy / g.DiskScaleLy)
        + 4 * CosmosMath.TwoPi * g.BulgeRadiusLy * g.BulgeRadiusLy * g.BulgeRadiusLy * g.BulgeStarsPerCubicLy;
}
