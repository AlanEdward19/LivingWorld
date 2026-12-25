using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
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

        int on = 0;
        for (int i = 0; i < pieces; i++) if (world.LightIsOn(home.Id.Value, i)) on++;
        bool lit = on > 0;
        // #503: a pré-condição é o gesto ser só dela: um gesto acende uma luz. Mais de uma acesa no passo é outro também ao interruptor (semente 275, com a tarde nova do casal: Rafael arrumando a casa
        // acende a sala e o quarto antes da decisão dela, e ela volta à TV sem gesto a medir), como a luz já acesa pela casa na 11 do mundo de antes de #289
        if (on > 1) return null;
        // #498: o fim do trecho de TV que cai na hora da janta (semente 280, dia 2 às 19:00, no mundo com a marcenaria de #498) a leva à mesa, noutro cômodo: o gesto medido aqui (a luz da TV e
        // voltar a sentar) não acontece nesse passo; a pré-condição é a de voltar à sala (a regra sem semente está em Constructed_control_dark_room_nobody_else_awake_she_goes_back_only_with_the_data)
        if (run.Marina.BodyTask is { Use: { } next } && next != "watch") return null;
        return (run.Marina.BodyTask is not null, lit);
    }


    /// <summary>#484: as sementes do controle montado por construção. Nada depende de a semente fazer a Marina ver TV no escuro (a cena é posta à mão); a semente só sorteia o desejo dela na decisão (em
    /// duas das dezesseis testadas ela vai à TV sem acender a luz, e aí não há gesto a medir). Mede-se nas sementes em que ela acende a luz, com o mesmo limite em cada uma.</summary>
    private static readonly ulong[] ConstructedSeeds = [280, 11, 1, 2, 4, 5, 6, 7];

    /// <summary>#484: o controle montado por construção, no mundo de hoje: às 20 h (escuro) Rafael dorme na cama do quarto (ninguém mais acordado: quem acenderia a luz é só ela), a Marina está no sofá,
    /// sem turno, com tudo em dia menos a diversão (só a TV a chama), e o trecho de TV acaba com as luzes da casa apagadas por escolha (a luz do motor respeita a escolha e não as reacende: acesa depois, é
    /// dela). Anda um passo do laço (5 min). Devolve se ela já está de novo num uso, se a luz da casa ficou acesa e se Rafael seguiu dormindo (a pré-condição).</summary>
    private static (bool Busy, bool LightOn, bool RafaelAsleep) ByConstruction(Action<JsonObject>? edit, ulong seed)
    {
        var run = Couple(body: false, 20, seed, edit);
        var (world, marina, rafael) = (run.World, run.Marina, run.Rafael);
        run.Host.Cycle(run.Service); // 20:05: a passada horária da ocupação (que tira de casa quem está à toa) fica longe do passo medido
        var home = HomeLife.HomeOf(world, marina)!;
        var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
        long now = world.CurrentDate.TotalMilliseconds;
        Assert.True(HomeTending.IsDark(world), "às 20 h o sandbox já é escuro");

        var bed = pieces.First(p => p.Id == "bed").Spot!.Value;
        rafael.SetCurrentActionAtMs(ActionType.Sleep, now);
        rafael.SetSleep(60, now / WorldMillis.PerHour);
        Assert.True(InteriorEntry.TryEnter(world, rafael, home.Id, new FloorLevel(bed.Floor), bed.Cell).IsSuccess);

        int tv = pieces.ToList().FindIndex(p => p.Id == "tv");
        var sofa = ObjectUsage.Resolve(world, home.Id.Value, tv, "watch").Value!;
        Assert.True(InteriorEntry.TryEnter(world, marina, home.Id, new FloorLevel(sofa.Floor), new CellCoord(sofa.Cell.X - home.Position!.Value.X, sofa.Cell.Y - home.Position!.Value.Y)).IsSuccess);
        world.Careers!.RemoveJob(marina.Id.Value); // sem turno à noite: nada a tira de casa
        marina.SetCurrentActionAtMs(ActionType.Idle, now);
        foreach (var (id, need) in marina.ExtraNeeds!.ToList()) marina.SetExtraNeed(id, new LazyNeed(id == "fun" ? 25 : 100, now, need.DecayRatePerHour));
        foreach (var id in new[] { "hunger", "thirst", "sleep", "social" }) marina.SetBuiltinNeedAtMs(id, 100, now);
        for (int i = 0; i < pieces.Count; i++)
        {
            world.SetLight(home.Id.Value, i, false);
            world.HoldLight(home.Id.Value, i, now + 2 * WorldMillis.PerHour); // apagada por escolha: a luz automática do motor não a reacende
        }

        marina.SetBodyTask(new BodyTask(ObjectUsage.Action, now, now + 30 * 60_000L) { Use = "watch", Building = home.Id.Value, Piece = tv, Doing = true, Auto = true, LastMs = now });
        Assert.True(marina.BodyTask is { Use: "watch", Doing: true, Auto: true });
        ObjectUsage.Stop(world, new TickContext(world, world.Rng, world.Scheduler), marina); // o trecho acabou: o corpo livre decide no próximo instante
        run.Host.Cycle(run.Service);

        bool lit = false;
        for (int i = 0; i < pieces.Count; i++) lit |= world.LightIsOn(home.Id.Value, i);
        return (marina.BodyTask is not null, lit, rafael.CurrentAction == ActionType.Sleep);
    }

    /// <summary>As sementes de <see cref="ConstructedSeeds"/> em que a Marina acende a luz ela mesma no mundo de <paramref name="edit"/>; nunca vazio (e a maioria: a cena não depende da semente).</summary>
    private static List<(bool Busy, bool LightOn, bool RafaelAsleep)> Constructed(Action<JsonObject>? edit)
    {
        var all = ConstructedSeeds.Select(seed => ByConstruction(edit, seed)).ToList();
        Assert.All(all, r => Assert.True(r.RafaelAsleep, "Rafael dorme: não é ele quem acende a luz"));
        var switched = all.Where(r => r.LightOn).ToList();
        Assert.True(switched.Count >= ConstructedSeeds.Length / 2, $"a Marina acendeu a luz em {switched.Count} de {all.Count} sementes");
        return switched;
    }

    [Fact]
    public void Constructed_control_dark_room_nobody_else_awake_she_goes_back_only_with_the_data()
    {
        // #484: o controle de antes da #289 (sem o dado da luz) montado por construção no mundo de hoje (escuro, Marina no sofá, ninguém mais acordado no cômodo), com o mesmo limite (um passo de 5 min)
        var with = Constructed(null);
        Assert.All(with, r => Assert.True(r.Busy, "com o dado, ela acende a luz e segue no mesmo despertar (de volta à TV)"));

        var without = Constructed(root => WithoutGoOn(root));
        Assert.All(without, r => Assert.False(r.Busy, "sem o dado, o gesto gasta o despertar: de pé ao lado do interruptor até o próximo checkMin")); // é o dado que a faz seguir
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
        // #468: e no bairro antigo, o do achado: no de hoje a caminhada muda a noite dessas sementes; a regra de hoje, no bairro de hoje, é a do teste por construção acima
        var rule = Across(root => { SmallRealisms289Tests.Before(root); SmallMaps.OldNeighborhood(root); });
        Assert.All(rule, r => Assert.True(r.Busy, "no mundo de antes de #289 a regra também a faz seguir"));

        // #349: os dois controles de antes da comida de fora (com ela, na 275, a Marina decide outra coisa no mesmo passo); no de hoje o controle é o por construção, acima
        foreach (var control in new[] { Across(root => { SmallMaps.OldNeighborhood(root); SandboxFixtures.WithoutMealsOut349(root); WithoutGoOn(root); }), Across(root => { SmallMaps.OldNeighborhood(root); SandboxFixtures.WithoutMealsOut349(root); WithoutGoOn(root); EatBeforeCare443Tests.Pre443(root); }) })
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
