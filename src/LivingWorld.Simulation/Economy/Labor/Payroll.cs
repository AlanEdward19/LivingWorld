using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Economy.Labor;

/// <summary>Se o empregador vem pagando o que deve (AD-128): falso depois de uma folha que não fechou, até voltar a ter caixa. Ninguém escolhe, nem fica anos, num
/// emprego que não paga: sem isso a oficina falida segurava dezenas de trabalhadores sem salário enquanto havia vaga paga
/// ao lado. Economia desligada ou ofício sem salário declarado: sempre pode.</summary>
internal static class Payroll
{
    public static bool CanPay(WorldState world, Workplace workplace, ProfessionType profession)
    {
        var rules = world.EconomyRules;
        if (!rules.Enabled || !rules.WageByProfession.ContainsKey(profession.Id)) return true;
        return !workplace.PayrollFailed;
    }

    /// <summary>#903: se o empregador pode tomar <paramref name="npc"/> no ofício: vem pagando (<see cref="CanPay"/>) e, na oficina de dono, o caixa
    /// cobre <see cref="CreditRules.HiringPayrollMonths"/> meses da folha já com ele. O próprio dono entra sempre: ele não é demitido por falta
    /// de caixa. A oficina da cidade também, porque a cidade cobre a folha dela.</summary>
    public static bool CanTakeOn(WorldState world, Workplace workplace, ProfessionType profession, Npc npc)
    {
        if (!CanPay(world, workplace, profession)) return false;
        if (!world.CreditOn || workplace.Owner is not { } owner || owner == npc.Id) return true;
        double months = world.EconomyRules.Credit!.HiringPayrollMonths;
        if (months <= 0 || !world.EconomyRules.WageByProfession.TryGetValue(profession.Id, out long payroll)) return true;
        if (world.EconomyRules.Reactive?.Wage is not null) payroll = (long)Math.Round(payroll * (workplace.WagePm / 1000.0)); // #170: o que esta oficina paga hoje
        if (workplace.Treasury.Amount < months * payroll) return false;
        var employees = workplace.Employees;
        for (int i = 0; i < employees.Count; i++)
            if (world.FindNpc(employees[i]) is { IsAlive: true } hand && WageOf(world, workplace, hand) is { } wage) payroll += wage;
        return workplace.Treasury.Amount >= months * payroll;
    }

    /// <summary>O salário do mês dele (o peso da criação já aplicado); nulo: a folha do mês não paga este.</summary>
    private static long? WageOf(WorldState world, Workplace workplace, Npc npc)
    {
        if (world.Careers is { Jobs.Count: > 0 } careers && careers.JobOf(npc.Id.Value) is not null) return null; // #285: quem tem cargo recebe pelo turno (o livro de carreiras), não a folha do mês do ofício
        if (!world.EconomyRules.WageByProfession.TryGetValue(npc.Profession.Id, out var wage)) return null;
        if (world.EconomyRules.Reactive?.Wage is not null) wage = (long)Math.Round(wage * (workplace.WagePm / 1000.0) * workplace.WageShareOf(npc.Id)); // #170
        return (long)Math.Round(world.FamilyRules.ApplyUpbringingWeight(wage, npc.Upbringing)
            * LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.PaidStay(world, npc)); // #148: as horas a mais que fez entram na folha
    }

    /// <summary>Salário do mês de cada empregado vivo com ofício assalariado, em ordem de id (o peso da criação já aplicado).</summary>
    public static List<(Npc Npc, Money Wage)> Due(WorldState world, Workplace workplace)
    {
        var employees = workplace.Employees;
        var due = new List<(Npc Npc, Money Wage)>(employees.Count);
        for (int i = 0; i < employees.Count; i++)
            if (world.FindNpc(employees[i]) is { IsAlive: true } npc && WageOf(world, workplace, npc) is { } wage) due.Add((npc, new Money(wage)));
        due.Sort(static (a, b) => a.Npc.Id.Value.CompareTo(b.Npc.Id.Value));
        return due;
    }

    /// <summary>A folha do mês inteira: a soma de <see cref="Due"/>, sem montar a lista.</summary>
    public static long Total(WorldState world, Workplace workplace)
    {
        long total = 0;
        var employees = workplace.Employees;
        for (int i = 0; i < employees.Count; i++)
            if (world.FindNpc(employees[i]) is { IsAlive: true } npc && WageOf(world, workplace, npc) is { } wage) total += wage;
        return total;
    }

    /// <summary>Preço de uma refeição do empregador na caderneta (AD-151), ou −1 sem contrato que a inclua (ofício sem salário). O
    /// preço é o da venda do local (o piso do recurso fora do mercado), nunca menos de 1. Não há teto aqui: o que o salário do mês
    /// não cobre a oficina paga em espécie (<see cref="WagePaymentSystem"/>), como o empregador que alimenta na carestia.</summary>
    public static long BoardCharge(WorldState world, Workplace workplace, Npc npc, ResourceType resource)
    {
        var rules = world.EconomyRules;
        if (!rules.WageByProfession.ContainsKey(npc.Profession.Id)) return -1;
        return workplace.Prices.TryGetValue(resource, out var p) && p > 0 ? p
            : rules.PriceFloor.TryGetValue(resource.Id, out var floor) && floor > 0 ? floor : 1;
    }

    /// <summary>Reserva de giro (AD-140/AD-144): <see cref="EconomyRules.WorkingCapitalPayrollMonths"/> meses da folha que o
    /// local pode ter de pagar: a maior entre a folha atual e a lotação possível (os adultos da cidade, até as vagas, ao salário
    /// do ofício do local), nunca menos que um salário. Só a folha do dia deixava a oficina que estava vazia no fim do mês com
    /// um salário de reserva: a gente voltava, a folha não fechava e todos fugiam dela (achado na vila de 30, AD-144).</summary>
    public static long WorkingReserve(WorldState world, Workplace workplace)
    {
        var rules = world.EconomyRules;
        long payroll = Total(world, workplace);

        long tradeWage = 0;
        foreach (var (profession, type) in world.EconomyCatalog.LocationTypeByProfession)
            if (type == workplace.LocationType.Id && rules.WageByProfession.TryGetValue(profession, out var wage))
                tradeWage = Math.Max(tradeWage, wage * WageMarket.PmOf(world, workplace) / 1000);

        long staff = 0;
        if (tradeWage > 0)
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (staff >= workplace.MaxVacancies) break;
                if (npc.City == workplace.City && npc.AgeYears(world.CurrentDate) >= 15) staff++;
            }

        long minWage = rules.WageByProfession.Count == 0 ? 0 : rules.WageByProfession.Values.Min();
        return (long)Math.Ceiling(Math.Max(Math.Max(payroll, staff * tradeWage), minWage) * Math.Max(0, rules.WorkingCapitalPayrollMonths));
    }
}
