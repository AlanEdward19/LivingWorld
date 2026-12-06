using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#246 (playtest 15, rodada 18): o que o 15º teste de jogo achou. Cada teste diz o controle que o faria falhar.</summary>
public class Round18Tests
{
    private static (WorldState World, SimulationHost Host, PlayerService Service) Sandbox(Action<System.Text.Json.Nodes.JsonObject>? edit = null)
    {
        var root = SandboxFixtures.Parse();
        edit?.Invoke(root);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        world.UsePlayers(null);
        var host = new SimulationHost(new WorldHost(world, clock));
        host.SetAccelerated(true);
        return (world, host, new PlayerService(new AllEvents()));
    }

    // ---------------------------------------------------------------- o primeiro dia do mundo

    [Fact]
    public void A_worker_whose_leave_hour_is_the_hour_the_world_starts_still_goes_to_the_first_shift()
    {
        // playtest 15: Helena (Monitor escolar, turno 08:00, sai às 07:00) e o mundo começa às 07:00: a 1ª passada horária é a das 08:00, e `hod == leave` nunca valia: "Faltou ao trabalho" no 1º dia de quem nem teve a hora de sair.
        // controle: voltar a `hod == leave` (nenhum NPC sai e todos com turno às 08:00 faltam)
        var (world, host, service) = Sandbox();
        var helena = world.Npcs.Single(n => n.Name == "Helena");
        Assert.Equal(7, world.CurrentDate.TotalHours % 24);
        long stop = world.CurrentDate.TotalMilliseconds + 12L * WorldMillis.PerHour;
        bool wentAway = false;
        while (world.CurrentDate.TotalMilliseconds < stop)
        {
            host.Cycle(service);
            wentAway |= CareerWork.IsAway(world, helena);
        }

        Assert.True(wentAway, "a professora saiu para o turno do primeiro dia");
        Assert.Equal(0, world.Careers!.JobOf(helena.Id.Value)!.Absences);
        Assert.DoesNotContain(world.Careers.Notices, n => n.Kind == "absent" && n.Text.Contains("Helena"));
    }

    // ---------------------------------------------------------------- a contratação do dia

    [Fact]
    public void Somebody_hired_after_todays_leave_hour_starts_tomorrow_and_does_not_miss_a_shift_that_ran_without_them()
    {
        // playtest 15: a Marina contratada às 09:25 (turno 09:00, sai às 08:00) levava "Faltou ao trabalho" às 10:00 do mesmo dia. Controle: sem `ShiftDay = hoje` na contratação ela falta (1 de 3) antes de ter trabalhado um dia.
        var (world, host, service) = Sandbox();
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        long stop = world.CurrentDate.TotalMilliseconds + 145L * 60_000; // 09:25: depois da hora de sair do escritório (08:00) e do começo do turno (09:00), antes da falta das 10:00
        while (world.CurrentDate.TotalMilliseconds < stop) host.Cycle(service);
        world.Careers!.RemoveJob(marina.Id.Value); // ela mesma se candidatou e foi contratada às 09:25 nesta trajetória (a prova abaixo parte de um emprego novo, sem faltas)
        world.Careers.Notices.Clear();
        Assert.True(CareerWork.Hire(world, marina, "escritorio", 0, world.FindWorkplace(new WorkplaceId(1))!, world.CurrentDate.TotalMilliseconds, announce: true).IsSuccess);
        stop += 38L * WorldMillis.PerHour; // até 23:00 do dia seguinte
        while (world.CurrentDate.TotalMilliseconds < stop) host.Cycle(service);
        var job = world.Careers.JobOf(marina.Id.Value)!;
        Assert.Equal(0, job.Absences);
        Assert.DoesNotContain(world.Careers.Notices, n => n.Kind == "absent" && n.Text.Contains("Marina"));
        Assert.True(job.Shifts >= 1, "e no dia seguinte ela trabalhou de verdade");
    }

    // ---------------------------------------------------------------- o aviso de quem o barulho acordou

    [Fact]
    public void The_player_is_told_whose_noise_woke_the_body_and_what_it_was()
    {
        // playtest 15: "Marina acordou com o barulho: Lavar a louça." sem dizer de quem. Controle: tirar o `by` do aviso (volta o texto sem nome).
        var run = Playtest13Tests.Couple(body: true, startHour: 23, seed: 281);
        var (world, marina) = (run.World, run.Marina);
        var home = HomeLife.HomeOf(world, marina)!;
        var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
        int bed = Enumerable.Range(0, pieces.Count).First(k => pieces[k].Spot is not null && world.ObjectCatalog!.Find(pieces[k].Id)!.Uses!.Any(u => u.Action == (int)ActionType.Sleep));
        var spot = pieces[bed].Spot!.Value;
        long now = world.CurrentDate.TotalMilliseconds;
        marina.SetCurrentActionAtMs(ActionType.Sleep, now - WorldMillis.PerHour);
        LivingWorld.Simulation.Cities.InteriorEntry.TryEnter(world, marina, home.Id, new FloorLevel(spot.Floor), spot.Cell);
        var tctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler);
        Noise.Emit(world, tctx, home, spot.Floor, spot.Cell.X, spot.Cell.Y, 140, run.Rafael.Id.Value, now, Rhythm.Rules(world)!.Noise, "Lavar a louça");
        Assert.NotEqual(ActionType.Sleep, marina.CurrentAction);
        var told = world.Careers!.Notices.Last(n => n.Npc == marina.Id.Value);
        Assert.Contains("Rafael", told.Text);
        Assert.Contains("Lavar a louça", told.Text);
    }
}
