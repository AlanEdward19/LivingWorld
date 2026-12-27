using LivingWorld.Domain.Shared;
using LivingWorld.Domain.Tectonics;

namespace LivingWorld.Domain.Geography.Relief;

/// <summary>#308: o que há embaixo de cada célula, pelo processo que o põe ali: solo que a encosta perde e o vale junta; rocha em camadas que
/// acompanham a dobra da serra; granito no miolo dela; veio na falha do pé da serra, no contato do granito ou na camada depositada; gruta no
/// calcário, no nível antigo do rio. Função pura de <see cref="ReliefSpec"/>.</summary>
internal static class SubsoilGenerator
{
    /// <summary>Piso das grutas sobre o fundo do vale (m), altura do salão e teto mínimo de rocha.</summary>
    internal const double CaveFloorM = 4.0, CaveHeightM = 2.6, CaveRoofM = 0.8;

    /// <summary>Abaixo disto o processo não deixou veio que se explore (0 a 1, perto da falha ou do contato).</summary>
    internal const double MinFavor = 0.3;

    internal sealed class Fields
    {
        public required float[] SoilDepthM;
        public required float[] Fertility;
        public required bool[] Granite;
        public required byte[] Ore; // 0 = nenhum; k = Ores[k − 1]
        public required float[] OreDepthM;
        public required int[] OreUnits;
        public required bool[] Cave;
    }

    public static Fields Generate(ReliefSpec spec, SubsoilRules rules, ReliefGenerator.Fields f, float[] slope, float[] moisture)
    {
        int w = spec.Width, n = f.Height.Length;
        var rng = new WorldRng(spec.Seed).Derive(0x53554253); // "SUBS"
        ulong Next() => (ulong)(rng.NextDouble() * (1UL << 53));
        ulong graniteSeed = Next(), caveSeed = Next(), soilSeed = Next();
        var oreSeeds = rules.Ores.Select(_ => Next()).ToArray();
        var o = new Fields
        {
            SoilDepthM = new float[n],
            Fertility = new float[n],
            Granite = new bool[n],
            Ore = new byte[n],
            OreDepthM = new float[n],
            OreUnits = new int[n],
            Cave = new bool[n],
        };
        double veinScale = Math.Max(24, f.SpacingM * 0.14), caveScale = 26;
        double caveWidth = 0.34 * rules.CaveShare;
        for (int i = 0; i < n; i++)
        {
            double s = f.Along[i], u = f.Across[i], z = f.Height[i], x = i % w * WorldScale.CellMeters, y = i / w * WorldScale.CellMeters;
            // o granito aparece onde a serra foi mais erguida (o miolo da dobra); em lugar ígneo, quase por toda parte
            double pluton = f.Fold[i] - 0.72 + 0.35 * ReliefNoise.Fbm(s / (f.SpacingM * 0.5), u / (f.SpacingM * 0.5), graniteSeed, 2)
                + (spec.Site.Rock == RockType.Igneous ? 0.35 : 0);
            o.Granite[i] = pluton > 0;

            // solo: a encosta íngreme perde, a baixada úmida junta
            double keep = 1 / (1 + 12 * slope[i] * slope[i]);
            double depth = rules.SoilMaxDepthM * keep * (0.35 + 0.65 * moisture[i]) * (0.85 + 0.3 * ReliefNoise.At(x / 18, y / 18, soilSeed));
            o.SoilDepthM[i] = (float)Math.Clamp(depth, 0, rules.SoilMaxDepthM);
            var top = MapGeology.RockOf(spec, rules, f.Fold[i], s, f.ReliefM, z - depth, o.Granite[i]);
            // fertilidade: fundo, nem seco nem encharcado, sobre rocha que dá nutriente
            double wet = moisture[i] < 0.62 ? moisture[i] / 0.62 : 1 - (moisture[i] - 0.62) / 0.6;
            double parent = top switch { RockKind.Limestone or RockKind.Basalt => 1.0, RockKind.Shale or RockKind.Slate => 0.9, RockKind.Gneiss => 0.8, _ => 0.68 };
            double root = Math.Min(1, depth / Math.Max(0.3, 0.45 * Math.Min(2, rules.SoilMaxDepthM)));
            o.Fertility[i] = (float)Math.Clamp(1.12 * parent * root * Math.Clamp(wet, 0, 1), 0, 1);

            // gruta: galerias no calcário, no nível em que o rio antigo corria
            double floor = CaveFloorM + spec.Rules.ValleyGradient * s;
            if (caveWidth > 0 && !f.Terrace[i] && z - floor - CaveHeightM >= CaveRoofM
                && MapGeology.RockOf(spec, rules, f.Fold[i], s, f.ReliefM, floor + 1, o.Granite[i]) == RockKind.Limestone
                && Math.Abs(ReliefNoise.Fbm(x / caveScale, y / caveScale, caveSeed, 2)) < caveWidth)
                o.Cave[i] = true;

            double strongest = 0;
            double fault = FaultProximity(rules, f, i);
            for (int k = 0; k < rules.Ores.Count; k++)
            {
                var ore = rules.Ores[k];
                double favor, oreDepth;
                double body = ReliefNoise.Fbm(s / (veinScale * 2.4), u / (veinScale * 0.8), oreSeeds[k], 2); // alongado no rumo da serra
                if (ore.Setting == OreSetting.Seam)
                {
                    // a camada acompanha a dobra: aflora em faixas na encosta e mergulha embaixo do vale
                    if (o.Granite[i] || spec.Site.Rock != RockType.Sedimentary) continue;
                    double period = rules.LayerThicknessM * 3;
                    double above = MapGeology.Stratum(spec, rules, f.Fold[i], s, f.ReliefM, z) - rules.LayerThicknessM * 1.9 - oreSeeds[k] % 100 / 100.0 * 2;
                    oreDepth = above - Math.Floor(above / period) * period;
                    favor = 1 - oreDepth / Math.Max(1, ore.MaxDepthM);
                    if (body < 0.4 - ore.Abundance) continue; // a bacia que juntou a matéria
                }
                else
                {
                    favor = ore.Setting == OreSetting.Fault ? fault : 1 / (1 + pluton * pluton * 180);
                    if (favor < MinFavor || Math.Abs(body) >= 0.42 * ore.Abundance * favor) continue;
                    double dive = 0.5 + 0.5 * ReliefNoise.At(s / veinScale, u / veinScale, oreSeeds[k] ^ 0xA5A5UL);
                    oreDepth = depth + ore.MaxDepthM * dive * (1 - 0.75 * favor);
                }
                if (oreDepth > ore.MaxDepthM || favor <= strongest) continue;
                if (ore.Hosts.Count > 0 && !ore.Hosts.Contains(MapGeology.RockOf(spec, rules, f.Fold[i], s, f.ReliefM, z - Math.Max(depth, oreDepth), o.Granite[i]))) continue;
                strongest = favor;
                o.Ore[i] = (byte)(k + 1);
                o.OreDepthM[i] = (float)Math.Max(0, oreDepth);
                double rich = 0.6 + 0.8 * favor * (0.5 + 0.5 * body);
                o.OreUnits[i] = (int)Math.Max(1, Math.Round(ore.UnitsPerCell * rich, MidpointRounding.AwayFromZero));
            }
        }
        return o;
    }

    /// <summary>1 em cima da falha do pé da serra, caindo com a distância pela largura da zona.</summary>
    internal static double FaultProximity(SubsoilRules rules, ReliefGenerator.Fields f, int i)
    {
        double turns = f.Across[i] / f.SpacingM;
        double inCell = Math.Abs(turns - Math.Round(turns, MidpointRounding.AwayFromZero)); // 0 no vale, 0,5 na crista
        double d = Math.Abs(inCell - 0.27) * f.SpacingM / rules.FaultWidthM;
        return 1 / (1 + d * d);
    }
}
