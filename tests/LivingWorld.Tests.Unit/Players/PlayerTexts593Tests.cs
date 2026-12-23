using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#599/#593 (AD-402): o clique logo depois de sair pela porta leva o corpo ao alvo (o "ir até" espera o passo curto acabar, como o
/// andar), e o texto ao jogador concorda com o sexo da pessoa: pelas duas formas escritas (<c>Gendered.Pick</c>) onde o motor sabe quem é,
/// sem gênero no texto do catálogo que vale para qualquer um.</summary>
public class PlayerTexts593Tests
{
    private static (WorldState World, WorldClock Clock) Couple()
    {
        var root = SandboxFixtures.CoupleOnly(SandboxFixtures.Parse());
        root["Seed"] = 267;
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        return result.Value;
    }

    [Fact]
    public void Going_somewhere_right_after_stepping_out_of_the_door_waits_for_the_step_and_walks_instead_of_refusing()
    {
        var (world, clock) = Couple();
        world.UsePlayers(null);
        world.ClearOpeningPass();
        var service = new PlayerService(new AllEvents());
        Assert.True(service.SetTickDelta(world, "alan", 250).IsSuccess);
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        Assert.True(service.Incarnate(world, marina.Id, "alan", PossessionMode.Full).IsSuccess);
        LivingWorld.Simulation.Objects.CriticalNeeds.SetFreeWill(world, marina, false); // #372: o assunto é o passo da porta; sem carreiras no catálogo o corpo livre também se cuida sozinho (ia beber)
        var home = world.FindBuilding(world.Households.First().Dwelling!.Value)!;
        var door = PlayerGround.DoorOf(home)!.Value;
        int dx = door.Doorstep.X - door.Door.X, dy = door.Doorstep.Y - door.Door.Y;
        marina.MoveTo(door.Doorstep, 0);
        Assert.True(service.Move(world, "alan", -dx, -dy).IsSuccess); // entra pela porta
        for (int i = 0; i < 400 && world.CurrentDate.TotalMilliseconds < marina.StepReadyAtMs; i++) clock.Tick(world, 250);

        Assert.True(service.Move(world, "alan", dx, dy).IsSuccess); // "Sair": o passo da porta para a soleira
        Assert.True(marina.StepReadyAtMs > world.CurrentDate.TotalMilliseconds, "o passo da saída ainda corre (a corrida do clique)");
        var went = service.Go(world, "alan", null, null, rafael.Id.Value, null, "Rafael");

        Assert.True(went.IsSuccess, went.Error); // antes: "conflict: go: o corpo está ocupado"
        for (int i = 0; i < 4000 && marina.BodyTask is not null; i++) clock.Tick(world, 250);
        var a = PlayerGround.PoseOf(world, marina);
        var b = PlayerGround.PoseOf(world, rafael);
        Assert.InRange(Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)), 0, 2);
    }

    [Fact]
    public void A_body_in_a_long_task_is_still_refused_to_go()
    {
        var (world, _) = Couple();
        world.UsePlayers(null);
        world.ClearOpeningPass();
        var service = new PlayerService(new AllEvents());
        Assert.True(service.SetTickDelta(world, "alan", 250).IsSuccess);
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        Assert.True(service.Incarnate(world, marina.Id, "alan", PossessionMode.Full).IsSuccess);
        long now = world.CurrentDate.TotalMilliseconds;
        marina.Step(now + PlayerInteractions.LongTaskMs + 60_000, 0, now); // cortando na mata: a tarefa longa (#239)

        var went = service.Go(world, "alan", null, null, rafael.Id.Value, null, "Rafael");

        Assert.False(went.IsSuccess);
        Assert.Contains("ocupado", went.Error); // o corpo (masculino), não a pessoa
    }

    [Theory]
    [InlineData(Sex.Female, "não é filha dependente de")]
    [InlineData(Sex.Male, "não é filho dependente de")]
    public void The_abandon_refusal_names_the_child_in_his_or_her_sex(Sex sex, string expected)
    {
        var arm = Village(593);
        var parent = arm.World.Npcs.First(n => n.IsAlive);
        var other = arm.World.Npcs.First(n => n.IsAlive && n.Id != parent.Id && n.Sex == sex && !PlayerOrders.DependentChild(arm.World, parent, n));

        var refused = PlayerOrders.AbandonChild(arm.World, arm.Ctx, parent, other);

        Assert.False(refused.IsSuccess);
        Assert.Contains($"{other.Name} {expected} {parent.Name}", refused.Error);
    }

    /// <summary>O texto do catálogo vale para qualquer pessoa (quem recusa a visita, quem desmaia, o aviso da necessidade): nenhum adjetivo
    /// só no masculino sobre a pessoa. Antes: "{target} ainda está magoado", "Você está entediado", "Desmaiado".</summary>
    [Theory]
    [InlineData("social.json")]
    [InlineData("home-life.json")]
    public void The_catalog_texts_about_a_person_do_not_assume_a_man(string file)
    {
        var masculine = new Regex(@"\b(magoado|entediado|cansado|exausto|sozinho|apertado|disposto|mandado embora|Desmaiado|desacordado)\b");
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", file)))!;
        var found = new List<string>();
        Walk(root, "", found, masculine);
        Assert.Empty(found);
    }

    private static void Walk(JsonNode? node, string key, List<string> found, Regex masculine)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (k, v) in o)
                    if (!o.ContainsKey(k + "Female")) Walk(v, k, found, masculine); // a forma da mulher escrita ao lado vale (AD-385)
                break;
            case JsonArray a:
                foreach (var v in a) Walk(v, key, found, masculine);
                break;
            case JsonValue v when v.TryGetValue<string>(out var text) && key is not ("id" or "description" or "rare") && !key.StartsWith('_') && masculine.IsMatch(text):
                found.Add($"{key}: {text}");
                break;
        }
    }
}
