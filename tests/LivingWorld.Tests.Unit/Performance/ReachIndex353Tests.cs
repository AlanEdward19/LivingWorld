using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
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
                Assert.Equal(info.Bucket.Select(n => n.Id.Value), info.Ids); // na mesma ordem
                Assert.All(info.Bucket, n => Assert.True(world.AliveNpcIndex.MayBeWithin(n.Id, cell.Key, 0) && !world.AliveNpcIndex.MayBeWithin(n.Id, new CellCoord(cell.Key.X + 2, cell.Key.Y), 1))); // #525: a célula guardada é a da pessoa
                Assert.Equal(Ids(cell.Where(n => n.Interior is null)), Ids(info.Outside));
                Assert.Equal(Ids(cell.Where(n => n.Interior is null && AliveNpcIndex.IsOffShift(n.CurrentAction))), Ids(info.OutsideOffShift));
                crowd = Math.Max(crowd, info.Outside.Count);
            }
        }
        Assert.True(crowd >= 20, $"o teste precisa de uma multidão numa célula ({crowd})");

        static long[] Ids(IEnumerable<LivingWorld.Domain.Population.Npc> people) => [.. people.Select(n => n.Id.Value).Order()];
    }

    /// <summary>#525 (custo): o teto da ida guardado por pessoa nunca fica abaixo da ida de verdade, com a pessoa mudando de lugar (responde
    /// pelo par perguntado, não pelo anterior) e com as rotas refeitas no meio.</summary>
    [Fact]
    public void Kept_commute_ceiling_is_never_below_the_real_trip()
    {
        var (world, clock) = ScaleScenarioFixture.CreateWorld(42, 200);
        int asked = 0;
        for (int h = 0; h < 72; h++)
        {
            clock.Tick(world);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (npc.Employer is not { } job || world.FindWorkplace(job) is not { } place || place.Location == npc.CurrentLocation) continue;
                for (int turn = 0; turn < 2; turn++) // a segunda pergunta vem do guardado
                    if (Mobility.TravelTicksCeiling(world, npc, npc.CurrentLocation, place.Location, 1, toWork: true) is { } ceiling)
                    {
                        asked++;
                        Assert.True(Mobility.TravelTicks(world, npc, npc.CurrentLocation, place.Location, 1) <= ceiling);
                    }
            }
            if (h == 48) LivingWorld.Simulation.Cities.Streets.StreetRoutes.StateOf(world).RouteVersion++;
        }
        Assert.True(asked > 1000);
    }

    /// <summary>#525 (custo): as lembranças de saída guardadas por pessoa saem no gravado na ordem de sempre (pessoa, célula), e o livro que se esvazia volta a nulo.</summary>
    [Fact]
    public void Outing_memories_keep_the_recorded_order_whatever_the_order_they_came()
    {
        var ledger = new LivingWorld.Simulation.Careers.CareerLedger();
        Assert.Null(ledger.OutingsSeen);
        (long Npc, int X, int Y)[] seen = [(7, 2, 1), (3, 5, 5), (7, 1, 9), (7, 1, 2), (3, 0, 8), (900, 0, 0)];
        var made = seen.Select(s => new LivingWorld.Simulation.Careers.OutingSeen { Npc = s.Npc, X = s.X, Y = s.Y }).ToList();
        foreach (var one in made) ledger.AddOuting(one);
        Assert.Equal(seen.Order(), ledger.OutingsSeen!.Select(o => (o.Npc, o.X, o.Y)));

        string recorded = System.Text.Json.JsonSerializer.Serialize(ledger);
        Assert.Contains("\"OutingsSeen\":[{\"Npc\":3,\"X\":0,\"Y\":8,\"AloneSinceMs\":0,\"GaveUpMs\":0},", recorded);
        Assert.Equal(recorded, System.Text.Json.JsonSerializer.Serialize(System.Text.Json.JsonSerializer.Deserialize<LivingWorld.Simulation.Careers.CareerLedger>(recorded)));

        var left = made.ToList();
        foreach (var one in new[] { made[2], made[0], made[5], made[3], made[4], made[1] }) // do meio, da ponta e a última de cada pessoa
        {
            ledger = Without(left, one, out left);
            Assert.Equal(left.Select(o => (o.Npc, o.X, o.Y)).Order(), ledger.OutingsSeen?.Select(o => (o.Npc, o.X, o.Y)) ?? []);
            Assert.Equal(left.Count > 0, ledger.HasOutings);
        }
        Assert.Null(ledger.OutingsSeen);

        static LivingWorld.Simulation.Careers.CareerLedger Without(List<LivingWorld.Simulation.Careers.OutingSeen> all, LivingWorld.Simulation.Careers.OutingSeen gone,
            out List<LivingWorld.Simulation.Careers.OutingSeen> rest)
        {
            var book = new LivingWorld.Simulation.Careers.CareerLedger();
            foreach (var one in all) book.AddOuting(one);
            book.RemoveOuting(gone);
            rest = all.Where(o => !ReferenceEquals(o, gone)).ToList();
            return book;
        }
    }

    /// <summary>#525 (custo): a gente de cada célula do térreo, contada por prédio com gente, é a da volta por todas as pessoas do mundo.</summary>
    [Theory]
    [InlineData(60)]
    [InlineData(300)]
    public void Ground_crowd_by_building_is_the_one_of_the_whole_world(int population)
    {
        var (world, clock) = ScaleScenarioFixture.CreateWorld(42, population);
        var crowd = new Dictionary<LivingWorld.Domain.Geography.CellCoord, int> { [new(-7, -7)] = 9 }; // o resto da vez anterior não conta
        int most = 0;
        for (int h = 0; h < 48; h++)
        {
            clock.Tick(world);
            var expected = new Dictionary<LivingWorld.Domain.Geography.CellCoord, int>();
            foreach (var npc in world.Npcs)
                if (npc is { IsAlive: true, Interior: { Floor.Value: 0 } inside } && world.FindBuilding(inside.Building) is { Position: { } origin })
                {
                    var at = new LivingWorld.Domain.Geography.CellCoord(origin.X + inside.LocalCell.X, origin.Y + inside.LocalCell.Y);
                    expected[at] = expected.GetValueOrDefault(at) + 1;
                }
            LivingWorld.Simulation.Cities.BuildingOccupancySystem.CrowdOnGround(world, crowd);
            Assert.Equal(expected.OrderBy(p => p.Key.Y).ThenBy(p => p.Key.X), crowd.OrderBy(p => p.Key.Y).ThenBy(p => p.Key.X));
            most = Math.Max(most, expected.Count);
        }
        Assert.True(most > 10, $"quase ninguém dentro de prédio ({most} células): o teste não mediu nada");
    }

    /// <summary>#525 (custo): a amostra de quem está por perto é a das menores (chave, id) da janela, na vila pequena (varre os vivos) e na grande (os blocos e só os ids da multidão).</summary>
    [Theory]
    [InlineData(60)]
    [InlineData(300)]
    public void Nearby_sample_is_the_smallest_keys_of_the_window(int population)
    {
        const int radius = 3;
        var (world, clock) = ScaleScenarioFixture.CreateWorld(42, population);
        int full = 0, partial = 0;
        var people = new LivingWorld.Domain.Population.Npc?[LivingWorld.Simulation.Behavior.Decision.NearbySample.Size];
        for (int h = 0; h < 30; h++)
        {
            clock.Tick(world);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                ulong salt = (ulong)(npc.Id.Value * 7919 + h);
                var here = npc.CurrentLocation;
                var expected = world.AliveNpcIndex.Alive
                    .Where(o => o != npc && o.City == npc.City && Math.Abs(o.CurrentLocation.X - here.X) <= radius && Math.Abs(o.CurrentLocation.Y - here.Y) <= radius)
                    .Select(o => o.Id.Value).OrderBy(id => LivingWorld.Simulation.Behavior.Decision.NearbySample.KeyOf(id, salt)).ThenBy(id => id).Take(people.Length).Order();
                int count = LivingWorld.Simulation.Behavior.Decision.NearbySample.Of(world, npc, salt, radius, people);
                Assert.Equal(expected, people[..count].Select(n => n!.Id.Value).Order());
                if (count == people.Length) full++;
                else if (count > 0) partial++;
            }
        }
        Assert.True(full > 0 && partial > 0, $"o teste precisa de amostra cheia ({full}) e incompleta ({partial})");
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
        int reached = 0, inside = 0, waiting = 0, spared = 0;
        for (int h = 0; h < hours; h++)
        {
            clock.Tick(world);
            var places = LivingWorld.Simulation.Economy.Market.MarketIndex.BuildForTick(world);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                bool scan = ScanReach(world, npc);
                Assert.Equal(scan, SocialInteractions.AnyoneInReach(world, npc));
                if (scan) reached++;
                var (waitingHere, sparedHere) = AssertCompanyLikeScan(world, npc, places);
                waiting += waitingHere;
                spared += sparedHere;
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
        if (expectWaiting) Assert.True(spared * 4 > waiting, $"a partida ainda pergunta por quem segue acompanhado: só {spared} de {waiting} dispensados");
    }

    /// <summary>#496 (custo): as perguntas de #488 (a companhia que fica, quem fica além de quem sai, quem pode estar esperando ao alcance) pelos blocos de células e pela extensão
    /// de quem está dentro de cada prédio respondem como a varredura de todos os vivos.</summary>
    private static (int Waiting, int Spared) AssertCompanyLikeScan(WorldState world, LivingWorld.Domain.Population.Npc npc, LivingWorld.Simulation.Economy.Market.MarketIndex places)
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
        // #496: a partida só pergunta por quem pode ficar sozinho; quem ela dispensa segue mesmo com companhia sem quem sai
        SocialInteractions.InReachOf(world, npc, at, into, places, maybeAlone: true);
        var maybeAlone = into.Select(n => n.Id.Value).ToHashSet();
        Assert.Subset(atPlace.ToHashSet(), maybeAlone);
        foreach (long id in atPlace)
            if (!maybeAlone.Contains(id))
                Assert.True(SocialInteractions.AnyoneStayingInReachBut(world, world.FindNpc(new LivingWorld.Domain.Shared.NpcId(id))!, npc), $"{id} ficaria sozinho com a saída de {npc.Id.Value}");
        if (someone is not null)
        {
            bool others = false;
            known = false;
            foreach (var other in world.AliveNpcIndex.Alive)
                if (other != someone && other.CurrentAction != ActionType.Travel && SocialInteractions.InReach(world, npc, at, other, ref known, ref inside)) { others = true; break; }
            Assert.Equal(others, SocialInteractions.AnyoneStayingInReachBut(world, npc, someone));
        }
        return (atPlace.Count, atPlace.Count - maybeAlone.Count);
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
