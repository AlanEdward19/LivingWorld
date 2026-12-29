using System.Globalization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;

namespace LivingWorld.Simulation.Observation;

/// <summary>#170: uma vez por ano, quanto se paga e a que preço se vende: o salário da fazenda e da ferraria (milésimos da tabela), o preço da
/// comida e da ferramenta, e a correlação entre a habilidade no ofício e o salário (em relação à tabela) de quem trabalha. Só lê.</summary>
public sealed class WageTally(WorldState world, SkillsRules skills)
{
    private readonly List<(double Skill, double Pay)> _pairs = [], _peers = [];
    private readonly List<int> _farm = [], _forge = [];
    private readonly List<long> _food = [], _tool = [];

    public void SampleYear()
    {
        int start = _pairs.Count;
        foreach (var shop in world.Workplaces)
        {
            if (shop.Closed || shop.Employees.Count == 0) continue;
            bool farm = shop.LocationType.Id == EconomyTally.FarmType;
            (farm ? _farm : _forge).Add(WageMarket.PmOf(world, shop));
            if (shop.Prices.TryGetValue(new ResourceType(farm ? world.EconomyRules.FoodResourceId : 4), out long price)) (farm ? _food : _tool).Add(price);
            foreach (var id in shop.Employees)
                if (world.FindNpc(id) is { IsAlive: true } npc && world.EconomyRules.WageByProfession.TryGetValue(npc.Profession.Id, out long table) && table > 0
                    && world.SkillsFor(skills).SkillByProfession.TryGetValue(npc.Profession.Id, out var skill))
                    _pairs.Add((npc.Skills.Get(skill), WageMarket.MonthlyOf(world, npc) / (double)table));
            // os colegas do mesmo ano e da mesma oficina, cada um em volta da média deles: o salário geral da época não entra na conta
            int hands = _pairs.Count - start;
            double skillMean = 0, payMean = 0;
            for (int i = start; i < _pairs.Count; i++) { skillMean += _pairs[i].Skill / hands; payMean += _pairs[i].Pay / hands; }
            for (int i = start; hands > 1 && i < _pairs.Count; i++) _peers.Add((_pairs[i].Skill - skillMean, _pairs[i].Pay - payMean));
            start = _pairs.Count;
        }
    }

    /// <summary>Todos os anos juntos: a época em que o salário geral é alto e a gente é nova pesa contra, e a em que ele cai com a gente já hábil também.</summary>
    public double SkillPayCorrelation => Correlation(_pairs);

    /// <summary>Entre colegas da mesma oficina no mesmo ano: o mais hábil ganha mais?</summary>
    public double PeerSkillPayCorrelation => Correlation(_peers);

    public string Line(ulong seed) => string.Create(CultureInfo.InvariantCulture,
        $"salario seed={seed} fazenda_pm={Mean(_farm.Select(v => (double)v)):F0} fazenda_max={(_farm.Count == 0 ? 0 : _farm.Max())} ferraria_pm={Mean(_forge.Select(v => (double)v)):F0} ferraria_max={(_forge.Count == 0 ? 0 : _forge.Max())} preco_comida={Mean(_food.Select(v => (double)v)):F2} preco_comida_max={(_food.Count == 0 ? 0 : _food.Max())} preco_ferramenta={Mean(_tool.Select(v => (double)v)):F1} ferramenta_min={(_tool.Count == 0 ? 0 : _tool.Min())} ferramenta_max={(_tool.Count == 0 ? 0 : _tool.Max())} corr_habilidade={SkillPayCorrelation:F3} corr_colegas={PeerSkillPayCorrelation:F3} n={_pairs.Count}");

    private static double Mean(IEnumerable<double> values) => values.DefaultIfEmpty(0).Average();

    private static double Correlation(List<(double X, double Y)> pairs)
    {
        if (pairs.Count < 2) return 0;
        double mx = pairs.Average(p => p.X), my = pairs.Average(p => p.Y);
        double sxy = 0, sxx = 0, syy = 0;
        foreach (var (x, y) in pairs) { sxy += (x - mx) * (y - my); sxx += (x - mx) * (x - mx); syy += (y - my) * (y - my); }
        return sxx <= 0 || syy <= 0 ? 0 : sxy / Math.Sqrt(sxx * syy);
    }
}
