using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#209: quem possui não sabe os nomes, a casa nem o ofício da pessoa: a oferta esconde o que falta, a escolha errada é uma
/// lacuna que quem convive estranha, a certa não, e tudo aprende-se.</summary>
public class PossessorLore209Tests
{
    private static readonly PlayerRules Lore = PlayerRules.Default with { Possession = PossessionRules.Default with { Knowledge = new PossessionKnowledge() } };

    private static (Arm Arm, PlayerService Service, Npc Body) Possessed(ulong seed, PlayerRules? rules = null)
    {
        var arm = Village(seed, rules ?? Lore);
        var body = Pick(arm.World);
        body.ImprintPersonality(body.Personality with { EmotionalStability = 40, Conscientiousness = 40, Impulsivity = 60, Altruism = 50, Loyalty = 50 });
        body.SetHealth(100);
        if (body.Interior is not null) body.ExitBuilding();
        body.MoveTo(PostOf(arm.World, body).Location, arm.World.CurrentDate.TotalHours); // no trabalho: longe de casa
        var service = new PlayerService(arm.Sink);
        Assert.True(service.Incarnate(arm.World, body.Id, "alan").IsSuccess);
        return (arm, service, body);
    }

    private static LivingWorld.Domain.Economy.Workplace PostOf(WorldState world, Npc body) => world.FindWorkplace(body.Employer!.Value)!;

    private static void Near(Npc who, Npc to, long tick)
    {
        if (who.Interior is not null) who.ExitBuilding();
        Beside(who, to, tick);
        who.SetCurrentAction(ActionType.Idle, tick);
    }

    private static List<Npc> Kin(WorldState world, Npc body) =>
        world.FindHousehold(body.Household!.Value)!.Members.Where(m => m != body.Id).OrderBy(m => m.Value).Select(m => world.FindNpc(m)!).Where(n => n.IsAlive).ToList();

    private static double Strangeness(WorldState world, Npc body) => world.Possession?.Suspicions.Where(s => s.Body == body.Id.Value).Sum(s => s.Value) ?? 0;

    /// <summary>O dia de quem possui: chama cada um da casa pelo nome, escolhe a porta de casa e o serviço; certo ou errado.</summary>
    private static (Arm Arm, PlayerService Service, Npc Body) Day(ulong seed, bool errs)
    {
        var (arm, service, body) = Possessed(seed);
        var world = arm.World;
        foreach (var other in Kin(world, body).Take(3))
        {
            Near(other, body, world.CurrentDate.TotalHours);
            var names = DialogueOffers.For(world, body, other).Where(c => c.Effect == DialogueOffers.Name).ToList();
            var pick = names.First(c => c.Id == PossessorLore.NameVerb + other.Id.Value == !errs);
            Assert.True(service.Interact(world, "alan", DialogueOffers.Kind, other.Id.Value, pick.Id).IsSuccess);
        }
        Work(world, service, body, errs);
        GoHome(world, service, body, errs);
        return (arm, service, body);
    }

    private static void Work(WorldState world, PlayerService service, Npc body, bool errs)
    {
        var made = world.EconomyCatalog.Recipes[PostOf(world, body).LocationType.Id].Outputs;
        var offer = PlayerInteractions.Offers(world, body).First(o => o.Verbs.Contains(PossessorLore.CraftVerb));
        var chosen = offer.Resources.First(r => made.ContainsKey(r.ResourceId) == !errs);
        Assert.True(service.Interact(world, "alan", offer.Kind, offer.Id, PossessorLore.CraftVerb, chosen.ResourceId).IsSuccess);
    }

    private static void GoHome(WorldState world, PlayerService service, Npc body, bool errs)
    {
        var own = world.FindHousehold(body.Household!.Value)!.Dwelling!.Value;
        var dwelling = errs ? world.Households.Where(h => !h.IsEmpty && h.Dwelling is { } d && d != own && PlayerGround.DoorOf(world.FindBuilding(d)!) is not null).OrderBy(h => h.Id.Value).First().Dwelling!.Value : own;
        body.MoveTo(PlayerGround.DoorOf(world.FindBuilding(dwelling)!)!.Value.Doorstep, world.CurrentDate.TotalHours);
        var tried = service.Interact(world, "alan", "door", dwelling.Value, PossessorLore.HomeVerb);
        Assert.True(tried.IsSuccess, tried.Error);
        Assert.Equal(errs ? "refused" : "done", tried.Value!.Outcome ?? "done");
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void Whoever_errs_the_names_the_home_and_the_craft_is_found_stranger_than_whoever_knows_them_in_at_least_18_of_20_seeds()
    {
        int wins = 0, quiet = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var knows = Day(seed, errs: false);
            var errs = Day(seed, errs: true);
            double calm = Strangeness(knows.Arm.World, knows.Body);
            if (Strangeness(errs.Arm.World, errs.Body) > calm) wins++;
            if (calm == 0) quiet++;
        }
        Assert.True(wins >= 18 && quiet >= 18, $"erra e é mais estranhado {wins}/20; sabe e ninguém suspeita {quiet}/20");
    }

    [Fact]
    public void The_offer_hides_the_name_until_it_is_learned_and_a_stranger_to_the_body_is_shown_as_always()
    {
        var (arm, service, body) = Possessed(3);
        var world = arm.World;
        var other = Kin(world, body)[0];
        Near(other, body, world.CurrentDate.TotalHours);

        var hidden = PlayerInteractions.Offers(world, body).Single(o => o.Kind == "person" && o.Id == other.Id.Value);
        Assert.True(hidden.Unnamed);
        Assert.DoesNotContain(other.Name, hidden.Label);
        var choices = DialogueOffers.For(world, body, other);
        Assert.Equal(new PossessionKnowledge().NameChoices, choices.Count(c => c.Effect == DialogueOffers.Name));
        Assert.Contains(choices, c => c.Effect == DialogueOffers.Name && c.Text.Contains(other.Name));
        Assert.DoesNotContain(choices, c => c.Effect != DialogueOffers.Name && c.Text.Contains(other.Name));
        Assert.Equal(choices.Select(c => c.Id), DialogueOffers.For(world, body, other).Select(c => c.Id)); // a mesma lista a cada leitura

        var wrong = choices.First(c => c.Effect == DialogueOffers.Name && !c.Text.Contains(other.Name));
        var said = service.Interact(world, "alan", DialogueOffers.Kind, other.Id.Value, wrong.Id);
        Assert.Equal("refused", said.Value!.Outcome);
        Assert.Contains(other.Name, said.Value.Note); // a pessoa corrige
        Assert.True(world.Possession!.Suspicions.Single(s => s.Observer == other.Id.Value && s.Body == body.Id.Value).Value >= new PossessionKnowledge().NameDeviation);

        var shown = PlayerInteractions.Offers(world, body).Single(o => o.Kind == "person" && o.Id == other.Id.Value);
        Assert.Equal(other.Name, shown.Label);
        Assert.Null(shown.Unnamed);
        Assert.DoesNotContain(DialogueOffers.For(world, body, other), c => c.Effect == DialogueOffers.Name);

        var stranger = world.Npcs.First(n => n.IsAlive && n.Household != body.Household && !SocialInteractions.Acquainted(world, body, n)
            && n.MotherId != body.Id && n.FatherId != body.Id && body.MotherId != n.Id && body.FatherId != n.Id && body.Spouse != n.Id);
        Assert.Equal(stranger.Name, PossessorLore.NameFor(world, body, stranger));
    }

    [Fact]
    public void Working_without_knowing_the_craft_is_refused_until_the_right_service_is_chosen()
    {
        var (arm, service, body) = Possessed(4);
        var world = arm.World;
        string before = WorldSnapshot.CanonicalHash(world);
        var refused = service.Act(world, "alan", ActionType.Work);
        Assert.False(refused.IsSuccess);
        Assert.StartsWith(PlayerCommands.Conflict, refused.Error);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(world)); // a recusa não muda o mundo
        Assert.DoesNotContain(PlayerInteractions.Offers(world, body), o => o.Id == body.Employer!.Value.Value && o.Verbs.Contains("work"));

        Work(world, service, body, errs: true);
        Assert.True(PossessorLore.CraftUnknown(world, body));
        Assert.True(Strangeness(world, body) > 0);
        Work(world, service, body, errs: false);
        Assert.False(PossessorLore.CraftUnknown(world, body));
        Assert.True(service.Act(world, "alan", ActionType.Work).IsSuccess);
    }

    [Fact]
    public void Every_home_door_offers_the_same_until_the_home_is_known_and_ringing_at_the_own_door_is_a_gap()
    {
        var (arm, service, body) = Possessed(5);
        var world = arm.World;
        var own = world.FindHousehold(body.Household!.Value)!.Dwelling!.Value;
        var others = world.Households.First(h => !h.IsEmpty && h.Dwelling is { } d && d != own).Dwelling!.Value;
        IReadOnlyList<string> VerbsAt(BuildingId id)
        {
            body.MoveTo(PlayerGround.DoorOf(world.FindBuilding(id)!)!.Value.Doorstep, world.CurrentDate.TotalHours);
            return PlayerInteractions.Offers(world, body).Single(o => o.Kind == "door" && o.Id == id.Value).Verbs;
        }

        Assert.Equal(VerbsAt(others), VerbsAt(own));
        Assert.Contains(PossessorLore.HomeVerb, VerbsAt(own));
        Assert.True(PlayerStartQuery.Of(world, body).HomeUnknown);
        Assert.True(service.Persuade(world, "alan").Value is { } told && told.Contains(body.Name)); // convencida, ela lembra onde mora
        Assert.DoesNotContain(PossessorLore.HomeVerb, VerbsAt(own));
        Assert.Equal(0, Strangeness(world, body));
        Assert.NotNull(PlayerStartQuery.Of(world, body).Home);
    }

    [Fact]
    public void At_the_own_door_of_a_world_with_visits_ringing_is_the_gap_and_the_body_goes_in()
    {
        var root = SandboxFixtures.Parse();
        root["Players"]!["Possession"] = JsonNode.Parse("""{ "Knowledge": { "HomeDeviation": 30 } }""");
        var world = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
        world.ClearOpeningPass();
        var service = new PlayerService(new AllEvents());
        Assert.True(service.SetTickDelta(world, "alan", 250).IsSuccess);
        var body = world.Npcs.Single(n => n.Name == "Marina");
        var home = world.FindBuilding(world.FindHousehold(body.Household!.Value)!.Dwelling!.Value)!;
        var door = PlayerGround.DoorOf(home)!.Value;
        if (body.Interior is not null) body.ExitBuilding();
        body.MoveTo(door.Doorstep, 0);
        Assert.True(service.Incarnate(world, body.Id, "alan", PossessionMode.Full).IsSuccess);

        var offer = PlayerInteractions.Offers(world, body).Single(o => o.Kind == "door" && o.Id == home.Id.Value);
        Assert.Equal([PlayerInteractions.RingVerb, PossessorLore.HomeVerb], offer.Uses!.Select(u => u.Id));
        var rang = service.Interact(world, "alan", "door", home.Id.Value, PlayerInteractions.RingVerb);
        Assert.True(rang.IsSuccess, rang.Error);
        Assert.Contains("campainha da própria casa", rang.Value!.Note);
        Assert.Equal(30, Strangeness(world, body));
        Assert.False(PossessorLore.HomeUnknown(world, body));
    }

    [Fact]
    public void The_own_character_knows_everything_and_a_world_without_the_block_is_as_before()
    {
        var arm = Village(6, Lore);
        var own = Pick(arm.World);
        own.MarkPlayerCharacter("alan");
        Assert.True(PlayerCommands.Incarnate(arm.World, arm.Ctx, own.Id, "alan").IsSuccess);
        Assert.False(PossessorLore.HomeUnknown(arm.World, own) || PossessorLore.CraftUnknown(arm.World, own));
        Assert.All(Kin(arm.World, own), k => Assert.False(PossessorLore.NameUnknown(arm.World, own, k)));

        var (plain, service, body) = Possessed(6, PlayerRules.Default);
        Assert.False(PossessorLore.HomeUnknown(plain.World, body) || PossessorLore.CraftUnknown(plain.World, body));
        Assert.True(service.Act(plain.World, "alan", ActionType.Work).IsSuccess);
        Assert.Null(plain.World.Possession?.Lore);
        Assert.DoesNotContain("Knowledge", WorldSnapshot.Serialize(plain.World));
    }

    [Fact]
    public void A_log_with_gaps_and_learning_replays_to_the_same_hash()
    {
        var arm = Village(7, Lore);
        var body = Pick(arm.World);
        if (body.Interior is not null) body.ExitBuilding();
        body.MoveTo(PostOf(arm.World, body).Location, arm.World.CurrentDate.TotalHours);
        var other = Kin(arm.World, body)[0];
        Near(other, body, arm.World.CurrentDate.TotalHours);
        string snapshot = WorldSnapshot.Serialize(arm.World);
        var service = new PlayerService(arm.Sink);
        Assert.True(service.Incarnate(arm.World, body.Id, "alan", PossessionMode.Full).IsSuccess);
        Assert.False(service.Act(arm.World, "alan", ActionType.Work).IsSuccess);
        var wrong = DialogueOffers.For(arm.World, body, other).First(c => c.Effect == DialogueOffers.Name && !c.Text.Contains(other.Name));
        Assert.True(service.Interact(arm.World, "alan", DialogueOffers.Kind, other.Id.Value, wrong.Id).IsSuccess);
        Work(arm.World, service, body, errs: true);
        Work(arm.World, service, body, errs: false);
        arm.Clock.Run(arm.World, 12);
        Assert.True(service.Act(arm.World, "alan", ActionType.Sleep).IsSuccess);
        arm.Clock.Run(arm.World, 12);
        long end = arm.World.CurrentDate.TotalMilliseconds;

        var replayed = PlayerReplay.Run(snapshot, service.Log.Records, new WorldClock(ScenarioRunner.DefaultSystems(), sink: new BufferingWorldEventSink()), new BufferingWorldEventSink(), end);
        Assert.Equal(WorldSnapshot.CanonicalHash(arm.World), WorldSnapshot.CanonicalHash(replayed));
        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(arm.World));
        Assert.Equal(WorldSnapshot.CanonicalHash(arm.World), WorldSnapshot.CanonicalHash(restored));
        Assert.Contains(other.Id.Value, restored.Possession!.Lore!.Single().Names);
    }

    [Theory]
    [InlineData("""{ "NameDeviation": -1 }""", "Players.Possession.Knowledge.NameDeviation")]
    [InlineData("""{ "NameChoices": 1 }""", "Players.Possession.Knowledge.NameChoices")]
    [InlineData("""{ "Greetings": [" "] }""", "Players.Possession.Knowledge.Greetings")]
    [InlineData("""{ "Texts": { "outra": "x" } }""", "Players.Possession.Knowledge.Texts.outra")]
    public void A_bad_block_is_refused_at_the_border_naming_the_field(string block, string field)
    {
        var root = SandboxFixtures.Parse();
        root["Players"]!["Possession"] = new JsonObject { ["Knowledge"] = JsonNode.Parse(block) };
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }

    [Fact]
    public void A_null_possession_block_is_refused_at_the_border_naming_the_field()
    {
        var root = SandboxFixtures.Parse();
        root["Players"]!["Possession"] = null;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.StartsWith("Players.Possession:", loaded.Error);
    }

    /// <summary>O jogador cria o mundo pelo menu: ali também quem possui não sabe nada da pessoa.</summary>
    [Theory]
    [InlineData("vila-pequena")]
    [InlineData("cidade-media")]
    [InlineData("grande-metropole")]
    public void In_every_world_of_the_menu_the_possessor_does_not_know_the_person(string period)
    {
        var root = JsonNode.Parse(LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor(period))!;
        root["InitialPopulation"] = 60; // a regra não depende do tamanho; o mundo inteiro só deixaria o teste lento
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        clock.Run(world, 24 * 3);
        var body = world.Npcs.First(n => n.IsAlive && n.Employer is not null && n.Household is { } h
            && world.FindHousehold(h) is { Dwelling: not null, Members.Count: >= 2 });
        Assert.True(new PlayerService(new BufferingWorldEventSink()).Incarnate(world, body.Id, "alan").IsSuccess);
        var housemate = world.FindNpc(world.FindHousehold(body.Household!.Value)!.Members.First(m => m != body.Id))!;

        Assert.NotEqual(housemate.Name, PossessorLore.NameFor(world, body, housemate));
        Assert.True(PossessorLore.CraftUnknown(world, body));
        Assert.StartsWith(PlayerCommands.Conflict, PlayerCommands.Act(world, body.Id, "alan", ActionType.Work).Error);
    }

    [Fact]
    public void An_order_the_body_cannot_take_teaches_nothing()
    {
        const string power = "possess-power";
        var (world, _) = ScenarioRunner.Create(4, extraordinary: new ExtraordinaryScenarioData(true,
            [new PowerDescriptor(power, "test", ["control.possess"], "Active", [], "Guaranteed", [], [], [], [])]));
        world.UsePlayers(Lore);
        new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: world.Extraordinary), sink: new BufferingWorldEventSink()).Run(world, 24);
        var body = Pick(world);
        if (body.Interior is not null) body.ExitBuilding();
        body.MoveTo(PostOf(world, body).Location, world.CurrentDate.TotalHours);
        var service = new PlayerService(new BufferingWorldEventSink());
        Assert.True(service.Incarnate(world, body.Id, "alan").IsSuccess);
        var offer = PlayerInteractions.Offers(world, body).First(o => o.Verbs.Contains(PossessorLore.CraftVerb));
        int right = world.EconomyCatalog.Recipes[PostOf(world, body).LocationType.Id].Outputs.Keys.First();

        // outra vontade toma o corpo, por poder: a ordem não vale, e escolher o serviço certo não pode ensinar nada
        var owner = world.Npcs.First(n => n.IsAlive && n.Id != body.Id);
        var look = new ExtraordinaryAppearanceState(1, "", "");
        world.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(owner.Id, [power], true, "active", look, null, world.CurrentDate.TotalHours));
        world.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(body.Id, [], false, "dormant", look, null, world.CurrentDate.TotalHours,
            PossessedBy: owner.Id));
        string before = WorldSnapshot.CanonicalHash(world);
        var refused = service.Interact(world, "alan", offer.Kind, offer.Id, PossessorLore.CraftVerb, right);
        Assert.False(refused.IsSuccess);
        Assert.True(PossessorLore.CraftUnknown(world, body));
        Assert.Equal(before, WorldSnapshot.CanonicalHash(world));
        Assert.True(service.Log.Records[^1].Refused); // vai ao registro como recusado, e o replay confere a recusa
    }

    // --- #707: o nome dito no texto livre da conversa ---

    /// <summary>{right} é quem ouve; {wrong}, outra pessoa do mundo; {me}, o corpo. R: chamou pelo certo; W: por outro nome; -: não chamou ninguém.</summary>
    [Theory]
    [InlineData("Oi {right}", "R")]
    [InlineData("bom dia, {right}! Como vai?", "R")]
    [InlineData("{right}, vem cá", "R")]
    [InlineData("Como vai, {wrong}?", "W")]
    [InlineData("Olá {wrong} tudo bem com você", "W")]
    [InlineData("OI, DONA {WRONG}", "W")]
    [InlineData("Vem cá, {wrong}, preciso falar com você", "W")]
    [InlineData("Oi {wrong}. Desculpe, {right}!", "R")]
    [InlineData("Você viu {wrong} hoje?", "-")]
    [InlineData("Encontrei a {wrong} na praça.", "-")]
    [InlineData("Minha irmã, {wrong}, chegou", "-")]
    [InlineData("{wrong} e {right} chegaram", "-")]
    [InlineData("{wrong} está em casa?", "-")]
    [InlineData("Sou eu, {me}", "-")]
    [InlineData("Oi! Tudo bem?", "-")]
    [InlineData("Oi, Zxqwv!", "-")]
    [InlineData(" ... ", "-")]
    public void The_engine_hears_only_the_name_the_person_is_called_by(string text, string heard)
    {
        var (arm, _, body) = Possessed(3);
        var world = arm.World;
        var other = Kin(world, body)[0];
        var wrong = world.Npcs.First(n => n.IsAlive && n.GivenName != other.GivenName && n.GivenName != body.GivenName);
        var named = SpokenName.Of(world, body, other, text.Replace("{right}", other.GivenName).Replace("{wrong}", wrong.GivenName)
            .Replace("{WRONG}", wrong.GivenName.ToUpperInvariant()).Replace("{me}", body.GivenName));
        Assert.Equal(heard, named is null ? "-" : named.Id == other.Id ? "R" : "W");
        if (heard == "W") Assert.Equal(wrong.GivenName, named!.GivenName);
    }

    [Fact]
    public void A_name_said_in_free_text_is_the_same_gap_as_the_chosen_one_and_the_replay_repeats_it()
    {
        var arm = Village(7, Lore);
        var world = arm.World;
        var body = Pick(world);
        var other = Kin(world, body)[0];
        Near(other, body, world.CurrentDate.TotalHours);
        string snapshot = WorldSnapshot.Serialize(world);
        var service = new PlayerService(arm.Sink);
        Assert.True(service.Incarnate(world, body.Id, "alan", PossessionMode.Full).IsSuccess);
        var offered = PossessorLore.NameChoices(world, body, other).Select(n => n.GivenName).ToHashSet();
        var wrong = world.Npcs.First(n => n.IsAlive && n.Id != body.Id && n.GivenName != body.GivenName && !offered.Contains(n.GivenName)); // fora das falas prontas

        var named = SpokenName.Of(world, body, other, $"Oi {wrong.GivenName}!")!;
        var said = service.Interact(world, "alan", DialogueOffers.Kind, other.Id.Value, PossessorLore.NameVerb + named.Id.Value);
        Assert.Equal("refused", said.Value!.Outcome);
        Assert.Contains(other.Name, said.Value.Note);
        Assert.True(world.Possession!.Suspicions.Single(s => s.Observer == other.Id.Value && s.Body == body.Id.Value).Value >= new PossessionKnowledge().NameDeviation);
        Assert.Null(SpokenName.Of(world, body, other, $"Oi {wrong.GivenName}!")); // já aprendeu: não há mais lacuna
        Assert.False(service.Interact(world, "alan", DialogueOffers.Kind, other.Id.Value, PossessorLore.NameVerb + named.Id.Value).IsSuccess);

        var replayed = PlayerReplay.Run(snapshot, service.Log.Records, new WorldClock(ScenarioRunner.DefaultSystems(), sink: new BufferingWorldEventSink()),
            new BufferingWorldEventSink(), world.CurrentDate.TotalMilliseconds);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(replayed));
    }

    /// <summary>#1000: a resposta de uma conversa vai ao registro com o que foi dito: repetir dá a mesma lembrança e a mesma relação, sem perguntar de novo a quem a escreveu.</summary>
    [Fact]
    public void A_reply_in_the_log_replays_to_the_same_world()
    {
        var arm = Village(7, Lore);
        var world = arm.World;
        var body = Pick(world);
        var other = Kin(world, body)[0];
        string snapshot = WorldSnapshot.Serialize(world);
        var service = new PlayerService(arm.Sink);
        Assert.True(service.Incarnate(world, body.Id, "alan").IsSuccess);
        arm.Clock.Run(world, 2);
        string silent = WorldSnapshot.CanonicalHash(world);
        Assert.True(service.Talk(world, "alan", other.Id, "chat", "Hoje a feira estava cheia.", world.CurrentDate.TotalHours - 1).IsSuccess);
        Assert.NotEqual(silent, WorldSnapshot.CanonicalHash(world));
        arm.Clock.Run(world, 3);

        var replayed = PlayerReplay.Run(snapshot, service.Log.Records, new WorldClock(ScenarioRunner.DefaultSystems(), sink: new BufferingWorldEventSink()),
            new BufferingWorldEventSink(), world.CurrentDate.TotalMilliseconds);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(replayed));
    }

    /// <summary>#1000: os nomes guardados acompanham o mundo (quem troca de nome, quem nasce) e a mensagem não custa mais com mais gente.</summary>
    [Fact]
    public void The_kept_names_follow_the_world_and_a_message_does_not_grow_with_the_people()
    {
        var arm = Village(7, Lore);
        var world = arm.World;
        var body = Pick(world);
        var other = Kin(world, body)[0];
        Assert.True(new PlayerService(arm.Sink).Incarnate(world, body.Id, "alan").IsSuccess);
        var someone = world.Npcs.First(n => n.IsAlive && n.Id != body.Id && n.Id != other.Id);
        const string Text = "Oi Zuleide!";
        Assert.Null(SpokenName.Of(world, body, other, Text));
        someone.Rename("Zuleide Prado");
        Assert.Equal(someone.Id, SpokenName.Of(world, body, other, Text)?.Id);

        long few = Bytes();
        long next = world.Npcs.Max(n => n.Id.Value) + 1;
        for (int i = 0; i < 10_000; i++)
            world.AddNpc(new Npc(new NpcId(next + i), $"Zuleide Nova{i}", someone.Sex, someone.BirthDate, someone.Culture, someone.CurrentLocation, null, null, null, 100,
                someone.Personality, ProfessionType.None, someone.CurrentLocation, city: someone.City));
        Assert.Equal(someone.Id, SpokenName.Of(world, body, other, Text)?.Id); // entre as da cidade, a de menor id
        long many = Bytes();
        Assert.InRange(many, 0, few * 1.02);

        long Bytes()
        {
            long least = long.MaxValue;
            for (int i = 0; i < 200; i++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                SpokenName.Of(world, body, other, Text);
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            }

            return least;
        }
    }

    [Fact]
    public void A_period_adds_its_own_greetings()
    {
        var rules = Lore with { Possession = Lore.Possession with { Knowledge = new PossessionKnowledge { Greetings = ["saudações"] } } };
        foreach (var (used, heard) in new[] { (Lore, false), (rules, true) })
        {
            var (arm, _, body) = Possessed(3, used);
            var other = Kin(arm.World, body)[0];
            Assert.Equal(heard, SpokenName.Of(arm.World, body, other, $"Saudações {other.GivenName} como está") is not null);
        }
    }
}
