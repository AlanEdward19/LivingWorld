using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Extraordinary.Inheritance;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using LivingWorld.Tests.Unit.Packs;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Catalog;

/// <summary>#1368: dar um poder do catálogo a qualquer pessoa, num mundo que nasceu sem nenhum.</summary>
public class PowerGiftsTests
{
    private const string Speed = "passo-do-poente", Flight = "voo-do-poente", Beam = "raio-de-quartzo", Heritable = "lume-do-farol";

    // --- o catálogo ---

    [Fact]
    public void The_catalog_lists_every_power_of_every_pack_once_with_name_effects_and_origins()
    {
        var world = new GiftVillage(0).World;
        Assert.False(world.Extraordinary.Enabled);
        var entries = GiftVillage.Catalog(world);
        var declared = GiftVillage.Packs.Value.SelectMany(p => (p.Blocks["Extraordinary"]?["Descriptors"] as JsonArray ?? []).Select(d => (string)d!["Id"]!)).ToList();
        Assert.Equal(declared.Order(StringComparer.Ordinal), entries.Select(e => e.Id).Order(StringComparer.Ordinal));
        Assert.All(entries, e =>
        {
            Assert.NotNull(PowerCatalogData.Embedded.Label(e.Id));
            Assert.NotEmpty(e.Does);
            Assert.All(e.Origins, o => Assert.NotNull(PowerCatalogData.Embedded.Origin(o)));
            Assert.DoesNotContain(e.Does.Concat(e.Costs), line => line.Contains(':') || line.Contains('{'));
        });
        Assert.Contains("caco do poente (pedra)", entries.Single(e => e.Id == Speed).WeakTo);
    }

    [Fact]
    public void Every_shipped_power_has_a_type_and_an_icon_and_is_found_by_the_everyday_word()
    {
        var data = PowerCatalogData.Embedded;
        var entries = GiftVillage.Catalog(ScenarioLoaderV2.LoadWorld(DefaultPeriodSeeder.PayloadFor("vila-pequena")).Value.World);
        Assert.All(data.Sorts, s => Assert.Contains(data.Types, t => t.Id == s.Type));
        Assert.All(entries, e => Assert.True(e.Type != PowerCatalogData.NoType && e.Icon.Length > 0, $"{e.Id}: sem tipo"));
        Assert.Contains(data.Types, t => t.Id == PowerCatalogData.NoType);
        string TypeOf(string id) => entries.Single(e => e.Id == id).Type;
        Assert.Equal(
            ["movimento", "movimento", "ataque", "defesa", "cura", "sentidos", "formas", "tempo", "corpo"],
            new[] { Speed, Flight, Beam, "guarda-de-longe", "seiva", "arrepio", "relogio-das-doze-vidas", "fio-das-horas", "mao-de-mestre" }.Select(TypeOf));
        Assert.Contains(entries, e => e.Id == Speed && e.Find.Contains("correr"));
        Assert.Contains(entries, e => e.Id == Flight && e.Find.Contains("voar"));
        Assert.DoesNotContain(entries, e => e.Id == Beam && e.Find.Contains("voar"));
    }

    [Fact]
    public void Every_shipped_power_tells_its_deciding_numbers_and_the_ones_that_do_almost_the_same_point_to_one()
    {
        var entries = GiftVillage.Catalog(new GiftVillage(0).World);
        Assert.All(entries, e =>
        {
            Assert.NotEmpty(e.Facts);
            Assert.All(e.Facts, f => Assert.False(f.Label.Length == 0 || f.Value.Length == 0 || f.Value.IndexOfAny(['{', '}', ':']) >= 0, $"{e.Id}: {f}"));
            Assert.InRange(e.Description.Length, 20, 140);
        });
        var offered = entries.Where(e => e.SameAs == "").ToList();
        Assert.All(entries.Where(e => e.SameAs != ""), e => Assert.Contains(offered, o => o.Id == e.SameAs)); // aponta para um que se oferece
        Assert.Equal(offered.Count, offered.Select(e => e.Name).Distinct().Count());
    }

    /// <summary>#1435: os números da tela saem da definição do poder, não de um texto à parte.</summary>
    [Fact]
    public void The_numbers_of_a_power_follow_its_definition()
    {
        PowerFact[] Of(string effects, string more = "") => [.. GiftVillage.Catalog(new GiftVillage(0).World, JsonNode.Parse(
            $$"""{"Id":"feito","Source":"x","Effects":[{{effects}}],"Mode":"Active","Costs":["energy.spend:9"],"Reliability":"Guaranteed"{{more}}}""")!.AsObject())
            .Single(e => e.Id == "feito").Facts];
        Assert.Equal([new("Dano", "17"), new("Alcance", "33 m"), new("Pode repetir em", "1,5 s")],
            Of("\"combat.projectile:calor:20:33:17\"", ",\"Cast\":{\"EffectId\":null,\"WindupMs\":200,\"DurationMs\":300,\"CooldownMs\":1500}"));
        Assert.Equal([new("Alcance", "12 m"), new("Prende por", "2,5 s")], Of("\"combat.grab:12:2500\""));
        Assert.Equal("Efeito", Assert.Single(Of("\"npc.teleport:10\"")).Label); // sem rótulo próprio, a frase dele
    }

    [Theory]
    [InlineData("Costs[energy.spend]: insuficiente", "movement.ascend:40:12:3", "Costs[energy.spend]: energia insuficiente para voar")]
    [InlineData("Costs[energy.spend]: insuficiente", "", "Costs[energy.spend]: energia insuficiente para mudar de forma")]
    [InlineData("Costs[carrier.sleep]: insuficiente", "npc.health:+8", "Costs[carrier.sleep]: descanso insuficiente para curar")]
    [InlineData("Costs[outra]: insuficiente", "attribute.fertility:2", "Costs[outra]: reserva insuficiente para usar este poder")]
    [InlineData("longe demais", "movement.ascend:40:12:3", "longe demais")]
    public void A_refusal_for_lack_says_what_is_missing_and_for_what(string refusal, string effect, string said) =>
        Assert.Equal(said, PowerCatalogData.Embedded.Explain(refusal, effect == "" ? [] : [effect]));

    [Theory]
    [InlineData("attribute.fertility:2", PowerCatalogData.NoType)] // nenhum tipo o conhece
    [InlineData("npc.health:+5", "cura")]
    [InlineData("npc.health:-5", "ataque")]
    public void The_type_comes_from_the_effect_of_any_power_the_player_makes(string effect, string type)
    {
        var made = JsonNode.Parse($$"""{"Id":"estranho","Source":"x","Effects":["{{effect}}"],"Mode":"Active","Costs":["carrier.sleep:3"],"Reliability":"Guaranteed"}""")!.AsObject();
        Assert.Equal(type, GiftVillage.Catalog(new GiftVillage(0).World, made).Single(e => e.Id == "estranho").Type);
    }

    [Fact]
    public void Every_power_of_the_shipped_packs_can_be_cut_out_of_them()
    {
        foreach (var pack in GiftVillage.Packs.Value)
            foreach (var power in pack.Blocks["Extraordinary"]?["Descriptors"] as JsonArray ?? [])
                Assert.Null(PowerParcel.Read(PowerParcel.Cut(pack.Blocks, (string)power!["Id"]!, PowerCatalogData.Embedded.NearTownCells)!).Error);
    }

    [Fact]
    public void Every_name_in_the_data_belongs_to_a_power_that_exists()
    {
        var menu = ScenarioLoaderV2.LoadWorld(DefaultPeriodSeeder.PayloadFor("vila-pequena")).Value.World; // com o bloco de poderes que o menu dá a todo mundo novo
        var known = GiftVillage.Catalog(menu).Select(e => e.Id).ToHashSet();
        Assert.Empty(PowerCatalogData.Embedded.Powers.Select(p => p.Id).Except(known));
    }

    [Fact]
    public void A_power_the_player_made_joins_the_catalog_and_can_be_given()
    {
        var v = new GiftVillage();
        var made = JsonNode.Parse("""{"Id":"Mão morna","Source":"dom","Effects":["npc.health:+5"],"Mode":"Active","Costs":["carrier.sleep:3"],"Reliability":"Guaranteed"}""")!.AsObject();
        var entry = GiftVillage.Catalog(v.World, made).Single(e => e.Id == "Mão morna");
        Assert.Equal((PowerCatalog.Own, "Mão morna"), (entry.Kind, entry.Name));
        Assert.True(v.Service.GivePower(v.World, "local", v.Hero.Id, entry.Id, "treino", entry.Parcel).IsSuccess);
        Assert.Contains("Mão morna", v.World.CarrierOf(v.Hero.Id)!.PowerIds);
    }

    [Fact]
    public void Reading_the_catalog_does_not_change_the_world()
    {
        var world = new GiftVillage().World;
        string before = WorldSnapshot.CanonicalHash(world);
        foreach (var entry in GiftVillage.Catalog(world)) Assert.Null(PowerGifts.Problem(world, entry.Id, entry.Origins[0], entry.Parcel));
        Assert.Equal(before, WorldSnapshot.CanonicalHash(world));
        Assert.Same(ExtraordinaryScenarioData.Disabled.Descriptors, ExtraordinaryScenarioData.Disabled.Descriptors);
        Assert.Empty(ExtraordinaryScenarioData.Disabled.Descriptors);
    }

    // --- dar ---

    [Fact]
    public void Every_power_of_the_catalog_enters_a_world_that_had_none_and_the_world_goes_on()
    {
        var v = new GiftVillage();
        foreach (var entry in GiftVillage.Catalog(v.World))
        {
            var given = v.Service.GivePower(v.World, "local", v.Hero.Id, entry.Id, entry.Origins[0], entry.Parcel);
            Assert.True(given.IsSuccess, $"{entry.Id}: {given.Error}");
        }
        Assert.False(ExtraordinaryScenarioData.Disabled.Enabled);
        Assert.Empty(ExtraordinaryScenarioData.Disabled.Descriptors);
        v.Clock.Run(v.World, 48);
        Assert.Contains(v.Clock.Systems, s => s.Name == PowerRealtimeSystem.SystemName);
    }

    [Fact]
    public void Speed_flight_and_beam_work_in_the_hands_of_the_player_right_after_the_gift()
    {
        var v = new GiftVillage();
        Assert.True(v.Service.Incarnate(v.World, v.Hero.Id, "p", PossessionMode.Full).IsSuccess);
        foreach (string power in new[] { Speed, Flight, Beam }) Assert.True(v.Give(power).IsSuccess, power);
        v.Clock.Tick(v.World, 50);

        Assert.True(PowerMobility.SprintOf(v.World, v.Hero) is { Mps: >= 200 });
        var view = v.Service.Powers(v.World, "p")!;
        Assert.True(view.EnergyMax >= 100, $"{view.EnergyMax}");
        var up = v.Service.UsePower(v.World, "p", Flight, null, null, null, null);
        Assert.True(up.IsSuccess, up.Error);
        var at = v.Hero.CurrentLocation;
        for (int i = 0; i < 60; i++) v.Clock.Tick(v.World, 50);
        var shot = v.Service.UsePower(v.World, "p", Beam, null, at.X + 6, at.Y, null);
        Assert.True(shot.IsSuccess, shot.Error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_npc_answers_a_blow_with_the_power_it_was_given_by_its_own_mind(bool given)
    {
        var a = PowerArena.Of(3, PowerArena.Power("nada"), "nada", apart: 1);
        if (given) Assert.True(a.Service.GivePower(a.World, "local", a.Other.Id, Beam, "acidente", GiftVillage.ParcelOf(Beam, a.World)).IsSuccess);
        a.Other.RewritePersonality(Personality.Create(90, 40, 50, 60, 60, 90, 80, 90, 80, 0).Value!);
        foreach (var npc in a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id)) npc.SetCurrentActionAtMs(ActionType.Sleep, a.World.CurrentDate.TotalMilliseconds);
        a.Fast(0);
        a.Sink.Events.Clear();
        PlayerCombat.ScheduleRetaliation(a.World, a.Other, a.Hero, a.World.CurrentDate.TotalMilliseconds);
        a.Fast(1500);
        Assert.Equal(given, a.Sink.Events.Any(e => e.Kind == WorldEventKind.ExtraordinaryUseAttempted
            && e.Payload.StartsWith($"{a.Other.Id.Value}|", StringComparison.Ordinal) && e.Payload.Contains($"|{Beam}|", StringComparison.Ordinal)));
    }

    /// <summary>No pacote quem protege quem corre é outro poder: quem ganha só a corrida não pode morrer na primeira parede.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_was_given_speed_survives_a_wall_at_cruise_pace(bool given)
    {
        var v = new GiftVillage();
        if (given) Assert.True(v.Give(Speed).IsSuccess);
        v.Hero.SetHealth(100);
        var ctx = new TickContext(v.World, v.World.Rng, v.World.Scheduler);
        double left = 28 / Math.Max(1, AttributeMechanic.ReactionSpeedMultiplier(v.World, v.Hero)); // a conta de HighSpeed.Hit, com o choque inteiro na parede
        Impacts.Push(v.World, ctx, v.Hero, 1, 0, Impacts.MassKg(v.World, v.Hero) * left, HighSpeed.Crash, null, defended: false, shockMps: left);
        Assert.Equal(given, v.Hero.IsAlive);
        if (given) Assert.True(v.Hero.Health < 100, "a parede ainda dói");
    }

    [Fact]
    public void Nobody_else_gains_a_power_or_the_gene_of_one()
    {
        var v = new GiftVillage();
        Assert.True(v.Give(Heritable, "nascenca").IsSuccess);
        Assert.True(v.Give(Speed).IsSuccess);
        Assert.Equal(v.Hero.Id, Assert.Single(v.World.ExtraordinaryCarriers).CarrierId);
        Assert.All(v.World.Npcs.Where(n => n.Id != v.Hero.Id), n => Assert.Equal(0UL, PowerGenome.Of(v.World, n)));
        v.Clock.Run(v.World, 24 * 60);
        Assert.Equal(v.Hero.Id, Assert.Single(v.World.ExtraordinaryCarriers).CarrierId);
    }

    /// <summary>Só passa aos filhos o poder que declara genética, e só em quem nasceu com ele.</summary>
    [Theory]
    [InlineData(Heritable, "nascenca", true)]
    [InlineData(Heritable, "treino", false)]
    [InlineData(Speed, "nascenca", false)]
    public void The_gene_only_comes_with_a_heritable_power_from_birth(string power, string origin, bool gene)
    {
        var v = new GiftVillage(0);
        Assert.True(v.Give(power, origin).IsSuccess);
        Assert.Equal(gene, PowerGeneticsMechanic.HasAffectedGenotype(v.World, v.Hero, PowerGenome.Find(v.World, power)!));
    }

    [Fact]
    public void A_world_that_already_has_powers_keeps_its_own_definition_and_its_own_genes()
    {
        var loaded = PackFixtures.World(DefaultPeriodSeeder.PayloadFor("vila-pequena"), HeroPacksTests.Read("brasa-interior"));
        var world = loaded.World;
        var before = world.Npcs.ToDictionary(n => n.Id, n => PowerGenome.Of(world, n));
        var had = world.Extraordinary.Descriptors.ToList();
        var hero = world.Npcs.First(n => n.IsAlive && world.CarrierOf(n.Id) is null);
        Assert.True(new PlayerService(new AllEvents()).GivePower(world, "local", hero.Id, Beam, "objeto", GiftVillage.ParcelOf(Beam, world)).IsSuccess);
        Assert.Equal(had, world.Extraordinary.Descriptors.Take(had.Count));
        Assert.All(world.Npcs, n => Assert.Equal(before[n.Id], PowerGenome.Of(world, n)));
        Assert.NotNull(world.Presentation!.Effect("quartzo-raio"));
        Assert.NotNull(world.Presentation.Effect("brasa-disparo"));
    }

    [Theory]
    [InlineData("nao-existe", "acidente")]
    [InlineData(Speed, "sorte")]
    public void A_refused_gift_changes_nothing(string power, string origin)
    {
        var v = new GiftVillage(0);
        string before = WorldSnapshot.CanonicalHash(v.World);
        Assert.False(v.Service.GivePower(v.World, "local", v.Hero.Id, power, origin, GiftVillage.Catalog(v.World).FirstOrDefault(e => e.Id == power)?.Parcel).IsSuccess);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(v.World));
        Assert.Empty(v.Service.Log.Records);
    }

    [Fact]
    public void The_same_power_is_not_given_twice()
    {
        var v = new GiftVillage(0);
        Assert.True(v.Give(Beam).IsSuccess);
        string once = WorldSnapshot.CanonicalHash(v.World);
        Assert.False(v.Give(Beam).IsSuccess);
        Assert.Equal(once, WorldSnapshot.CanonicalHash(v.World));
    }

    // --- o fato na vida ---

    [Fact]
    public void Who_is_near_and_awake_sees_an_accident_and_nobody_sees_a_birth()
    {
        var v = new GiftVillage();
        var watched = v.World.Npcs.Where(n => n.IsAlive).Select(n => (Npc: n, Saw: PowerWitness.Watching(v.World, n))).First(x => x.Saw.Count > 0);
        var ids = watched.Saw.Select(n => n.Id.Value).ToList();
        bool Knows(long id, long about) => v.World.FindNpc(new NpcId(id))!.Psyche?.Memories.Any(m => m.Kind == LifeEventKind.SawPower && m.Other == about) == true;

        Assert.True(v.Give(Beam, "nascenca", watched.Npc).IsSuccess);
        Assert.DoesNotContain(v.World.Npcs, n => Knows(n.Id.Value, watched.Npc.Id.Value));

        Assert.True(v.Give(Flight, "acidente", watched.Npc).IsSuccess);
        Assert.Equal(ids, v.World.Npcs.Where(n => Knows(n.Id.Value, watched.Npc.Id.Value)).Select(n => n.Id.Value).Order());
        var fact = v.Sink.Events.Last(e => e.Kind == WorldEventKind.ExtraordinaryAcquired && e.Payload.Contains(Flight));
        Assert.Equal($"{watched.Npc.Id.Value}|{Flight}|acidente|{string.Join(',', ids)}", fact.Payload);
        Assert.Contains(watched.Npc.Psyche!.Memories, m => m.Kind == LifeEventKind.GainedPower && m.Other == watched.Npc.Id.Value);
    }

    [Fact]
    public void Taking_the_power_away_takes_the_reserve_that_came_with_it_and_is_remembered()
    {
        var v = new GiftVillage();
        Assert.True(v.Give(Beam).IsSuccess);
        Assert.True(v.Give(Flight).IsSuccess);
        Assert.Equal(3, v.World.CarrierOf(v.Hero.Id)!.PowerIds.Count); // os dois e uma reserva só
        Assert.True(v.Service.TakePower(v.World, "local", v.Hero.Id, Beam).IsSuccess);
        Assert.Equal(2, v.World.CarrierOf(v.Hero.Id)!.PowerIds.Count); // o voo ainda precisa dela
        Assert.True(v.Service.TakePower(v.World, "local", v.Hero.Id, Flight).IsSuccess);
        Assert.Null(v.World.CarrierOf(v.Hero.Id));
        Assert.Contains(v.Hero.Psyche!.Memories, m => m.Kind == LifeEventKind.LostPower);
        Assert.False(v.Service.TakePower(v.World, "local", v.Hero.Id, Flight).IsSuccess);
    }

    // --- determinismo ---

    [Fact]
    public void The_saved_world_reopens_with_the_power_and_lives_the_same_days()
    {
        var v = new GiftVillage();
        foreach (string power in new[] { Speed, Flight, Beam }) Assert.True(v.Give(power).IsSuccess);
        var opened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(v.World));
        Assert.Equal(WorldSnapshot.CanonicalHash(v.World), WorldSnapshot.CanonicalHash(opened));
        Assert.NotNull(opened.Presentation!.Effect("quartzo-raio"));
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: opened.Extraordinary), sink: new AllEvents());
        Assert.Equal(new WorldClock(ScenarioRunner.DefaultSystems()).Systems.Count + 8, clock.Systems.Count);
        v.Clock.Run(v.World, 72);
        clock.Run(opened, 72);
        Assert.Equal(v.Clock.Systems.Select(s => s.Name), clock.Systems.Select(s => s.Name)); // os mesmos sistemas, na mesma ordem
        Assert.Equal(WorldSnapshot.CanonicalHash(v.World), WorldSnapshot.CanonicalHash(opened));
    }

    [Fact]
    public void The_record_replays_the_gift_without_the_packs()
    {
        var v = new GiftVillage();
        string start = WorldSnapshot.Serialize(v.World);
        Assert.True(v.Give(Beam).IsSuccess);
        v.Clock.Run(v.World, 30);
        Assert.True(v.Service.TakePower(v.World, "local", v.Hero.Id, Beam).IsSuccess);
        Assert.True(v.Give(Speed, "objeto").IsSuccess);
        v.Clock.Run(v.World, 30);
        var records = v.Service.Log.Records.Select(r => JsonSerializer.Deserialize<PlayerCommandRecord>(JsonSerializer.Serialize(r))!).ToList(); // como no arquivo
        var replayed = PlayerReplay.Run(start, records, new WorldClock(ScenarioRunner.DefaultSystems(), sink: new AllEvents()), new AllEvents(), v.World.CurrentDate.TotalMilliseconds);
        Assert.Equal(WorldSnapshot.CanonicalHash(v.World), WorldSnapshot.CanonicalHash(replayed));
    }

    // --- o criador de personagem ---

    [Fact]
    public void A_character_enters_already_able_to_use_what_was_chosen()
    {
        var v = new GiftVillage();
        var city = v.World.ActiveCities().First();
        var spec = new CharacterSpec(city.Id.Value, Seed: 3, Powers: [new(Flight, "nascenca", GiftVillage.ParcelOf(Flight, v.World)), new(Beam, "treino", GiftVillage.ParcelOf(Beam, v.World))]);
        string before = WorldSnapshot.CanonicalHash(v.World);
        Assert.True(CharacterBuilder.Resolve(v.World, "p", spec).IsSuccess);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(v.World)); // a prévia não traz nada ao mundo
        var made = v.Service.Character(v.World, "p", spec);
        Assert.True(made.IsSuccess, made.Error);
        Assert.Superset(new HashSet<string> { Flight, Beam }, v.World.CarrierOf(made.Value!.Id)!.PowerIds.ToHashSet());
        v.Clock.Tick(v.World, 50);
        var up = v.Service.UsePower(v.World, "p", Flight, null, null, null, null);
        Assert.True(up.IsSuccess, up.Error);
    }

    [Fact]
    public void Without_a_chosen_power_the_record_and_the_person_are_the_same_as_before()
    {
        var city = new GiftVillage(0).World.ActiveCities().First();
        Assert.DoesNotContain("Powers", JsonSerializer.Serialize(new CharacterSpec(city.Id.Value)), StringComparison.Ordinal);
        Assert.DoesNotContain("Parcel", JsonSerializer.Serialize(new PlayerCommandRecord(0, 0, "p", PlayerCommandKind.Jump)), StringComparison.Ordinal);
    }

    [Fact]
    public void A_character_with_an_unknown_power_is_refused_and_the_world_stays()
    {
        var v = new GiftVillage(0);
        string before = WorldSnapshot.CanonicalHash(v.World);
        var refused = v.Service.Character(v.World, "p", new CharacterSpec(v.World.ActiveCities().First().Id.Value, Powers: [new("nao-existe", "nascenca")]));
        Assert.Contains("nao-existe", refused.Error);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(v.World));
    }
}
