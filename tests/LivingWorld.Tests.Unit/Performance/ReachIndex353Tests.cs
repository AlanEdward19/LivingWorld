using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Performance;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Performance;

/// <summary>#353 (custo): o alcance da conversa (<see cref="SocialInteractions.AnyoneInReach"/>) olha as células perto e os grupos de quem está dentro de prédio, e o
/// prédio da célula (<see cref="PlayerGround.BuildingIdAt"/>) sai do índice de células. As respostas têm de ser as da varredura de antes (todos os vivos, todos os
/// prédios), hora a hora, no sandbox (gente dentro de casa e no turno) e no mundo de escala.</summary>
public class ReachIndex353Tests
{
    [Fact]
    public void Reach_and_building_lookups_answer_like_the_full_scan_in_the_sandbox()
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 263UL;
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        AssertSameAsScan(world, clock, hours: 72);
    }

    [Fact]
    public void Reach_and_building_lookups_answer_like_the_full_scan_in_the_scale_world()
    {
        var (world, clock) = ScaleScenarioFixture.CreateWorld(42, 200);
        AssertSameAsScan(world, clock, hours: 48, expectWaiting: true);
    }

    /// <summary>#525 (custo): as listas de cada célula (todos, fora de prédio, fora do turno) com a posição de cada um guardada: depois de cada hora de chegadas, partidas, trocas de ação e mortes,
    /// têm exatamente quem a varredura dos vivos diz, uma vez cada um.</summary>
    [Fact]
    public void Crowd_lists_of_each_cell_hold_exactly_who_is_there()
    {
        var (world, clock) = ScaleScenarioFixture.CreateWorld(42, 300);
        int crowd = 0;
        for (int h = 0; h < 60; h++)
        {
            clock.Tick(world);
            if (h % 7 == 3) world.AliveNpcIndex.OnDied(world.AliveNpcIndex.Alive[^1]);
            if (h % 7 == 5) world.AliveNpcIndex.OnBorn(world.Npcs.Last(n => n.IsAlive && !world.AliveNpcIndex.Alive.Contains(n)));
            world.AliveNpcIndex.InteriorGroups();
            foreach (var cell in world.AliveNpcIndex.Alive.GroupBy(n => n.CurrentLocation))
            {
                var info = world.AliveNpcIndex.OccupiedInBlock(AliveNpcIndex.BlockOf(cell.Key.X), AliveNpcIndex.BlockOf(cell.Key.Y)).Single(c => c.Cell == cell.Key);
                Assert.Equal(Ids(cell), Ids(info.Bucket));
                Assert.Equal(Ids(cell.Where(n => n.Interior is null)), Ids(info.Outside));
                Assert.Equal(Ids(cell.Where(n => n.Interior is null && AliveNpcIndex.IsOffShift(n.CurrentAction))), Ids(info.OutsideOffShift));
                crowd = Math.Max(crowd, info.Outside.Count);
            }
        }
        Assert.True(crowd >= 20, $"o teste precisa de uma multidão numa célula ({crowd})");

        static long[] Ids(IEnumerable<LivingWorld.Domain.Population.Npc> people) => [.. people.Select(n => n.Id.Value).Order()];
    }

    /// <summary>#496 (custo): a foto das células de prédio segue a obra que termina com o passar das horas, o lote gravado, a obra concluída na hora e a versão das plantas mexida
    /// por outro mundo (a versão é do processo): a resposta é sempre a da varredura, com o mapa de bits e sem ele (a caixa grande demais).</summary>
    [Theory]
    [InlineData(40)]
    [InlineData(100_000)]
    public void Building_cell_snapshot_follows_works_lots_and_time(int far)
    {
        var (world, clock) = ScaleScenarioFixture.CreateWorld(42, 200);
        clock.Tick(world);
        var model = world.Buildings.First(b => b.Position is not null);
        var origin = model.Position!.Value;
        long now = world.CurrentDate.TotalHours;
        // os cantos fora da vila (a caixa das origens dos prédios, com folga para a planta): ali não há prédio nenhum
        var placed = world.Buildings.Where(b => b.Position is not null).Select(b => b.Position!.Value).ToList();
        int minX = placed.Min(c => c.X) - 40 - far, minY = placed.Min(c => c.Y) - 40 - far, maxX = placed.Max(c => c.X) + 40 + far, maxY = placed.Max(c => c.Y) + 40 + far;
        Building Make(long completedAt, CellCoord? at) =>
            new(world.NextBuildingIdAndAdvance(), model.City, model.BuildingTypeId, completedAt, at, at is null ? null : 0, shape: model.Shape);

        var later = new CellCoord(maxX, maxY);
        world.AddBuilding(Make(now + 3, later)); // termina daqui a 3 h: até lá não cobre
        AssertCells(world, later, covered: false);
        clock.Tick(world);
        AssertCells(world, later, covered: false);
        clock.Tick(world);
        clock.Tick(world);
        AssertCells(world, later, covered: true);

        var lot = new CellCoord(minX, maxY);
        var unplaced = Make(world.CurrentDate.TotalHours, null);
        world.AddBuilding(unplaced);
        AssertCells(world, lot, covered: false);
        unplaced.RecordLot(lot, 0, 0);
        AssertCells(world, lot, covered: true);

        var site = new CellCoord(maxX, minY);
        var work = Make(long.MaxValue, site);
        world.AddBuilding(work);
        AssertCells(world, site, covered: false);
        _ = Make(0, new CellCoord(minX, minY)); // prédio de outro mundo (fora da lista): só a versão do processo muda
        AssertCells(world, site, covered: false);
        AssertCells(world, origin, covered: true);
        work.Complete(world.CurrentDate.TotalHours);
        AssertCells(world, site, covered: true);
        world.RemoveBuilding(work);
        AssertCells(world, site, covered: false);
    }

    private static void AssertCells(WorldState world, CellCoord around, bool covered)
    {
        int found = 0;
        for (int dy = -12; dy <= 12; dy++)
            for (int dx = -12; dx <= 12; dx++)
            {
                var cell = new CellCoord(around.X + dx, around.Y + dy);
                long? expected = ScanBuilding(world, cell);
                Assert.Equal(expected, PlayerGround.BuildingIdAt(world, cell));
                Assert.Equal(expected is not null, BuildingGroundIndex.Covered(world, cell));
                if (expected is not null) found++;
            }
        Assert.Equal(covered, found > 0);
    }

    private static void AssertSameAsScan(WorldState world, WorldClock clock, int hours, bool expectWaiting = false)
    {
        int reached = 0, inside = 0, waiting = 0;
        for (int h = 0; h < hours; h++)
        {
            clock.Tick(world);
            var places = LivingWorld.Simulation.Economy.Market.MarketIndex.BuildForTick(world);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                bool scan = ScanReach(world, npc);
                Assert.Equal(scan, SocialInteractions.AnyoneInReach(world, npc));
                if (scan) reached++;
                waiting += AssertCompanyLikeScan(world, npc, places);
                var at = PlayerGround.PoseOf(world, npc);
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        var cell = new CellCoord(at.X + dx, at.Y + dy);
                        long? expected = ScanBuilding(world, cell);
                        Assert.Equal(expected, PlayerGround.BuildingIdAt(world, cell));
                        Assert.Equal(expected is not null, BuildingGroundIndex.Covered(world, cell));
                        if (expected is not null) inside++;
                    }
            }
        }
        Assert.True(reached > 0 && inside > 0, $"o teste precisa de gente ao alcance ({reached}) e de células com prédio ({inside})");
        if (expectWaiting) Assert.True(waiting > 0, "o teste precisa de gente esperando num lugar de ver gente ao alcance de alguém");
    }

    /// <summary>#496 (custo): as perguntas de #488 (a companhia que fica, quem fica além de quem sai, quem pode estar esperando ao alcance) pelos blocos de células e pela extensão
    /// de quem está dentro de cada prédio respondem como a varredura de todos os vivos.</summary>
    private static int AssertCompanyLikeScan(WorldState world, LivingWorld.Domain.Population.Npc npc, LivingWorld.Simulation.Economy.Market.MarketIndex places)
    {
        var at = PlayerGround.PoseOf(world, npc);
        bool known = false;
        long? inside = null;
        bool offShift = false, onShift = false;
        var waiting = new List<long>();
        var atPlace = new List<long>();
        LivingWorld.Domain.Population.Npc? someone = null;
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            if (!SocialInteractions.InReach(world, npc, at, other, ref known, ref inside)) continue;
            var action = other.CurrentAction;
            if (action != ActionType.Travel)
            {
                someone ??= other;
                if (action == ActionType.Work) onShift = true;
                else offShift = true;
            }
            if (action is not (ActionType.Sleep or ActionType.Work or ActionType.Travel) && !AtHome(world, other))
            {
                waiting.Add(other.Id.Value);
                if (SocialOuting.AtPlace(world, other, other.CurrentLocation, places, out _)) atPlace.Add(other.Id.Value);
            }
        }
        SocialInteractions.StayingCompany(world, npc, out bool gotOff, out bool gotOnly);
        Assert.Equal((offShift, !offShift && onShift), (gotOff, gotOnly));
        var into = new List<LivingWorld.Domain.Population.Npc>();
        SocialInteractions.InReachOf(world, npc, at, into);
        Assert.Equal(waiting, into.Select(n => n.Id.Value).ToList());
        // #496: com o lugar perguntado antes do alcance (a partida, SocialOuting.Left), ficam os mesmos que o lugar deixaria depois
        SocialInteractions.InReachOf(world, npc, at, into, places);
        Assert.Equal(atPlace, into.Select(n => n.Id.Value).ToList());
        if (someone is not null)
        {
            bool others = false;
            known = false;
            foreach (var other in world.AliveNpcIndex.Alive)
                if (other != someone && other.CurrentAction != ActionType.Travel && SocialInteractions.InReach(world, npc, at, other, ref known, ref inside)) { others = true; break; }
            Assert.Equal(others, SocialInteractions.AnyoneStayingInReachBut(world, npc, someone));
        }
        return atPlace.Count;
    }

    private static bool AtHome(WorldState world, LivingWorld.Domain.Population.Npc npc) =>
        npc.Household is { } hh && world.FindHousehold(hh) is { IsHomeless: false } home && home.Location == npc.CurrentLocation;

    private static bool ScanReach(WorldState world, LivingWorld.Domain.Population.Npc npc)
    {
        var at = PlayerGround.PoseOf(world, npc);
        bool known = false;
        long? inside = null;
        foreach (var other in world.AliveNpcIndex.Alive)
            if (SocialInteractions.InReach(world, npc, at, other, ref known, ref inside)) return true;
        return false;
    }

    private static long? ScanBuilding(WorldState world, CellCoord cell)
    {
        long now = world.CurrentDate.TotalHours;
        foreach (var building in world.Buildings)
        {
            if (building.Position is not { } origin || building.CompletedAtTick > now) continue;
            if (BuildingLayoutCache.Of(building).CoversGround(new CellCoord(cell.X - origin.X, cell.Y - origin.Y))) return building.Id.Value;
        }
        return null;
    }
}
