using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#286 (teste de jogo 15): Dona Lúcia ficou 4,5 h na casa do casal (07:36–12:10) quando quem a recebeu (Rafael) saiu para o turno no meio da estada de 40 min.
/// Uma pessoa realista não fica na casa do vizinho depois que o anfitrião sai: a estada acaba pelo estado (o anfitrião foi embora), não só pela conversa ou pelo relógio da estada.</summary>
public class VisitHostLeaves286Tests
{
    private const int Step = 500;

    private static (WorldState World, WorldClock Clock, PlayerService Service) Load(ulong seed = 272)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        var result = ScenarioLoaderV2.LoadWorld(Welcoming(root).ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        var (world, clock) = result.Value;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        return (world, clock, new PlayerService(new AllEvents()));
    }

    /// <summary>Quem atende sempre recebe (a chance de receber do dado em 1000): o teste é sobre o fim da estada, não sobre a porta.</summary>
    private static JsonObject Welcoming(JsonObject root)
    {
        var social = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "social.json")))!["Social"]!.AsObject();
        social["rules"]!["visits"]!["welcome"]!["base"] = 1000;
        root["Social"] = social.DeepClone();
        return root;
    }

    private static Npc Who(WorldState world, string name) => world.Npcs.Single(n => n.Name == name);

    private static int Hour(WorldState world) => (int)(world.CurrentDate.TotalMilliseconds / 3_600_000 % 24);

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static void RunUntil(WorldState world, WorldClock clock, Func<bool> done, long maxMs)
    {
        long until = world.CurrentDate.TotalMilliseconds + maxMs;
        while (!done() && world.CurrentDate.TotalMilliseconds < until) clock.Tick(world, Step);
    }

    private static VisitState Inside(WorldState world, WorldClock clock, PlayerService service, Npc visitor, Npc host)
    {
        while (Hour(world) != 7) clock.Tick(world, 1000);
        var marina = Who(world, "Marina");
        Assert.True(service.SetTickDelta(world, "alan", Step).IsSuccess);
        Assert.True(service.Incarnate(world, marina.Id, "alan", PossessionMode.Full).IsSuccess);
        for (int i = 0; i < 6000 && Visits.Of(world, visitor.Id.Value) is null; i++)
        {
            visitor.SetSocial(45, world.CurrentDate.TotalHours);
            var home = world.FindHousehold(visitor.Household!.Value)!;
            if (visitor.CurrentLocation != home.Location) visitor.MoveTo(home.Location, 0);
            clock.Tick(world, Step);
            Visits.TryDecide(world, Ctx(world), visitor);
        }

        RunUntil(world, clock, () => Visits.Of(world, visitor.Id.Value) is { Stage: "inside" }, 15 * 60_000L); // o jogador não atende: o cônjuge acordado em casa atende
        var visit = Visits.Of(world, visitor.Id.Value);
        Assert.Equal("inside", visit?.Stage);
        Assert.Equal(host.Id.Value, visit!.Host);
        return visit;
    }

    [Fact]
    public void When_the_host_leaves_for_the_shift_mid_stay_the_visitor_says_goodbye_and_walks_home()
    {
        var (world, clock, service) = Load();
        var lucia = Who(world, "Dona Lúcia");
        var rafael = Who(world, "Rafael");
        var visit = Inside(world, clock, service, lucia, rafael);
        long admitted = world.CurrentDate.TotalMilliseconds;
        Assert.True(CareerWork.Depart(world, Ctx(world), rafael, admitted).IsSuccess, "Rafael sai para o turno no meio da estada");
        Assert.True(CareerWork.IsAway(world, rafael));

        RunUntil(world, clock, () => Visits.Of(world, lucia.Id.Value) is not { Stage: "inside" }, 3 * 60 * 60_000L);
        long left = world.CurrentDate.TotalMilliseconds - admitted;
        Assert.True(left <= 2 * 60_000L, $"a visita saiu {left / 60_000} min depois de o anfitrião sair (a estada do dado é de 40 min; o teste de jogo viu 4,5 h)");
        RunUntil(world, clock, () => Visits.Of(world, lucia.Id.Value) is null, 30 * 60_000L);
        Assert.Null(Visits.Of(world, lucia.Id.Value));
        Assert.Null(lucia.Interior);
        Assert.NotEqual(visit.Building, PlayerGround.InsideBuilding(world, lucia) ?? 0);
        Assert.Equal(world.FindHousehold(lucia.Household!.Value)!.Location, lucia.CurrentLocation);
    }

    [Fact]
    public void Control_with_the_host_at_home_the_visit_lasts_the_stay_of_the_data()
    {
        var (world, clock, service) = Load();
        var lucia = Who(world, "Dona Lúcia");
        var rafael = Who(world, "Rafael");
        world.Careers!.RemoveJob(rafael.Id.Value); // sem turno: o anfitrião fica
        Inside(world, clock, service, lucia, rafael);
        long admitted = world.CurrentDate.TotalMilliseconds;
        RunUntil(world, clock, () => Visits.Of(world, lucia.Id.Value) is not { Stage: "inside" }, 3 * 60 * 60_000L);
        long stayed = world.CurrentDate.TotalMilliseconds - admitted;
        Assert.InRange(stayed, 35 * 60_000L, 41 * 60_000L);
    }

    /// <summary>A causa do teste de jogo: sem estado de visita, a folga (a casa do conhecido, AD-186/#242) e o passeio levavam a pessoa para dentro da casa de outra família e a deixavam lá, usando a pia e a TV
    /// de lá (semente 11: Dona Lúcia 270 min na casa de Helena; 280: 55 a 65 min por manhã na do casal). Com visitas de verdade, a casa do outro só se entra pela campainha.</summary>
    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void Nobody_lingers_inside_another_familys_house_without_a_visit(ulong seed)
    {
        var run = Playtest13Tests.Couple(body: false, 7, seed);
        var since = new Dictionary<long, long>();
        long worst = 0;
        string who = "";
        Playtest13Tests.Live(run, 14, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            foreach (var n in w.Npcs)
            {
                bool trespass = n.IsAlive && Visits.Of(w, n.Id.Value) is null && PlayerGround.InsideBuilding(w, n) is { } b
                    && w.Households.FirstOrDefault(h => h.Dwelling?.Value == b) is { } home && home.Id != n.Household && !OnOwnWall(w, n);
                if (!trespass) { since.Remove(n.Id.Value); continue; }
                if (!since.TryGetValue(n.Id.Value, out long from)) since[n.Id.Value] = from = now;
                if (now - from > worst) (worst, who) = (now - from, n.Name);
            }
        });

        Assert.True(worst <= 20 * 60_000L, $"{who} ficou {worst / 60_000} min dentro da casa de outra família sem visita (antes: até 390 min)");
    }

    /// <summary>Casas geminadas: a peça encostada na parede da própria casa (a TV de Marcos, semente 11) pode deixar o corpo na célula de divisa, que o chão conta
    /// como do vizinho. Isso é geometria da divisa (pendência fora do #286), não entrar na casa do outro: fica de fora quem está colado na pegada da própria casa.</summary>
    private static bool OnOwnWall(WorldState w, Npc n)
    {
        if (n.Household is not { } h || w.FindHousehold(h)?.Dwelling is not { } dw || w.FindBuilding(dw) is not { Position: { } o } own) return false;
        var layout = BuildingLayoutCache.Of(own);
        var at = PlayerGround.PoseOf(w, n);
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                if (layout.CoversGround(new CellCoord(at.X + dx - o.X, at.Y + dy - o.Y))) return true;
        return false;
    }
}
