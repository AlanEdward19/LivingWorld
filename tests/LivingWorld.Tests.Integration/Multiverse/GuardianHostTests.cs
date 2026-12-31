using LivingWorld.Api.Multiverse;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>#1174 com o jogo inteiro rodando: quem joga volta no tempo, mexe na história, é avisado pela API e levado de volta; e o guardião é o mesmo em qualquer universo do jogo.</summary>
public class GuardianHostTests
{
    private const string Player = "jogador";

    private static MultiverseRules Rules => new()
    {
        Travel = new TravelRules { BaseDifficulty = 0, PerDecade = 0, FactWeight = 0, DriftDays = 0, Injury = 0 },
        Alteration = new AlterationRules { DelayDays = 1, PreciseDays = 1 },
        Guardian = new GuardianRules
        {
            ObserveDays = 1, CatchChance = 1, TalkChance = 0, LoseDays = 200,
            Models = [new() { Id = "teste", Names = ["Um", "Outro", "Terceiro"], Goals = [GuardianGoal.Order], Agents = new(4, 4), Weaknesses = [GuardianWeakness.Veil], Says = "Pare." }],
        },
    };

    [Fact]
    public void Careless_player_is_warned_then_taken_home_by_agents_who_walk_to_find_them()
    {
        using var host = new MultiverseHost(rules: Rules);
        host.Live(4);
        var home = host.Library.CurrentId;
        var me = host.World.Npcs.First(n => n is { IsAlive: true } && n.AgeYears(host.World.CurrentDate) is > 20 and < 45);
        Assert.True(PlayerCommands.Incarnate(host.World, new TickContext(host.World, host.World.Rng, host.World.Scheduler, host.Sink), me.Id, Player).IsSuccess);
        host.Library.Save(host.World);
        var jump = host.Service.Jump(3 * MultiverseHost.DayMs, true, null, Player, new Voyager(me.Id, Player, ByOrder: true));
        Assert.True(jump.Ok, jump.Error);
        Assert.NotEqual(home, host.Library.CurrentId);
        var line = host.Library.CurrentId;
        var body = PlayerCommands.ControlledBy(host.World, Player)!;
        Assert.Null(host.Service.Passages(Player)!.Guardian);

        var steps = new List<string>();
        for (int day = 0; day < 90 && host.Library.CurrentId == line; day++)
        {
            var victim = host.World.Npcs.First(n => n.IsAlive && n.Id != body.Id && n.ControllerId is null);
            for (int i = 0; i < (day == 0 ? 4 : 1); i++) new TickContext(host.World, host.World.Rng, host.World.Scheduler, host.Sink).LogEvent(WorldEventKind.Assault, $"{body.Id.Value}|{victim.Id.Value}|vinganca|100|morto|0|-1", "test");
            host.LiveWaiting(1);
            if (host.Library.CurrentId == line && host.Service.Passages(Player)?.Guardian is { } seen && (steps.Count == 0 || steps[^1] != seen.Step))
            {
                steps.Add(seen.Step);
                Assert.Equal((host.Service.Registry()!.Guardian!.Name, "Pare."), (seen.Name, seen.Says));
            }
        }
        Assert.True(host.Library.CurrentId == home, $"{string.Join(", ", steps)}; {System.Text.Json.JsonSerializer.Serialize(host.World.Multiverse!.Guardian)}; linha {host.Library.CurrentId == line}, dia {host.World.CurrentDate.TotalHours / 24}, sinal {Alterations.SignalOf(host.World)}, {host.StoryOf(body.Id)}");
        Assert.Equal("warn", steps[0]);
        Assert.Equal(me.Id, PlayerCommands.ControlledBy(host.World, Player)!.Id);
    }

    [Fact]
    public void Another_universe_of_the_game_has_the_same_guardian()
    {
        using var host = new MultiverseHost(rules: Rules);
        host.Live(1);
        var drawn = host.Service.Registry()!.Guardian!;
        for (ulong seed = 1; seed <= 4; seed++)
        {
            var (world, _) = LivingWorld.Simulation.Scenarios.ScenarioRunner.Create(seed, initialPopulation: 12);
            world.UseMultiverse(Rules);
            Guardians.Adopt(world, drawn);
            Assert.Equal(drawn.Name, Guardians.Of(world)!.Name);
        }
        var again = System.Text.Json.JsonSerializer.Deserialize<MultiverseRegistry>(System.Text.Json.JsonSerializer.Serialize(host.Service.Registry()));
        Assert.Equal(drawn.Name, again!.Guardian!.Name);
        Assert.Equal(409, host.Service.AnswerGuardian(Player, "mend").Status); // não conduz ninguém
    }
}
