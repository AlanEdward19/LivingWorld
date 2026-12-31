using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Relief;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Economy.Mining;

/// <summary>#308 (ADR-0072): o turno da mina lê a camada. Procura o veio pelo sinal na superfície (o mais raso, depois o mais perto), abre o
/// poço por solo e rocha (cada uma com a sua dureza, mais cara abaixo do lençol), tira o minério da célula até acabar e segue o veio pela
/// vizinha; sem vizinha, abre outro poço. Sem veio ao alcance a mina está esgotada. Só a frente de lavra custa por dia: O(1).</summary>
internal static class MineWorks
{
    /// <summary>Seção do poço e da galeria: uma célula (m²).</summary>
    private const double SectionM2 = WorldScale.CellMeters * WorldScale.CellMeters;
    private const double Milli = 1000.0;

    private static readonly (int Dx, int Dy)[] Sides = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];

    /// <summary>O mapa e a receita dão mina: há subsolo e a receita cava.</summary>
    internal static bool Digs(WorldState world, ProductionRecipe recipe) => recipe.Mine is not null && world.Map.Geology is { HasSubsoil: true };

    /// <summary>A mina sem veio ao alcance: não toma mais gente e o trabalho ali não vale nada.</summary>
    internal static bool IsSpent(WorldState world, Workplace workplace) => world.Mines?.Of(workplace.Id.Value) is { Spent: true };

    /// <summary>Um turno com <paramref name="workerDays"/> dias de trabalho (já com perícia, força e ferramenta). Devolve o que saiu, por recurso.</summary>
    internal static SortedDictionary<int, long> Work(WorldState world, Workplace workplace, ProductionRecipe recipe, EconomyRules economy, double workerDays)
    {
        var rules = recipe.Mine!;
        var geology = world.Map.Geology!;
        var yield = new SortedDictionary<int, long>();
        if (workerDays <= 0 || IsSpent(world, workplace)) return yield;
        var ledger = world.MineBook();
        var mine = ledger.Open(workplace.Id.Value);
        long budget = mine.CarryWork + (long)Math.Round(workerDays * Milli, MidpointRounding.AwayFromZero);
        int? stone = rules.StoneUnitsPerM3 > 0 ? geology.Spec.Rules.Subsoil!.StoneResourceId : null;
        while (budget > 0)
        {
            var face = mine.Face;
            if (face is null)
            {
                face = NextFace(world, geology, ledger, mine, workplace, recipe, rules);
                if (face is null) { mine.Spent = true; budget = 0; break; }
                if (face.Shaft) MineSpoil.Reserve(world, ledger, face, workplace, stone is not null);
                ledger.Add(mine, face);
            }
            if (face.WorkLeft > 0)
            {
                long spent = Math.Min(budget, face.WorkLeft);
                if (stone is not null && face.Work > 0)
                    mine.CarryStone += (long)(RockVolumeM3(geology, face) * rules.StoneUnitsPerM3 * Milli * spent / face.Work);
                if (mine.OpenShaft is { SpoilCells: > 0 } shaft)
                {
                    double litres = 1000 * (face.Shaft ? SectionM2 * face.DepthCm / 100.0 : RockVolumeM3(geology, face));
                    if (stone is not null) litres -= 1000 * RockVolumeM3(geology, face);
                    long before = face.Work - face.WorkLeft;
                    shaft.SpoilLitres += (long)(litres * (before + spent) / face.Work) - (long)(litres * before / face.Work);
                }
                face.WorkLeft -= spent;
                budget -= spent;
                continue;
            }
            long perDay = recipe.Outputs[face.Ore];
            var ore = new ResourceType(face.Ore);
            long room = economy.CapacityOf(ore, workplace.LocationType) - workplace.Stock.GetValueOrDefault(ore) - yield.GetValueOrDefault(face.Ore);
            if (room <= 0) { budget = 0; break; } // depósito cheio: o minério fica na terra, não no chão
            long units = Math.Min(Math.Min(face.Left, room), budget * perDay / 1000);
            if (units <= 0) break; // menos de uma unidade: o trabalho fica para amanhã
            face.Left -= units;
            budget -= (units * 1000 + perDay - 1) / perDay;
            yield[face.Ore] = yield.GetValueOrDefault(face.Ore) + units;
        }
        mine.CarryWork = Math.Max(0, budget);
        if (stone is { } stoneId && mine.CarryStone >= 1000)
        {
            yield[stoneId] = yield.GetValueOrDefault(stoneId) + mine.CarryStone / 1000;
            mine.CarryStone %= 1000;
        }
        return yield;
    }

    /// <summary>A próxima célula: a vizinha do mesmo veio (a partir da frente, de trás para a frente) ou um poço novo no melhor sinal.</summary>
    private static MineCut? NextFace(WorldState world, MapGeology g, MineLedger ledger, Mine mine, Workplace workplace, ProductionRecipe recipe, MiningRules rules)
    {
        for (int k = mine.Cuts.Count - 1; k >= 0; k--)
        {
            var from = mine.Cuts[k];
            MineCut? best = null;
            foreach (var (dx, dy) in Sides)
            {
                var cell = new CellCoord(from.X + dx, from.Y + dy);
                if (g.VeinAt(cell) is not { } vein || vein.Ore.ResourceId != from.Ore || vein.DepthM > rules.MaxDepthM) continue;
                if (g.IsWater(cell) || ledger.CutAt(cell) is not null || !InReach(cell, workplace.Location, rules)) continue;
                // a galeria sobe ou desce com o veio; o que se tira a mais é a diferença de cota entre os dois pisos
                double step = Math.Abs(g.HeightM(cell) - vein.DepthM - (g.HeightM(from.Cell) - from.DepthCm / 100.0));
                double work = step * SectionM2 * HardnessAt(g, cell, vein.DepthM, rules) / rules.DigM3PerWorkerDay;
                if (best is not null && vein.Units <= best.Left) continue;
                best = Cut(cell, vein, work, shaft: false);
            }
            if (best is not null) return best;
        }
        return Prospect(world, ledger, workplace.Location, recipe, rules) is { } site
            ? Cut(site, g.VeinAt(site)!.Value, ShaftWork(g, site, g.VeinAt(site)!.Value.DepthM, rules), shaft: true)
            : null;
    }

    private static MineCut Cut(CellCoord cell, (OreRule Ore, double DepthM, int Units) vein, double work, bool shaft)
    {
        long milli = (long)Math.Round(work * Milli, MidpointRounding.AwayFromZero);
        return new MineCut
        {
            X = cell.X,
            Y = cell.Y,
            DepthCm = (int)Math.Round(vein.DepthM * 100, MidpointRounding.AwayFromZero),
            Ore = vein.Ore.ResourceId,
            Left = vein.Units,
            Work = milli,
            WorkLeft = milli,
            Shaft = shaft,
        };
    }

    private static bool InReach(CellCoord cell, CellCoord from, MiningRules rules)
    {
        double dx = cell.X - from.X, dy = cell.Y - from.Y, reach = rules.ReachM / WorldScale.CellMeters;
        return dx * dx + dy * dy <= reach * reach;
    }

    /// <summary>Quem procura acha o veio pelo sinal que chega à superfície: o de menor profundidade (em faixas da altura do afloramento) e,
    /// entre iguais, o mais perto. Fora do terraço da vila, da água e do que já foi aberto. Nulo = nada ao alcance.</summary>
    internal static CellCoord? Prospect(WorldState world, MineLedger? ledger, CellCoord from, ProductionRecipe recipe, MiningRules rules)
    {
        var g = world.Map.Geology!;
        int reach = (int)(rules.ReachM / WorldScale.CellMeters);
        double limit = Math.Min(rules.MaxDepthM, Math.Max(rules.ProspectDepthM, MapGeology.OutcropDepthM));
        HashSet<CellCoord>? built = null;
        CellCoord? best = null;
        (int Band, long Distance) bestScore = default;
        for (int y = Math.Max(0, from.Y - reach); y <= Math.Min(g.Height - 1, from.Y + reach); y++)
            for (int x = Math.Max(0, from.X - reach); x <= Math.Min(g.Width - 1, from.X + reach); x++)
            {
                var cell = new CellCoord(x, y);
                if (g.VeinAt(cell) is not { } vein || vein.DepthM > limit || !recipe.Outputs.TryGetValue(vein.Ore.ResourceId, out long perDay) || perDay <= 0) continue;
                if (g.IsWater(cell) || g.IsTerrace(cell) || !InReach(cell, from, rules) || ledger?.CutAt(cell) is not null || ledger?.Keeps(cell) == true) continue;
                if (LivingWorld.Simulation.Cities.WorkStands.IsUnderBuilding(world, cell)) continue;
                long dx = x - from.X, dy = y - from.Y;
                var score = ((int)(vein.DepthM / MapGeology.OutcropDepthM), dx * dx + dy * dy);
                if (best is not null && score.CompareTo(bestScore) >= 0) continue;
                if (!MineSpoil.FreeAround(world, ledger, cell, built ??= MineSpoil.Unlotted(world))) continue;
                best = cell;
                bestScore = score;
            }
        return best;
    }

    /// <summary>Dias de trabalhador para abrir o poço até <paramref name="depthM"/>, camada por camada.</summary>
    internal static double ShaftWork(MapGeology g, CellCoord cell, double depthM, MiningRules rules)
    {
        const double step = 0.25;
        double work = 0;
        for (double d = 0; d < depthM; d += step)
        {
            double slice = Math.Min(step, depthM - d);
            work += slice * SectionM2 * HardnessAt(g, cell, d + slice / 2, rules);
        }
        return work / rules.DigM3PerWorkerDay;
    }

    private static double HardnessAt(MapGeology g, CellCoord cell, double depthM, MiningRules rules) =>
        g.Spec.Rules.Subsoil!.HardnessOf(g.RockAt(cell, depthM)) * (depthM > g.WaterTableM(cell) ? 1 + rules.FloodedExtraWork : 1);

    /// <summary>Rocha (sem o solo) que sai ao abrir a célula, em m³.</summary>
    private static double RockVolumeM3(MapGeology g, MineCut cut) =>
        (cut.Shaft ? Math.Max(0, cut.DepthCm / 100.0 - g.SoilDepthM(cut.Cell)) : MapGeology.VeinThicknessM) * SectionM2;
}
