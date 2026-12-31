using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Circulation;

namespace LivingWorld.Simulation.Cities;

/// <summary>#900: a freguesia de uma oficina. O freguês não sabe de longe o preço do dia: vai a um lugar e compra do mais barato que vê ali
/// (<see cref="Arrange"/>). Onde há mais oficinas à vista ele espera achar preço menor, e a ida só pesa se for longa; por isso quem abre longe das outras
/// vende menos (<see cref="LostAt"/>), e ofícios iguais se juntam sem que nada marque o lugar.</summary>
internal sealed class ShopCustom
{
    private readonly record struct Buyer(CellCoord At, double Worth, double Spend);

    private readonly List<Buyer> _buyers = [];
    private List<Workplace> _rivals = [];
    private int[] _seen = [];
    private CompareRules _rules = null!;
    private double _hourValue;

    internal static CompareRules? RulesOf(WorldState world) =>
        world.StreetRules.Places?.Compare is { } rules && WorkPlaces.On(world) ? rules : null;

    private static int Apart(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>A parte do preço que se espera poupar comparando <paramref name="sellers"/> vendedores: o menor de n preços espalhados por igual em
    /// torno da média, com o desvio-padrão da regra.</summary>
    internal static double Saving(CompareRules rules, int sellers) => sellers <= 1 ? 0 : 1.7320508 * rules.PriceSpread * (sellers - 1) / (sellers + 1);

    private static double WalkCost(double hourValue, int cells) => 2 * cells * WorldScale.CellBaseHours * hourValue;

    private static double HourValue(WorldState world) => PavingDecision.DayWage(world) / (double)Math.Max(1, world.StreetRules.CrewHoursPerDay);

    /// <summary>A ordem em que quem está em <paramref name="at"/> procura estes vendedores: primeiro o lugar que lhe sai mais em conta (a ida menos o que
    /// espera poupar no gasto <paramref name="spend"/>) e, nele, do mais barato ao mais caro; o que faltar, no lugar seguinte. Sem a regra ou com um
    /// vendedor só, a ordem recebida.</summary>
    internal static IReadOnlyList<Workplace> Arrange(WorldState world, CellCoord at, IReadOnlyList<Workplace> sellers, Func<Workplace, long> price, long units)
    {
        if (sellers.Count < 2 || RulesOf(world) is not { } rules) return sellers;
        double hour = HourValue(world), spend = units * sellers.Average(s => (double)price(s));
        var left = sellers.ToList();
        var order = new List<Workplace>(left.Count);
        while (left.Count > 0)
        {
            Workplace? spot = null;
            double least = double.MaxValue;
            foreach (var s in left.OrderBy(s => Apart(s.Location, at)).ThenBy(s => s.Id.Value)) // empate: o mais perto, depois o mais antigo
            {
                int seen = 0;
                foreach (var o in left) if (Apart(o.Location, s.Location) <= rules.SightCells) seen++;
                double cost = WalkCost(hour, Apart(s.Location, at)) - spend * Saving(rules, seen);
                if (cost < least) (spot, least) = (s, cost);
            }
            var here = left.Where(s => Apart(s.Location, spot!.Location) <= rules.SightCells)
                .OrderBy(price).ThenBy(s => Apart(s.Location, at)).ThenBy(s => s.Id.Value).ToList();
            order.AddRange(here);
            left.RemoveAll(here.Contains);
        }
        return order;
    }

    /// <summary>Quem compra o que este ofício faz, quanto gasta por ano e por ida, e os concorrentes da cidade; nulo sem a regra, sem concorrente (a
    /// freguesia é dele em qualquer lote) ou sem quem compre.</summary>
    internal static ShopCustom? Of(WorldState world, City city, int locationType)
    {
        if (RulesOf(world) is not { } rules || !world.EconomyCatalog.Recipes.TryGetValue(locationType, out var recipe)) return null;
        var rivals = world.Workplaces.Where(w => w.City == city.Id && !w.Closed && w.LocationType.Id == locationType).OrderBy(w => w.Id.Value).ToList();
        if (rivals.Count == 0) return null;
        var custom = new ShopCustom { _rules = rules, _rivals = rivals, _hourValue = HourValue(world) };
        custom._seen = [.. rivals.Select(r => rivals.Count(o => Apart(o.Location, r.Location) <= rules.SightCells))];
        double days = world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear;
        void Add(CellCoord at, double units, long price)
        {
            if (units > 0) custom._buyers.Add(new(at, units * price, Math.Max(1, units / world.Calendar.MonthsPerYear) * price)); // compra uma vez por mês
        }
        foreach (int made in recipe.Outputs.Keys.Order())
        {
            var resource = new ResourceType(made);
            long price = rivals.Min(r => Economy.Supply.InputSupplySystem.PriceOf(world.EconomyRules, r, resource));
            foreach (var shop in world.Workplaces)
            {
                if (shop.City != city.Id || shop.Closed || !world.EconomyCatalog.Recipes.TryGetValue(shop.LocationType.Id, out var other)) continue;
                double units = other.Inputs.TryGetValue(made, out long used) ? used * shop.Employees.Count * days : 0;
                if (other.Tool is { } tool && tool.ResourceId == made) units += tool.WearPerWorkerYear * shop.Employees.Count;
                Add(shop.Location, units, price);
            }
            if (world.EconomyRules.Circulation?.HomeWares is not { } wares || HomeWaresSystem.WareOf(world)?.Id != made) continue;
            foreach (var home in world.Households)
                if (home.City == city.Id && !home.IsEmpty && !home.IsHomeless)
                    Add(home.Location, HomeWaresSystem.KitOf(world, home, wares) * wares.WearPerYear, price);
        }
        return custom._buyers.Count == 0 ? null : custom;
    }

    /// <summary>O concorrente com mais oficinas à vista: perto dele é o primeiro lugar que quem abre vai olhar.</summary>
    internal CellCoord Busiest => _rivals[Array.IndexOf(_seen, _seen.Max())].Location;

    /// <summary>A venda de um ano que fica com os concorrentes se a oficina abrir em <paramref name="cell"/>, a preços iguais.</summary>
    internal double LostAt(CellCoord cell)
    {
        int here = 1;
        foreach (var rival in _rivals) if (Apart(rival.Location, cell) <= _rules.SightCells) here++;
        double lost = 0;
        foreach (var (at, worth, spend) in _buyers)
        {
            double mine = WalkCost(_hourValue, Apart(cell, at)) - spend * Saving(_rules, here), least = double.MaxValue;
            int sellers = 1;
            bool withMe = false;
            for (int i = 0; i < _rivals.Count; i++)
            {
                bool near = Apart(_rivals[i].Location, cell) <= _rules.SightCells;
                int seen = _seen[i] + (near ? 1 : 0);
                double cost = WalkCost(_hourValue, Apart(_rivals[i].Location, at)) - spend * Saving(_rules, seen);
                if (cost < least) (least, sellers, withMe) = (cost, seen, near);
            }
            if (mine < least) (sellers, withMe) = (here, true);
            lost += withMe ? worth * (sellers - 1) / sellers : worth; // no mesmo lugar, a freguesia se reparte
        }
        return lost;
    }
}
