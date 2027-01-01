using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Careers;

/// <summary>#694 (ADR-0090): de onde vem o caixa de quem não tem balcão. O cargo que vende serviço para fora do mapa (<see cref="OutsideSale"/>) traz ao empregador a nota das horas que alguém cumpriu; o
/// serviço público (<see cref="PublicServiceDef"/>) recebe da bolsa da cidade por pessoa atendida. As duas pagam com o tesouro da cidade, que guarda o que a cidade comprou de fora e o imposto: a moeda só
/// muda de mão. Sem os blocos do dado, nada acontece.</summary>
public static class ServiceIncome
{
    /// <summary>O freguês de fora paga as horas do turno que acabou: <paramref name="wages"/> (salário × horas cumpridas) vezes a margem, até a fração do caixa de fora que uma nota leva.</summary>
    internal static void Bill(WorldState world, TickContext ctx, CareerCatalog catalog, CareerJob job, Workplace employer, long wages)
    {
        if (catalog.OutsideSales is not { } sales || wages <= 0) return;
        foreach (var sale in sales)
        {
            if (sale.Career != job.Career || world.FindCity(employer.City) is not { } city) continue;
            long due = Math.Min((long)Math.Floor(wages * sale.Markup * CityBudget.ContractShare(world, catalog, city)), (long)Math.Floor(CareerWork.OutsideFunds(world, city) * sale.FundsShare));
            Transfer(world, ctx, city, employer, due);
            return;
        }
    }

    /// <summary>No dia do dado, a bolsa da cidade paga cada serviço público pelas pessoas que ele atende; a próxima aposentadoria fica guardada, e bolsa curta paga o que tem.</summary>
    internal static void PayPublicServices(WorldState world, TickContext ctx, CareerCatalog catalog, long day)
    {
        if (catalog.PublicServices is not { } services) return;
        foreach (var service in services)
        {
            if (day < service.FirstDay || (day - service.FirstDay) % service.EveryDays != 0) continue;
            foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value).ToList())
            {
                var places = world.Workplaces.Where(w => !w.Closed && w.City == city.Id && w.LocationType.Id == service.EmployerType).OrderBy(w => w.Id.Value).ToList();
                long people = places.Count == 0 ? 0 : Served(world, service, city);
                for (int i = 0; i < places.Count; i++)
                {
                    long mine = people / places.Count + (i < people % places.Count ? 1 : 0);
                    Transfer(world, ctx, city, places[i], Math.Min(mine * service.PerPerson, city.Treasury.Amount - CareerWork.PensionReserve(world, catalog, city)));
                }
            }
        }
    }

    /// <summary>O que a próxima folha de serviço público pede à bolsa: a economia de fora não gasta esta moeda.</summary>
    internal static long Reserve(WorldState world, CareerCatalog catalog, City city)
    {
        if (catalog.PublicServices is not { } services) return 0;
        long sum = 0;
        foreach (var service in services)
            if (world.Workplaces.Any(w => !w.Closed && w.City == city.Id && w.LocationType.Id == service.EmployerType)) sum += Served(world, service, city) * service.PerPerson;
        return sum;
    }

    /// <summary>Quem o serviço atende (o aluno matriculado): os vivos que moram na cidade com a idade do dado.</summary>
    internal static long Served(WorldState world, PublicServiceDef service, City city)
    {
        long people = 0;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            double age = npc.AgeYears(world.CurrentDate);
            if (age >= service.MinAgeYears && age <= service.MaxAgeYears && npc.Household is { } id && world.FindHousehold(id)?.City == city.Id) people++;
        }

        return people;
    }

    /// <summary>#1426: o local da cidade que atende o doente (<see cref="PublicServiceDef.Consults"/>) com alguém no turno agora, que não seja o próprio doente; nulo = vale o posto de saúde fora do mapa.</summary>
    internal static Workplace? OnCall(WorldState world, CityId city, Npc patient)
    {
        if (CareerWork.CatalogOf(world)?.PublicServices is not { } services || world.Careers is not { } ledger) return null;
        foreach (var service in services)
            if (service.Consults)
                foreach (var job in ledger.Jobs)
                    if (job.ArriveMs > 0 && job.Npc != patient.Id.Value && world.FindWorkplace(new WorkplaceId(job.Employer)) is { Closed: false } place && place.City == city && place.LocationType.Id == service.EmployerType)
                        return place;
        return null;
    }

    private static void Transfer(WorldState world, TickContext ctx, City city, Workplace to, long coins)
    {
        if (coins <= 0 || !city.TryDebitTreasury(new Money(coins)).IsSuccess) return;
        to.CreditTreasury(new Money(coins));
        world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: 0, spending: coins);
    }
}
