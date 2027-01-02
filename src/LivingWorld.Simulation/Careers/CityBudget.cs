using LivingWorld.Domain.Cities;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Careers;

/// <summary>#1426: a prefeitura que se ajusta (<see cref="CityBudgetDef"/>). Com a bolsa abaixo da reserva, devagar, o imposto alcança o dinheiro parado (o caixa de empresa muito acima da folha e a poupança alta das casas) e os
/// contratos de fora encolhem; com a reserva cheia, tudo volta. Quem guarda muito é o esteio da cidade: se fecha ou vai embora, o imposto dele some. A moeda só muda de mão.</summary>
internal static class CityBudget
{
    private const int SpendingMonths = 3; // a média que diz o gasto da cidade
    private const int NewsStepPm = 250; // a notícia sai a cada quarto do teto, e quando o imposto começa ou acaba

    internal static void Tick(WorldState world, TickContext ctx, CareerCatalog catalog, long day)
    {
        if (catalog.CityBudget is not { } rules || day < rules.FirstDay || (day - rules.FirstDay) % rules.EveryDays != 0) return;
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value).ToList())
        {
            long target = Target(world, rules, city, day);
            int before = PmOf(world, city), wanted = target <= 0 ? 0 : (int)Math.Clamp(1000 * (target - city.Treasury.Amount) / target, 0, 1000);
            int now = Math.Abs(wanted - before) < rules.StepPm && wanted > 0 ? before : before + Math.Clamp(wanted - before, -rules.StepPm, rules.StepPm); // a folga de um passo: perto da reserva o imposto não sobe e desce todo mês
            if (now != before) Set(world, ctx, city, now, target);

            if (now > 0) Collect(world, ctx, catalog, rules, city, now);
        }
    }

    /// <summary>A reserva pretendida: os dias do dado vezes o gasto médio por dia dos últimos meses cheios.</summary>
    private static long Target(WorldState world, CityBudgetDef rules, City city, long day)
    {
        long perMonth = world.Calendar.DaysPerMonth, full = day / perMonth, months = Math.Min(SpendingMonths, full);
        if (months == 0) return 0;
        long spent = 0;
        foreach (var m in world.TreasuryOf(city.Id, (full - months) * perMonth, full * perMonth - 1))
            if (m.Month < full && m.Month >= full - months) spent += m.Spending;
        return spent * rules.ReserveDays / (months * perMonth);
    }

    /// <summary>As empresas da cidade pagam sobre o caixa que não precisam para a folha. O serviço que a própria cidade paga fica de fora.</summary>
    private static void Collect(WorldState world, TickContext ctx, CareerCatalog catalog, CityBudgetDef rules, City city, int pm)
    {
        foreach (var place in world.Workplaces.Where(w => !w.Closed && w.City == city.Id).OrderBy(w => w.Id.Value).ToList())
        {
            if (catalog.PublicServices?.Any(s => s.EmployerType == place.LocationType.Id) == true) continue;
            long payroll = world.Careers is { } ledger ? CareerWork.WeeklyWages(ledger, catalog, place.Id.Value) * rules.CompanyKeepDays / Math.Max(1, catalog.Rules.WeekDays) : 0;
            long tax = TaxOn(world, place.Treasury.Amount - Math.Max(payroll, rules.CompanyKeep), rules.CompanyPerYear, pm, rules.EveryDays);
            if (tax <= 0 || !place.TryDebitTreasury(new Money(tax)).IsSuccess) continue;
            city.CreditTreasury(new Money(tax));
            world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: tax, spending: 0);
        }
    }

    /// <summary>O que a poupança alta da casa acrescenta à conta da cidade (<c>houseBill</c>): zero para quem guarda pouco e com a reserva cheia.</summary>
    internal static long HouseTax(WorldState world, CareerCatalog catalog, BillDef bill, Household household, List<Npc> members) =>
        catalog.CityBudget is { } rules && rules.HouseBill == bill.Id && world.FindCity(household.City) is { } city && PmOf(world, city) is > 0 and var pm
            ? TaxOn(world, SpareMoney.Above(members, rules.HouseKeepPerPerson), rules.HousePerYear, pm, bill.EveryDays) : 0;

    /// <summary>A parte das notas de fora que a cidade ainda contrata.</summary>
    internal static double ContractShare(WorldState world, CareerCatalog catalog, City city) =>
        catalog.CityBudget is { } rules ? 1 - rules.ContractCut * PmOf(world, city) / 1000.0 : 1;

    private static long TaxOn(WorldState world, long idle, double perYear, int pm, int days) =>
        idle <= 0 ? 0 : (long)Math.Floor(idle * perYear * pm / 1000.0 * days / (world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear));

    internal static int PmOf(WorldState world, City city) => world.Careers?.CityTaxes?.Find(t => t.City == city.Id.Value)?.Pm ?? 0;

    private static CityTax TaxOf(WorldState world, City city)
    {
        var ledger = world.CareersLedger();
        ledger.CityTaxes ??= [];
        if (ledger.CityTaxes.Find(t => t.City == city.Id.Value) is not { } tax)
        {
            ledger.CityTaxes.Add(tax = new CityTax { City = city.Id.Value });
            ledger.CityTaxes.Sort((a, b) => a.City.CompareTo(b.City));
        }

        return tax;
    }

    /// <summary>A notícia de que a bolsa não cobre os serviços públicos, e a de que voltou a cobrir (só com o dobro do repasse em caixa, para não repetir «cortou» e «voltou»).</summary>
    internal static void TellCut(WorldState world, TickContext ctx, City city, long purse, long asked)
    {
        bool was = world.Careers?.CityTaxes?.Find(t => t.City == city.Id.Value)?.ServicesCut == true, cut = purse < (was ? 2 * asked : asked);
        if (cut == was) return;
        var tax = TaxOf(world, city);
        tax.ServicesCut = cut;
        ctx.LogEvent(WorldEventKind.CityTaxChanged, $"{city.Id.Value}|{tax.ToldPm}|{tax.Pm}|{purse}|{asked}|{(cut ? "cortou" : "repos")}", sourceSystem: CareerSystem.SystemName);
        world.CareersChanged();
    }

    private static void Set(WorldState world, TickContext ctx, City city, int pm, long target)
    {
        var tax = TaxOf(world, city);
        tax.Pm = pm;
        if (pm != tax.ToldPm && (pm == 0 || tax.ToldPm == 0 || Math.Abs(pm - tax.ToldPm) >= NewsStepPm))
        {
            string what = tax.ToldPm == 0 ? "comecou" : pm == 0 ? "acabou" : pm > tax.ToldPm ? "subiu" : "baixou";
            ctx.LogEvent(WorldEventKind.CityTaxChanged, $"{city.Id.Value}|{tax.ToldPm}|{pm}|{city.Treasury.Amount}|{target}|{what}", sourceSystem: CareerSystem.SystemName);
            tax.ToldPm = pm;
        }

        world.CareersChanged();
    }
}
