using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Press;

/// <summary>#1566: a pauta de todo dia, para o jornal não viver só de assalto: o tempo, as vagas, as contas da cidade, o preço da comida e as festas do calendário. Tudo é fato do mundo, lido uma vez por
/// dia por cidade que tem jornal; nada é inventado.</summary>
internal static class PressAgenda
{
    private const int WeatherDays = 12, JobsDays = 10, AccountsDays = 30, PriceDays = 7;

    internal static void Daily(WorldState world, TickContext ctx, long day)
    {
        PressIntake.Missed(world, ctx);
        var done = new HashSet<Guid>();
        foreach (var desk in world.Press!.Desks)
            if (done.Add(desk.City) && world.FindCity(new LivingWorld.Domain.Shared.CityId(desk.City)) is { } city)
            {
                Weather(world, ctx, city, day);
                Jobs(world, ctx, city, day);
                if (city.Treasury.Amount > 0 && Due(world, city, "accounts", day, AccountsDays)) Put(world, ctx, city, "accounts", city.Treasury.Amount, null);
                Food(world, ctx, city, day);
                Feast(world, ctx, city, day);
            }
    }

    private static void Put(WorldState world, TickContext ctx, City city, string topic, long count, string? thing) =>
        PressIntake.Put(world, ctx, new PressLead { Topic = topic, Count = count, Thing = thing, Official = true }, city.Id, city.Location);

    /// <summary>Passou o intervalo desde a última vez? Então marca hoje. A primeira vez espera um intervalo sorteado pelo nome da cidade, para as pautas não caírem todas no mesmo dia.</summary>
    private static bool Due(WorldState world, City city, string topic, long day, int every)
    {
        string key = $"{topic}|{city.Id.Value}";
        var agenda = world.Press!.Agenda;
        if (!agenda.TryGetValue(key, out long last)) agenda[key] = last = day - (city.Name.Length * 7 + topic.Length * 3) % every;
        if (day - last < every) return false;
        agenda[key] = day;
        return true;
    }

    private static void Weather(WorldState world, TickContext ctx, City city, long day)
    {
        if (WeatherNow.RowAt(world, city.Location) is not { } row) return;
        string? what = row.Storm || row.Hail ? "sky-storm" : row.Kind == Precipitation.Snow ? "sky-snow" : row.MaxCenti >= 3600 ? "sky-heat" : row.MinCenti <= -300 ? "sky-cold"
            : row.NormalAvgTenths > 10 && row.RainAvgTenths * 3 < row.NormalAvgTenths ? "sky-dry" : null;
        if (what is not null && Due(world, city, what, day, WeatherDays)) Put(world, ctx, city, "weather", 0, what);
    }

    private static void Jobs(WorldState world, TickContext ctx, City city, long day)
    {
        if (!Due(world, city, "jobs", day, JobsDays)) return;
        int free = 0;
        var taken = new Dictionary<long, int>();
        foreach (var job in world.Careers?.Jobs ?? []) taken[job.Employer] = taken.GetValueOrDefault(job.Employer) + 1;
        foreach (var shop in world.Workplaces)
            if (!shop.Closed && shop.City == city.Id)
            {
                free += Math.Max(0, shop.MaxVacancies - Math.Max(shop.Employees.Count, taken.GetValueOrDefault(shop.Id.Value)));
            }
        if (free > 0) Put(world, ctx, city, "jobs", free, null);
    }

    /// <summary>O preço médio da comida na cidade andou ao menos um décimo em uma semana.</summary>
    private static void Food(WorldState world, TickContext ctx, City city, long day)
    {
        if (!world.EconomyRules.Enabled || !Due(world, city, "prices", day, PriceDays)) return;
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        long sum = 0;
        int shops = 0;
        foreach (var shop in world.Workplaces)
            if (!shop.Closed && shop.City == city.Id && shop.Prices.TryGetValue(food, out long price)) (sum, shops) = (sum + price, shops + 1);
        if (shops == 0) return;
        long now = sum * 100 / shops;
        string key = $"food|{city.Id.Value}";
        long before = world.Press!.Agenda.GetValueOrDefault(key);
        world.Press.Agenda[key] = now;
        if (before > 0 && Math.Abs(now - before) * 10 >= before) Put(world, ctx, city, now > before ? "prices-up" : "prices-down", Math.Abs(now - before) * 100 / before, null);
    }

    /// <summary>A festa do calendário do mundo, a que não é de toda semana.</summary>
    private static void Feast(WorldState world, TickContext ctx, City city, long day)
    {
        if (world.ActionCatalog.Rhythm?.Calendar is not { Days.Count: > 0 } calendar) return;
        foreach (var feast in calendar.Days)
            if (feast.Weekdays is null && feast.Square + feast.Friend > 0 && feast.FallsOn(world.Calendar, day)) Put(world, ctx, city, "festival", 0, feast.Name);
    }
}
