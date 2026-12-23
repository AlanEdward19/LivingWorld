using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Geography;

/// <summary>ADR-0052 (AD-197o): a escala única do mundo gerado. Mede a pessoa contra o andar e a porta (que o motor declara e o cliente
/// desenha) e a largura das ruas; as medidas que ainda não batem com o alvo ficam registradas na medida (próximas partes do ADR).</summary>
public class WorldScaleTests
{
    [Fact]
    public void Adults_measure_like_people_and_fit_under_the_door_and_far_under_a_floor()
    {
        var (world, _) = ScenarioRunner.Create(7);
        var adults = world.Npcs.Where(n => n.IsAlive && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Adult)
            .Select(n => n.Height).ToList();
        Assert.NotEmpty(adults);
        adults.Sort();
        double median = adults[adults.Count / 2];
        Assert.InRange(median, 1.50, 1.90); // pessoa adulta pelo corpo do motor
        Assert.True(adults.Max() < WorldScale.FloorMeters, $"o mais alto ({adults.Max():0.00} m) cabe num andar de {WorldScale.FloorMeters} m");
        Assert.True(median <= WorldScale.DoorMeters, "a pessoa mediana passa pela porta sem se curvar");
        Assert.InRange(WorldScale.FloorMeters / WorldScale.CellMeters, 1.8, 2.1); // um andar: duas células de altura
    }

    /// <summary>#214 (AD-343), aceite: no mundo gerado a casa comum tem frente e fundo de 6 m ou mais (o dono via casas da largura de duas
    /// pessoas) e é ao menos 10 vezes mais larga que os ombros do adulto mais largo; sem o dimensionamento do motor a casa tinha 4,5 m.</summary>
    [Theory]
    [InlineData(7UL)]
    [InlineData(1UL)]
    [InlineData(2UL)]
    public void The_common_house_is_a_real_house_ten_shoulders_wide(ulong seed)
    {
        var (world, _) = ScenarioRunner.Create(seed);
        var adults = world.Npcs.Where(n => n.IsAlive && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Adult).ToList();
        double shoulders = adults.Max(n => BodyMeasures.ShoulderWidthMeters(n.Height, n.Sex));
        Assert.InRange(shoulders, 0.40, 0.60); // ~0,5 m de ombros
        var houses = world.Buildings.Where(b => b.BuildingTypeId == PopulationSeeder.InitialHouseBuildingTypeId && b.Position is not null).ToList();
        Assert.NotEmpty(houses);
        foreach (var house in houses)
        {
            var cells = BuildingFootprintGenerator.Generate(house);
            double a = (cells.Max(c => c.Cell.X) - cells.Min(c => c.Cell.X) + 1) * WorldScale.CellMeters;
            double b = (cells.Max(c => c.Cell.Y) - cells.Min(c => c.Cell.Y) + 1) * WorldScale.CellMeters;
            double front = Math.Min(a, b);
            Assert.True(front >= 6.0, $"casa {house.Id.Value}: {a:0.0} × {b:0.0} m");
            Assert.True(Math.Max(a, b) <= 12.0, $"casa comum até 12 m de fundo: {a:0.0} × {b:0.0} m");
            Assert.True(front / shoulders >= 10, $"casa {house.Id.Value}: {front:0.0} m ÷ ombros {shoulders:0.00} m");
        }
        // e não são todas iguais: a família e o sorteio do mundo mudam a planta
        Assert.True(houses.Select(h => h.Shape).Distinct().Count() > 1, "todas as casas com a mesma planta");
    }

    /// <summary>#214 (AD-343): o celeiro de 160 lavradores sobe em chão seco e fora da rua, nunca no último degrau cobrindo rua e água; sem
    /// chão para o grande, o menor (9 × 12 m). #637 (AD-411): com a água de um lugar (riacho e nascentes, não 10% das células) já há chão seco
    /// para um celeiro maior que o menor (a vila da semente 1 o ergue); o tamanho fica entre o menor e o lado máximo.</summary>
    [Fact]
    public void The_village_barn_rises_on_dry_ground_off_the_street_at_least_as_big_as_the_smallest_barn()
    {
        var world = ScenarioRunner.Create(seed: 1).World;
        var streets = CityStreets.AllStreetCells(world);
        var barn = LivingWorld.Tests.Shared.Cities.CityLayoutStats.PlacedBuildings(world).Single(p => p.Building.BuildingTypeId == 1);
        var smallest = BuildingSizing.Compact(new BuildingShape(BuildingShape.MaxSide, BuildingShape.MaxSide, 1), BuildingSizeRules.Default, BuildingUse.Barn)!.Value;
        Assert.Equal((6, 8), (smallest.Width, smallest.Depth)); // 9 × 12 m
        Assert.True(barn.Building.Shape!.Value.Width * barn.Building.Shape.Value.Depth >= smallest.Width * smallest.Depth, "nunca menor que o menor celeiro");
        Assert.True(barn.Building.Shape.Value.IsValid);
        Assert.DoesNotContain(barn.Cells, streets.Contains);
        Assert.All(barn.Cells, c => Assert.True(world.Map.TryGetCell(c, out var ground) && !ground.HasWater, $"água em {c}"));
    }

    /// <summary>#214 (AD-343), aceite: a árvore adulta do mundo gerado tem ao menos 4 vezes a altura do adulto mais alto (o dono: "árvore tá
    /// pequena comparado ao NPC"), pela espécie e pela idade; a árvore nova é mais baixa que a adulta da mesma espécie.</summary>
    [Fact]
    public void An_adult_tree_is_at_least_four_people_tall()
    {
        var (world, _) = ScenarioRunner.Create(7);
        double tallest = world.Npcs.Where(n => n.IsAlive && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Adult)
            .Max(n => n.Height);
        var trees = world.Map.Cells.Select(c => c.Coord).Where(c => PlayerNature.TreeAt(world, c) is not null).ToList();
        Assert.NotEmpty(trees);
        var adult = trees.Where(PlayerNature.IsAdult).ToList();
        Assert.True(adult.Count > trees.Count / 2, $"a maioria é adulta ({adult.Count} de {trees.Count})");
        double lowest = adult.Min(PlayerNature.HeightMeters);
        Assert.True(lowest >= 4 * tallest, $"a árvore adulta mais baixa ({lowest:0.0} m) ≥ 4 × o adulto mais alto ({tallest:0.00} m)");
        Assert.True(adult.Max(PlayerNature.HeightMeters) <= 25.0);
        Assert.True(trees.Select(PlayerNature.SpeciesAt).Distinct().Count() >= 3, "mata de várias espécies");
        foreach (var young in trees.Where(t => !PlayerNature.IsAdult(t)))
            Assert.True(PlayerNature.HeightMeters(young) < PlayerNature.SpeciesAt(young).AdultMinMeters);
        // paridade com o cliente (scenery.gd faz a mesma conta com a tabela de /world/info; os mesmos valores em test_busy.gd)
        Assert.Equal("birch", PlayerNature.SpeciesAt(new CellCoord(3, 5)).Id);
        Assert.Equal(14.29, PlayerNature.HeightMeters(new CellCoord(3, 5)), 4);
        Assert.Equal(18.158375, PlayerNature.HeightMeters(new CellCoord(12, 40)), 4);
        Assert.Equal(20.527, PlayerNature.HeightMeters(new CellCoord(-4, 7)), 4);
    }

    /// <summary>#214 (AD-343): a rua principal e as travessas do mundo gerado têm de 4 a 6 m (3 células); as vielas, uma célula (~1,5 m).
    /// <c>LW_MEASURE_OUT</c> grava a medida.</summary>
    [Fact]
    public void The_street_width_of_the_generated_village_is_measured_in_meters()
    {
        var (world, _) = ScenarioRunner.Create(7);
        var city = world.ActiveCities().First();
        var net = CityStreets.Of(world, city);
        // largura no ponto: a menor das duas corridas de rua (de leste a oeste e de norte a sul) que passam pela célula; a mediana
        int Run(CellCoord c, int dx, int dy)
        {
            int n = 1;
            for (int k = 1; net.Contains(new CellCoord(c.X + dx * k, c.Y + dy * k)); k++) n++;
            for (int k = 1; net.Contains(new CellCoord(c.X - dx * k, c.Y - dy * k)); k++) n++;
            return n;
        }
        var widths = net.Cells.Select(c => Math.Min(Run(c, 1, 0), Run(c, 0, 1))).OrderBy(w => w).ToList();
        int widest = widths[widths.Count / 2];
        double meters = widest * WorldScale.CellMeters;
        string line = FormattableString.Invariant($"streetCells={net.Count} medianWidthCells={widest} medianWidthMeters={meters:0.0}");
        if (Environment.GetEnvironmentVariable("LW_MEASURE_OUT") is { Length: > 0 } path) File.WriteAllText(path, line + "\n");
        Assert.True(net.Count > 0, line);
        var main = Enumerable.Range(0, net.Count).Where(i => net.IsMain[i] && !net.InSquare(i))
            .Select(i => Math.Min(Run(net.Cells[i], 1, 0), Run(net.Cells[i], 0, 1))).OrderBy(w => w).ToList();
        double mainMeters = main[main.Count / 2] * WorldScale.CellMeters;
        Assert.InRange(mainMeters, 4.0, 6.0);
        Assert.DoesNotContain(widths, w => w == 1); // #659 (AD-421): nenhum beco de 1,5 m no traçado
        Assert.Contains(widths, w => w == 2); // as vielas de segunda ordem têm 2 células (3 m)
    }
}
