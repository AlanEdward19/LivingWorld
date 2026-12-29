using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>#772: no passo fino (Δ 2 s, o do observador a 60×) quem vai ao trabalho anda até o posto dele, na lavoura também: não salta da porta do lugar para o canteiro no tick da chegada.</summary>
[Trait("Category", "Scenario")]
public class WalkToPost772Tests
{
    private const int Delta = 2000;

    /// <summary>Na versão de antes a Vila 4242 tinha 78 saltos na chegada, de 20 células em média, e a Cidade 214, até 44 células (66 m).</summary>
    [Theory]
    [InlineData("cidade-media", 4242, 24, 60)]
    [InlineData("cidade-media", 7, 24, 60)]
    [InlineData("cidade-media", 11, 14, 40)]
    [InlineData("grande-metropole", 4242, 14, 150)]
    public void Who_arrives_at_work_walks_to_the_post_and_no_post_holds_more_than_its_limit(string period, int seed, int hours, int atLeast)
    {
        var (world, clock) = MenuWorlds.Load(period, (ulong)seed);
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 5) clock.Run(world, 1);
        var last = new Dictionary<long, (CellCoord Pose, bool ToWork)>();
        int atField = 0, jumps = 0, crowded = 0;
        double worst = 0;
        var worstOf = "";
        for (int t = 0; t < hours * 3600 * 1000L / Delta; t++)
        {
            clock.Run(world, 1, Delta);
            var onPlot = new Dictionary<CellCoord, int>();
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                var pose = PlayerGround.PoseOf(world, npc);
                bool field = npc.Interior is not null && PlayerGround.InsideBuilding(world, npc) is null;
                if (field && npc.CurrentAction == ActionType.Work && npc.Employer is { } at && WorkStands.IsField(world.FindWorkplace(at)!)) onPlot[pose] = onPlot.GetValueOrDefault(pose) + 1;
                if (last.TryGetValue(npc.Id.Value, out var was) && was.ToWork && npc.CurrentAction != ActionType.Travel)
                {
                    if (field && npc.CurrentAction == ActionType.Work) atField++;
                    double moved = Math.Sqrt(Math.Pow(was.Pose.X - pose.X, 2) + Math.Pow(was.Pose.Y - pose.Y, 2));
                    if (moved > 4) jumps++; // 6 m em 2 s
                    if (moved > worst) (worst, worstOf) = (moved, $"{npc.Id} {npc.CurrentAction} {was.Pose}→{pose} {world.CurrentDate}");
                }

                last[npc.Id.Value] = (pose, npc.CurrentAction == ActionType.Travel && npc.TravelPurpose == ActionType.Work);
            }

            crowded = Math.Max(crowded, onPlot.Count == 0 ? 0 : onPlot.Values.Max());
        }

        Assert.True(atField >= atLeast, $"só {atField} chegadas a posto no campo");
        Assert.True(jumps == 0, $"{jumps} saltos na chegada, o maior de {worst:F0} células em 2 s: {worstOf}");
        Assert.True(crowded == 1, $"{crowded} lavradores no mesmo canteiro"); // #253: um por canteiro
    }

    /// <summary>#660 + #772: o chão de dentro do lote do trabalho entra uma vez só no tempo da ida. O tempo da perna sem o da rota de rua é o do trecho desenhado da porta ao posto, medido célula a célula;
    /// ao posto fora do prédio (o canteiro) não há esse trecho, e o tempo é o da rua.</summary>
    [Fact]
    public void The_ground_inside_the_workplace_counts_once_on_the_way_to_the_post()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 4242);
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 5) clock.Run(world, 1);
        double half = MovementCost.Between(world.Map, new CellCoord(0, 0), new CellCoord(1, 0)) * WorldMillis.PerHour / 2; // a porta de casa cortada na quina: até meia célula entre o desenho e a soleira
        var seen = new HashSet<(long, long)>();
        int inside = 0, outside = 0;
        for (int t = 0; t < 6 * 1800; t++)
        {
            clock.Run(world, 1, Delta);
            foreach (var npc in world.AliveNpcIndex.Travellers())
            {
                if (npc.TravelStand is not { } stand || npc.TravelLegTo != stand || !seen.Add((npc.Id.Value, npc.ActionStartedAtMs))) continue;
                double body = BodyMechanic.MovementCostMultiplier(world, npc);
                long whole = Mobility.TravelMs(world, npc, npc.TravelOrigin, stand, body, sheltered: true), street = Mobility.TravelMs(world, npc, npc.TravelOrigin, stand, body, sheltered: true, step: true); // no seco: a lama alonga os dois trechos
                if (street <= 1000 || LotOf(world, npc.TravelOrigin) is { } home && home == LotOf(world, stand)) continue; // o mínimo de um segundo, ou nem sai do prédio
                var path = StreetRoutes.PathOf(world, npc.TravelOrigin, stand);
                int sill = path.Count - 1; // a soleira: a última célula da rota antes do lote do posto
                if (LotOf(world, stand) is { } lot)
                    while (sill > 0 && LotOf(world, path[sill]) == lot) sill--;
                double drawn = path[sill] == stand ? 0 : MovementCost.Between(world.Map, path[sill], stand) * body * WorldMillis.PerHour;
                int first = 0; // e o chão do prédio de onde ela sai (a cama até a porta), até a primeira célula fora dele
                if (LotOf(world, npc.TravelOrigin) is { } left)
                    while (first < sill && LotOf(world, path[first]) == left) first++;
                if (first > 0) drawn += MovementCost.Between(world.Map, npc.TravelOrigin, path[first]) * body * WorldMillis.PerHour;
                Assert.True(Math.Abs(whole - street - drawn) <= Math.Max(2, drawn * 0.05) + (first > 0 ? half : 0), $"{npc.Id} {npc.TravelOrigin}→{stand}: {whole - street} ms dentro dos lotes, desenhados {drawn:F0}");
                if (path[sill] != stand) inside++;
                else outside++;
            }
        }

        Assert.True(inside >= 4 && outside >= 20, $"idas a posto dentro {inside}, fora {outside}");
    }

    /// <summary>#653 + #772: a pé até o posto a pessoa contorna os prédios de pé, também os que a rota de rua ainda não conhece: nenhuma célula da pose cai em
    /// prédio que não é o da saída nem o da chegada, e a volta custa tempo (senão o corpo teria de correr para chegar na hora).</summary>
    [Theory]
    [InlineData("cidade-media", 4242, 20)]
    [InlineData("grande-metropole", 4242, 60)]
    public void The_walk_to_the_post_goes_around_the_standing_buildings_at_the_pace_of_the_street(string period, int seed, int atLeast)
    {
        var (world, clock) = MenuWorlds.Load(period, (ulong)seed);
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 5) clock.Run(world, 1);
        long Owner(CellCoord cell) => BuildingGroundIndex.Covering(world, cell)?.Id.Value ?? -1; // o primeiro prédio do mundo tem o número 0
        static double Length(IReadOnlyList<CellCoord> way) => Enumerable.Range(1, way.Count - 1).Sum(i => Math.Sqrt(Math.Pow(way[i].X - way[i - 1].X, 2) + Math.Pow(way[i].Y - way[i - 1].Y, 2)));
        var seen = new HashSet<(long, long)>();
        int around = 0, checkedPoses = 0;
        for (int t = 0; t < 6 * 1800; t++)
        {
            clock.Run(world, 1, Delta);
            foreach (var npc in world.AliveNpcIndex.Travellers())
            {
                if (npc.TravelStand is not { } stand || npc.TravelLegTo != stand) continue;
                long own = Owner(npc.TravelOrigin), end = Owner(stand), at = Owner(PlayerGround.PoseOf(world, npc));
                Assert.True(at == -1 || at == own || at == end, $"{npc.Id} no prédio {at} a caminho de {stand}, {world.CurrentDate}");
                checkedPoses++;
                if (!seen.Add((npc.Id.Value, npc.ActionStartedAtMs))) continue;
                var route = StreetRoutes.PathOf(world, npc.TravelOrigin, stand);
                var way = StreetRoutes.AroundBuildings(world, route);
                if (way.Count == 0 || Length(way) <= Length(route) * 1.02) continue;
                long street = Mobility.TravelMs(world, npc, npc.TravelOrigin, stand, BodyMechanic.MovementCostMultiplier(world, npc)), taken = npc.TravelLegEndMs - npc.ActionStartedAtMs;
                Assert.True(Math.Abs(taken - street * Length(way) / Length(route)) <= 2 + taken * 0.01, $"{npc.Id}: {taken} ms, a rota {street} ms, a volta {Length(way) / Length(route):F2}× mais longa");
                around++;
            }
        }

        Assert.True(checkedPoses > 1000 && around >= atLeast, $"{around} idas com volta, {checkedPoses} poses");
    }

    private static long? LotOf(WorldState world, CellCoord cell)
    {
        foreach (var building in world.Buildings)
            if (building.Position is { } origin && BuildingLayoutCache.Of(building).CoversGround(new CellCoord(cell.X - origin.X, cell.Y - origin.Y))) return building.Id.Value;
        return null;
    }

    /// <summary>O posto guardado é do mundo, não da memória do processo: salvo com gente a caminho e reaberto, cada um chega ao mesmo posto na mesma hora. E o mundo salvo antes do campo existir abre igual.</summary>
    [Fact]
    public void A_walker_saved_on_the_way_to_the_post_arrives_at_the_same_post()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 7);
        Assert.DoesNotContain("TravelStand", WorldSnapshot.Serialize(world), StringComparison.OrdinalIgnoreCase); // sem ninguém a caminho no passo fino o campo não aparece
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 5) clock.Run(world, 1);
        Assert.DoesNotContain("TravelStand", WorldSnapshot.Serialize(world), StringComparison.OrdinalIgnoreCase); // nem de hora em hora
        for (int t = 0; t < 6 * 1800 && world.Npcs.Count(n => n.TravelStand is not null && n.CurrentAction == ActionType.Travel) < 3; t++) clock.Run(world, 1, Delta);
        var walkers = world.Npcs.Where(n => n.TravelStand is not null && n.CurrentAction == ActionType.Travel).Select(n => n.Id).ToList();
        Assert.True(walkers.Count >= 3);
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        for (int t = 0; t < 900; t++)
        {
            clock.Run(world, 1, Delta);
            clock.Run(reopened, 1, Delta);
            foreach (var id in walkers)
                Assert.Equal(PlayerGround.PoseOf(world, world.FindNpc(id)!), PlayerGround.PoseOf(reopened, reopened.FindNpc(id)!));
        }

        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
    }
}
