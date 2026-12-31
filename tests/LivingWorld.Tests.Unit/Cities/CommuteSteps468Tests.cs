using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#468 (custo): os passos de casa ao trabalho são contados uma vez por foto dos prédios, não uma vez por empregado e por dia; a conta guardada é a da busca
/// sem os carros parados (#1361: eles vão e voltam sem a foto mudar, e um mundo recarregado contaria outra coisa).</summary>
public class CommuteSteps468Tests
{
    private static WorldState Neighborhood() => ScenarioLoaderV2.LoadWorld(SandboxFixtures.Parse().ToJsonString()).Value.World;

    private static List<(CellCoord Home, CellCoord Work)> Commutes(WorldState world) =>
        [.. from job in world.Careers!.Jobs
            let npc = world.FindNpc(new NpcId(job.Npc))
            where npc?.Household is not null
            let home = world.FindHousehold(npc!.Household!.Value)?.Dwelling
            let work = world.FindWorkplace(new WorkplaceId(job.Employer))?.Building
            where home is not null && work is not null
            select (PlayerGround.DoorOf(world.FindBuilding(home!.Value)!)!.Value.Doorstep, PlayerGround.DoorOf(world.FindBuilding(work!.Value)!)!.Value.Doorstep)];

    [Fact]
    public void The_steps_kept_for_a_commute_are_the_steps_of_the_search()
    {
        var world = Neighborhood();
        var walker = world.AliveNpcIndex.Alive[0];
        var commutes = Commutes(world);
        Assert.True(commutes.Count >= 5, $"{commutes.Count} idas");
        foreach (var (home, work) in commutes)
        {
            int searched = HomeFreight.Path(world, walker, home, work, cars: false)?.Count ?? -1;
            Assert.True(searched > 0);
            Assert.Equal(searched, CareerWork.StepsBetween(world, walker, home, work));
            Assert.Equal(searched, CareerWork.StepsBetween(world, walker, home, work)); // agora do que ficou guardado
        }

        Assert.Equal(commutes.Distinct().Count(), world.GroundCover!.Steps.Count(kept => commutes.Contains(kept.Key)));
    }

    [Fact]
    public void A_building_put_on_the_way_makes_the_steps_be_counted_again()
    {
        var world = Neighborhood();
        var walker = world.AliveNpcIndex.Alive[0];
        var (home, work) = Commutes(world).MaxBy(c => HomeFreight.Path(world, walker, c.Home, c.Work, cars: false)!.Count);
        int before = CareerWork.StepsBetween(world, walker, home, work);
        var like = world.Buildings.First(x => x.Position is not null);
        int now = before;
        for (int put = 0; put < 8 && now == before; put++) // um prédio sobre a rota de cada vez, até a volta ficar mais longa
        {
            var path = HomeFreight.Path(world, walker, home, work, cars: false)!;
            var ground = world.GroundCover;
            world.AddBuilding(new Building(new BuildingId(world.Buildings.Max(x => x.Id.Value) + 1), like.City, like.BuildingTypeId, completedAtTick: 0, position: path[path.Count / 2]));
            now = CareerWork.StepsBetween(world, walker, home, work);
            Assert.NotSame(ground, world.GroundCover);
            Assert.Equal(HomeFreight.Path(world, walker, home, work, cars: false)?.Count ?? -1, now);
        }

        Assert.NotEqual(before, now);
    }

    /// <summary>#1361: a conta guardada com os carros na vaga é a mesma que um mundo recarregado faria com eles fora dela.</summary>
    [Fact]
    public void The_steps_do_not_depend_on_where_the_cars_are()
    {
        var world = Neighborhood();
        var walker = world.AliveNpcIndex.Alive[0];
        var commutes = Commutes(world).Distinct().ToList();
        var kept = commutes.ConvertAll(c => CareerWork.StepsBetween(world, walker, c.Home, c.Work));
        world.GroundCover!.Steps.Clear();
        foreach (var building in world.Buildings)
            if (HomeFreight.ParkCells(world, building) is not null) (building.Edit ??= new HomeEdit()).Car = new CarSpot(1, 1);
        Assert.Equal(kept, commutes.ConvertAll(c => CareerWork.StepsBetween(world, walker, c.Home, c.Work)));
    }
}
