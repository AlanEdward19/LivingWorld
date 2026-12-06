using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#275 (épico #246): sobras da 11ª rodada de jogo do sandbox: o uso em curso não volta como oferta ("Fila" repetindo o banho que se toma).</summary>
public class Playtest14Tests
{
    private const int Fine = 250;

    [Fact]
    public void The_use_the_body_is_running_is_not_offered_again_so_the_queue_never_repeats_the_current_bath()
    {
        var root = SandboxFixtures.Parse();
        root["StartHour"] = 14;
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        var (world, clock) = result.Value;
        world.UsePlayers(null);
        world.ClearOpeningPass(); // #290: o teste monta o estado depois de criar; a passada de abertura decidiria antes dele
        var service = new PlayerService(new AllEvents());
        Assert.True(service.SetTickDelta(world, "alan", Fine).IsSuccess);
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        Assert.True(service.Incarnate(world, marina.Id, "alan", PossessionMode.Full).IsSuccess);
        var shower = PlayerService.Reach(world, "alan")!.First(o => o.Kind == "object" && o.Uses!.Any(u => u.Id == "shower"));
        Assert.True(service.Interact(world, "alan", "object", shower.Id, "use:shower").IsSuccess);
        for (int i = 0; i < 40 && marina.BodyTask is not { Use: "shower" }; i++) clock.Tick(world, Fine);
        Assert.Equal("shower", marina.BodyTask?.Use);

        var again = PlayerService.Reach(world, "alan")!.Where(o => o.Kind == "object" && o.Id == shower.Id).ToList();
        Assert.DoesNotContain(again, o => o.Uses!.Any(u => u.Id == "shower")); // o banho em curso não se oferece nem entra na fila
        Assert.False(service.Interact(world, "alan", "object", shower.Id, "queue:shower").IsSuccess);
        Assert.Contains(PlayerService.Reach(world, "alan")!, o => o.Kind == "object" && o.Id != shower.Id); // as outras peças seguem à mão, para a fila
    }

    [Theory]
    [InlineData(1UL, 6)]
    [InlineData(2UL, 12)]
    public void The_conducted_free_will_body_does_not_let_fun_and_company_sink_to_the_floor_over_two_weeks_of_admin_jump(ulong seed, int hour)
    {
        var run = Playtest13Tests.Couple(body: true, hour, seed);
        double minFun = 100, minSocial = 100;
        long skip = run.World.CurrentDate.TotalMilliseconds + 72L * 3_600_000;
        var outcome = Playtest13Tests.Live(run, 14, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            if (now < skip || now / 3_600_000 % 24 != 21 || now % 3_600_000 >= 5 * 60_000) return; // a noite de cada dia, depois da tarde em casa (no trabalho a diversão cai por conta do turno)
            minFun = Math.Min(minFun, HomeLife.Value(w, run.Marina, "fun", now) ?? 100);
            minSocial = Math.Min(minSocial, HomeLife.Value(w, run.Marina, "social", now) ?? 100);
        });
        Assert.True(outcome.BothAlive);
        Assert.True(minFun >= 20, $"a diversão chegou a {minFun:F0}"); // acima do fundo do poço (10): procura a TV ou o telefone antes
        Assert.True(minSocial >= 20, $"a companhia chegou a {minSocial:F0}");
    }
}
