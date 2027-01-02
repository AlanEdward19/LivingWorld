using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Emergencies;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Emergencies;

/// <summary>#1426: o dinheiro que fica no prédio de um negócio, e o que vale a pena para quem rouba. O <c>Treasury</c> é tudo o que o lugar tem; quase tudo está no banco, fora do alcance de quem entra armado. Na gaveta
/// fica o movimento de uns dias, medido pela folha, e o dado diz quem guarda mais. Quem rouba pesa o que imagina levar contra o risco de ser pego e o que tem a perder; o saldo ninguém vê.</summary>
internal static class Tills
{
    /// <summary>O que o assalto encontra: o que o lugar costuma guardar, se ele ainda tem isso.</summary>
    internal static long OnPremises(WorldState world, EmergencyRules rules, Workplace shop) => Math.Min(shop.Treasury.Amount, Known(world, rules.TillsOr, shop));

    /// <summary>O que se imagina que haja ali, olhando de fora: o tipo de lugar, a folha e há quanto tempo o levaram. Cada dia sem roubo repõe um dia de movimento; enquanto dura o alerta o dono leva o
    /// dinheiro ao banco mais vezes (metade no começo), e o cofre só volta a encher no fim dele.</summary>
    internal static long Known(WorldState world, TillRules rules, Workplace shop)
    {
        var type = TypeOf(rules, shop);
        double since = DaysSinceRobbed(world, rules, shop);
        double calm = Math.Min(1, since / Math.Max(1, rules.AlertDays));
        return (long)(DayPay(world, shop) * Math.Min(since, DaysOf(rules, type, shop)) * (1 + calm) / 2 + (type?.Coins ?? 0) * calm);
    }

    private static double DaysOf(TillRules rules, TillType? type, Workplace shop) => type?.Days ?? (shop.Prices.Count > 0 ? rules.CounterDays : rules.BackDays);

    /// <summary>Há na cidade dele algum caixa que renda o bastante, com alerta ou sem? Não vale o negócio dele nem o lugar onde trabalha.</summary>
    internal static bool Any(WorldState world, EmergencyRules rules, Npc npc)
    {
        var tills = rules.TillsOr;
        foreach (var shop in world.Workplaces)
            if (Within(world, npc, shop) && DayPay(world, shop) * DaysOf(tills, TypeOf(tills, shop), shop) + (TypeOf(tills, shop)?.Coins ?? 0) >= Math.Max(1, rules.RobberyTill)) return true;
        return false;
    }

    /// <summary>O que espera quem pensa em roubar: o melhor caixa e a rua à noite, já descontados o risco e o que ele perde se for pego. Zero ou menos não compensa.</summary>
    internal static (double Till, double Street) Hopes(WorldState world, EmergencyRules rules, Npc npc)
    {
        double till = 0, stake = Stake(world, rules.TillsOr, npc);
        foreach (var shop in world.Workplaces) till = Math.Max(till, Hope(world, rules, npc, shop, stake));
        return (till, Net(Pocket(world, npc) * StreetShare, rules.TillsOr.StreetRisk, stake));
    }

    internal const double StreetShare = 0.7;

    /// <summary>Para onde vai quem decidiu roubar um caixa: sorteio semeado entre os lugares da cidade dele, pelo que cada um promete depois do risco. <paramref name="busy"/>: os prédios com gente
    /// dentro agora, que da rua se vê; porta fechada não é roubo a caixa.</summary>
    internal static Workplace? Choose(WorldState world, EmergencyRules rules, Npc npc, double draw, IReadOnlySet<long>? busy = null)
    {
        double stake = Stake(world, rules.TillsOr, npc), sum = 0;
        var hopes = world.Workplaces.Where(w => busy is null || w.Building is { } at && busy.Contains(at.Value)).OrderBy(w => w.Id.Value).Select(shop => (Shop: shop, Hope: Hope(world, rules, npc, shop, stake))).Where(h => h.Hope > 0).ToList();
        foreach (var (_, hope) in hopes) sum += hope;
        double left = draw * sum;
        foreach (var (shop, hope) in hopes)
            if ((left -= hope) < 0) return shop;
        return hopes.Count == 0 ? null : hopes[^1].Shop;
    }

    /// <summary>Os prédios com algum adulto dentro.</summary>
    internal static IReadOnlySet<long> Busy(WorldState world, Npc npc)
    {
        var busy = new HashSet<long>();
        foreach (var other in world.AliveNpcIndex.Alive)
            if (other.Id != npc.Id && other.City == npc.City && other.AgeYears(world.CurrentDate) >= 18 && LivingWorld.Simulation.Players.PlayerGround.InsideBuilding(world, other) is { } inside) busy.Add(inside);
        return busy;
    }

    private static double Hope(WorldState world, EmergencyRules rules, Npc npc, Workplace shop, double stake)
    {
        if (!Within(world, npc, shop)) return 0;
        long known = Known(world, rules.TillsOr, shop);
        return known < Math.Max(1, rules.RobberyTill) ? 0 : Math.Max(0, Net(known * rules.RobberyShare, RiskOf(world, rules.TillsOr, shop), stake));
    }

    /// <summary>Quanto sobra, em média: o que se leva se der certo, menos o que se perde se for pego. O risco 1 é meio a meio.</summary>
    private static double Net(double take, double risk, double stake) => (take - risk * stake) / (1 + risk);

    /// <summary>A gente atrás do balcão, a vigilância do tipo de lugar, um posto da guarda ao lado e o alerta de quem foi roubado há pouco.</summary>
    internal static double RiskOf(WorldState world, TillRules rules, Workplace shop)
    {
        double risk = rules.StaffRisk * Staff(world, shop) + (TypeOf(rules, shop)?.Risk ?? 0);
        foreach (var post in world.Workplaces)
            if (TypeOf(rules, post) is { Guard: true } && Math.Abs(post.Location.X - shop.Location.X) + Math.Abs(post.Location.Y - shop.Location.Y) <= rules.GuardCells) { risk += rules.GuardRisk; break; }
        return risk + rules.AlertRisk * Math.Max(0, 1 - DaysSinceRobbed(world, rules, shop) / Math.Max(1, rules.AlertDays));
    }

    /// <summary>O que quem é pego deixa para trás: a pena, em dias de salário, para qualquer um; outro tanto para quem perde um emprego e outro para quem tem família em casa.</summary>
    private static double Stake(WorldState world, TillRules rules, Npc npc)
    {
        double day = LivingWorld.Simulation.Cities.Streets.PavingDecision.DayWage(world) * rules.StakeDays;
        bool family = npc.Household is { } home && world.FindHousehold(home) is { Members.Count: > 1 };
        return day + (npc.Employer is not null ? day : 0) + (family ? day : 0);
    }

    /// <summary>O que um adulto comum da cidade costuma ter no bolso: a mediana, que um rico não puxa.</summary>
    private static double Pocket(WorldState world, Npc npc)
    {
        var purses = world.AliveNpcIndex.Alive.Where(n => n.City == npc.City && n.Id != npc.Id && n.AgeYears(world.CurrentDate) >= 18).Select(n => n.Wallet.Amount).Order().ToList();
        return purses.Count == 0 ? 0 : purses[purses.Count / 2];
    }

    private static bool Within(WorldState world, Npc npc, Workplace shop) =>
        shop.City == npc.City && !shop.Closed && shop.Owner != npc.Id && npc.Employer != shop.Id && !shop.Employees.Contains(npc.Id) && shop.Building is { } at && world.FindBuilding(at)?.Position is not null;

    private static double DaysSinceRobbed(WorldState world, TillRules rules, Workplace shop)
    {
        foreach (var hit in world.Emergencies?.Robbed ?? [])
            if (hit.Shop == shop.Id.Value) return Math.Max(0, world.CurrentDate.TotalMilliseconds - hit.AtMs) / (double)(WorldMillis.PerHour * world.Calendar.HoursPerDay);
        return double.MaxValue;
    }

    private static TillType? TypeOf(TillRules rules, Workplace shop)
    {
        foreach (var type in rules.Types ?? [])
            if (type.LocationType == shop.LocationType.Id) return type;
        return null;
    }

    private static double DayPay(WorldState world, Workplace shop)
    {
        double careers = CareerWork.DayPayOf(world, shop);
        return careers > 0 ? careers : shop.Employees.Count * LivingWorld.Simulation.Cities.Streets.PavingDecision.DayWage(world);
    }

    private static int Staff(WorldState world, Workplace shop)
    {
        int jobs = 0;
        foreach (var job in world.Careers?.Jobs ?? [])
            if (job.Employer == shop.Id.Value) jobs++;
        return Math.Max(jobs, shop.Employees.Count);
    }
}
