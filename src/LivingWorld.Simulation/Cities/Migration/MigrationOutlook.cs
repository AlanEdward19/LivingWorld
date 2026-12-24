using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Migration;

/// <summary>#141: emprego e comida de cada cidade como ficariam com a casa morando nela, pela mesma conta para a cidade onde ela está e
/// para as outras: moradores, quem já está a caminho, as vagas do ofício de quem procura trabalho e a comida das despensas e das oficinas.
/// Vale por um tick da migração: nele ninguém troca de cidade, só entra na estrada.</summary>
internal sealed class MigrationOutlook(WorldState world)
{
    private sealed class City
    {
        public int People, Employed;
        public long Population, Pantries, Shops;
        public readonly Dictionary<int, int> Openings = []; // por tipo de oficina
        public int ComingPeople, ComingHomes;
        public long ComingFood;
        public readonly Dictionary<int, int> ComingSeekers = [];
        public (double Served, double RationsEach)? Dearth;
    }

    private Dictionary<CityId, City>? _cities;
    private readonly Dictionary<int, int> _seekers = [];
    private readonly bool _dearth = LivingWorld.Simulation.Economy.Relief.DearthKitchen.AnyOpen(world);

    private City Of(CityId id)
    {
        _cities ??= Count();
        if (!_cities.TryGetValue(id, out var city)) _cities[id] = city = new City { Population = CityPopulationQuery.Population(world, id) };
        return city;
    }

    private Dictionary<CityId, City> Count()
    {
        var cities = new Dictionary<CityId, City>();
        foreach (var city in world.ActiveCities()) cities[city.Id] = new City { Population = CityPopulationQuery.Population(world, city.Id) };
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (!cities.TryGetValue(npc.City, out var city)) continue;
            city.People++;
            if (npc.Employer is not null) city.Employed++;
        }
        var economy = world.EconomyRules;
        foreach (var home in world.Households)
            if (cities.TryGetValue(home.City, out var city)) city.Pantries += economy.FoodIn(home.Stock);
        foreach (var shop in world.Workplaces)
        {
            if (!cities.TryGetValue(shop.City, out var city)) continue;
            city.Shops += economy.FoodIn(shop.Stock);
            int open = shop.Closed ? 0 : shop.MaxVacancies - shop.Employees.Count;
            if (open > 0) city.Openings[shop.LocationType.Id] = city.Openings.GetValueOrDefault(shop.LocationType.Id) + open;
        }
        foreach (var home in world.Households)
            if (home.PendingRelocationCity is { } destination && cities.TryGetValue(destination, out var city)) Add(city, destination, home);
        return cities;
    }

    /// <summary>A casa entrou na estrada para <paramref name="destination"/>: as próximas a decidir já contam com ela lá.</summary>
    public void SetOut(Household home, CityId destination) => Add(Of(destination), destination, home);

    private void Add(City city, CityId id, Household home)
    {
        city.ComingHomes++;
        city.ComingPeople += Joining(home, id);
        if (home.City != id) city.ComingFood += world.EconomyRules.FoodIn(home.Stock);
        AddSeekers(city.ComingSeekers, home, id);
    }

    public int HomesComingTo(CityId id) => Of(id).ComingHomes;

    /// <summary>Rações por morador só nas despensas, hoje: a falta que faz a casa pensar em sair.</summary>
    public double PantryLevel(CityId id)
    {
        var city = Of(id);
        return Level(city, id, city.Pantries, city.Population);
    }

    /// <summary>Rações por pessoa (até 1) com <paramref name="home"/> em <paramref name="id"/>; a despensa dela vai junto.</summary>
    public double FoodLevel(CityId id, Household home)
    {
        var city = Of(id);
        long people = city.Population + city.ComingPeople + Joining(home, id);
        long pantries = city.Pantries + city.ComingFood + (home.City == id ? 0 : world.EconomyRules.FoodIn(home.Stock));
        return Level(city, id, _dearth ? pantries : pantries + city.Shops, people); // na carestia a oficina já conta pela panela
    }

    /// <summary>Rações por pessoa, até 1; com cozinha de carestia aberta (#1197), a parte dos dias até a ceifa em que há comida, contando a panela.</summary>
    private double Level(City city, CityId id, long food, long people)
    {
        if (!_dearth) return people <= 0 ? 1.0 : Math.Min(1.0, food / (double)people);
        var (served, each) = city.Dearth ??= LivingWorld.Simulation.Economy.Relief.DearthKitchen.FoodUntilHarvest(world, id);
        return Math.Min(1.0, served + (people > 0 ? food / (people * each) : 0));
    }

    /// <summary>Parte das pessoas com trabalho, com <paramref name="home"/> em <paramref name="id"/>: cada um que procura só ocupa vaga do
    /// próprio ofício, e quem já está a caminho disputa as mesmas.</summary>
    public double EmploymentLevel(CityId id, Household home)
    {
        var city = Of(id);
        int people = city.People + city.ComingPeople + Joining(home, id);
        if (people == 0) return 1.0;
        _seekers.Clear();
        foreach (var (trade, count) in city.ComingSeekers) _seekers[trade] = count;
        AddSeekers(_seekers, home, id);
        int employed = city.Employed;
        foreach (var (trade, count) in _seekers) employed += Math.Min(count, city.Openings.GetValueOrDefault(trade));
        return employed / (double)people;
    }

    private int Joining(Household home, CityId id)
    {
        int count = 0;
        foreach (var member in home.Members)
            if (world.FindNpc(member) is { IsAlive: true } npc && npc.City != id) count++;
        return count;
    }

    /// <summary>Adultos da casa que procurariam trabalho em <paramref name="id"/>: quem mora lá sem emprego e todos os que chegam (o emprego
    /// de agora fica para trás), pelo tipo de oficina do ofício.</summary>
    private void AddSeekers(Dictionary<int, int> seekers, Household home, CityId id)
    {
        foreach (var member in home.Members)
        {
            if (world.FindNpc(member) is not { IsAlive: true } npc || (npc.City == id && npc.Employer is not null)) continue;
            int age = npc.AgeYears(world.CurrentDate);
            if (world.LifeStageRules.LifeStageOf(age) != LifeStage.Adult || !world.PopulationRules.IsTradeAge(age)) continue;
            if (world.EconomyCatalog.LocationTypeByProfession.TryGetValue(npc.Profession.Id, out int trade)) seekers[trade] = seekers.GetValueOrDefault(trade) + 1;
        }
    }
}
