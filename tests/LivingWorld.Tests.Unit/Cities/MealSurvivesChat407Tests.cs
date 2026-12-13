using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#407 (AD-324): a campainha tocou no meio do jantar e a refeição se perdia. Quem atende levanta (o prato fica: <see cref="ObjectUsage.Pause"/>), recebe a visita, conversa e volta à mesa com o
/// que sobrou, sem servir outro prato (antes: jantava de novo, inteiro, às 21:40). O dado é <c>resumes</c> nos usos de comer e beber; o controle é o mesmo mundo sem ele.</summary>
public class MealSurvivesChat407Tests
{
    private static string Catalog(string name) => File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", $"{name}.json"));

    /// <summary>O controle: os objetos do catálogo sem <c>resumes</c> (o prato interrompido se perde, como antes de #407).</summary>
    internal static void NoResume(JsonObject root)
    {
        var objects = new JsonArray();
        foreach (var o in JsonNode.Parse(Catalog("home-life"))!["Objects"]!.AsArray())
        {
            if (o!["uses"] is not JsonArray uses || uses.All(u => u!["resumes"] is null)) continue;
            var copy = o.DeepClone();
            foreach (var u in copy["uses"]!.AsArray()) u!.AsObject().Remove("resumes");
            objects.Add(copy);
        }

        root["Objects"] = objects;
    }

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static void RunUntil(WorldState world, WorldClock clock, Func<bool> done, long maxMs)
    {
        long until = world.CurrentDate.TotalMilliseconds + maxMs;
        while (!done() && world.CurrentDate.TotalMilliseconds < until) clock.Tick(world, 1000);
    }

    private static long Pot(Household home) => home.Stock.GetValueOrDefault(new ResourceType(Meal));

    private const int Food = 1, Water = 2, Meal = 3;

    /// <summary>O que aconteceu com o prato de quem atendeu: o resto quando a porta abriu, as refeições que ele começou depois (quanto duraram e se tiraram da panela) e se a próxima refeição veio da panela.</summary>
    internal sealed record Door(long LeftMs, IReadOnlyList<(long Ms, bool Served)> After);

    /// <summary>Às 18 h, quem vai atender a porta senta para jantar com fome (20) e Dona Lúcia toca a campainha (a chance de receber em 1000: o teste é sobre o prato, não sobre a porta). A panela é só dele:
    /// sem comida crua (ninguém cozinha) e os outros sem fome, então só o prato dele mexe nela. Mede as refeições dele nos 40 min depois de a porta abrir.</summary>
    private static Door AnswerMidDinner(bool rules)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 272;
        root["StartHour"] = 18;
        var social = JsonNode.Parse(Catalog("social"))!["Social"]!.AsObject();
        social["rules"]!["visits"]!["welcome"]!["base"] = 1000;
        root["Social"] = social.DeepClone();
        if (!rules) NoResume(root);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        foreach (var n in world.Npcs) world.Careers?.RemoveJob(n.Id.Value); // ninguém sai para o turno no meio
        var lucia = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        for (int i = 0; i < 6000 && Visits.Of(world, lucia.Id.Value) is null; i++)
        {
            lucia.SetSocial(45, world.CurrentDate.TotalHours);
            var home = world.FindHousehold(lucia.Household!.Value)!;
            if (lucia.CurrentLocation != home.Location) lucia.MoveTo(home.Location, 0);
            clock.Tick(world, 1000);
            Visits.TryDecide(world, Ctx(world), lucia);
        }

        RunUntil(world, clock, () => Visits.Of(world, lucia.Id.Value) is { Stage: "ring" }, 30 * 60_000L);
        var visit = Visits.Of(world, lucia.Id.Value);
        Assert.Equal("ring", visit?.Stage);
        var host = world.FindNpc(new NpcId(visit!.Host))!;
        var house = world.FindBuilding(new BuildingId(visit.Building))!;
        var household = world.FindHousehold(host.Household!.Value)!;
        long now = world.CurrentDate.TotalMilliseconds;
        household.Withdraw(new ResourceType(Food), household.Stock.GetValueOrDefault(new ResourceType(Food))); // ninguém cozinha nem belisca: a panela só muda pelos pratos do jantar
        household.Deposit(new ResourceType(Meal), 3); // a panela do jantar: uma porção para cada um e uma que sobra (dá para servir de novo)
        household.Deposit(new ResourceType(Water), 6);
        world.FoodChanged();
        var pieces = HomeFurniture.Of(house, world.ObjectCatalog!).ToList();
        var mate = household.Members.Select(world.FindNpc).Single(m => m is { IsAlive: true } && m.Id != host.Id && m.Name != "Dona Lúcia")!;
        foreach (var (who, piece) in new[] { (mate, pieces.FindIndex(p => p.Id == "chair")), (host, pieces.FindIndex(p => p.Id == "table")) }) // o casal janta junto: o outro segue na cadeira
        {
            if (SocialInteractions.Active(who)) SocialInteractions.Stop(world, Ctx(world), who);
            ObjectUsage.Stop(world, Ctx(world), who);
            who.SetUseQueue(null);
            who.SetCurrentActionAtMs(ActionType.Idle, now);
            who.Step(now, 0, now);
            who.SetBuiltinNeedAtMs("hunger", 20, now);
            who.SetBuiltinNeedAtMs("thirst", 100, now); // sem sede: o copo do pote (AD-184), que come da despensa por fora do uso, não entra na conta (#410)
            var sat = ObjectUsage.Begin(world, Ctx(world), who, house.Id.Value, piece, "meal");
            Assert.True(sat.IsSuccess, sat.Error);
        }

        var meal = host.BodyTask!;
        Assert.True(meal is { Use: "meal", Doing: true });

        RunUntil(world, clock, () => host.BodyTask?.StartedAtMs != meal.StartedAtMs, 5 * 60_000L); // a campainha: ele levanta para abrir
        long paused = world.CurrentDate.TotalMilliseconds;
        Assert.True(paused < meal.UntilMs, "a porta abriu antes de o prato acabar");
        Assert.Equal("inside", Visits.Of(world, lucia.Id.Value)?.Stage);

        var after = new List<(long, bool)>();
        long seen = meal.StartedAtMs, pot = Pot(household);
        RunUntil(world, clock, () =>
        {
            if (host.BodyTask is { Use: "meal", Doing: true } t && t.StartedAtMs != seen)
            {
                seen = t.StartedAtMs;
                after.Add((t.UntilMs - t.StartedAtMs, Pot(household) < pot));
            }

            pot = Pot(household);
            return false;
        }, 40 * 60_000L);
        return new Door(meal.UntilMs - paused, after);
    }

    private static readonly Lazy<Door> WithRule = new(() => AnswerMidDinner(rules: true));

    [Fact]
    [Trait("Speed", "Slow")]
    public void Whoever_answers_the_door_mid_dinner_goes_back_to_the_plate_with_what_was_left()
    {
        var d = WithRule.Value;
        Assert.True(d.After is [var back, ..] && back.Ms == d.LeftMs, $"o resto era {d.LeftMs / 1000} s; depois comeu {string.Join(", ", d.After.Select(a => $"{a.Ms / 1000} s"))}");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_plate_left_on_the_table_is_not_served_again_from_the_pantry()
    {
        var d = WithRule.Value;
        Assert.True(d.After.Count > 0 && d.After.All(a => !a.Served), $"refeições depois da porta: {string.Join(", ", d.After.Select(a => a.Served ? "da panela" : "o resto"))}");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Control_without_resumes_the_plate_is_lost_at_the_door()
    {
        var d = AnswerMidDinner(rules: false);
        Assert.False(d.After.Any(a => a.Ms == d.LeftMs && !a.Served), $"controle: sem resumes o resto não volta (depois da porta: {string.Join(", ", d.After.Select(a => $"{a.Ms / 1000} s {(a.Served ? "da panela" : "sem servir")}"))})");
    }

    [Fact]
    public void Resumes_on_a_use_with_nothing_in_hand_fails_the_load()
    {
        var root = SandboxFixtures.Parse();
        var objects = JsonNode.Parse(Catalog("home-life"))!["Objects"]!.AsArray();
        var tv = objects.First(o => o!["id"]!.ToString() == "tv")!.DeepClone();
        tv["uses"]![0]!["resumes"] = true; // ver TV não gasta nada: não há prato para voltar
        root["Objects"] = new JsonArray(tv);

        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());

        Assert.False(loaded.IsSuccess);
        Assert.Contains("resumes", loaded.Error);
    }
}
