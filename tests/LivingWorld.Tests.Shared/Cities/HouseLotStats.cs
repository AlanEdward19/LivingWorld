using System.Globalization;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Shared.Cities;

/// <summary>#251 (AD-368): a moradia de um mundo, para o antes e depois do loteamento pela pegada real: casas, domicílios por casa, quem
/// está sem casa, área de piso por pessoa, casas vazias (lote construído sem família) e os cômodos da casa (quantos e se dá para jogar:
/// quarto, cozinha e sala no térreo, cada um com um quadrado de <see cref="PlayableRoomSide"/> × <see cref="PlayableRoomSide"/> células).</summary>
public sealed record HouseLotStats(
    int Houses, int Households, int HousedHouseholds, double HouseholdsPerHouse, int MaxHouseholdsPerHouse, int SharedHouses,
    int People, int Homeless, double FloorM2PerPerson, int VacantHouses, double MeanWidth, double MeanDepth, double MeanRooms,
    int PlayableHouses, string Shapes)
{
    /// <summary>O menor cômodo em que uma pessoa usa o móvel e ainda passa: um quadrado de 2 × 2 células (3 × 3 m), não uma faixa de 1,5 m.</summary>
    public const int PlayableRoomSide = 2;

    public string Line(string label) => string.Create(CultureInfo.InvariantCulture,
        $"{label} casas={Houses} domicilios={Households} comCasa={HousedHouseholds} dom/casa={HouseholdsPerHouse:0.00} max={MaxHouseholdsPerHouse} " +
        $"divididas={SharedHouses} pessoas={People} semCasa={Homeless} m2/pessoa={FloorM2PerPerson:0.0} vagas={VacantHouses} " +
        $"planta={MeanWidth:0.0}x{MeanDepth:0.0} comodos={MeanRooms:0.0} jogaveis={PlayableHouses}/{Houses} formas={Shapes}");

    /// <summary>Uma casa de família: o prédio de moradia (casa inicial ou receita só de moradia, sem diária nem vaga de aluguel).</summary>
    public static bool IsHouse(WorldState world, Building building) =>
        building.Position is not null && BuildingSizes.UseOf(world, building.BuildingTypeId) == BuildingUse.Dwelling;

    /// <summary>A casa tem quarto, cozinha e sala de tamanho jogável no térreo (pelos usos do cômodo: dormir, comer e o resto).</summary>
    public static bool IsPlayable(WorldState world, Building building, out int rooms)
    {
        var floor = BuildingRooms.Of(building, world.ObjectCatalog).Floors[0];
        rooms = floor.Rooms.Count;
        var kinds = floor.Rooms.Where(r => r.Kind is not null && RoomPlanner.Fits(r.Cells, PlayableRoomSide)).Select(r => r.Kind!).ToHashSet();
        return kinds.Contains("quarto") && kinds.Contains("cozinha") && kinds.Contains("sala");
    }

    public static HouseLotStats Measure(WorldState world)
    {
        var houses = world.Buildings.Where(b => IsHouse(world, b)).OrderBy(b => b.Id.Value).ToList();
        var tenants = DwellingCapacity.TenantsByBuilding(world);
        var live = world.Households.Where(h => !h.IsEmpty).ToList();
        int housed = live.Count(h => h.Dwelling is not null);
        var perHouse = houses.Select(h => tenants.GetValueOrDefault(h.Id)).ToList();
        int people = 0, homeless = 0;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            people++;
            var household = world.Households.FirstOrDefault(h => h.Members.Contains(npc.Id));
            if (household?.Dwelling is null) homeless++;
        }
        double floorM2 = 0;
        int playable = 0;
        double rooms = 0;
        var shapes = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var house in houses)
        {
            var layout = BuildingLayoutCache.Of(house).Layout;
            int cells = layout.FloorLayouts.Sum(f => f.Cells.Count);
            if (tenants.GetValueOrDefault(house.Id) > 0) floorM2 += cells * WorldScale.CellMeters * WorldScale.CellMeters;
            if (IsPlayable(world, house, out int r)) playable++;
            rooms += r;
            var s = house.Shape;
            string key = s is null ? "tipo" : $"{s.Value.Width}x{s.Value.Depth}x{s.Value.Floors}";
            shapes[key] = shapes.GetValueOrDefault(key) + 1;
        }
        int housedPeople = people - homeless;
        return new HouseLotStats(
            houses.Count, live.Count, housed, perHouse.Count(n => n > 0) == 0 ? 0 : perHouse.Where(n => n > 0).Average(),
            perHouse.DefaultIfEmpty(0).Max(), perHouse.Count(n => n > 1), people, homeless,
            housedPeople == 0 ? 0 : floorM2 / housedPeople, perHouse.Count(n => n == 0),
            houses.Count == 0 ? 0 : houses.Average(h => h.Shape?.Width ?? 3), houses.Count == 0 ? 0 : houses.Average(h => h.Shape?.Depth ?? 3),
            houses.Count == 0 ? 0 : rooms / houses.Count, playable,
            string.Join(',', shapes.OrderByDescending(p => p.Value).Take(4).Select(p => $"{p.Key}:{p.Value}")));
    }
}
