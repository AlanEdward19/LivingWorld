using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Periods;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Snapshot;
using LivingWorld.Tests.Unit.Cities;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using LivingWorld.Tests.Unit.Packs;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1383: a regra completa do corpo (o choque e a corrida) vale em todo mundo novo, sem mudar quem não corre nem o mundo já salvo.</summary>
public class NewWorldBodyTests
{
    private static PlayerRules RulesOf(JsonObject root)
    {
        var read = PeriodDefinitionValidator.Validate(root.ToJsonString());
        Assert.True(read.IsSuccess, read.Error);
        return read.Value!.Rules.Player!;
    }

    public static TheoryData<string> Periods()
    {
        var found = new TheoryData<string>();
        foreach (var path in Directory.GetFiles(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods"), "*.json").Order(StringComparer.Ordinal)) found.Add(Path.GetFileName(path));
        return found;
    }

    [Theory]
    [MemberData(nameof(Periods))]
    public void Every_world_of_the_menu_is_born_with_the_whole_rule(string period)
    {
        var rules = RulesOf(JsonNode.Parse(PackFixtures.Read("periods", period))!.AsObject());
        Assert.NotNull(rules.Impact);
        Assert.Equal(FastBodyRules.NewWorld, rules.Fast);
    }

    [Fact]
    public void Every_pack_ends_with_the_whole_rule_and_keeps_its_own_numbers()
    {
        foreach (var folder in Directory.GetDirectories(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "packs")).Order(StringComparer.Ordinal))
        {
            string pack = Path.GetFileName(folder);
            var blocks = JsonNode.Parse(PackFixtures.Read("packs", pack, "pack.json"))!["blocks"]!;
            var root = SandboxFixtures.Parse();
            if (blocks["Players"] is { } players) root["Players"] = players.DeepClone();
            var rules = RulesOf(root);
            var own = blocks["Players"]?.Deserialize<PlayerRules>(ScenarioLoaderV2.PlayersJson);
            string Text<T>(T part) => $"{pack}: {JsonSerializer.Serialize(part, ScenarioLoaderV2.PlayersJson)}";
            Assert.Equal(Text(own?.Fast ?? FastBodyRules.NewWorld), Text(rules.Fast)); // campo a campo
            var impact = own?.Impact ?? new BodyImpactRules();
            Assert.Equal(Text(impact with { BlowMps = impact.BlowMps ?? 3.2, ElderFooting = impact.ElderFooting ?? 0.8 }), Text(rules.Impact));
        }
    }

    [Theory]
    [InlineData("""{ "Impact": null }""", false, false)]
    [InlineData("""{ "Fast": null }""", true, false)]
    [InlineData("""{ "WalkMetersPerSecond": 1.1 }""", true, true)]
    public void Writing_null_turns_it_off_and_leaving_it_out_does_not(string players, bool impact, bool fast)
    {
        var root = SandboxFixtures.Parse();
        root["Players"] = JsonNode.Parse(players);
        var rules = RulesOf(root);
        Assert.Equal((impact, fast), (rules.Impact is not null, rules.Fast is not null));
    }

    /// <summary><c>Rules.Player</c> vale por cima de <c>Players</c>: desliga o que quiser, e o padrão com nome não tira a regra de um mundo novo.</summary>
    [Theory]
    [InlineData(null, """{ "Impact": null }""", false, false)]
    [InlineData(null, """{ "Fast": null }""", true, false)]
    [InlineData(null, """{ "Preset": "Default" }""", true, true)]
    [InlineData(null, """{ "Impact": { "MomentumPerHarm": 6 } }""", true, true)]
    [InlineData("""{ "Impact": null }""", """{ "WalkMetersPerSecond": 1.1 }""", false, false)]
    [InlineData("""{ "Impact": null }""", """{ "Impact": { "MomentumPerHarm": 6 } }""", true, true)]
    public void The_rules_block_has_the_last_word(string? players, string player, bool impact, bool fast)
    {
        var root = SandboxFixtures.Parse();
        if (players is not null) root["Players"] = JsonNode.Parse(players);
        root["Rules"] = new JsonObject { ["Player"] = JsonNode.Parse(player) };
        var rules = RulesOf(root);
        Assert.Equal((impact, fast), (rules.Impact is not null, rules.Fast is not null));
        if (!impact) return;
        Assert.Equal((player.Contains("Momentum", StringComparison.Ordinal) ? 6 : new BodyImpactRules().MomentumPerHarm, 3.2, 0.8), (rules.Impact!.MomentumPerHarm, rules.Impact.BlowMps, rules.Impact.ElderFooting));
    }

    [Fact]
    public void A_world_saved_before_the_rule_opens_as_it_was()
    {
        var opened = OldSaves.Open(OldSaves.Sandbox); // gravado de verdade em 23/12, sem o bloco
        Assert.Null(opened.Players.Impact);
        Assert.Null(opened.Players.Fast);
        Assert.Equal(OldSaves.SandboxHash, OldSaves.HashBeforeConversion(opened));
    }

    [Fact]
    public void A_world_saved_with_the_old_block_keeps_its_numbers_and_its_hash()
    {
        var loaded = ScenarioLoaderV2.LoadWorld(SandboxFixtures.Parse().ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        world.UsePlayers(world.Players with { Impact = new BodyImpactRules(), Fast = null }); // o bloco como os pacotes o gravavam
        string saved = WorldSnapshot.Serialize(world);
        Assert.DoesNotContain(nameof(BodyImpactRules.BlowMps), saved, StringComparison.Ordinal);
        var opened = WorldSnapshot.Deserialize(saved);
        Assert.Equal(new BodyImpactRules(), opened.Players.Impact);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(opened));
    }

    // --- quem corre, no sandbox ---

    /// <summary>O sandbox como o jogador o cria, com um poder de correr dado a um morador, que ele encarna num campo aberto.</summary>
    private static PowerArena Sandbox(int mps)
    {
        var root = SandboxFixtures.CoupleOnly(SandboxFixtures.Parse());
        root["Extraordinary"] = JsonNode.Parse($$"""{ "Enabled": true, "Descriptors": [{{Power("corredor", $"\"movement.sprint:{mps}\"", mode: "Passive")}}] }""");
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        var sink = new PlayerAbsenceTests.AllEvents();
        var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
        var (hero, other) = (world.Npcs[0], world.Npcs[1]);
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, ctx, hero.Id, "corredor").IsSuccess);
        var a = new PowerArena
        {
            World = world,
            Clock = new WorldClock(loaded.Value.Clock.Systems, loaded.Value.Clock.MaxIterationsPerTick, sink),
            Sink = sink,
            Ctx = ctx,
            Service = new PlayerService(sink),
            Hero = hero,
            Other = other,
        };
        Assert.True(a.Service.Incarnate(world, hero.Id, "alan", PossessionMode.Full).IsSuccess);
        var o = Clearing(a, 26, 9);
        Place(world, hero, new CellCoord(o.X + 1, o.Y + 4));
        Place(world, other, new CellCoord(o.X + 1, o.Y));
        hero.SetHealth(100);
        a.Fast(Fine);
        hero.SetBuiltinNeedAtMs("hunger", 95, world.CurrentDate.TotalMilliseconds);
        return a;
    }

    private static void Aim(PowerArena a, double degrees) => a.Service.Walk(a.World, "alan", (int)Math.Round(1000 * Math.Cos(degrees * Math.PI / 180)),
        (int)Math.Round(1000 * Math.Sin(degrees * Math.PI / 180)), run: true);

    private static PowerArena Running(int mps = 24)
    {
        var a = Sandbox(mps);
        for (int i = 0; i < 8; i++) { Aim(a, 0); a.Fast(Fine); }
        Assert.True(HighSpeed.MpsOf(a.World, a.Hero) > a.World.Players.RunMaxMps * 1.5, $"{HighSpeed.MpsOf(a.World, a.Hero)} m/s");
        return a;
    }

    [Fact]
    public void A_runner_made_in_the_sandbox_brakes_with_distance()
    {
        var a = Running();
        double at = PlayerCombat.Where(a.World, a.Hero).X;
        a.Service.Walk(a.World, "alan", 0, 0);
        a.Fast(3000);
        Assert.InRange((PlayerCombat.Where(a.World, a.Hero).X - at) * a.World.Players.CellM, 0.5, 15);
    }

    [Fact]
    public void A_runner_made_in_the_sandbox_skids_in_the_curve_and_falls_if_he_insists()
    {
        var a = Running();
        Aim(a, 110);
        Assert.True(HighSpeed.SkidOf(a.World, a.Hero) > 0);
        Assert.False(Impacts.Down(a.World, a.Hero));
        Aim(a, 220);
        Assert.Equal(HighSpeed.Slipped, a.Hero.Combat?.Thrown?.Cause);
        var refused = a.Service.Act(a.World, "alan", ActionType.Eat);
        Assert.False(refused.IsSuccess);
        Assert.Contains("espere levantar", refused.Error); // o jogador lê por que o corpo não atende
    }

    [Fact]
    public void A_runner_made_in_the_sandbox_is_hurt_by_the_wall()
    {
        var a = Running();
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        Raise(a, new CellCoord(at.X + 3, at.Y - 2), 3, 5, 1);
        for (int i = 0; i < 20 && a.Hero is { IsAlive: true, Health: 100 }; i++) { Aim(a, 0); a.Fast(Fine); }
        a.Fast(2000);
        var end = PlayerGround.PoseOf(a.World, a.Hero);
        Assert.True(!a.Hero.IsAlive || a.Hero.Health < 100, $"de {at} a {end}, {HighSpeed.MpsOf(a.World, a.Hero)} m/s, corpo {a.Hero.Combat?.Thrown}");
    }

    [Fact]
    public void A_runner_made_in_the_sandbox_gets_hungry_and_slows_down()
    {
        var a = Running();
        double Hunger() => a.Hero.HungerNeed.ValueAtMs(a.World.CurrentDate.TotalMilliseconds);
        double before = Hunger(), full = HighSpeed.MpsOf(a.World, a.Hero);
        for (int i = 0; i < 6; i++) { Aim(a, 0); a.Fast(Fine); }
        Assert.True(Hunger() < before - 0.01, $"{before} {Hunger()}");
        a.Hero.SetBuiltinNeedAtMs("hunger", 10, a.World.CurrentDate.TotalMilliseconds);
        for (int i = 0; i < 4; i++) { Aim(a, 0); a.Fast(Fine); }
        double weak = HighSpeed.MpsOf(a.World, a.Hero), run = a.World.Players.RunMaxMps;
        Assert.True(weak - run < (full - run) * 0.5, $"{full} m/s saciado, {weak} m/s com fome");
    }

    // --- quem não corre ---

    /// <summary>Quantas de <paramref name="blows"/> brigas de um golpe só derrubam, com os dois corpos dados.</summary>
    private static (int Falls, int Thrown) Brawl(double weight, double muscle, double hitter = 30, bool elder = false, int blows = 400)
    {
        var a = Of(3, Power("nada"), "nada", 1, player: false, rules: r => r with { Impact = new BodyImpactRules().ForNewWorld() });
        a.World.UseCrime(a.World.CrimeRules! with { Violence = a.World.CrimeRules.Violence with { LethalChance = 0 } }, a.World.Crime);
        LifeStage Stage(Npc n) => a.World.LifeStageRules.LifeStageOf(n.AgeYears(a.World.CurrentDate));
        var struck = a.World.Npcs.First(n => n.IsAlive && Stage(n) == (elder ? LifeStage.Elder : LifeStage.Adult) && n.Id != a.Hero.Id && n.Reproduction?.Pregnancy is null);
        var from = a.Other.CurrentLocation;
        if (struck.Id != a.Other.Id) Place(a.World, a.Other, new CellCoord(1, 1));
        for (int i = 0; i < blows; i++)
        {
            a.Hero.SetBody(1.75, 70, hitter);
            struck.SetBody(1.75, weight, muscle);
            struck.SetHealth(100);
            Place(a.World, struck, from);
            Violence.Fight(a.World, a.Ctx, a.Hero, struck, "teste", a.Ctx.OneShot($"brawl-{i}"), defense: true);
        }
        var bodies = a.Sink.Events.Where(e => e.Kind == WorldEventKind.BodyThrown && e.Payload.StartsWith($"{struck.Id.Value}|", StringComparison.Ordinal)).ToList();
        Assert.All(bodies, e => Assert.Contains($"|{Impacts.Blow}|", e.Payload, StringComparison.Ordinal)); // a queda diz de onde veio
        return (bodies.Count(e => e.Payload.Contains("|caido|", StringComparison.Ordinal)), bodies.Count(e => e.Payload.Contains("|lancado|", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_common_blow_knocks_down_sometimes_by_the_bodies_and_never_lifts_anyone()
    {
        var equal = Brawl(70, 30);
        var light = Brawl(52, 20);
        var heavy = Brawl(100, 45);
        var old = Brawl(70, 30, elder: true);
        Assert.Equal(0, equal.Thrown + light.Thrown + heavy.Thrown + old.Thrown);
        Assert.InRange(equal.Falls, 0, 80); // entre iguais, no máximo um em cada cinco
        Assert.InRange(light.Falls, 80, 280); // o mais leve e mais fraco cai bastante, e não sempre
        Assert.Equal(0, heavy.Falls);
        Assert.True(old.Falls > equal.Falls, $"{old.Falls} {equal.Falls}");
    }

    [Theory]
    [InlineData(1.75, 70, 21, false)] // o vendaval que começa a ferir faz dar passos
    [InlineData(1.75, 70, 28, true)] // força 10: derruba
    [InlineData(1.75, 70, 45, true)] // furacão: derruba, e não faz voar
    [InlineData(1.1, 20, 30, true)]
    public void Only_a_really_strong_wind_knocks_people_down_and_it_does_not_make_them_fly(double height, double weight, double wind, bool falls)
    {
        var a = Of(3, Power("nada"), "nada", 1, player: false, rules: r => r with { Impact = new BodyImpactRules().ForNewWorld() });
        a.Other.SetBody(height, weight, weight * 0.43);
        a.Other.SetHealth(100);
        a.Fast(0);
        Impacts.Gust(a.World, a.Ctx, a.Other, wind);
        Assert.Equal(falls ? ThrownHow.Fall : ThrownHow.Step, a.Other.Combat?.Thrown?.How);
    }

    [Fact]
    public void In_a_world_saved_before_the_strong_wind_still_lifts_people()
    {
        var a = Of(3, Power("nada"), "nada", 1, player: false, rules: r => r with { Impact = new BodyImpactRules() }); // o bloco como os mundos salvos o têm
        a.Other.SetBody(1.75, 70, 30);
        a.Other.SetHealth(100);
        a.Fast(0);
        Impacts.Gust(a.World, a.Ctx, a.Other, 45); // no mundo novo, este vento só derruba
        Assert.Equal(ThrownHow.Throw, a.Other.Combat?.Thrown?.How);
    }

    /// <summary>O golpe comum em quem é mais frágil: ninguém sai do chão, seja quem for.</summary>
    [Theory]
    [InlineData("criança")]
    [InlineData("grávida")]
    [InlineData("com bebê")]
    [InlineData("de cama")]
    public void A_common_blow_never_lifts_the_frail(string who)
    {
        var a = Of(3, Power("nada"), "nada", 1, player: false, rules: r => r with { Impact = new BodyImpactRules().ForNewWorld() });
        a.World.UseCrime(a.World.CrimeRules! with { Violence = a.World.CrimeRules.Violence with { LethalChance = 0 } }, a.World.Crime);
        long hour = a.World.CurrentDate.TotalHours;
        var struck = who switch
        {
            "criança" => a.World.Npcs.First(n => n.IsAlive && n.AgeYears(a.World.CurrentDate) is >= 4 and <= 10),
            "grávida" => a.World.Npcs.First(n => n.IsAlive && n.Sex == Sex.Female && n.Id != a.Hero.Id && n.AgeYears(a.World.CurrentDate) is >= 18 and <= 40),
            _ => a.Other,
        };
        var from = a.Other.CurrentLocation;
        if (struck.Id != a.Other.Id) Place(a.World, a.Other, new CellCoord(1, 1));
        Place(a.World, struck, from);
        if (who == "de cama") a.World.AddInfection(new LivingWorld.Domain.Health.Infection(struck.Id, 1, hour + 500) { Symptomatic = true, Bedridden = true });
        var baby = who == "com bebê" ? ImpactTests.InArms(a) : null;
        for (int i = 0; i < 200; i++)
        {
            a.Hero.SetBody(1.75, 70, 30);
            if (who == "criança") struck.SetBody(1.15, 21, 8);
            else struck.SetBody(1.65, 60, 24);
            struck.SetHealth(100);
            if (who == "grávida") // a cada golpe: a briga pode custar a gravidez
                struck.SetReproduction(new ReproductiveState(Pregnancy: new PregnancyState(hour - 200 * 24, hour + 68 * 24, a.Hero.Id.Value, "F", 268, false)));
            struck.SetCombat(null);
            Place(a.World, struck, from);
            if (baby is not null) Place(a.World, baby, from);
            Violence.Fight(a.World, a.Ctx, a.Hero, struck, "teste", a.Ctx.OneShot($"frail-{i}"), defense: true);
            if (baby is null) continue;
            Assert.Equal((struck.CurrentLocation, (long?)struck.Id.Value), (baby.CurrentLocation, baby.CarriedBy));
        }
        // pelos eventos: fora do tempo fino, quem cai já está de pé quando o golpe volta
        int Times(string how) => a.Sink.Events.Count(e => e.Kind == WorldEventKind.BodyThrown && e.Payload.StartsWith($"{struck.Id.Value}|", StringComparison.Ordinal) && e.Payload.Contains($"|{how}|", StringComparison.Ordinal));
        int down = Times("caido"), lifted = Times("lancado");
        Assert.Equal(0, lifted);
        if (baby is not null) Assert.DoesNotContain(a.Sink.Events, e => e.Kind == WorldEventKind.BodyThrown && e.Payload.StartsWith($"{baby.Id.Value}|", StringComparison.Ordinal)); // vai com quem o leva
        if (who == "criança") Assert.True(down > 100, $"caiu {down} vezes em 200");
        else if (who != "de cama") Assert.True(down > 0, "o golpe não derrubou ninguém"); // deitado, o golpe fraco não o tira do lugar
    }

    /// <summary>Grávida, miúda e com a saúde abaixo de 40, ela se firma tão pouco que o golpe comum passa da velocidade de voar: só a regra do golpe comum a mantém no chão.</summary>
    [Fact]
    public void A_common_blow_floors_a_weak_pregnant_woman_and_never_lifts_her()
    {
        var a = Of(3, Power("nada"), "nada", 1, player: false, rules: r => r with { Impact = new BodyImpactRules().ForNewWorld() });
        a.Fast(0);
        long hour = a.World.CurrentDate.TotalHours;
        var she = a.World.Npcs.First(n => n.IsAlive && n.Sex == Sex.Female && n.Id != a.Hero.Id && n.AgeYears(a.World.CurrentDate) is >= 18 and <= 40);
        var from = a.Other.CurrentLocation;
        if (she.Id != a.Other.Id) Place(a.World, a.Other, new CellCoord(1, 1));
        Place(a.World, she, from);
        she.SetReproduction(new ReproductiveState(Pregnancy: new PregnancyState(hour - 200 * 24, hour + 68 * 24, a.Hero.Id.Value, "F", 268, false)));
        she.SetBody(1.55, 45, 16);
        she.SetHealth(39);
        she.SetCombat(null);
        Impacts.Struck(a.World, a.Ctx, a.Hero, she, 30, "teste", defended: false, bare: true);
        Assert.Equal(ThrownHow.Fall, she.Combat?.Thrown?.How);
    }

    /// <summary>O golpe que faz dar um passo atrás: quem está de pé anda, quem está de cama fica onde está.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_blow_worth_a_step_moves_who_stands_and_not_who_is_bedridden(bool bedridden)
    {
        var a = Of(3, Power("nada"), "nada", 1, player: false, rules: r => r with { Impact = new BodyImpactRules().ForNewWorld() });
        a.Fast(0);
        a.Other.SetBody(1.65, 60, 24);
        a.Other.SetHealth(100);
        a.Other.SetCombat(null);
        if (bedridden) a.World.AddInfection(new LivingWorld.Domain.Health.Infection(a.Other.Id, 1, a.World.CurrentDate.TotalHours + 500) { Symptomatic = true, Bedridden = true });
        Assert.NotEqual(ActionType.Sleep, a.Other.CurrentAction); // é a cama da doença que conta aqui, não o sono
        Impacts.Struck(a.World, a.Ctx, a.Hero, a.Other, 20, "teste", defended: false, bare: true);
        if (bedridden) Assert.Null(a.Other.Combat?.Thrown);
        else
        {
            Assert.Equal(ThrownHow.Step, a.Other.Combat?.Thrown?.How);
            Assert.NotEmpty(a.Other.Combat!.Thrown!.Legs);
        }
    }

    [Fact]
    public void Where_nobody_is_struck_the_world_is_the_same_with_and_without_the_rule()
    {
        string Lived(bool on)
        {
            var root = JsonNode.Parse(PackFixtures.Read("periods", "medieval.json"))!.AsObject();
            root["InitialPopulation"] = 30;
            root["Crime"] = JsonNode.Parse("""{ "Enabled": false }""");
            if (!on) root["Players"]!["Impact"] = null;
            var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
            Assert.True(loaded.IsSuccess, loaded.Error);
            var sink = new PlayerAbsenceTests.AllEvents();
            var world = loaded.Value.World;
            Assert.Equal(on, world.Players.Fast is not null);
            new WorldClock(loaded.Value.Clock.Systems, loaded.Value.Clock.MaxIterationsPerTick, sink).Run(world, 24 * 20);
            Assert.DoesNotContain(sink.Events, e => e.Kind == WorldEventKind.BodyThrown);
            world.UsePlayers(null); // compara o que foi vivido, não o bloco escrito
            return WorldSnapshot.CanonicalHash(world);
        }
        Assert.Equal(Lived(false), Lived(true));
    }
}
