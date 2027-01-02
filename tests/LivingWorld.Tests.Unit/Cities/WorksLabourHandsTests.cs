using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Tests.Shared.Cities;
using LivingWorld.Workers;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#205: uma ferramenta não corta em duas mãos, seja de NPC ou de jogador; o jogador lê por que o corte demora; só quem procuraria
/// vaga conta na falta de trabalho; a ajuda na obra é em horas, não em moeda.</summary>
public class WorksLabourHandsTests
{
    private static (WorldState World, WorldClock Clock, Npc Npc, PlayerService Service, Household Home, ResourceType Tool) Woods(int tools)
    {
        var (arm, npc, service) = Body(3);
        var w = arm.World;
        Place(w, npc, w.Map.Cells.Select(c => c.Coord).Where(c => PlayerNature.TreeAt(w, c) is not null).OrderBy(c => c.Y).ThenBy(c => c.X).First());
        var home = w.FindHousehold(npc.Household!.Value)!;
        var tool = new ResourceType(Felling.ToolOf(w)!.Value);
        if (home.Stock.GetValueOrDefault(tool) is > 0 and var had) home.Withdraw(tool, had);
        if (tools > 0) home.Deposit(tool, tools);
        return (w, arm.Clock, npc, service, home, tool);
    }

    private static InteractionOffer Tree(WorldState w) => Assert.Single(PlayerService.Reach(w, "alan")!, o => o.Kind == "nature");

    private static BuildWork Trip(WorldState w, Household home)
    {
        var work = new BuildWork { Id = 9000, City = home.City.Value, Household = home.Id.Value };
        work.Hauls.Add(new HaulTrip { Npc = 1, ToolHome = home.Id.Value, Source = "natureza" });
        w.Ground!.Builds.Add(work);
        return work;
    }

    [Fact]
    public void The_tool_an_npc_took_to_the_woods_is_not_in_the_players_hand_too()
    {
        var (w, _, npc, service, home, _) = Woods(1);
        long tooled = Tree(w).Cut!.Ms;
        Assert.Null(Tree(w).Cut!.NoTool);
        Trip(w, home);
        var cut = Tree(w).Cut!;
        Assert.Equal(("in-use", (long?)tooled), (cut.NoTool, cut.TooledMs));
        Assert.True(cut.Ms > 4 * tooled);

        Assert.True(service.Interact(w, "alan", "nature", Tree(w).Id, "gather").IsSuccess);
        Assert.Null(npc.BodyTask!.ToolHome);
        Assert.Equal((true, cut.Ms), (PlayerTasks.Of(w, npc)!.Untooled, PlayerTasks.Of(w, npc)!.TotalMs));
    }

    [Fact]
    public void The_tool_in_the_players_hand_is_not_lent_to_an_npc_until_the_cut_ends()
    {
        var (w, _, npc, service, home, tool) = Woods(1);
        Assert.True(service.Interact(w, "alan", "nature", Tree(w).Id, "gather").IsSuccess);
        Assert.Equal(home.Id.Value, npc.BodyTask!.ToolHome);
        Assert.Null(PlayerTasks.Of(w, npc)!.Untooled);
        Assert.Null(Felling.HomeWithTool(w, home.Id.Value, tool));
        home.Deposit(tool, 1);
        Assert.NotNull(Felling.HomeWithTool(w, home.Id.Value, tool)); // a segunda peça está livre
        home.Withdraw(tool, 1);

        var saved = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(w)); // o mundo salvo lembra de quem é a peça
        Assert.Equal(home.Id.Value, saved.FindNpc(npc.Id)!.BodyTask!.ToolHome);
        Assert.Equal(WorldSnapshot.CanonicalHash(w), WorldSnapshot.CanonicalHash(saved));

        Assert.True(service.Interrupt(w, "alan").IsSuccess);
        Assert.NotNull(Felling.HomeWithTool(w, home.Id.Value, tool));
    }

    [Fact]
    public void Without_a_tool_the_cut_wears_nothing_and_a_tool_that_wears_out_ends_it()
    {
        var (w, clock, npc, service, home, tool) = Woods(1);
        var work = Trip(w, home);
        Assert.True(service.Interact(w, "alan", "nature", Tree(w).Id, "gather").IsSuccess);
        Until(w, clock, npc, 1);
        Assert.Null(w.Ground!.ToolWear); // a peça está com o outro: quem corta sem ela não a gasta
        service.Interrupt(w, "alan");
        w.Ground.Builds.Remove(work);

        npc.SetHunger(100, w.CurrentDate.TotalHours);
        npc.SetThirst(100, w.CurrentDate.TotalHours);
        w.Ground.ToolWear = [[home.Id.Value, Felling.WornOut - 1]];
        long had = npc.CarriedQuantity;
        Assert.True(service.Interact(w, "alan", "nature", Tree(w).Id, "gather").IsSuccess);
        Assert.True(npc.BodyTask!.Units > 1);
        Until(w, clock, npc, 1);
        Assert.Null(npc.BodyTask); // acabou na mão: o que já saiu fica e o corpo é solto
        Assert.Equal((had + 1, 0L), (npc.CarriedQuantity, home.Stock.GetValueOrDefault(tool)));
        Assert.Equal("none", Tree(w).Cut!.NoTool);
    }

    private static void Until(WorldState w, WorldClock clock, Npc npc, long units)
    {
        long had = npc.CarriedQuantity;
        for (int i = 0; i < 3000 && npc.BodyTask is not null && npc.CarriedQuantity < had + units; i++) clock.Tick(w, 600_000);
    }

    [Fact]
    public void Only_who_would_take_a_job_counts_as_out_of_work()
    {
        var (w, clock) = MenuWorlds.Load("vila-pequena", 1);
        clock.Run(w, 7 * 24); // a vila já contratou
        var city = w.ActiveCities().First();
        var idle = w.AliveNpcIndex.Alive.Where(n => n.City == city.Id && n.Employer is null && n.PlayerCharacterOf is null
            && w.LifeStageRules.LifeStageOf(n.AgeYears(w.CurrentDate)) == LifeStage.Adult).OrderBy(n => n.Id.Value).Take(4).ToList();
        if (idle.Count < 4)
        {
            idle = w.AliveNpcIndex.Alive.Where(n => n.City == city.Id && w.LifeStageRules.LifeStageOf(n.AgeYears(w.CurrentDate)) == LifeStage.Adult)
                .OrderBy(n => n.Id.Value).Take(4).ToList();
            foreach (var n in idle) n.Fire();
        }
        double before = WorkQueue.Need.Of(w, city).Jobs, last = before;
        void Falls(string why)
        {
            double jobs = WorkQueue.Need.Of(w, city).Jobs;
            Assert.True(jobs < last, $"{why}: {jobs} não caiu de {last}");
            last = jobs;
        }
        w.RestoreHouseholdCare(new CareLedger { Elders = [new() { Npc = idle[0].Id.Value, SinceTick = 0 }] });
        Falls("aposentado");
        w.RestoreHouseholdCare(new CareLedger { Elders = new[] { idle[0], idle[1] }.OrderBy(n => n.Id.Value).Select(n => new ElderCare { Npc = n.Id.Value, Dependent = true }).ToList() });
        Falls("dependente");
        w.AddInfection(new LivingWorld.Domain.Health.Infection(idle[2].Id, 3, w.CurrentDate.TotalHours + 100) { Symptomatic = true, Bedridden = true });
        Falls("de cama");
        w.Crime!.AddCaptivity(new LivingWorld.Simulation.Crime.Captivity { Victim = idle[3].Id.Value, Offender = -1 });
        Falls("preso");
    }

    [Fact]
    public void Hours_of_help_at_a_site_are_neither_coin_nor_food_in_the_famine_trace()
    {
        var sink = new FamineTraceCommand.Sink();
        sink.Record(new WorldEvent(1, WorldEventKind.AidGiven, "3|7|40|work"));
        Assert.Equal((0L, 0L), (sink.AidMoney, sink.AidFood));
        sink.Record(new WorldEvent(1, WorldEventKind.AidGiven, "3|7|40|money"));
        sink.Record(new WorldEvent(1, WorldEventKind.AidGiven, "3|7|4|food"));
        Assert.Equal((1L, 1L, 4L), (sink.AidMoney, sink.AidFood, sink.AidFoodUnits));
    }
}
