using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Behavior;

/// <summary>#594 (AD-403): em 1× a rua não para entre as horas cheias. O ritmo pessoal troca no minuto (no passo fino), a rua perto de
/// casa vem do dado (Rhythm.Outdoors). Cada teste nomeia o controle que o faria falhar.</summary>
public class StreetThroughHour594Tests
{
    private static Personality Traits(int conscientiousness, int impulsivity, int extroversion) =>
        Personality.Create(extroversion, 50, conscientiousness, 50, 50, 50, 50, 50, impulsivity, 50).Value!;

    private static WorldState World(ActionCatalog? catalog = null)
    {
        var world = ScenarioRunner.Create(1, initialPopulation: 0, actionCatalog: catalog).World;
        world.CurrentDate = world.CurrentDate.AddHours((24 - world.CurrentDate.Hour) % 24); // meia-noite de um dia cheio
        return world;
    }

    private static Npc Person(WorldState world, long id, Personality personality, int age = 30)
    {
        var city = world.ActiveCities().First();
        var npc = new Npc(new NpcId(1000 + id), $"p{id} Galmor", Sex.Female, world.CurrentDate.AddYears(-age), ScenarioRunner.DefaultCulture, city.Location,
            motherId: null, fatherId: null, household: null, health: 100, personality: personality, profession: new ProfessionType(1), currentLocation: city.Location, city: city.Id);
        world.AddNpc(npc);
        return npc;
    }

    /// <summary>Controle: o plano em horas inteiras (o arredondamento de antes) põe toda troca na hora cheia, e a cidade inteira sai junta.</summary>
    [Fact]
    public void In_fine_time_the_personal_rhythm_changes_on_the_minute_while_the_hourly_step_keeps_the_full_hour()
    {
        var world = World();
        var people = Enumerable.Range(0, 24).Select(i => Person(world, i, Traits(5 + i * 4, 95 - i * 4, 20 + i * 3))).ToList();
        long dayStart = world.CurrentDate.TotalMilliseconds;
        List<long> Changes()
        {
            var all = new List<long>();
            foreach (var p in people)
            {
                long at = dayStart;
                for (int i = 0; i < 12; i++)
                {
                    var (next, _) = CareerRoutine.NextChangeMs(world, p, world.ActionCatalog, p.Profession == ProfessionType.None ? null : p.Profession, LifeStage.Adult, at);
                    if (next >= dayStart + 24 * WorldMillis.PerHour) break;
                    all.Add(next);
                    at = next;
                }
            }
            return all;
        }

        world.TickDeltaMs = WorldMillis.PerHour; // de hora em hora: a conta de antes, byte a byte
        var hourly = Changes();
        Assert.NotEmpty(hourly);
        Assert.All(hourly, at => Assert.Equal(0, at % WorldMillis.PerHour));

        world.TickDeltaMs = 50; // 1×
        var fine = Changes();
        int offHour = fine.Count(at => at % WorldMillis.PerHour != 0);
        Assert.True(offHour * 2 >= fine.Count, $"no passo fino a troca cai no minuto de cada um: só {offHour} de {fine.Count} fora da hora cheia");
        Assert.True(fine.Distinct().Count() > hourly.Distinct().Count(), "os minutos espalham quem antes trocava na mesma hora");
    }

    /// <summary>Controle: sem o bloco no dado (o cenário de código e as fixtures) ninguém sai à rua sem destino, e de hora em hora nunca.</summary>
    [Fact]
    public void The_street_near_home_comes_from_the_data_only_in_fine_time_and_by_stage()
    {
        var bare = World();
        var plain = Person(bare, 1, Traits(50, 50, 50), age: 8);
        bare.TickDeltaMs = 50;
        Assert.Null(BehaviorDecisionSystem.OutdoorsRulesFor(bare, plain)); // o cenário de código não tem Outdoors

        var world = World(ScenarioRunner.DefaultActionCatalog with { Rhythm = ScenarioRunner.DefaultLivingRhythm with { Outdoors = ScenarioRunner.DefaultOutdoors } });
        var child = Person(world, 1, Traits(50, 50, 50), age: 8);
        var toddler = Person(world, 2, Traits(50, 50, 50), age: 2);
        world.TickDeltaMs = 50;
        Assert.Equal(LifeStage.Child, BehaviorDecisionSystem.OutdoorsRulesFor(world, child)?.Stage);
        Assert.Null(BehaviorDecisionSystem.OutdoorsRulesFor(world, toddler)); // MinAgeYears 4: a criança pequena não sai sozinha

        world.TickDeltaMs = WorldMillis.PerHour;
        Assert.Null(BehaviorDecisionSystem.OutdoorsRulesFor(world, child)); // de hora em hora a hora é um resumo: o tempo livre de antes
    }

    [Theory]
    [InlineData(0, 30, 60, 0.1)] // raio zero
    [InlineData(12, 60, 30, 0.1)] // pausa mínima maior que a máxima
    [InlineData(12, 10, 60, 1.5)] // chance de voltar acima de 1
    public void The_loader_refuses_an_outdoors_entry_out_of_range(int radius, double pauseMin, double pauseMax, double homeShare)
    {
        var rules = ScenarioRunner.DefaultLivingRhythm with
        {
            Outdoors = [new RhythmOutdoors(LifeStage.Child, 4, radius, pauseMin, pauseMax, 10, 40, homeShare, 1)],
        };
        var result = rules.Validate();
        Assert.False(result.IsSuccess);
        Assert.Contains("Rhythm.Outdoors", result.Error);
    }

    [Fact]
    public void The_loader_refuses_two_outdoors_entries_for_the_same_stage_and_accepts_the_menu_data()
    {
        var twice = ScenarioRunner.DefaultLivingRhythm with { Outdoors = [ScenarioRunner.DefaultOutdoors[0], ScenarioRunner.DefaultOutdoors[0]] };
        Assert.False(twice.Validate().IsSuccess);
        Assert.True((ScenarioRunner.DefaultLivingRhythm with { Outdoors = ScenarioRunner.DefaultOutdoors }).Validate().IsSuccess);
    }
}
