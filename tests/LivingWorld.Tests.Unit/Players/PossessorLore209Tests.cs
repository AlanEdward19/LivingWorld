using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#209, revista na #1462: quem possui alcança da mente da pessoa o que o êxito e o modo da posse deixam; o que falta é dito como falta de acesso, sem
/// nomes a adivinhar; o nome errado escrito à mão segue levantando suspeita; o personagem próprio sabe tudo o que ele sabe.</summary>
public class PossessorLore209Tests
{
    /// <summary>A mente fechada em qualquer modo (só a Superfície): o que se testa aqui não depende da vontade de quem foi sorteado.</summary>
    private static readonly PossessionKnowledge Shut = Reaching(0);
    private static readonly PlayerRules Lore = With(Shut);

    internal static PossessionKnowledge Reaching(double access) => new()
    {
        Access = new MindAccessRules { Modes = new[] { "common", "power", "yielded", "swap", "full" }.ToDictionary(m => m, _ => new MindModeLimits(access, access)) },
    };

    private static PlayerRules With(PossessionKnowledge? knowledge) => PlayerRules.Default with { Possession = PossessionRules.Default with { Knowledge = knowledge } };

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

    private static InteractionOffer Person(WorldState world, Npc body, Npc other) => PlayerInteractions.Offers(world, body).Single(o => o.Kind == "person" && o.Id == other.Id.Value);

    [Fact]
    public void Out_of_reach_the_offer_says_so_and_no_name_is_offered_to_guess()
    {
        var (arm, service, body) = Possessed(3);
        var world = arm.World;
        var other = Kin(world, body)[0];
        Near(other, body, world.CurrentDate.TotalHours);

        var hidden = Person(world, body, other);
        Assert.True(hidden.Unnamed);
        Assert.DoesNotContain(other.Name, hidden.Label);
        Assert.DoesNotContain("conhece", hidden.Label); // nunca "alguém que fulano conhece": como se vê a pessoa
        Assert.StartsWith("Você ainda não alcança esta lembrança", hidden.Unreached);
        Assert.Contains("Lembranças soltas", hidden.Unreached); // o nível que abre
        var choices = DialogueOffers.For(world, body, other);
        foreach (var npc in world.Npcs.Where(n => n.IsAlive && n.Id != body.Id)) Assert.DoesNotContain(choices, c => c.Text.Contains(npc.Name));
        Assert.Equal(choices.Count, choices.Select(c => c.Text).Distinct().Count());

        var asked = service.Interact(world, "alan", DialogueOffers.Kind, other.Id.Value, choices.Single(c => c.Effect == DialogueOffers.AskName).Id); // perguntar com jeito
        Assert.Contains(other.Name, asked.Value!.Note);
        Assert.InRange(Strangeness(world, body), 1, new PossessionKnowledge().NameDeviation - 1); // estranha, menos que o nome errado
        Assert.Equal(other.Name, Person(world, body, other).Label);
        Assert.Null(Person(world, body, other).Unreached);
        Assert.DoesNotContain(DialogueOffers.For(world, body, other), c => c.Effect == DialogueOffers.AskName);
    }

    /// <summary>Cada nível dá o que diz: a família e a casa; quem ela conhece; os segredos.</summary>
    [Theory]
    [InlineData(39, MindLevel.Surface, false, false)]
    [InlineData(40, MindLevel.Memories, true, false)]
    [InlineData(60, MindLevel.Most, true, true)]
    [InlineData(90, MindLevel.Open, true, true)]
    public void Each_level_of_access_opens_what_it_names(double access, MindLevel level, bool family, bool acquaintances)
    {
        var (arm, _, body) = Possessed(3, With(Reaching(access)));
        var world = arm.World;
        var kin = Kin(world, body)[0];
        var friend = world.Npcs.First(n => n.IsAlive && n.Household != body.Household && n.Spouse != body.Id && n.MotherId != body.Id && n.FatherId != body.Id && body.MotherId != n.Id
            && body.FatherId != n.Id && (body.MotherId is null || n.MotherId != body.MotherId) && (body.FatherId is null || n.FatherId != body.FatherId));
        world.GetOrCreateRelationship(new(body.Id, friend.Id), 0);

        Assert.Equal(level, PossessorLore.LevelOf(world, body));
        Assert.Equal(family, !PossessorLore.NameUnknown(world, body, kin));
        Assert.Equal(family, !PossessorLore.HomeUnknown(world, body));
        Assert.Equal(family, PlayerStartQuery.Of(world, body).HomeUnreached is null);
        Assert.Equal(acquaintances, !PossessorLore.NameUnknown(world, body, friend));
        Assert.Equal(acquaintances, !PossessorLore.Borrowed(world, body)!.CraftUnknown); // #1447: o trabalho no mapa vem com «o que faz»
        var view = PossessorLore.ViewOf(world, body)!;
        Assert.Equal(level.ToString().ToLowerInvariant(), view.Level);
        Assert.Equal(level == MindLevel.Open, view.Next is null && view.How is null);
    }

    [Fact]
    public void The_access_rises_as_she_yields_or_tires_and_falls_when_she_resists()
    {
        var (arm, service, body) = Possessed(4, PlayerRules.Default);
        var world = arm.World;
        double start = PossessorLore.AccessOf(world, body);
        Assert.InRange(start, 1, 89);
        Assert.True(service.Persuade(world, "alan").IsSuccess);
        double yielded = PossessorLore.AccessOf(world, body);
        Assert.True(yielded > start, $"{yielded} > {start}");

        PossessionContest.Shift(world, body, world.CurrentDate.TotalHours, +40); // alguém a apoia: ela resiste mais
        Assert.True(PossessorLore.AccessOf(world, body) < start);
        PossessionContest.Shift(world, body, world.CurrentDate.TotalHours, -100); // cedeu de vez
        Assert.Equal(MindLevel.Open, PossessorLore.LevelOf(world, body));
        Assert.Equal(MindAccessRules.Yielded, PossessorLore.ViewOf(world, body)!.Mode);
    }

    [Fact]
    public void A_strong_will_hides_more_than_a_weak_one_and_the_full_possession_opens_the_mind()
    {
        static double Of(int trait, PossessionMode mode)
        {
            var arm = Village(5, PlayerRules.Default);
            var body = Pick(arm.World);
            body.SetHealth(100);
            body.ImprintPersonality(body.Personality with { EmotionalStability = trait, Conscientiousness = trait, Impulsivity = 100 - trait });
            Assert.True(PlayerCommands.Incarnate(arm.World, arm.Ctx, body.Id, "alan", mode).IsSuccess);
            return PossessorLore.AccessOf(arm.World, body);
        }

        Assert.True(Of(20, PossessionMode.Common) > Of(80, PossessionMode.Common));
        Assert.Equal(100, Of(80, PossessionMode.Full));
    }

    [Fact]
    public void Searching_the_memory_brings_back_one_thing_at_a_time_without_a_gap()
    {
        var (arm, service, body) = Possessed(5);
        var world = arm.World;
        Assert.NotNull(PlayerStartQuery.Of(world, body).HomeUnreached);
        Assert.True(PossessorLore.Borrowed(world, body)!.HomeUnknown); // #1447: o mapa também não a mostra
        Assert.True(service.Persuade(world, "alan").Value is { } told && told.Contains(body.Name)); // convencida, ela lembra onde mora
        Assert.NotNull(PlayerStartQuery.Of(world, body).Home);
        Assert.False(PossessorLore.Borrowed(world, body)!.HomeUnknown);
        Assert.Equal(0, Strangeness(world, body));
        arm.Clock.Run(world, 1);
        Assert.True(service.Persuade(world, "alan").IsSuccess);
        Assert.Contains(Kin(world, body), k => !PossessorLore.NameUnknown(world, body, k)); // e depois o nome de quem lhe é mais próximo
    }

    /// <summary>A suspeita à vista: o aviso vem antes de escolher, quem estranhou aparece com o porquê, e o nível sobe com o que acontece no próximo.</summary>
    [Fact]
    public void What_is_not_her_way_is_said_before_choosing_and_who_noticed_is_shown_with_the_reason()
    {
        var (arm, service, body) = Possessed(3, With(Reaching(100)));
        var world = arm.World;
        var other = Kin(world, body)[0];
        body.ImprintPersonality(body.Personality with { Loyalty = 100 }); // ela quer bem a este parente: tratá-lo mal foge do jeito dela
        Near(other, body, world.CurrentDate.TotalHours);
        var before = PossessionManner.ViewOf(world, body)!;
        Assert.Equal("none", before.Level);
        Assert.Empty(before.Who);

        var choices = DialogueOffers.For(world, body, other);
        var tease = choices.Single(c => c.Id == "tease");
        Assert.StartsWith($"Não é do jeito de {body.GivenName}: ", tease.Odd);
        Assert.Null(choices.Single(c => c.Id == "greet").Odd);
        var said = service.Interact(world, "alan", DialogueOffers.Kind, other.Id.Value, "tease");
        Assert.True(said.IsSuccess, said.Error);

        var after = PossessionManner.ViewOf(world, body)!;
        var noticed = after.Who.Single(w => w.Id == other.Id.Value);
        Assert.Contains("tratou mal", noticed.Why);
        Assert.Contains(body.GivenName, noticed.Say);
        Assert.Equal("noticed", noticed.Level);
        Assert.Equal("none", after.Level);

        var rules = world.Players.Possession;
        world.PossessionBook().Of(other.Id.Value, body.Id.Value).Value = rules.RumorAt;
        Assert.Equal("wary", PossessionManner.ViewOf(world, body)!.Level);
        Assert.Contains(other.Name, PossessionManner.ViewOf(world, body)!.Next);
        double belief = PossessionWitness.Belief(world, other);
        if (belief > 0)
        {
            world.PossessionBook().Of(other.Id.Value, body.Id.Value).Value = rules.ConcludeAt / belief - 1;
            Assert.Equal("almost", PossessionManner.ViewOf(world, body)!.Level);
        }
        world.PossessionBook().Of(other.Id.Value, body.Id.Value).Concluded = true;
        Assert.Equal("sure", PossessionManner.ViewOf(world, body)!.Level);
    }

    /// <summary>Do personagem próprio ninguém suspeita, nem há o que avisar.</summary>
    [Fact]
    public void Nobody_suspects_the_own_character()
    {
        var arm = Village(6, Lore);
        var own = Pick(arm.World);
        own.MarkPlayerCharacter("alan");
        Assert.True(PlayerCommands.Incarnate(arm.World, arm.Ctx, own.Id, "alan").IsSuccess);
        var other = Kin(arm.World, own)[0];
        Near(other, own, arm.World.CurrentDate.TotalHours);
        Assert.Null(PossessionManner.ViewOf(arm.World, own));
        Assert.All(DialogueOffers.For(arm.World, own, other), c => Assert.Null(c.Odd));
        new PlayerService(arm.Sink).Interact(arm.World, "alan", DialogueOffers.Kind, other.Id.Value, "tease");
        Assert.Equal(0, Strangeness(arm.World, own));
    }

    [Fact]
    public void The_own_character_knows_what_it_knows_and_sees_a_stranger_as_he_looks()
    {
        var arm = Village(6, Lore);
        var own = Pick(arm.World);
        own.MarkPlayerCharacter("alan");
        Assert.True(PlayerCommands.Incarnate(arm.World, arm.Ctx, own.Id, "alan").IsSuccess);
        Assert.False(PossessorLore.HomeUnknown(arm.World, own));
        Assert.Null(PossessorLore.ViewOf(arm.World, own));
        Assert.Null(PossessorLore.Borrowed(arm.World, own)); // #1447: no mapa, casa e trabalho à vista
        Assert.All(Kin(arm.World, own), k => Assert.False(PossessorLore.NameUnknown(arm.World, own, k)));

        var stranger = arm.World.Npcs.First(n => n.IsAlive && !PossessorLore.Acquainted(arm.World, own, n) && n.Id != own.Id);
        if (own.Interior is not null) own.ExitBuilding();
        Near(stranger, own, arm.World.CurrentDate.TotalHours);
        var shown = Person(arm.World, own, stranger);
        Assert.True(shown.Unnamed);
        Assert.Null(shown.Unreached); // não falta acesso: ele não a conhece mesmo
        Assert.DoesNotContain(stranger.Name, shown.Label);

        var service = new PlayerService(arm.Sink);
        var meet = DialogueOffers.For(arm.World, own, stranger);
        Assert.Contains(own.Name, meet[0].Text); // apresenta-se
        Assert.Contains(stranger.Name, service.Interact(arm.World, "alan", DialogueOffers.Kind, stranger.Id.Value, meet[0].Id).Value!.Note);
        Assert.Equal(stranger.Name, Person(arm.World, own, stranger).Label);
        Assert.Equal(0, Strangeness(arm.World, own));
    }

    /// <summary>Como no jogo: primeiro se puxa a conversa, depois vêm as falas. Conversar não é apresentar-se, e a fala gentil rende uma vez por hora.</summary>
    [Fact]
    public void After_opening_the_talk_a_stranger_is_still_met_by_name_and_kind_words_count_once()
    {
        var arm = Village(6, Lore);
        var world = arm.World;
        var own = Pick(world);
        own.MarkPlayerCharacter("alan");
        Assert.True(PlayerCommands.Incarnate(world, arm.Ctx, own.Id, "alan").IsSuccess);
        if (own.Interior is not null) own.ExitBuilding();
        var service = new PlayerService(arm.Sink);
        long tick = world.CurrentDate.TotalHours;
        var strangers = world.Npcs.Where(n => n.IsAlive && n.Id != own.Id && n.AgeYears(world.CurrentDate) >= 18 && !PossessorLore.Acquainted(world, own, n)).Take(2).ToList();
        double Felt(Npc who) => world.FindRelationship(who.Id, own.Id)!.Affection;
        void Open(Npc who)
        {
            Near(who, own, tick);
            var talk = service.Interact(world, "alan", "person", who.Id.Value, "talk");
            Assert.True(talk.IsSuccess, talk.Error);
        }

        void Choose(Npc who, string id) => Assert.True(service.Interact(world, "alan", DialogueOffers.Kind, who.Id.Value, id).IsSuccess);

        var stranger = strangers[0];
        Open(stranger);
        Open(stranger); // fechar e abrir de novo não dá o nome
        Assert.True(PossessorLore.NameUnknown(world, own, stranger));
        Assert.DoesNotContain(stranger.Name, Person(world, own, stranger).Label);
        Assert.Contains(DialogueOffers.For(world, own, stranger), c => c.Id == "introduce");
        var saved = System.Text.Json.JsonSerializer.Serialize(world.FindRelationship(own.Id, stranger.Id));
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<LivingWorld.Domain.Population.Family.Relationship>(saved)!.Nameless); // e o mundo salvo lembra
        Choose(stranger, "introduce");
        Assert.Equal(stranger.Name, Person(world, own, stranger).Label);
        Assert.DoesNotContain(DialogueOffers.For(world, own, stranger), c => c.Id == "introduce");

        var known = strangers[1];
        world.GetOrCreateRelationship(new(own.Id, known.Id), tick - 5);
        world.GetOrCreateRelationship(new(known.Id, own.Id), tick - 5);
        Open(known);
        double before = Felt(known);
        var kind = DialogueOffers.For(world, own, known).First(c => c.Effect == DialogueOffers.Talk && c.Id != "tease").Id;
        Choose(known, kind);
        double after = Felt(known);
        Assert.True(after > before, $"{kind}: {before} → {after}");
        Choose(known, kind);
        Open(known);
        double reopened = Felt(known);
        Choose(known, kind);
        Assert.Equal(reopened, Felt(known)); // na mesma hora não rende de novo, nem reabrindo
    }

    [Fact]
    public void A_world_without_the_block_has_the_levels_and_saves_the_same_bytes()
    {
        var (plain, service, body) = Possessed(6, PlayerRules.Default);
        Assert.NotNull(PossessorLore.ViewOf(plain.World, body));
        Assert.True(service.Act(plain.World, "alan", ActionType.Work).IsSuccess); // o trabalho não depende do que ele alcança
        Assert.DoesNotContain("Knowledge", WorldSnapshot.Serialize(plain.World));
        Assert.DoesNotContain("Access", System.Text.Json.JsonSerializer.Serialize(new PossessionKnowledge())); // o bloco antigo grava o que gravava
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
        Assert.True(service.Interact(arm.World, "alan", DialogueOffers.Kind, other.Id.Value, "ask-name").IsSuccess);
        Assert.True(service.Interact(arm.World, "alan", DialogueOffers.Kind, other.Id.Value, "offer-help").IsSuccess);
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
    [InlineData("""{ "Access": { "MostAt": 30 } }""", "Players.Possession.Knowledge.Access.MemoriesAt")]
    [InlineData("""{ "Access": { "Modes": { "sonho": { "Floor": 0, "Cap": 50 } } } }""", "Players.Possession.Knowledge.Access.Modes.sonho")]
    [InlineData("""{ "Access": { "Modes": { "common": { "Floor": 60, "Cap": 50 } } } }""", "Players.Possession.Knowledge.Access.Modes.common")]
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

    /// <summary>O mundo criado pelo menu, com qualquer época: o personagem próprio e a posse do administrador sabem tudo o que a pessoa sabe.</summary>
    [Theory]
    [InlineData("vila-pequena", true)]
    [InlineData("cidade-media", true)]
    [InlineData("grande-metropole", true)]
    [InlineData("grande-metropole", false)]
    public void In_every_world_of_the_menu_the_owner_and_the_admin_know_the_person(string period, bool own)
    {
        var root = JsonNode.Parse(LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor(period))!;
        root["InitialPopulation"] = 60; // a regra não depende do tamanho; o mundo inteiro só deixaria o teste lento
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        clock.Run(world, 24);
        var body = world.Npcs.First(n => n.IsAlive && n.Employer is not null && n.Household is { } h
            && world.FindHousehold(h) is { Dwelling: not null, Members.Count: >= 2 });
        if (own) body.MarkPlayerCharacter("alan");
        Assert.True(new PlayerService(new BufferingWorldEventSink()).Incarnate(world, body.Id, "alan", PossessionMode.Full).IsSuccess);
        var housemate = world.FindNpc(world.FindHousehold(body.Household!.Value)!.Members.First(m => m != body.Id))!;

        Assert.Equal(housemate.Name, PossessorLore.NameFor(world, body, housemate));
        Assert.True(PlayerCommands.Act(world, body.Id, "alan", ActionType.Work).IsSuccess);
        Assert.Contains(DialogueOffers.For(world, body, housemate), c => c.Text.Contains(housemate.Name));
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
    [InlineData("Cadê sua mãe, {wrong}?", "W")] // #1001: no fim da frase também se chama
    [InlineData("Cadê sua mãe, {right}?", "R")]
    [InlineData("Onde deixou a minha bolsa, {wrong}.", "W")]
    [InlineData("Guarde o seu casaco, {wrong}, que está frio", "W")]
    [InlineData("Perdi a minha irmã mais nova, {wrong}.", "-")]
    [InlineData("O seu irmão, {wrong}, já chegou?", "-")]
    [InlineData("Cadê a {wrong}?", "-")]
    [InlineData("Você viu a minha mãe e a {wrong}?", "-")]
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
    public void A_wrong_name_said_in_free_text_is_a_gap_and_the_replay_repeats_it()
    {
        var arm = Village(7, Lore);
        var world = arm.World;
        var body = Pick(world);
        var other = Kin(world, body)[0];
        Near(other, body, world.CurrentDate.TotalHours);
        string snapshot = WorldSnapshot.Serialize(world);
        var service = new PlayerService(arm.Sink);
        Assert.True(service.Incarnate(world, body.Id, "alan", PossessionMode.Full).IsSuccess);
        var wrong = world.Npcs.First(n => n.IsAlive && n.Id != body.Id && n.GivenName != body.GivenName && n.GivenName != other.GivenName);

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

    [Fact]
    public void A_period_adds_its_own_greetings()
    {
        var rules = Lore with { Possession = Lore.Possession with { Knowledge = Shut with { Greetings = ["saudações"] } } };
        foreach (var (used, heard) in new[] { (Lore, false), (rules, true) })
        {
            var (arm, _, body) = Possessed(3, used);
            var other = Kin(arm.World, body)[0];
            Assert.Equal(heard, SpokenName.Of(arm.World, body, other, $"Saudações {other.GivenName} como está") is not null);
        }
    }
}
