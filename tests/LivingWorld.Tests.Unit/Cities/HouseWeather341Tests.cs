using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#341: o tempo lá fora é um só para o bairro do sandbox e, dentro de um prédio, o frio é o da casa: o tempo da soleira mais o abrigo, igual em todo cômodo. O controle é o tempo de antes, com a região
/// de 5 células (<see cref="SandboxFixtures.RegionalWeather"/>): ali a célula de cada canto da casa tem outra temperatura, e a regra antiga (a célula do corpo) dava dois frios à mesma sala.</summary>
public class HouseWeather341Tests
{
    private static long Now(Run run) => run.World.CurrentDate.TotalMilliseconds;

    /// <summary>As células do térreo da casa do casal, do mundo.</summary>
    private static List<CellCoord> HouseCells(Run run)
    {
        var home = HomeLife.HomeOf(run.World, run.Marina)!;
        return run.World.Map.Cells.Select(c => c.Coord).Where(c => PlayerGround.BuildingIdAt(run.World, c) == home.Id.Value).ToList();
    }

    /// <summary>Põe a pessoa acordada numa célula da casa, no térreo.</summary>
    private static void Stand(Run run, Npc npc, CellCoord cell)
    {
        if (npc.Interior is not null) npc.ExitBuilding();
        npc.SetCurrentActionAtMs(ActionType.Idle, Now(run));
        npc.MoveTo(cell, run.World.CurrentDate.TotalHours);
        Assert.NotNull(PlayerGround.InsideBuilding(run.World, npc));
    }

    /// <summary>Os dois cantos da casa com a maior diferença de tempo pela célula (a regra antiga).</summary>
    private static (CellCoord Cold, CellCoord Mild, double Gap) Corners(Run run)
    {
        var cells = HouseCells(run).OrderBy(c => Wardrobe.ApparentAt(run.World, c)).ThenBy(c => c.Y).ThenBy(c => c.X).ToList();
        return (cells[0], cells[^1], Wardrobe.ApparentAt(run.World, cells[^1])!.Value - Wardrobe.ApparentAt(run.World, cells[0])!.Value);
    }

    [Fact]
    public void The_whole_sandbox_neighborhood_has_one_weather_and_the_old_region_size_had_many()
    {
        static int Weathers(Run run) => run.World.Map.Cells.Select(c => Wardrobe.ApparentAt(run.World, c.Coord)!.Value).Distinct().Count();
        Assert.Equal(1, Weathers(Couple(body: false)));
        Assert.True(Weathers(Couple(body: false, edit: r => SandboxFixtures.RegionalWeather(r))) > 1); // controle: a região de 7,5 m
    }

    [Fact]
    public void Two_people_in_different_rooms_of_the_same_house_feel_the_same_cold_even_where_the_weather_changes_from_cell_to_cell()
    {
        var run = Couple(body: false, edit: r => SandboxFixtures.RegionalWeather(r));
        var (cold, mild, gap) = Corners(run);
        Assert.True(gap > 0.1, $"controle: a regra antiga (a célula do corpo) dava {gap:0.00} °C de diferença entre dois cantos da casa");
        Stand(run, run.Marina, cold);
        Stand(run, run.Rafael, mild);

        var door = PlayerGround.DoorOf(HomeLife.HomeOf(run.World, run.Marina)!)!.Value.Doorstep;
        double street = Wardrobe.ApparentAt(run.World, door)!.Value, house = street + Wardrobe.Rules(run.World)!.Moments.IndoorC;
        Assert.Equal(house, Wardrobe.FeltC(run.World, run.Marina)!.Value);
        Assert.Equal(house, Wardrobe.FeltC(run.World, run.Rafael)!.Value);

        run.Marina.MoveTo(door, run.World.CurrentDate.TotalHours); // na soleira já é rua: sem o abrigo
        Assert.Equal(street, Wardrobe.FeltC(run.World, run.Marina)!.Value);
    }

    /// <summary>O frio do corpo (<c>chill</c>), o agasalho que se veste em casa e, sem camadas, a roupa que o frio pede não mudam com o canto da casa.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_same_person_makes_the_same_choice_in_every_cell_of_the_house(bool layers)
    {
        var probe = Couple(body: false, edit: r => SandboxFixtures.RegionalWeather(r));
        var (cold, mild, _) = Corners(probe);
        double indoor = Wardrobe.Rules(probe.World)!.Moments.IndoorC;
        double line = (Wardrobe.ApparentAt(probe.World, cold)!.Value + Wardrobe.ApparentAt(probe.World, mild)!.Value) / 2 + indoor; // a linha do frio entre os dois cantos
        var run = Couple(body: false, edit: root =>
        {
            SandboxFixtures.RegionalWeather(root);
            var clothes = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "clothes.json")))!["Clothes"]!.DeepClone().AsObject();
            clothes["moments"]!["coldBelowC"] = line;
            if (!layers) clothes.Remove("layers");
            root["Clothes"] = clothes;
        });
        var who = run.Marina;
        var rules = Wardrobe.Rules(run.World)!;
        var start = who.Wardrobe!;
        bool old(CellCoord c) => Wardrobe.ApparentAt(run.World, c)!.Value + indoor < line;
        Assert.True(old(cold) && !old(mild), "controle: pela célula, um canto da casa pede o agasalho e o outro não");

        var choices = new HashSet<(double?, string?, string)>();
        foreach (var cell in HouseCells(run))
        {
            who.SetWardrobe(start);
            Stand(run, who, cell);
            var chill = Wardrobe.Measure(run.World, who, "chill", Now(run));
            string wanted = Wardrobe.Wanted(run.World, who, rules, Now(run));
            Wardrobe.AtHome(run.World, who, Now(run));
            choices.Add((chill, who.Wardrobe!.OverGarment?.Kind, wanted));
        }

        Assert.Single(choices);
    }

    [Fact]
    public void The_heat_of_the_day_is_the_same_in_every_room()
    {
        var run = Couple(body: false, startHour: 14, edit: r => SandboxFixtures.RegionalWeather(r));
        var heat = BodySymptoms.RulesOf(run.World)!.Heat!;
        var (cold, mild, gap) = Corners(run);
        Assert.True(gap > 0.1);
        Stand(run, run.Marina, cold);
        Stand(run, run.Rafael, mild);
        Assert.Equal(SymptomCauses.FeltC(run.World, run.Marina, heat), SymptomCauses.FeltC(run.World, run.Rafael, heat));
    }

    private sealed record Life(int Changes, int Coat, double Chill, double Chilly, double SleepHours);

    /// <summary>14 dias, a cada 10 min: trocas da roupa de baixo e do agasalho por cima, o frio médio do corpo acordado no mapa, a parte dessas amostras com o humor "Com frio" e as horas de sono por dia.</summary>
    private static Life Fortnight(ulong seed, Action<JsonObject>? edit)
    {
        var run = Couple(body: false, 7, seed, edit);
        var last = new Dictionary<long, (long? Under, long? Over)>();
        int changes = 0, coat = 0, samples = 0, asleep = 0, awake = 0, chilly = 0;
        double chill = 0;
        long slot = -1;
        Live(run, 14, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            if (now / 600_000 == slot) return;
            slot = now / 600_000;
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.Wardrobe is not { } state) continue;
                samples++;
                (long? Under, long? Over) worn = (state.WornGarment?.Id, state.OverGarment?.Id);
                if (last.TryGetValue(n.Id.Value, out var was)) { if (was.Under != worn.Under) changes++; if (was.Over != worn.Over) coat++; }
                last[n.Id.Value] = worn;
                if (n.CurrentAction == ActionType.Sleep) { asleep++; continue; }
                if (CareerWork.IsAway(w, n)) continue;
                awake++;
                chill += Wardrobe.Measure(w, n, "chill", now) ?? 0;
                if (MoodMechanic.Moments(w, n, now).Any(m => m.Id == "chilly")) chilly++;
            }
        });
        return new Life(changes, coat, chill / awake, chilly / (double)awake, 24.0 * asleep / samples);
    }

    /// <summary>O realismo não piora (medido em 8 sementes, main → esta issue: trocas de roupa 3390 → 3386, de agasalho 2112 → 2034, <c>chill</c> médio 0,039 → 0,034 °C, "Com frio" 0,77% → 0,54% do tempo
    /// acordado, sono 8,02 → 8,04 h). Aqui, quatro delas contra o tempo de antes.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Fourteen_days_with_one_weather_keep_the_clothes_the_sleep_and_the_cold_of_before()
    {
        ulong[] seeds = [275, 11, 280, 99];
        var now = seeds.Select(s => Fortnight(s, null)).ToList();
        var before = seeds.Select(s => Fortnight(s, r => SandboxFixtures.RegionalWeather(r))).ToList();
        string table = $"agora {string.Join("; ", now)} | antes {string.Join("; ", before)}";
        Assert.InRange(now.Sum(l => l.Changes) / (double)before.Sum(l => l.Changes), 0.9, 1.1);
        Assert.InRange(now.Sum(l => l.Coat) / (double)before.Sum(l => l.Coat), 0.8, 1.2);
        Assert.True(now.Average(l => l.Chill) < 0.1 && now.Average(l => l.Chilly) < 0.02, table);
        Assert.True(Math.Abs(now.Average(l => l.SleepHours) - before.Average(l => l.SleepHours)) < 0.25, table);
    }
}
