using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Catalog;

/// <summary>#1368: o corpo depende dos poderes que a pessoa tem, nunca de como chegou a eles; e tirar um não deixa resto.</summary>
public class PowerGiftSetsTests
{
    private const string Speed = "passo-do-poente", Flight = "voo-do-poente", Beam = "raio-de-quartzo";

    private static JsonObject Made(string id, string effect, string cost = "carrier.sleep:3", string extra = "") =>
        JsonNode.Parse($$"""{"Id":"{{id}}","Source":"x","Effects":["{{effect}}"],"Mode":"Active","Costs":["{{cost}}"],"Reliability":"Guaranteed"{{extra}}}""")!.AsObject();

    /// <summary>A energia, o reflexo e a proteção contra a batida.</summary>
    private static string BodyOf(WorldState world, Npc npc) => $"{string.Join(',', world.CarrierOf(npc.Id)!.PowerIds)}|{PowerEnergy.MaxMilli(world, world.CarrierOf(npc.Id)!)}|"
        + AttributeMechanic.ReactionSpeedMultiplier(world, npc);

    private static IEnumerable<string[]> Orders(string[] set) =>
        set.Length < 2 ? [set] : set.SelectMany(first => Orders([.. set.Where(p => p != first)]).Select(rest => (string[])[first, .. rest]));

    [Theory]
    [InlineData(Beam, Speed)]
    [InlineData("corpo-de-brasa", Speed)]
    [InlineData("mao-de-caco", Speed)]
    [InlineData("corpo-de-outro-sol", Speed, Beam)]
    [InlineData("corpo-de-brasa", "chuva-de-fagulhas", Speed)]
    public void The_same_powers_make_the_same_body_in_any_order_and_whoever_runs_survives_the_wall(params string[] set)
    {
        string start = WorldSnapshot.Serialize(new GiftVillage().World);
        string? first = null;
        foreach (var order in Orders(set))
        {
            var v = new GiftVillage(WorldSnapshot.Deserialize(start));
            foreach (string power in order) Assert.True(v.Give(power).IsSuccess, power);
            first ??= BodyOf(v.World, v.Hero);
            Assert.Equal(first, BodyOf(v.World, v.Hero));
            v.Hero.SetHealth(100);
            double left = 28 / Math.Max(1, AttributeMechanic.ReactionSpeedMultiplier(v.World, v.Hero));
            Impacts.Push(v.World, new TickContext(v.World, v.World.Rng, v.World.Scheduler), v.Hero, 1, 0, Impacts.MassKg(v.World, v.Hero) * left, HighSpeed.Crash, null, defended: false, shockMps: left);
            Assert.True(v.Hero.IsAlive, string.Join(" e depois ", order));

            foreach (string power in order.Where(p => p != Speed)) Assert.True(v.Service.TakePower(v.World, "local", v.Hero.Id, power).IsSuccess, power);
            var alone = new GiftVillage(WorldSnapshot.Deserialize(start));
            Assert.True(alone.Give(Speed).IsSuccess);
            Assert.Equal(BodyOf(alone.World, alone.Hero), BodyOf(v.World, v.Hero)); // e o que sobra é o de quem só ganhou a corrida
        }
    }

    /// <summary>#1435: chega-se com o domínio escolhido, cada poder com o seu, em qualquer ordem, e o replay repete a escolha.</summary>
    [Fact]
    public void Each_power_comes_with_the_mastery_that_was_chosen_for_it()
    {
        string LevelsWith(string origin, params (string Power, string? Level)[] gifts)
        {
            var v = new GiftVillage();
            foreach (var (power, level) in gifts)
                Assert.True(v.Service.GivePower(v.World, "local", v.Hero.Id, power, origin, GiftVillage.ParcelOf(power, v.World), level).IsSuccess);
            Assert.Equal(gifts.Select(g => g.Level), v.Service.Log.Records.Where(r => r.Kind == PlayerCommandKind.GivePower).Select(r => r.Mastery));
            return string.Join(" ", PowerMasteryView.For(v.World, v.Hero)!.Powers.OrderBy(p => p.Id, StringComparer.Ordinal).Select(p => $"{p.Id}={p.Level}"));
        }

        Assert.Equal($"{Beam}=descobriu", LevelsWith("acidente", (Beam, null)));
        Assert.Equal($"{Beam}=domina", LevelsWith("acidente", (Beam, "domina")));
        Assert.Equal($"{Beam}=descobriu", LevelsWith("nascenca", (Beam, "descobriu"))); // nasceu com ele e ainda não o controla
        string both = LevelsWith("acidente", (Beam, "descobriu"), (Flight, "mestre"));
        Assert.Contains($"{Beam}=descobriu", both);
        Assert.Contains($"{Flight}=mestre", both);
        Assert.Equal(both, LevelsWith("acidente", (Flight, "mestre"), (Beam, "descobriu")));
    }

    /// <summary>#1435: o poder que já era da pessoa ao chegar não entra de novo, e o nível que o jogador disse vale; sem dizer nada, fica como estava.</summary>
    [Theory]
    [InlineData("mestre", "mestre")]
    [InlineData("descobriu", "descobriu")]
    [InlineData(null, "controla")]
    public void A_power_already_theirs_takes_the_chosen_mastery_and_does_not_come_twice(string? chosen, string level)
    {
        var v = new GiftVillage();
        Assert.True(v.Give(Beam, "nascenca").IsSuccess);
        var before = v.World.CarrierOf(v.Hero.Id)!;
        v.Sink.Events.Clear();
        Assert.True(PowerGifts.Arrive(v.World, v.Context, v.Hero.Id, new CharacterPower(Beam, "nascenca", Mastery: chosen)).IsSuccess);
        Assert.Equal(before.PowerIds, v.World.CarrierOf(v.Hero.Id)!.PowerIds);
        Assert.DoesNotContain(v.Sink.Events, e => e.Kind == WorldEventKind.ExtraordinaryAcquired);
        Assert.Equal(level, PowerMasteryView.For(v.World, v.Hero)!.Powers.Single(p => p.Id == Beam).Level);
    }

    /// <summary>O nível que o catálogo diz para cada origem é o que o motor dá a quem não escolhe.</summary>
    [Theory]
    [InlineData("nascenca")]
    [InlineData("acidente")]
    public void The_start_told_for_an_origin_is_the_one_the_engine_gives(string origin)
    {
        var v = new GiftVillage();
        string told = PowerMastery.StartFor(v.World, PowerCatalogData.Embedded.Origin(origin)!.Born);
        Assert.True(v.Give(Beam, origin).IsSuccess);
        Assert.Equal(told, PowerMasteryView.For(v.World, v.Hero)!.Powers.Single(p => p.Id == Beam).Level);
    }

    [Fact]
    public void An_unknown_mastery_changes_nothing()
    {
        var v = new GiftVillage();
        var no = v.Service.GivePower(v.World, "local", v.Hero.Id, Beam, "acidente", GiftVillage.ParcelOf(Beam, v.World), "deus");
        Assert.False(no.IsSuccess);
        Assert.Contains("descobriu, controla, domina, mestre", no.Error);
        Assert.Null(v.World.CarrierOf(v.Hero.Id));
    }

    [Theory]
    [InlineData("corpo-de-brasa", "disparo-de-brasa")]
    [InlineData("corpo-de-outro-sol", "olhar-de-brasa")]
    public void Losing_the_source_of_the_energy_leaves_the_other_powers_working(string source, string other)
    {
        var v = new GiftVillage();
        Assert.True(v.Give(source).IsSuccess);
        Assert.True(v.Give(other).IsSuccess);
        Assert.True(v.Service.TakePower(v.World, "local", v.Hero.Id, source).IsSuccess);
        Assert.True(PowerEnergy.MaxMilli(v.World, v.World.CarrierOf(v.Hero.Id)!) >= 100_000);
        v.Clock.Run(v.World, 2);
        Assert.Null(PowerCommands.UseRefusal(v.World, new TickContext(v.World, v.World.Rng, v.World.Scheduler), v.Hero, other));
    }

    [Fact]
    public void A_power_dearer_than_the_usual_reserve_brings_a_larger_one()
    {
        var v = new GiftVillage();
        Assert.True(v.Service.GivePower(v.World, "local", v.Hero.Id, "caro", "treino", PowerParcel.Of(Made("caro", "npc.health:+5", "energy.spend:750"))).IsSuccess);
        v.Clock.Run(v.World, 2);
        Assert.Null(PowerCommands.UseRefusal(v.World, new TickContext(v.World, v.World.Rng, v.World.Scheduler), v.Hero, "caro"));
        Assert.True(v.Service.TakePower(v.World, "local", v.Hero.Id, "caro").IsSuccess);
        Assert.Null(v.World.CarrierOf(v.Hero.Id));
    }

    // --- recusa inteira ---

    [Fact]
    public void A_power_with_a_broken_look_is_refused_before_anyone_enters_the_world()
    {
        var v = new GiftVillage(0);
        var parcel = PowerParcel.Of(Made("torto", "npc.health:+5"));
        parcel["Presentation"] = JsonNode.Parse("""{"effects":[{"id":"x"}]}""");
        string before = WorldSnapshot.CanonicalHash(v.World);
        int people = v.World.Npcs.Count;
        Assert.False(v.Service.GivePower(v.World, "local", v.Hero.Id, "torto", "treino", parcel).IsSuccess);
        var spec = new CharacterSpec(v.World.ActiveCities().First().Id.Value, Seed: 3, Powers: [new("torto", "treino", parcel)]);
        Assert.False(CharacterBuilder.Resolve(v.World, "p", spec).IsSuccess);
        Assert.False(v.Service.Character(v.World, "p", spec).IsSuccess);
        Assert.Equal((people, before), (v.World.Npcs.Count, WorldSnapshot.CanonicalHash(v.World)));
    }

    [Theory]
    [InlineData("""[{"Id":7},{"Id":"bom","Source":"x","Effects":["npc.health:+5"],"Mode":"Active","Costs":["carrier.sleep:3"],"Reliability":"Guaranteed"}]""")]
    [InlineData("""[{"Id":"bom","Source":"x","Effects":["npc.health:+5"],"Mode":"Active","Costs":["carrier.sleep:3"],"Reliability":"Guaranteed"},{"Id":"bom","Source":"y","Effects":["npc.health:+9"],"Mode":"Active","Costs":[],"Reliability":"Guaranteed"}]""")]
    [InlineData("""[{"Id":"ruim","Source":5,"Effects":"nada","Mode":[],"Forms":[{"Id":3,"Powers":[1]}]},{"Id":"bom","Source":"x","Effects":["npc.health:+5"],"Mode":"Active","Costs":["carrier.sleep:3"],"Reliability":"Guaranteed"}]""")]
    public void A_bad_power_in_a_pack_does_not_take_the_others_down(string descriptors)
    {
        var world = new GiftVillage(0).World;
        var bad = new PowerSource("meu", "Meu pacote", new JsonObject { ["Extraordinary"] = new JsonObject { ["Descriptors"] = JsonNode.Parse(descriptors) } });
        var good = PowerCatalog.Build(world, GiftVillage.Packs.Value, []).Select(e => e.Id).ToList();
        var all = PowerCatalog.Build(world, [bad, .. GiftVillage.Packs.Value], [Made("7", "npc.health:+5"), JsonNode.Parse("""{"Id":7}""")!.AsObject()]).Select(e => e.Id).ToList();
        Assert.Empty(good.Except(all));
        Assert.Contains("bom", all);
        Assert.DoesNotContain("ruim", all);
    }

    // --- tirar no meio do uso ---

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Losing_the_power_of_the_form_leaves_the_form_first(bool other)
    {
        const string source = "jato-de-cinza", form = "cinza-viva";
        var v = new GiftVillage();
        Assert.True(v.Service.Incarnate(v.World, v.Hero.Id, "p", PossessionMode.Full).IsSuccess);
        Assert.True(v.Give(source).IsSuccess);
        if (other) Assert.True(v.Give(Beam).IsSuccess);
        PowerForms.Force(v.World, v.Context, v.Hero, form);
        Assert.Equal((form, 1.12), (v.World.CarrierOf(v.Hero.Id)!.Runtime!.FormId, v.World.CarrierOf(v.Hero.Id)!.Appearance!.ScaleMultiplier));
        Assert.True(v.Service.TakePower(v.World, "local", v.Hero.Id, source).IsSuccess);
        Assert.Contains(v.Sink.Events, e => e.Kind == WorldEventKind.PowerFormChanged && e.Payload.StartsWith($"{v.Hero.Id.Value}|{source}|{form}|", StringComparison.Ordinal) && !e.Payload.EndsWith("assumiu", StringComparison.Ordinal));
        var left = v.World.CarrierOf(v.Hero.Id);
        Assert.Equal(other, left is not null);
        if (other) Assert.Equal((null, 1.0), (left!.Runtime!.FormId, left.Appearance!.ScaleMultiplier));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Losing_the_flight_in_the_air_falls_by_the_rule_and_then_is_nobody_special(bool other)
    {
        var a = PowerArena.Of(3, PowerArena.Power("nada"), "nada");
        Assert.True(a.Service.TakePower(a.World, "local", a.Hero.Id, "nada").IsSuccess);
        foreach (string power in other ? new[] { Flight, Beam } : [Flight])
            Assert.True(a.Service.GivePower(a.World, "local", a.Hero.Id, power, "acidente", GiftVillage.ParcelOf(power, a.World)).IsSuccess);
        a.Fast(50);
        var up = a.Service.UsePower(a.World, "alan", Flight, null, null, null, 20);
        Assert.True(up is { IsSuccess: true, Value.Applied: true }, up.Error ?? up.Value!.Reason);
        a.Fast(5000);
        double top = PowerMobility.HeightM(a.World, a.Hero);
        Assert.InRange(top, 15, 25);
        Assert.True(a.Service.TakePower(a.World, "local", a.Hero.Id, Flight).IsSuccess);
        Assert.InRange(PowerMobility.HeightM(a.World, a.Hero), top - 1, top); // cai, não some de lá
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: reopened.Extraordinary), sink: new AllEvents());
        double last = top;
        for (int i = 0; i < 160; i++)
        {
            a.Fast(50);
            clock.Tick(reopened, 50);
            double now = PowerMobility.HeightM(a.World, a.Hero);
            Assert.True(now <= last, "nunca volta a subir");
            last = now;
        }
        Assert.Equal(0, last);
        Assert.Equal(other, a.World.CarrierOf(a.Hero.Id) is not null);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(reopened));
    }

    [Fact]
    public void An_npc_that_loses_the_speed_on_the_way_brakes_at_once()
    {
        var a = PowerArena.Of(3, PowerArena.Power("nada"), "nada", player: false, rules: r => r with { Impact = new BodyImpactRules(), Fast = new FastBodyRules { WeakHunger = 40, FaintHunger = 4, StopM = 12 } });
        Assert.True(a.Service.GivePower(a.World, "local", a.Hero.Id, Speed, "acidente", GiftVillage.ParcelOf(Speed, a.World)).IsSuccess);
        a.Fast(50);
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.Hero.SetCurrentActionAtMs(ActionType.Travel, now);
        a.Hero.SetTravelLeg(new CellCoord(at.X + 30, at.Y), now + 2500);
        Assert.True(HighSpeed.MpsOf(a.World, a.Hero) > 10);
        Assert.True(a.Service.TakePower(a.World, "local", a.Hero.Id, Speed).IsSuccess);
        a.Fast(50);
        Assert.Equal(HighSpeed.Brake, a.Hero.Combat?.Thrown?.Cause);
    }

    // --- quem viu, e o custo do relógio ---

    [Theory]
    [InlineData("nascenca", false)]
    [InlineData("acidente", true)]
    public void The_culture_only_reacts_to_a_power_that_somebody_saw_arrive(string origin, bool reacts)
    {
        var v = new GiftVillage();
        var watched = v.World.Npcs.First(n => n.IsAlive && PowerWitness.Watching(v.World, n).Count > 0);
        var parcel = PowerParcel.Of(Made("brilha", "npc.health:+5", extra: ",\"Manifestations\":[\"brilho\"]"));
        parcel["Extraordinary"]!["CulturalResponses"] = new JsonArray(new JsonObject { ["CultureId"] = watched.Culture.Id, ["Manifestation"] = "brilho", ["Response"] = "temor" });
        Assert.True(v.Service.GivePower(v.World, "local", watched.Id, "brilha", origin, parcel).IsSuccess);
        Assert.Equal(reacts, v.Sink.Events.Any(e => e.Kind == WorldEventKind.ExtraordinaryCulturalReaction));
    }

    [Fact]
    public void The_systems_of_powers_are_built_once_and_not_on_every_tick()
    {
        var v = new GiftVillage();
        Assert.True(v.Give(Beam).IsSuccess);
        v.Clock.Tick(v.World, 50);
        var systems = v.Clock.Systems.ToList();
        for (int i = 0; i < 5; i++) v.Clock.Tick(v.World, 50);
        Assert.Equal(systems.Count, v.Clock.Systems.Count);
        Assert.All(systems.Zip(v.Clock.Systems), pair => Assert.Same(pair.First, pair.Second));
        Assert.False(v.World.PowersArrived);
    }

    // --- o criador e o catálogo inteiro ---

    [Fact]
    public void The_record_replays_a_character_who_arrives_with_powers()
    {
        var v = new GiftVillage();
        string start = WorldSnapshot.Serialize(v.World);
        var spec = new CharacterSpec(v.World.ActiveCities().First().Id.Value, Seed: 3,
            Powers: [new(Beam, "treino", GiftVillage.ParcelOf(Beam, v.World)), new(Speed, "nascenca", GiftVillage.ParcelOf(Speed, v.World))]);
        Assert.True(v.Service.Character(v.World, "p", spec).IsSuccess);
        v.Clock.Run(v.World, 30);
        var records = v.Service.Log.Records.Select(r => JsonSerializer.Deserialize<PlayerCommandRecord>(JsonSerializer.Serialize(r))!).ToList();
        var replayed = PlayerReplay.Run(start, records, new WorldClock(ScenarioRunner.DefaultSystems(), sink: new AllEvents()), new AllEvents(), v.World.CurrentDate.TotalMilliseconds);
        Assert.Equal(WorldSnapshot.CanonicalHash(v.World), WorldSnapshot.CanonicalHash(replayed));
    }

    public static TheoryData<string> Everything => [.. GiftVillage.Packs.Value.SelectMany(p => (p.Blocks["Extraordinary"]?["Descriptors"] as JsonArray ?? []).Select(d => (string)d!["Id"]!))];

    /// <summary>Quem só ganhou este poder consegue mesmo usá-lo: o que se usa sai e cobra; o que age sozinho muda o corpo; a forma que não se aprende se assume.</summary>
    [Theory]
    [MemberData(nameof(Everything))]
    public void Each_power_works_for_who_was_given_only_that_one(string id)
    {
        bool Does(string effect) => GiftVillage.Packs.Value.SelectMany(p => p.Blocks["Extraordinary"]?["Descriptors"]?.AsArray() ?? []).Any(d => (string)d!["Id"]! == id
            && d["Effects"]!.AsArray().Any(e => ((string)e!).StartsWith(effect, StringComparison.Ordinal)));
        bool dark = Does("stealth.shadow"), high = Does("movement.glide"); // #1504: some quem está no escuro, plana quem está no alto
        var a = PowerArena.Of(3, PowerArena.Power("nada"), "nada", apart: 2,
            climate: dark ? LivingWorld.Domain.Climate.ClimateRules.Default with { Weather = LivingWorld.Domain.Climate.WeatherRules.Default } : null);
        var here = PlayerGround.PoseOf(a.World, a.Hero);
        PowerClimbTests.Raise(a, new CellCoord(here.X - 1, here.Y - 4), 3, 3, 3); // onde o fio se prende
        a.World.UseMultiverse(new LivingWorld.Domain.Multiverse.MultiverseRules());
        Assert.True(a.Service.TakePower(a.World, "local", a.Hero.Id, "nada").IsSuccess);
        Assert.True(a.Service.GivePower(a.World, "local", a.Hero.Id, id, "acidente", GiftVillage.ParcelOf(id, a.World)).IsSuccess);
        a.Hero.SetHealth(60);
        a.Fast(1000);
        var power = PowerEffects.Find(a.World, id)!;
        foreach (string effect in power.Effects)
            if (SprintMechanic.Sprint.TryParse(effect, out var sprint)) Assert.True(PowerMobility.SprintOf(a.World, a.Hero) is { Mps: var mps } && mps >= Math.Min(sprint.Mps, 20) * 0.9, effect);
        foreach (var form in power.Forms ?? [])
            if (form.Learn.Count == 0)
            {
                Assert.True(a.Service.Form(a.World, "alan", form.Id) is { IsSuccess: true }, $"{form.Id}: {a.Service.Form(a.World, "alan", form.Id).Error}");
                break;
            }
        if (power.Mode == "Passive") return;
        if (power.Effects.Any(e => e.StartsWith(SpellOpenMechanic.Key, StringComparison.Ordinal) || e.StartsWith(SpellMendMechanic.Key, StringComparison.Ordinal))) // #1371: porta trancada e parede machucada ao alcance
        {
            var house = a.World.Buildings.First(b => Doors.FrontOf(b) is not null && b.UnderWork is null);
            var front = Doors.FrontOf(house)!.Value;
            house.TakeDamage(300);
            a.World.SetDoor(new DoorMark { Building = house.Id.Value, Ax = front.A.X, Ay = front.A.Y, Bx = front.B.X, By = front.B.Y, State = Doors.Locked, Who = -1, Why = Doors.WhyNight }, Doors.Open);
            Players.PlayerControlTests.Place(a.World, a.Hero, PlayerGround.DoorOf(house)!.Value.Doorstep);
            here = PlayerGround.PoseOf(a.World, a.Hero);
        }
        if (power.Effects.Any(e => e.StartsWith("movement.climb", StringComparison.Ordinal))) // #1505: quem sobe pela parede precisa estar encostado nela
            Players.PlayerControlTests.Place(a.World, a.Hero, new CellCoord(here.X, here.Y - 1));
        if (power.Effects.Any(e => e.StartsWith(SpellEchoMechanic.Key, StringComparison.Ordinal))) // #1371: só responde a voz de quem a pessoa perdeu
            LivingWorld.Simulation.Cognition.PsycheMechanic.Remember(a.World, a.Hero, LivingWorld.Domain.Cognition.LifeEventKind.FriendDied, a.Other.Id.Value, a.World.CurrentDate.TotalHours, 80);
        bool jumps = power.Effects.Any(e => e.StartsWith("npc.teleport", StringComparison.Ordinal)); // #1505: aparece numa célula livre, não na que já ocupa
        if (dark)
        {
            a.World.UseWeather(new() { Day = 0, DaylightMinutes = 0 });
            Players.PlayerControlTests.Place(a.World, a.Hero, PowerMobilityTests.Crossing(a, unlit: true).Before);
            here = PlayerGround.PoseOf(a.World, a.Hero);
        }
        if (high)
        {
            Realtime.PowerStealth1504Tests.OnARoof(a);
            here = PlayerGround.PoseOf(a.World, a.Hero);
        }
        double before = a.Energy;
        bool atOther = power.Effects.Any(e => PowerCombat.Touches(e) || GrabMechanic.Grab.TryParse(e, out _) || e.StartsWith(SpellMoveMechanic.Key, StringComparison.Ordinal) || e.StartsWith(SpellDisarmMechanic.Key, StringComparison.Ordinal)
            || e.StartsWith(SpellCompelMechanic.Key, StringComparison.Ordinal) || e.StartsWith(SpellTormentMechanic.Key, StringComparison.Ordinal));
        bool moves = power.Effects.Any(e => e.StartsWith("movement.", StringComparison.Ordinal));
        var used = a.Service.UsePower(a.World, "alan", id, atOther ? a.Other.Id.Value : null, atOther ? null : jumps ? here.X + 3 : high ? here.X - 2 : here.X, atOther ? null : moves && !high ? here.Y - 2 : here.Y, moves ? 8 : null);
        if (power.Effects.Any(e => e.StartsWith(SpellDisarmMechanic.Key, StringComparison.Ordinal))) // #1371: de mãos vazias não há o que tirar; o desarme de fato é de PowerStudyTests
        {
            Assert.Contains("não tem na mão", used.Error ?? used.Value!.Reason);
            return;
        }
        Assert.True(used.IsSuccess, used.Error);
        Assert.True(used.Value!.Applied, used.Value.Reason);
        if (power.Costs.Any(c => c.StartsWith("energy.spend", StringComparison.Ordinal))) Assert.True(a.Energy < before, "não cobrou");
    }
}
