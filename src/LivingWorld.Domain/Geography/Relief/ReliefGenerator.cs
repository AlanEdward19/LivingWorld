using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Geography.Relief;

/// <summary>#308 (ADR-0072): o relevo do mapa local. Serras paralelas dobradas (com passos, picos e planaltos) e vales entre elas, o
/// assentamento no fundo do vale; a água entalha as encostas (potência de corrente implícita, Braun e Willett 2013), o talude desmorona e
/// a drenagem final dá o rio. Só depende de <see cref="ReliefSpec"/>; roda uma vez por carga de mundo, nunca no tick.</summary>
internal static class ReliefGenerator
{
    /// <summary>Entalhe por passada: K·Δt·√área/Δx, com a área em m². Calibrado para o rio chegar ao nível de base em ~10 passadas.</summary>
    private const double Incision = 1.4e-3;

    /// <summary>Altura do terraço da vila sobre o fundo do vale (m): acima da várzea, o rio passa ao lado e não dentro.</summary>
    private const double TerraceM = 2.0;

    /// <summary>Declive da margem entre o terraço da vila e o leito (m por m).</summary>
    private const double BankSlope = 0.45;

    /// <summary>Quanto o leito corta o fundo do vale (m).</summary>
    private const double BedDepthM = 2.2;

    /// <summary>Largura do rio de 1 km² de bacia, em metros; cresce com a raiz da bacia (geometria hidráulica, ordem de grandeza).</summary>
    private const double RiverWidthAt1Km2 = 3.0;
    private const int MaxRiverCells = 8;

    /// <summary>Os campos crus que o subsolo e o <see cref="MapGeology"/> leem (índice y × largura + x; metros sobre o terraço da vila).</summary>
    internal sealed class Fields
    {
        public required double[] Height;
        public required double[] Fold; // 0 no fundo do vale, 1 na crista (a dobra)
        public required double[] Along; // metros ao longo da serra
        public required double[] Across; // metros através dela, já ondulados
        public required double[] AreaM2;
        public required double[] AboveWaterM; // altura sobre a água mais perto no caminho da drenagem
        public required int[] Receiver;
        public required bool[] Water;
        public required bool[] Terrace;
        public bool[]? Sea; // #1427: nulo sem mar
        public double[]? SeaDistanceM;
        public double SeaLevelM; // sobre o terraço da vila, como as alturas
        public required double ReliefM;
        public required double SpacingM;
    }

    public static Fields Generate(ReliefSpec spec)
    {
        var r = spec.Rules;
        int w = spec.Width, h = spec.Height, n = w * h;
        const double cell = WorldScale.CellMeters;
        double relief = r.ReliefM * spec.Site.Ruggedness;
        var rng = new WorldRng(spec.Seed).Derive(0x52454C46); // "RELF": stream próprio, não desloca os outros sorteios do gerador
        ulong Next() => (ulong)(rng.NextDouble() * (1UL << 53));
        ulong warpSeed = Next(), crestSeed = Next(), hillSeed = Next(), spurSeed = Next(), plateauSeed = Next(), bendSeed = Next();
        double turns = r.RangeAngleDeg is { } deg ? deg / 360.0 : rng.NextDouble();
        double cos = DeterministicMath.CosTurns(turns), sin = DeterministicMath.SinTurns(turns);

        var anchors = spec.Anchors;
        double cx = anchors.Count > 0 ? (anchors[0].X + 0.5) * cell : w * cell / 2, cy = anchors.Count > 0 ? (anchors[0].Y + 0.5) * cell : h * cell / 2;
        double radius = r.SettlementRadiusM;
        double spacing = Math.Max(r.RangeSpacingM, radius * 4); // a vila cabe no fundo do vale

        // a altura natural (antes da erosão) num ponto em metros, com as coordenadas da serra
        double Natural(double x, double y, out double fold, out double s, out double u)
        {
            double dx = x - cx, dy = y - cy;
            s = dx * cos + dy * sin;
            double v = dy * cos - dx * sin;
            // a ondulação da serra é nula no meio do mapa: o vale da vila passa pela vila
            double calm = SmoothStep(Math.Sqrt(dx * dx + dy * dy) / spacing);
            u = v + calm * spacing * 0.3 * ReliefNoise.Fbm(s / (spacing * 1.3), v / (spacing * 1.3), warpSeed, 2);
            double wave = 0.5 - 0.5 * DeterministicMath.CosTurns(u / spacing);
            fold = wave;
            double crest = 0.78 + 0.32 * ReliefNoise.Fbm(s / (spacing * 0.55), u / spacing, crestSeed, 2); // picos e passos ao longo da crista
            double spur = 1 - Math.Abs(ReliefNoise.Fbm(s / (spacing * 0.32), u / (spacing * 0.45), spurSeed, 3)) * 1.1; // contrafortes
            double shape = wave * wave * (3 - 2 * wave) * crest * (0.7 + 0.3 * spur);
            double cut = SmoothStep((ReliefNoise.At(s / (spacing * 1.7) + 0.37, u / (spacing * 1.2), plateauSeed) * 1.2 + 0.5 - (1 - r.PlateauShare)) / 0.35);
            double top = 1 - 0.42 * cut;
            if (shape > top - 0.08 && cut > 0) shape = top - 0.08 + (shape - top + 0.08) * (1 - 0.92 * cut);
            double hills = r.HillShare * (0.15 + 0.85 * wave) * ReliefNoise.Fbm(x / (spacing * 0.22), y / (spacing * 0.22), hillSeed, 3);
            return relief * (shape + hills) + r.ValleyGradient * s;
        }

        // o leito: uma calha que serpenteia pelo fundo do vale e contorna o terraço da vila; é por ela que o rio desce
        double side = bendSeed % 2 == 0 ? 1 : -1;
        double Carve(double height, double s, double u)
        {
            double valley = Math.Round(u / spacing, MidpointRounding.AwayFromZero), local = u - valley * spacing;
            double centre = spacing * 0.3 * ReliefNoise.Fbm(s / (spacing * 0.27), valley * 7.3 + 0.5, bendSeed, 2);
            if (valley == 0 && radius > 0)
            {
                double detour = SmoothStep(1 - Math.Abs(s) / (radius * 2.4));
                centre = centre * (1 - detour) + side * radius * 1.3 * detour;
            }
            double w = SmoothStep(1.35 * (1 - Math.Abs(local - centre) / (spacing * 0.08 + radius * 0.2)));
            return height + (Math.Min(height, r.ValleyGradient * s - Math.Min(BedDepthM, relief * 0.1)) - height) * w;
        }

        var levels = new double[anchors.Count];
        for (int k = 0; k < anchors.Count; k++)
            levels[k] = Natural((anchors[k].X + 0.5) * cell, (anchors[k].Y + 0.5) * cell, out _, out _, out _) + TerraceM;

        var z = new double[n];
        var fold = new double[n];
        var along = new double[n];
        var across = new double[n];
        var terrace = new bool[n];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                double px = (x + 0.5) * cell, py = (y + 0.5) * cell;
                double height = Natural(px, py, out fold[i], out along[i], out across[i]), bank = double.MinValue;
                for (int k = 0; k < anchors.Count; k++)
                {
                    double ax = px - (anchors[k].X + 0.5) * cell, ay = py - (anchors[k].Y + 0.5) * cell;
                    double d = Math.Sqrt(ax * ax + ay * ay);
                    if (d <= radius) { terrace[i] = true; height = levels[k]; break; }
                    if (radius > 0 && d < radius * 1.6)
                    {
                        // fora do terraço o chão volta ao natural; do lado do vale desce primeiro à várzea
                        double back = SmoothStep((d - radius) / (radius * 0.6));
                        height = levels[k] + (height - levels[k]) * back;
                        bank = Math.Max(bank, levels[k] - (d - radius) * BankSlope); // a margem desce em rampa, sem degrau na porta da vila
                    }
                }
                z[i] = terrace[i] ? height : Math.Max(bank, Carve(height, along[i], across[i]));
            }

        // #1427: o mar no pé do vale; a erosão o vê plano, no nível dele, e o fundo volta no fim
        bool[]? ocean = null;
        double[]? seabed = null;
        double seaLevel = 0;
        if (r.Sea is { } sea)
        {
            var coast = new WorldRng(spec.Seed).Derive(0x53454153); // "SEAS"
            ulong wiggleSeed = (ulong)(coast.NextDouble() * (1UL << 53)), roughSeed = (ulong)(coast.NextDouble() * (1UL << 53));
            seaLevel = (anchors.Count > 0 ? levels[0] : 0) - sea.LevelBelowVillageM;
            ocean = new bool[n];
            seabed = new double[n];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (terrace[i]) continue;
                    double side2 = ((y + 0.5) * cell - cy) * cos - ((x + 0.5) * cell - cx) * sin;
                    double offshore = -along[i] - sea.DistanceM - sea.WiggleM * ReliefNoise.Fbm(side2 / 70, 0.5, wiggleSeed, 3);
                    double rough = ReliefNoise.Fbm(x * cell / 9, y * cell / 9, roughSeed, 3);
                    double shaped = SeaShaper.Shape(sea, seaLevel, z[i], offshore, side2, rough);
                    ocean[i] = shaped < seaLevel;
                    seabed[i] = shaped;
                    z[i] = Math.Max(shaped, seaLevel);
                }
        }

        var outlet = new bool[n];
        int inlet = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (x > 0 && y > 0 && x < w - 1 && y < h - 1) continue;
                int i = y * w + x;
                bool upstream = along[i] > 0 && Math.Abs(across[i]) < spacing * 0.5; // o alto do vale: por ali a água entra, não sai
                if (upstream) { if (inlet < 0 || z[i] < z[inlet]) inlet = i; }
                else outlet[i] = true;
            }
        for (int i = 0; i < n && ocean is not null; i++) outlet[i] |= ocean[i]; // todo rio acaba no mar
        if (Array.IndexOf(outlet, true) < 0) outlet[LowestBorder(z, w, h)] = true;
        double inflow = r.RiverCatchmentHa * 10_000;
        if (inflow <= 0) inlet = -1;

        var drainage = new DrainageGrid(w, h);
        var routing = new double[n];
        void Route()
        {
            for (int i = 0; i < n; i++) routing[i] = terrace[i] ? z[i] + 6 : z[i]; // a água contorna o terraço
            drainage.Route(routing, outlet, inlet, inflow);
        }

        for (int step = 0; step < r.ErosionSteps; step++)
        {
            Route();
            foreach (int c in drainage.Order)
            {
                if (terrace[c] || ocean?[c] == true) continue;
                int to = drainage.Receiver[c];
                double here = drainage.Filled[c]; // o buraco se enche de sedimento
                if (to == c || terrace[to]) { z[c] = here; continue; }
                double f = r.ErosionStrength * Incision * Math.Sqrt(drainage.AreaM2[c]) / cell;
                z[c] = (here + f * z[to]) / (1 + f);
            }
            if (step % 3 == 2 || step == r.ErosionSteps - 1) Relax(z, terrace, w, h, r.TalusSlope * cell);
            for (int i = 0; i < n && ocean is not null; i++) z[i] = ocean[i] ? seaLevel : Math.Max(z[i], seaLevel + 0.03);
        }

        Route();
        for (int i = 0; i < n; i++)
            if (!terrace[i]) z[i] = drainage.Filled[i];
        var water = MarkWater(r, drainage, z, terrace, w, h, ocean);
        for (int i = 0; i < n && ocean is not null; i++)
            if (ocean[i]) (water[i], z[i]) = (true, seabed![i]);

        double datum = anchors.Count > 0 ? levels[0] : 0;
        for (int i = 0; i < n; i++) z[i] -= datum;
        var above = new double[n];
        var source = new int[n];
        foreach (int c in drainage.Order) // de baixo para cima: a água de referência é a do receptor
        {
            int to = drainage.Receiver[c];
            source[c] = water[c] || to == c ? c : source[to];
            above[c] = Math.Max(0, z[c] - (ocean?[source[c]] == true ? seaLevel - datum : z[source[c]]));
        }
        return new Fields
        {
            Height = z,
            Fold = fold,
            Along = along,
            Across = across,
            AreaM2 = drainage.AreaM2,
            AboveWaterM = above,
            Receiver = drainage.Receiver,
            Water = water,
            Terrace = terrace,
            Sea = ocean,
            SeaDistanceM = ocean is null ? null : SeaShaper.Distances(ocean, w, h),
            SeaLevelM = seaLevel - datum,
            ReliefM = relief,
            SpacingM = spacing,
        };
    }

    /// <summary>O talude: onde a encosta passa do que o material segura, metade do excesso desce; depois um arraste leve arredonda.</summary>
    private static void Relax(double[] z, bool[] fixedCell, int w, int h, double maxDrop)
    {
        for (int pass = 0; pass < 3; pass++)
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (x + 1 < w) Slump(z, fixedCell, i, i + 1, maxDrop);
                    if (y + 1 < h) Slump(z, fixedCell, i, i + w, maxDrop);
                }
    }

    private static void Slump(double[] z, bool[] fixedCell, int a, int b, double maxDrop)
    {
        double d = z[a] - z[b], excess = Math.Abs(d) - maxDrop;
        double move = d * 0.02 + (excess > 0 ? (d > 0 ? excess : -excess) * 0.5 : 0);
        if (!fixedCell[a]) z[a] -= move * 0.5;
        if (!fixedCell[b]) z[b] += move * 0.5;
    }

    /// <summary>A água: toda célula por onde passa a bacia do riacho; o rio se alarga com a raiz da bacia, no nível do canal.</summary>
    private static bool[] MarkWater(ReliefRules r, DrainageGrid drainage, double[] z, bool[] terrace, int w, int h, bool[]? sea)
    {
        int n = w * h;
        var water = new bool[n];
        double threshold = r.StreamCatchmentHa * 10_000;
        int largest = -1;
        for (int i = 0; i < n; i++)
        {
            if (terrace[i] || sea?[i] == true) continue;
            if (largest < 0 || drainage.AreaM2[i] > drainage.AreaM2[largest]) largest = i;
            if (drainage.AreaM2[i] >= threshold) water[i] = true;
        }
        if (largest >= 0) water[largest] = true; // todo mapa tem de onde beber: ao menos a baixada que mais junta água
        var channel = (bool[])water.Clone();
        // de cima para baixo: onde dois canais se tocam vale o nível do de baixo
        for (int k = n - 1; k >= 0; k--)
        {
            int c = drainage.Order[k];
            if (!channel[c]) continue;
            int width = Math.Clamp((int)Math.Round(RiverWidthAt1Km2 * Math.Sqrt(drainage.AreaM2[c] / 1e6) / WorldScale.CellMeters, MidpointRounding.AwayFromZero), 1, MaxRiverCells);
            int lo = -(width - 1) / 2, hi = width / 2, cx = c % w, cy = c / w;
            for (int dy = lo; dy <= hi; dy++)
                for (int dx = lo; dx <= hi; dx++)
                {
                    int x = cx + dx, y = cy + dy;
                    if (x < 0 || y < 0 || x >= w || y >= h) continue;
                    int i = y * w + x;
                    if (terrace[i] || channel[i] || sea?[i] == true) continue;
                    water[i] = true;
                    if (z[c] >= z[i]) continue; // já está mais baixa: segue o caminho dela
                    z[i] = z[c]; // a margem alagada tem o nível do canal e corre para ele
                    drainage.Receiver[i] = c;
                }
        }
        return water;
    }

    private static int LowestBorder(double[] z, int w, int h)
    {
        int best = 0;
        for (int i = 0; i < z.Length; i++)
        {
            int x = i % w, y = i / w;
            if ((x == 0 || y == 0 || x == w - 1 || y == h - 1) && z[i] < z[best]) best = i;
        }
        return best;
    }

    internal static double SmoothStep(double t) => t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t);
}
