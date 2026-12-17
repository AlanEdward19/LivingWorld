using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#281 (rodada 17, A): o horário do mundo é DO LUGAR, em dado (<c>Careers.places</c> e o turno de cada ofício), não um relógio único: o mercado, o escritório, a escola e a loja de móveis abrem em horas e dias diferentes (cada carreira nova usa um tipo de local que já existe: um local novo mudaria a planta da cidade),
/// quem se candidata espera a abertura DAQUELE empregador, e um vizinho trabalha à noite de verdade.</summary>
public class Round17PlacesTests
{
    private static (WorldState World, WorldClock Clock) Load(Action<JsonObject>? edit = null, ulong seed = 281)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        edit?.Invoke(root);
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        return result.Value;
    }

    private static long Day(WorldState world) => (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;

    [Fact]
    public void Every_place_has_its_own_hours_and_days_and_a_night_only_place_wraps_past_midnight()
    {
        var (world, _) = Load();
        var catalog = CareerWork.CatalogOf(world)!;
        long day = Day(world);
        long Hour(long d, int h) => d * day + h * (long)WorldMillis.PerHour;
        var market = catalog.PlaceOf(world.Workplaces.First().LocationType.Id)!; // #386: o mercado tem tipo de lugar próprio
        Assert.True(CareerWork.PlaceIsOpen(world, catalog, market.LocationType, Hour(3, 21)) && !CareerWork.PlaceIsOpen(world, catalog, market.LocationType, Hour(3, 23)), "o mercado abre cedo e fecha às 22h");
        var office = catalog.PlaceOf(2)!;
        Assert.False(CareerWork.PlaceIsOpen(world, catalog, office.LocationType, Hour(5, 10)), "o escritório fecha no fim de semana (dias 5 e 6)");
        Assert.Equal(Hour(7, 8), CareerWork.NextOpenMs(world, catalog, office.LocationType, Hour(4, 18)));
        var shop = catalog.PlaceOf(4)!;
        Assert.True(CareerWork.PlaceIsOpen(world, catalog, shop.LocationType, Hour(5, 19)) && !CareerWork.PlaceIsOpen(world, catalog, shop.LocationType, Hour(6, 12)), "a loja abre no sábado e fecha no domingo");
        Assert.True(catalog.Places!.Select(p => (p.OpenHour, p.CloseHour)).Distinct().Count() >= 3, "cada lugar tem o seu horário");
    }

    [Fact]
    public void A_place_open_only_at_night_belongs_the_small_hours_to_the_day_it_opened()
    {
        var (world, _) = Load();
        var catalog = CareerWork.CatalogOf(world)! with { Places = [new PlaceHours(6, "Pronto-socorro", 19, 7), new PlaceHours(7, "Restaurante", 16, 2, [2, 3, 4, 5, 6]), new PlaceHours(5, "Padaria", 4, 12, [1, 2, 3, 4, 5, 6])] };
        long day = Day(world);
        long Hour(long d, int h) => d * day + h * (long)WorldMillis.PerHour;
        Assert.True(CareerWork.PlaceIsOpen(world, catalog, 6, Hour(3, 23)) && CareerWork.PlaceIsOpen(world, catalog, 6, Hour(3, 2)) && !CareerWork.PlaceIsOpen(world, catalog, 6, Hour(3, 12)));
        Assert.True(CareerWork.PlaceIsOpen(world, catalog, 7, Hour(2, 20)));
        Assert.True(CareerWork.PlaceIsOpen(world, catalog, 7, Hour(3, 1)), "01h do dia 3 é a noite do dia 2, que abriu");
        Assert.False(CareerWork.PlaceIsOpen(world, catalog, 7, Hour(2, 1)), "01h do dia 2 é a noite do dia 1, que não abre");
        Assert.False(CareerWork.PlaceIsOpen(world, catalog, 7, Hour(1, 20)));
        Assert.False(CareerWork.PlaceIsOpen(world, catalog, 5, Hour(7, 8)), "a padaria fecha na segunda (dia 0 da semana)");
        Assert.Equal(Hour(8, 4), CareerWork.NextOpenMs(world, catalog, 5, Hour(7, 8)));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(10)]
    [InlineData(13)]
    [InlineData(22)]
    public void Applying_waits_for_the_opening_of_that_employer_and_nobody_else(int hour)
    {
        var (world, _) = Load();
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var catalog = CareerWork.CatalogOf(world)!;
        long now = world.CurrentDate.TotalMilliseconds - world.CurrentDate.TotalMilliseconds % Day(world) + hour * (long)WorldMillis.PerHour;
        CareerWork.Search(world, marina, now);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        CareerWork.Pursue(world, ctx, marina, now);
        var search = world.Careers!.SearchOf(marina.Id.Value)!;
        Assert.True(search.InterviewAtMs > 0, "agendou a entrevista");
        var career = catalog.Careers.Single(c => c.Id == search.PendingCareer);
        Assert.True(CareerWork.PlaceIsOpen(world, catalog, career.EmployerType, search.InterviewAtMs), $"{career.Id}: na hora que o empregador atende");
        long commute = CareerWork.CommuteMsOf(world, marina, career, search.PendingEmployer);
        Assert.Equal(CareerWork.NextOpenMs(world, catalog, career.EmployerType, now + commute), search.InterviewAtMs);
    }

    [Fact]
    public void The_neighbours_have_different_working_days_one_of_them_works_at_night()
    {
        var (world, clock) = Load();
        var marcos = world.Npcs.Single(n => n.Name == "Marcos");
        var helena = world.Npcs.Single(n => n.Name == "Helena");
        long day = Day(world);
        var awayByDay = new Dictionary<(string, long), List<int>>(); // no turno (#298: a ida ao mercado, de manhã, também tira do mapa e não conta; #297: nem a caminhada)
        for (int i = 0; i < 8 * 24 * 12; i++)
        {
            clock.Tick(world, 300_000);
            long now = world.CurrentDate.TotalMilliseconds;
            foreach (var who in new[] { marcos, helena }) // #503/#508: só o turno (a loja de roupa às 20 h, o médico e a peça do conserto também não contam)
                if (CareerWork.IsAway(world, who) && !LivingWorld.Simulation.Objects.Groceries.IsAway(world, who) && !LivingWorld.Simulation.Objects.PastimeOuting.IsAway(world, who)
                    && CareerWork.ErrandOf(world, who) is null && !LivingWorld.Simulation.Objects.HomeRepair.IsAway(world, who)) (awayByDay.TryGetValue((who.Name, now / day), out var l) ? l : awayByDay[(who.Name, now / day)] = []).Add((int)(now % day / WorldMillis.PerHour));
        }

        var nightHours = awayByDay.Where(kv => kv.Key.Item1 == "Marcos").SelectMany(kv => kv.Value).ToList();
        Assert.NotEmpty(nightHours);
        Assert.True(nightHours.All(h => h >= 20 || h < 8), "o plantão de Marcos é de noite: nunca fora às 10h ou às 15h");
        Assert.Contains(nightHours, h => h is >= 23 or <= 3);
        var marcosDays = awayByDay.Keys.Where(k => k.Item1 == "Marcos").Select(k => k.Item2).ToHashSet();
        Assert.True(marcosDays.Count is >= 5 and <= 7, "folga: não vai todos os dias");
        var helenaHours = awayByDay.Where(kv => kv.Key.Item1 == "Helena").SelectMany(kv => kv.Value).ToList();
        Assert.NotEmpty(helenaHours);
        Assert.True(helenaHours.All(h => h is >= 7 and <= 17), "Helena dá aula de dia");
        var helenaDays = awayByDay.Keys.Where(k => k.Item1 == "Helena").Select(k => k.Item2).ToHashSet();
        Assert.NotEqual(marcosDays.OrderBy(x => x % 7).Select(x => x % 7), helenaDays.OrderBy(x => x % 7).Select(x => x % 7));
    }
}
