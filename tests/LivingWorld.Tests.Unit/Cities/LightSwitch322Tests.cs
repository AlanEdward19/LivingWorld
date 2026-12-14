using System.Text.Json.Nodes;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>AD-322 (main vermelha depois de #378 e #399): acender a luz ao escurecer é instantâneo (o uso acaba ao chegar ao interruptor), mas gastava o despertar inteiro: a pessoa ficava de pé
/// um <c>checkMin</c> (10 min) ao lado da TV antes de sentar de novo, e a noite se partia em sentadas (Marina, semente 275, dia 3: oito sentadas, uma delas partida pela luz às 20:05).
/// Com <c>AutoLight.goOnAfterSwitch</c> (dado) quem acende segue no mesmo despertar.</summary>
public class LightSwitch322Tests
{
    private const long DayMs = 24L * 3_600_000;

    /// <summary>A semente em que a Marina vê TV no escuro com o interruptor ao alcance (sem caminhar até ele): o gesto acontece dentro da própria decisão.</summary>
    private const ulong Seed = 280;

    /// <summary>#443 (AD-347, como o controle desde #297/#380): a semente 280 e as do controle; com a fome antes do cuidado a noite da 280 mudou e a Marina não vê TV no escuro em três dias (na 275 e na 11
    /// vê, às 21:05 do dia 0 e às 19:55 do dia 1). Mede-se nas sementes em que a pré-condição acontece (pelo menos uma), com o mesmo limite em cada uma.</summary>
    private static readonly ulong[] Seeds = [Seed, 275UL, 11UL];

    /// <summary>As sementes de <see cref="Seeds"/> em que a pré-condição acontece no mundo de <paramref name="edit"/>; nunca vazio.</summary>
    private static List<(bool Busy, bool LightOn)> Across(Action<JsonObject>? edit)
    {
        var found = Seeds.Select(seed => TryAfterTheSegment(edit, seed)).Where(r => r is not null).Select(r => r!.Value).ToList();
        Assert.NotEmpty(found);
        return found;
    }

    /// <summary>O mundo de antes (<c>AutoLight.goOnAfterSwitch</c> falso): o gesto da luz gasta o despertar. Para as medidas de outra coisa cujo controle foi achado nesse mundo.</summary>
    internal static JsonObject WithoutGoOn(JsonObject root)
    {
        var light = (root["AutoLight"] ?? JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["AutoLight"])!.DeepClone();
        light["goOnAfterSwitch"] = false;
        root["AutoLight"] = light;
        return root;
    }

    /// <summary>Anda o casal até a Marina estar vendo TV por vontade no escuro (com o programa ainda por meia hora), apaga as luzes da casa, tira-a do sofá (o fim do trecho) e anda um
    /// passo do laço (5 min): se ela já está de novo num uso e se a luz da casa ficou acesa; nulo se em três dias a Marina não sentou para ver TV no escuro (a pré-condição).</summary>
    private static (bool Busy, bool LightOn)? TryAfterTheSegment(Action<JsonObject>? edit, ulong seed)
    {
        var run = Couple(body: false, 18, seed, edit);
        var world = run.World;
        long stop = world.CurrentDate.TotalMilliseconds + 3 * DayMs;
        while (true)
        {
            run.Host.Cycle(run.Service);
            long now = world.CurrentDate.TotalMilliseconds;
            if (now >= stop) return null;
            if (HomeTending.IsDark(world) && run.Marina.BodyTask is { Use: "watch", Doing: true, Auto: true } && world.Careers?.SessionOf(run.Marina.Id.Value) is { } s && s.UntilMs - now >= 30 * 60_000L) break;
        }

        var home = HomeLife.HomeOf(world, run.Marina)!;
        int pieces = HomeFurniture.Of(home, world.ObjectCatalog!).Count;
        for (int i = 0; i < pieces; i++) world.SetLight(home.Id.Value, i, false);
        ObjectUsage.Stop(world, new TickContext(world, world.Rng, world.Scheduler), run.Marina); // o trecho acabou: o corpo livre decide no próximo instante
        run.Host.Cycle(run.Service);

        bool lit = false;
        for (int i = 0; i < pieces; i++) lit |= world.LightIsOn(home.Id.Value, i);
        return (run.Marina.BodyTask is not null, lit);
    }

    [Fact]
    public void Who_switches_the_light_on_at_dusk_sits_back_down_in_the_same_step()
    {
        var rule = Across(null);

        Assert.All(rule, r => Assert.True(r.LightOn, "no escuro, a Marina acende a luz"));
        Assert.All(rule, r => Assert.True(r.Busy, "acendeu a luz e ficou de pé o passo inteiro"));
    }

    [Fact]
    public void Control_without_go_on_after_switch_the_light_spends_the_wake_and_she_stands()
    {
        // #289: o controle no dado de antes de #289 (com as regras novas a agenda da semente 280 muda e, sem o dado da luz, a Marina não vê TV no escuro em três dias); a regra vale no de hoje (acima) e no de antes
        // #297 (#380: soma de sementes, como Layers361): depois da #416 a noite da semente 280 mudou e, no dado de antes, a Marina não vê TV no escuro em três dias; o controle se mede nas sementes
        // em que a pré-condição acontece (pelo menos uma), com o mesmo limite em cada uma
        // #443 (AD-347): o controle se mede no mundo de hoje (280 e 275; a 11 não vê TV no escuro) e, a mais, no de antes da #443 (as mesmas); no de antes de #289 sem o dado, a agenda da 11 mudou
        // (às 19:55 do dia 2 ela volta à TV: a luz já acesa pela casa antes da decisão), então lá fica só a regra
        var rule = Across(SmallRealisms289Tests.Before);
        Assert.All(rule, r => Assert.True(r.Busy, "no mundo de antes de #289 a regra também a faz seguir"));

        foreach (var control in new[] { Across(root => WithoutGoOn(root)), Across(root => { WithoutGoOn(root); EatBeforeCare443Tests.Pre443(root); }) })
        {
            Assert.All(control, r => Assert.True(r.LightOn, "o controle também acende a luz"));
            Assert.All(control, r => Assert.False(r.Busy, "sem o dado, o gesto gasta o despertar: de pé até o próximo checkMin (10 min)")); // é o dado que a faz seguir
        }
    }

    [Fact]
    public void The_loader_refuses_a_go_on_that_is_not_a_boolean()
    {
        var root = SandboxFixtures.Parse();
        var light = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["AutoLight"]!.DeepClone();
        light["goOnAfterSwitch"] = 1;
        root["AutoLight"] = light;

        var loaded = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString());

        Assert.False(loaded.IsSuccess);
        Assert.Contains("AutoLight.goOnAfterSwitch", loaded.Error);
    }
}
