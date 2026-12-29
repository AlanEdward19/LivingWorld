using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Tests.Shared.Behavior;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#223: trabalhador não se empilha no prédio de trabalho: cada um fica num posto com lotação por célula, e quem lavra
/// fica no campo (fora da planta), não dentro do prédio.</summary>
public class WorkStandsTests
{
    [Fact]
    public void Workers_of_a_workday_respect_the_cell_crowd_and_farmers_stand_in_the_field()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 2);
        var footprints = new HashSet<CellCoord>();
        int crowdLimit = world.Players.CellCrowd;
        int farmHands = 0;
        for (int hour = 0; hour < 24 * 4; hour++)
        {
            clock.Run(world, 1);
            if (hour % 24 < 9 || hour % 24 > 16) continue;
            footprints.Clear();
            foreach (var building in world.Buildings.Where(b => b.Position is not null))
                foreach (var cell in BuildingFootprintGenerator.Generate(building))
                    footprints.Add(new CellCoord(building.Position!.Value.X + cell.Cell.X, building.Position.Value.Y + cell.Cell.Y));

            var perCell = new Dictionary<CellCoord, int>();
            foreach (var npc in world.Npcs.Where(n => n.IsAlive && n.CurrentAction == ActionType.Work && n.Interior is { Floor.Value: 0 } && n.Employer is not null))
            {
                var origin = world.FindBuilding(npc.Interior!.Building)!.Position!.Value;
                var pose = new CellCoord(origin.X + npc.Interior.LocalCell.X, origin.Y + npc.Interior.LocalCell.Y);
                perCell[pose] = perCell.GetValueOrDefault(pose) + 1;
                var workplace = world.FindWorkplace(npc.Employer!.Value)!;
                if (workplace.Building != npc.Interior.Building) continue;
                if (workplace.LocationType.Id == LivingWorld.Simulation.Economy.Production.CropSystem.DefaultFarmLocationTypeId)
                {
                    farmHands++;
                    Assert.DoesNotContain(pose, footprints);
                }
            }

            foreach (var (cell, count) in perCell)
                Assert.True(count <= crowdLimit, $"célula {cell} com {count} pessoas (lotação {crowdLimit}) na hora {hour}");
        }

        Assert.True(farmHands > 20, $"o teste precisa de lavradores de verdade ({farmHands})");
    }

    [Fact]
    public void Pick_takes_the_emptiest_cell_and_never_passes_the_limit()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 2);
        int limit = world.Players.CellCrowd;
        var stands = new[] { new CellCoord(1, 1), new CellCoord(2, 1), new CellCoord(3, 1) };
        var crowd = new Dictionary<CellCoord, int>();
        for (int n = 0; n < stands.Length * limit; n++)
        {
            var pick = WorkStands.Pick(world, stands, crowd);
            Assert.NotNull(pick);
            crowd[pick.Value] = crowd.GetValueOrDefault(pick.Value) + 1;
            if (n < stands.Length) Assert.Equal(1, crowd[pick.Value]); // enche um por célula antes de dobrar
        }

        Assert.Null(WorkStands.Pick(world, stands, crowd));
        Assert.All(crowd.Values, count => Assert.Equal(limit, count));
    }

    /// <summary>#253: na lavoura cada lavrador tem um canteiro, a metros do vizinho (o reticulado de <c>FieldPlotCells</c>), um por canteiro.
    /// Controle: com o canteiro de 1 célula (o comportamento de antes) os postos são vizinhos e cabem três por célula, o bloco.</summary>
    [Fact]
    public void Farmhands_get_one_plot_each_metres_apart_on_the_field()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 2);
        var farm = world.Workplaces.First(w => WorkStands.IsField(w) && w.Building is not null);
        var building = world.FindBuilding(farm.Building!.Value)!;
        int plot = world.Players.FieldPlotCells;
        Assert.True(plot > 1);
        var stands = WorkStands.Of(world, building, farm, WorkStands.BlockedCells(world), 40);
        Assert.True(stands.Length >= 40, $"{stands.Length} canteiros para 40 lavradores");
        Assert.Equal(1, WorkStands.LimitOf(world, farm));
        Assert.True(MinGap(stands) >= plot, $"canteiros a {MinGap(stands)} célula(s)");

        world.UsePlayers(world.Players with { FieldPlotCellsValue = 1 });
        var packed = WorkStands.Of(world, building, farm, WorkStands.BlockedCells(world), 40);
        Assert.Equal(1, MinGap(packed));
        Assert.Equal(world.Players.CellCrowd, WorkStands.LimitOf(world, farm));
    }

    /// <summary>#253/#282: na cidade do menu a turma da lavoura não chega toda na mesma hora nem fica no mesmo bloco: menos da metade dos
    /// primeiros turnos do dia começa na hora mais comum (na tabela global de antes, 65–70% às 06:00) e, em horário de turno, nenhum par de
    /// lavradores no campo fica a menos de um canteiro (antes, três por célula, lado a lado).</summary>
    [Fact]
    public void In_the_menu_city_the_farm_crew_is_spread_in_time_and_space()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 2);
        int plot = world.Players.FieldPlotCells;
        var starts = new int[24];
        var lastAction = new Dictionary<long, ActionType?>();
        var startedDay = new Dictionary<long, long>();
        int closePairs = 0, fieldSamples = 0;
        for (int hour = 0; hour < 24 * 5; hour++)
        {
            clock.Run(world, 1);
            long day = world.CurrentDate.TotalHours / 24;
            var onField = new Dictionary<long, List<CellCoord>>();
            foreach (var npc in world.Npcs.Where(n => n.IsAlive).OrderBy(n => n.Id.Value))
            {
                if (npc.CurrentAction == ActionType.Work && lastAction.GetValueOrDefault(npc.Id.Value) != ActionType.Work
                    && startedDay.GetValueOrDefault(npc.Id.Value, -1) != day && hour >= 24)
                {
                    startedDay[npc.Id.Value] = day;
                    starts[world.CurrentDate.Hour]++;
                }
                lastAction[npc.Id.Value] = npc.CurrentAction;
                if (npc.CurrentAction != ActionType.Work || npc.Employer is not { } e || world.FindWorkplace(e) is not { } wp || !WorkStands.IsField(wp)
                    || npc.Interior is not { Floor.Value: 0 } inside || world.FindBuilding(inside.Building) is not { Position: { } origin }) continue;
                if (!onField.TryGetValue(e.Value, out var cells)) onField[e.Value] = cells = [];
                cells.Add(new CellCoord(origin.X + inside.LocalCell.X, origin.Y + inside.LocalCell.Y));
            }
            foreach (var cells in onField.Values)
            {
                fieldSamples += cells.Count;
                for (int i = 0; i < cells.Count; i++)
                    for (int j = i + 1; j < cells.Count; j++)
                        if (Math.Max(Math.Abs(cells[i].X - cells[j].X), Math.Abs(cells[i].Y - cells[j].Y)) < plot) closePairs++;
            }
        }

        Assert.True(fieldSamples > 500, $"o teste precisa de lavradores no campo ({fieldSamples})");
        Assert.Equal(0, closePairs);
        Assert.True(starts.Max() < 0.5 * starts.Sum(), $"{starts.Max()} de {starts.Sum()} primeiros turnos na mesma hora");
    }

    /// <summary>#253 (AD-291): a lavoura grande é vários campos, cada um com a turma dele (<c>FieldCrew</c>), separados por uma faixa da
    /// largura do campo; o primeiro campo enche antes do próximo. Controle: com <c>FieldCrewValue</c> 0 (a AD-288) é um campo só, com a turma toda.</summary>
    [Fact]
    public void A_big_farm_is_several_fields_of_one_crew_each()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 2);
        var farm = world.Workplaces.First(w => WorkStands.IsField(w) && w.Building is not null);
        var building = world.FindBuilding(farm.Building!.Value)!;
        int crew = world.Players.FieldCrew;
        Assert.True(crew > 1);
        var stands = WorkStands.Of(world, building, farm, WorkStands.BlockedCells(world), 40);
        var fields = stands.Select(c => WorkStands.FieldOf(world, building, farm, c)).ToList();
        Assert.All(fields, f => Assert.NotNull(f));
        var perField = fields.GroupBy(f => f).ToList();
        Assert.True(perField.Count >= (40 + crew - 1) / crew, $"{perField.Count} campos para 40 lavradores");
        Assert.All(perField, g => Assert.InRange(g.Count(), 1, crew));
        var runs = fields.Where((f, i) => i == 0 || f != fields[i - 1]).ToList();
        Assert.Equal(runs.Count, runs.Distinct().Count()); // cada campo é um trecho só da lista: enche antes do próximo, e a turma dele trabalha junta
        int side = WorkStands.FieldLayoutOf(world, farm).Side;
        for (int i = 0; i < stands.Length; i++)
            for (int j = i + 1; j < stands.Length; j++)
                if (fields[i] != fields[j])
                    Assert.True(Math.Max(Math.Abs(stands[i].X - stands[j].X), Math.Abs(stands[i].Y - stands[j].Y)) > side, "campos vizinhos separados pela faixa");

        world.UsePlayers(world.Players with { FieldCrewValue = 0 });
        var one = WorkStands.Of(world, building, farm, WorkStands.BlockedCells(world), 40);
        Assert.Single(one.Select(c => WorkStands.FieldOf(world, building, farm, c)).Distinct());
        Assert.True(one.Length >= 40);
    }

    /// <summary>#253 (AD-291): na cidade do menu, em horário de turno, nenhum campo da lavoura tem mais gente que a turma de um campo, mesmo
    /// com dezenas de lavradores no mesmo empregador. Controle: com um campo só (<c>FieldCrewValue</c> 0) o campo tem a turma inteira.</summary>
    [Fact]
    public void At_work_no_field_holds_more_than_one_crew()
    {
        static (int PerField, int PerFarm) Peaks(int? fieldCrew)
        {
            var (world, clock) = MenuWorlds.Load("cidade-media", 2);
            if (fieldCrew is { } c) world.UsePlayers(world.Players with { FieldCrewValue = c });
            int perField = 0, perFarm = 0;
            for (int hour = 0; hour < 24 * 2; hour++)
            {
                clock.Run(world, 1);
                var fields = new Dictionary<(long, (int, int)), int>();
                var farms = new Dictionary<long, int>();
                foreach (var npc in world.Npcs.Where(n => n.IsAlive && n.CurrentAction == ActionType.Work))
                {
                    if (npc.Employer is not { } e || world.FindWorkplace(e) is not { } wp || !WorkStands.IsField(wp) || npc.Interior is not { Floor.Value: 0 } inside
                        || world.FindBuilding(inside.Building) is not { Position: { } origin } b) continue;
                    var field = WorkStands.FieldOf(world, b, wp, new CellCoord(origin.X + inside.LocalCell.X, origin.Y + inside.LocalCell.Y));
                    Assert.NotNull(field);
                    fields[(e.Value, field!.Value)] = fields.GetValueOrDefault((e.Value, field.Value)) + 1;
                    farms[e.Value] = farms.GetValueOrDefault(e.Value) + 1;
                }
                if (fields.Count > 0) perField = Math.Max(perField, fields.Values.Max());
                if (farms.Count > 0) perFarm = Math.Max(perFarm, farms.Values.Max());
            }
            return (perField, perFarm);
        }

        var (world0, _) = MenuWorlds.Load("cidade-media", 2);
        int crew = world0.Players.FieldCrew;
        var fieldsOn = Peaks(null);
        Assert.True(fieldsOn.PerFarm > 2 * crew, $"a turma do empregador ({fieldsOn.PerFarm}) precisa ser grande para o teste medir");
        Assert.InRange(fieldsOn.PerField, 1, crew);
        var oneField = Peaks(0);
        Assert.True(oneField.PerField > crew, $"controle: um campo só tem {oneField.PerField}");
    }

    /// <summary>#354 (AD-294): no fim da tarde a turma que segue no lugar de trabalho (conversa, come, descansa, sai a caminho) fica no posto
    /// em que trabalhou, então nenhum quadrado de 3×3 junta a turma inteira na célula única do lugar. Controle: sem ficar no posto
    /// (<c>LingerAtPostValue</c> false) o quadrado da célula do lugar junta a turma. #214: com a vila em metros (idas mais longas) a turma que
    /// fica depois do turno num lugar só passou a ser de 5 a 9 por mundo; os picos somam três seeds para o controle seguir grande para medir.</summary>
    [Fact]
    public void After_the_shift_the_crew_that_stays_keeps_its_posts()
    {
        static int Peak(bool linger) => new ulong[] { 1, 2, 3 }.Sum(seed => Peak1(seed, linger));
        static int Peak1(ulong seed, bool linger)
        {
            var (world, clock) = MenuWorlds.Load("cidade-media", seed, root => { RoutineProbe.WithoutSeason(root); root.Remove("Hearth"); }); // #149, #189: a cena é a do turno de 8 h; com o de inverno (6 h) ou com o frio, a turma já foi embora às 16 h
            world.UsePlayers(world.Players with { LingerAtPostValue = linger });
            int peak = 0;
            for (int hour = 0; hour < 24 * 2; hour++)
            {
                clock.Run(world, 1);
                if (world.CurrentDate.Hour is < 16 or > 20) continue;
                var blocks = new Dictionary<(int, int), int>();
                foreach (var npc in world.Npcs.Where(n => n.IsAlive && n.CurrentAction is not (ActionType.Work or ActionType.Sleep)))
                {
                    if (npc.Employer is not { } e || world.FindWorkplace(e) is not { } wp || npc.CurrentLocation != wp.Location) continue;
                    var pose = npc.CurrentLocation;
                    if (npc.Interior is { } at && world.FindBuilding(at.Building) is { Position: { } o }) pose = new CellCoord(o.X + at.LocalCell.X, o.Y + at.LocalCell.Y);
                    var block = (Math.DivRem(pose.X, 3).Quotient - (pose.X < 0 ? 1 : 0), Math.DivRem(pose.Y, 3).Quotient - (pose.Y < 0 ? 1 : 0));
                    blocks[block] = blocks.GetValueOrDefault(block) + 1;
                }
                if (blocks.Count > 0) peak = Math.Max(peak, blocks.Values.Max());
            }
            return peak;
        }

        int stays = Peak(true), leaves = Peak(false);
        Assert.True(leaves >= 10, $"controle: sem ficar no posto, a turma fora do turno junta {leaves} num quadrado (somado em três seeds; precisa ser grande para medir; ficando: {stays})");
        Assert.True(stays * 3 <= leaves, $"ficando no posto, o pico por quadrado ({stays}) deveria ser no máximo um terço do controle ({leaves})");
    }

    private static int MinGap(CellCoord[] cells)
    {
        int gap = int.MaxValue;
        for (int i = 0; i < cells.Length; i++)
            for (int j = i + 1; j < cells.Length; j++)
                gap = Math.Min(gap, Math.Max(Math.Abs(cells[i].X - cells[j].X), Math.Abs(cells[i].Y - cells[j].Y)));
        return gap;
    }
}
