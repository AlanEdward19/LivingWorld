using System.Text.Json.Nodes;
using LivingWorld.AI;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#207: a mente presa só diz o que o motor sabe dela. A LLM reescreve; o que sai do estado é recusado; nada muda o mundo.</summary>
public class CaptiveMind207Tests
{
    private static readonly string[] Emotions = ["neutral", "concerned", "happy", "sad", "afraid", "angry"];

    /// <summary>Um provedor falso que diz o que o teste mandar.</summary>
    private sealed class Scripted(Func<LlmContext, string> says, IReadOnlyList<string>? actions = null) : ILlmProvider
    {
        public LlmContext? Seen { get; private set; }

        public Task<LlmResponse> GetResponseAsync(LlmContext context, CancellationToken cancellationToken = default)
        {
            Seen = context;
            return Task.FromResult(new LlmResponse(says(context), "concerned", "answer", actions ?? [], []));
        }
    }

    private static (WorldState World, Npc Body, PlayerService Service) Captive(ulong seed = 1)
    {
        var arm = Village(seed, PlayerRules.Default);
        var body = Pick(arm.World);
        var service = new PlayerService(arm.Sink);
        Assert.True(service.Incarnate(arm.World, body.Id, "alan", PossessionMode.Full).IsSuccess);
        return (arm.World, body, service);
    }

    private static void Needs(Npc npc, int hunger, int thirst, int sleep, int social, long tick)
    {
        npc.SetHunger(hunger, tick);
        npc.SetThirst(thirst, tick);
        npc.SetSleep(sleep, tick);
        npc.SetSocial(social, tick);
    }

    private static async Task<(MindLine? Line, LlmFallbackReason Reason)> Ask(ILlmProvider provider, MindSnapshot mind) =>
        await MindSpeech.Ask(provider, "fake", mind, MindSpeech.Context(mind, "Como você está?"), Emotions, TimeSpan.FromSeconds(5));

    [Fact]
    public async Task A_reply_made_of_the_state_is_accepted_and_the_same_reply_with_an_invented_fact_is_refused()
    {
        var (world, body, _) = Captive();
        var mind = MindState.Of(world, body)!;
        var honest = new Scripted(c => $"Eu sinto tudo daqui de dentro. {c.BeliefFacts![0]}");
        var (line, reason) = await Ask(honest, mind);
        Assert.Equal(LlmFallbackReason.None, reason);
        Assert.Contains(mind.Facts[0].Text, line!.Text);
        Assert.Equal(mind.Facts.Select(f => f.Text), honest.Seen!.BeliefFacts); // a LLM só recebe os fatos do motor
        Assert.Null(honest.Seen.State);

        var stranger = world.Npcs.First(n => mind.Facts.All(f => !f.Text.Contains(n.Name)) && n.Id != body.Id);
        foreach (string invented in (string[])["O meu irmão morreu ontem.", $"{stranger.Name} me ajuda.", "Tenho 37 moedas.", "carlos me espera.", "A ponte caiu.", "Vi alguém entrar.", "Faz três dias."])
        {
            var (refused, why) = await Ask(new Scripted(c => $"Eu sinto tudo daqui de dentro. {c.BeliefFacts![0]} {invented}"), mind);
            Assert.True(refused is null && why == LlmFallbackReason.Invalid, invented);
        }
        Assert.Equal(LlmFallbackReason.Invalid, (await Ask(new Scripted(c => c.BeliefFacts![0], ["end_conversation"]), mind)).Reason); // nem ação
        Assert.Equal(LlmFallbackReason.Invalid, (await Ask(new FakeLlmProvider(), mind)).Reason); // o eco do falso traz um código que não é do estado
    }

    [Fact]
    public void Denying_a_fact_of_the_state_is_inventing_too()
    {
        var mind = new MindSnapshot(1, "Ana", Sex.Female, PossessionMind.Default, [new("fear", "Estou com medo.")], "afraid");
        Assert.Null(MindSpeech.Check("Sim, tenho muito medo.", mind));
        Assert.NotNull(MindSpeech.Check("Eu não tenho medo.", mind));
        Assert.NotNull(MindSpeech.Check("Estou com fome.", mind));
    }

    /// <summary>Palavras do estado em outra ordem também inventam: quem é de quem, há quanto tempo, quem sente. Nada disso passa.</summary>
    [Fact]
    public void The_words_of_the_state_put_together_as_another_fact_are_refused()
    {
        var mind = new MindSnapshot(1, "Ana", Sex.Female, PossessionMind.Default,
        [
            new("spouse", "Sou casada com Bruno.", "Bruno"), new("parent", "Carla me criou.", "Carla"), new("housemate", "Moro com Davi.", "Davi"),
            new("fear", "Estou com medo."), new("since", "Estou presa aqui dentro há 5 horas.", "5 horas"), new("home", "A minha casa fica em Vida.", "Vida"),
        ], "afraid");
        foreach (string honest in (string[])["Estou com medo.", "Sou casada com Bruno, sim.", "Sim, tenho muito medo. Carla me criou.", "Eu sinto medo aqui dentro!", "A minha casa fica em Vida.",
            "Não, estou com medo.", "Eu ainda sinto muito medo aqui dentro. Me solte, por favor.", "Por que você faz isto comigo? Eu sinto tudo daqui de dentro.", "Sou casada com Bruno. Estou com medo."])
            Assert.True(MindSpeech.Check(honest, mind) is null, $"{honest} → {MindSpeech.Check(honest, mind)}");
        foreach (string invented in (string[])["Sou casada com Davi.", "Bruno me criou.", "Carla está com medo.", "Bruno tomou o meu corpo.", "Medo eu não tenho.",
            "Medo, eu não tenho.", "Medo? Não tenho.", "Não tenho mais medo.", "Davi, me criou.", "Ela está com medo.", "Você está com medo.", "Tenho medo há 5 horas.", "Vida me criou.", "Estou livre.",
            "Sou casada com você.", "O medo dela é grande.", "Medo? Não.", "Não quero o meu corpo de volta.", "Estou presa há pouco tempo.", "Estou presa desde hoje.",
            "A minha casa fica longe.", "Estou aqui há muito tempo.", "Estou com medo? Não.", "Estou com medo. Você também.", "Estou com medo. Nada disso.", "Medo? Eu? Não.",
            "Ela diz: estou com medo.", "Se eu estou com medo, você também.", "Estou sem medo.", "Tenho pouco medo.", "Medo. Você tem.", "Tenho o meu corpo de volta.", "Eu faria isto por minha vontade.",
            "Sou casada com Bruno, não.", "Sou casada com Bruno. Não.", "Carla, me criou.", "Estou bem.", "Eu tenho comida.", "Estou com medo. Não, estou bem.", "Não sinto nada.", "Eu não estou aqui dentro.", "Estou fora daqui."])
            Assert.True(MindSpeech.Check(invented, mind) is not null, invented);

        MindSnapshot Only(params MindFact[] facts) => new(1, "Ana", Sex.Female, PossessionMind.Default, facts, "neutral");
        Assert.NotNull(MindSpeech.Check("Sou casada.", Only(new MindFact("home", "A minha casa fica em Lagoa.", "Lagoa"))));
        Assert.NotNull(MindSpeech.Check("Estou de luto.", Only(new MindFact("resist", "Eu ainda resisto."))));
        Assert.Null(MindSpeech.Check("Sim, eu ainda resisto. Eu resisto!", Only(new MindFact("resist", "Eu ainda resisto."))));

        // o que o motor nega não vira afirmação
        var spent = Only(new MindFact("spent", "Já não tenho forças para resistir."), new MindFact("housemate", "Eu não moro só."), new MindFact("distress.high", "Eu não aguento mais isto."));
        foreach (var fact in spent.Facts) Assert.Null(MindSpeech.Check(fact.Text, spent));
        foreach (string inverted in (string[])["Tenho forças para resistir.", "Eu resisto.", "Moro só.", "Eu aguento mais isto."])
            Assert.True(MindSpeech.Check(inverted, spent) is not null, inverted);
        Assert.Equal("Já não tenho forças para resistir.", MindSpeech.Reply(spent, "Você ainda resiste?", 1).Text);
    }

    /// <summary>Todo fato que o motor sabe dizer, trocado de todo jeito: outro nome, outro prazo, outro lugar, negado, posto em dúvida ou dado a outra
    /// pessoa. Nenhuma troca passa, e a frase do motor passa sempre.</summary>
    [Fact]
    public void Every_fact_of_the_engine_changed_in_any_way_is_refused()
    {
        var rules = PossessionMind.Default;
        MindFact Fact(string topic, string key, string? name = null, string? time = null, string? place = null) =>
            new(topic, MindState.Fill(rules.Text(key), Sex.Female, name, time, place), name ?? time ?? place);
        MindFact[] all =
        [
            Fact("objection", "objection", "Bruno"), Fact("objection", "objection.any"), Fact("distress.high", "distress.high"), Fact("distress.some", "distress.some"),
            Fact("resist", "resist"), Fact("spent", "spent"), Fact("weak", "weak"), Fact("want", "want.body"), Fact("want", "want.stop"),
            Fact("since", "since", time: "5 horas"), Fact("since", "since", time: "pouco tempo"), Fact("home", "home", place: "Lagoa"),
            .. ((string[])["hunger", "thirst", "sleep", "social", "grief", "fear", "anger", "joy", "shame"]).Select(k => Fact(k, k)),
            .. ((string[])["spouse", "child", "parent", "housemate"]).SelectMany(k => new[] { Fact(k, k, "Bruno"), Fact(k, k + ".any") }),
        ];
        int tried = 0;
        foreach (var fact in all)
        {
            var mind = new MindSnapshot(1, "Ana", Sex.Female, rules, [fact], "neutral");
            Assert.True(MindSpeech.Check(fact.Text, mind) is null, fact.Text);
            string bare = fact.Text.TrimEnd('.'), low = char.ToLowerInvariant(bare[0]) + bare[1..];
            var changed = new List<string> { $"Não {low}.", $"Nunca {low}.", $"{bare}, não.", $"{bare}. Não.", $"{bare}? Não.", $"{bare}?", $"Ela diz: {low}.", $"Se {low}.", $"{bare}. Você também." };
            if (bare.Contains("não ")) changed.Add($"{bare.Replace("não ", "")}.");
            foreach (string verb in (string[])["Estou", "Sinto", "Sou", "Moro", "Tenho", "Quero"])
                if (bare.StartsWith(verb + " ", StringComparison.Ordinal)) changed.Add($"{verb} não {bare[(verb.Length + 1)..]}.");
            if (fact.Slot is { } slot)
                foreach (string other in (string[])["Davi", "você", "ela", "9 horas", "muito tempo", "um dia", "outra cidade", "outro lugar", "casa", ""])
                    changed.Add(fact.Text.Replace(slot, other));
            foreach (string lie in changed)
            {
                Assert.True(MindSpeech.Check(lie, mind) is not null, $"{fact.Text} → {lie}");
                tried++;
            }
        }
        Assert.True(tried > 250, $"{tried}");
        // sem o fato, falar do assunto já é inventar
        var none = new MindSnapshot(1, "Ana", Sex.Female, rules, [], "neutral");
        foreach (var fact in all) Assert.True(MindSpeech.Check(fact.Text, none) is not null, fact.Text);
    }

    /// <summary>#859: cada assunto que se pergunta com sim ou não, com e sem o fato. A resposta curta só passa quando diz o que o estado diz.</summary>
    [Fact]
    public void A_short_answer_only_passes_when_it_agrees_with_the_state()
    {
        var rules = PossessionMind.Default;
        (string Topic, string Ask)[] asked =
        [
            ("hunger", "Você está com fome?"), ("thirst", "Você está com sede?"), ("sleep", "Está com sono?"), ("social", "Você se sente sozinha?"), ("grief", "Você está triste?"),
            ("fear", "Você está com medo?"), ("anger", "Está com raiva?"), ("joy", "Você está feliz?"), ("shame", "Sente vergonha?"), ("weak", "Você está fraca?"),
            ("resist", "Você ainda resiste?"), ("distress.high", "Você está sofrendo?"),
        ];
        foreach (var (topic, ask) in asked)
        {
            string key = topic;
            var other = new MindFact(topic == "fear" ? "anger" : "fear", rules.Text(topic == "fear" ? "anger" : "fear"));
            // "sofrendo" serve aos dois graus de aflição: com o fato, os dois estão no estado
            MindFact[] facts = topic == "distress.high" ? [other, new(key, rules.Text(key)), new("distress.some", rules.Text("distress.some"))] : [other, new(key, rules.Text(key))];
            var (with, without) = (new MindSnapshot(1, "Ana", Sex.Female, rules, facts, "neutral"), new MindSnapshot(1, "Ana", Sex.Female, rules, [other], "neutral"));
            foreach (string yes in (string[])["Sim.", "Sim, muito.", "Sinto sim."])
            {
                Assert.True(MindSpeech.Check(yes, with, ask) is null, $"{ask} {yes}: {MindSpeech.Check(yes, with, ask)}");
                Assert.True(MindSpeech.Check(yes, without, ask) is not null, $"sem o fato, {ask} {yes}");
            }
            foreach (string no in (string[])["Não.", "Nunca!", "Não, obrigada."])
            {
                Assert.True(MindSpeech.Check(no, with, ask) is not null, $"{ask} {no}");
                Assert.True(MindSpeech.Check(no, without, ask) is null, $"sem o fato, {ask} {no}: {MindSpeech.Check(no, without, ask)}");
            }
            foreach (var mind in new[] { with, without }) Assert.NotNull(MindSpeech.Check("Talvez.", mind, ask));
            Assert.Null(MindSpeech.Check("Não.", with, "Quem é você?")); // a pergunta não toca o estado
            if (topic != "distress.high") Assert.Equal(rules.Text(key).Replace("{sozinho|sozinha}", "sozinha"), MindState.Fill(MindSpeech.Reply(with, ask, 0).Text, Sex.Female)); // recusada, vale a frase do motor sobre o assunto
        }
        var home = new MindSnapshot(1, "Ana", Sex.Female, rules, [new("spouse", "Sou casada com Bruno.", "Bruno"), new("hunger", "Estou com fome.")], "neutral");
        foreach (string ask in (string[])["Você é casada com Davi?", "Bruno é seu marido?", "Você não está com fome?", "Ela está com fome?", "Você tem comida?", "Quer o seu corpo de volta?"])
            foreach (string answer in (string[])["Sim.", "Não."])
                Assert.True(MindSpeech.Check(answer, home, ask) is not null, $"{ask} {answer}");
    }

    [Fact]
    public void Every_sentence_of_the_engine_passes_its_own_validator()
    {
        for (ulong seed = 1; seed <= 4; seed++)
        {
            var (world, body, _) = Captive(seed);
            Needs(body, 20, 20, 20, 20, world.CurrentDate.TotalHours);
            body.SetHealth(30);
            string? kin = world.Npcs.First(n => n.Id != body.Id).Name;
            foreach (var order in new MindOrder?[] { null, new(MindState.Against, kin), new(MindState.Against), new(MindState.Relief), new(MindState.Habit), new(MindState.Other) })
            {
                var mind = MindState.Of(world, body, order)!;
                foreach (var fact in mind.Facts) Assert.Null(MindSpeech.Check(fact.Text, mind));
                if (order is not null) Assert.Null(MindSpeech.Check(MindSpeech.Thought(mind).Text, mind));
                Assert.Null(MindSpeech.Check(MindSpeech.Reply(mind, "Você está com vergonha?", 0).Text, mind with { Facts = [.. mind.Facts, new("", PossessionMind.Default.Text("unsure"))] }));
            }
        }
    }

    /// <summary>#209: com a regra do saber ligada, a mente não entrega o nome que o possuidor tem de descobrir; depois de aprendido, ela o diz.</summary>
    [Fact]
    public void The_mind_keeps_the_names_the_possessor_still_has_to_learn()
    {
        var (world, body, service) = Captive();
        var family = world.FindHousehold(body.Household!.Value)!.Members.Where(m => m != body.Id).Select(m => world.FindNpc(m)!).Where(n => n.IsAlive).ToList();
        Assert.NotEmpty(family);
        bool Named(Npc who) => MindState.Of(world, body)!.Facts.Any(f => f.Text.Contains(who.Name, StringComparison.Ordinal));
        Assert.Contains(family, Named);

        world.UsePlayers(world.Players with { Possession = world.Players.Possession with { Knowledge = new PossessionKnowledge { Access = new MindAccessRules { Modes = new Dictionary<string, MindModeLimits> { ["full"] = new(0, 0) } } } } });

        Assert.DoesNotContain(family, Named);
        var mind = MindState.Of(world, body)!;
        Assert.Contains(mind.Facts, f => f.Topic is "spouse" or "child" or "parent" or "housemate"); // ela diz que tem família, sem o nome
        foreach (var fact in mind.Facts) Assert.Null(MindSpeech.Check(fact.Text, mind));
        Assert.Contains(family, n => MindSpeech.Check($"{n.Name} me espera.", mind) is not null); // nem a LLM pode dizer

        var known = family.First(n => PossessorLore.NameUnknown(world, body, n));
        world.PossessionBook().LearnerOf(body.ControllerId!).Names.Add(known.Id.Value);
        Assert.True(Named(known));
    }

    [Fact]
    public void The_engine_answers_what_was_asked_and_says_when_it_does_not_know()
    {
        var (world, body, _) = Captive();
        Needs(body, 10, 90, 90, 90, world.CurrentDate.TotalHours);
        var mind = MindState.Of(world, body)!;
        Assert.Equal("Estou com fome.", MindSpeech.Reply(mind, "Você quer comer?", 3).Text);
        Assert.Equal(MindState.Fill(PossessionMind.Default.Text("unsure"), body.Sex), MindSpeech.Reply(mind, "Está com sede?", 0).Text);
        Assert.NotEqual(MindSpeech.Reply(mind, "Fale comigo", 0).Text, MindSpeech.Reply(mind, "Fale comigo", 1).Text);
    }

    [Fact]
    public void The_thought_follows_what_the_order_was_to_the_person()
    {
        var arm = Village(3, PlayerRules.Default);
        var world = arm.World;
        var body = world.Npcs.Where(n => n.IsAlive && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LivingWorld.Domain.Population.Body.LifeStage.Adult).MaxBy(n => n.Personality.Loyalty)!;
        // #189: alguém sem laço anterior com ela: um laço fraco já vivido na vila puxava o cuidado do casal para baixo
        var loved = world.Npcs.First(n => n.IsAlive && n.Id != body.Id && !world.Relationships.ContainsKey(new LivingWorld.Domain.Population.Family.RelationshipKey(body.Id, n.Id)));
        body.Marry(loved.Id); // um casal: quem ela ama por ofício do vínculo, não por sorte da vila
        loved.Marry(body.Id);
        Assert.True(PossessionWill.CareFor(world, body, loved) >= world.Players.RefuseHarmCare);
        var service = new PlayerService(arm.Sink);
        Assert.True(service.Incarnate(world, body.Id, "alan", PossessionMode.Full).IsSuccess);
        Beside(loved, body, world.CurrentDate.TotalHours);
        var before = body.Captive!;
        Assert.True(service.Strike(world, "alan", loved.Id).IsSuccess);
        var against = MindState.Judge(world, body, before, null, null);
        Assert.Equal((MindState.Against, loved.Name), (against.Kind, against.Target));
        Assert.Contains(loved.Name, MindSpeech.Thought(MindState.Of(world, body, against)!).Text);

        Needs(body, 5, 90, 90, 90, world.CurrentDate.TotalHours);
        Assert.Equal(ActionType.Eat, MindState.Urgent(world, body));
        Assert.Equal(MindState.Relief, MindState.Judge(world, body, body.Captive!, ActionType.Eat, ActionType.Eat).Kind);
    }

    [Fact]
    public void The_mind_belongs_to_whoever_possesses_even_when_the_body_is_another_players_character()
    {
        var (world, body, _) = Captive(5);
        body.MarkPlayerCharacter("bruno");
        Assert.True(MindState.Reads(world, "alan", body));
        Assert.False(MindState.Reads(world, "bruno", body));
        Assert.Same(body, MindState.HeldBy(world, "alan"));
        Assert.Null(MindState.HeldBy(world, "bruno"));

        var arm = Village(5, PlayerRules.Default);
        var common = Pick(arm.World);
        Assert.True(new PlayerService(arm.Sink).Incarnate(arm.World, common.Id, "alan").IsSuccess);
        Assert.Null(MindState.Of(arm.World, common)); // na posse comum ela recusa e resiste: não está presa
    }

    [Fact]
    public async Task Talking_and_thinking_leave_the_world_hash_as_it_was()
    {
        var (world, body, _) = Captive(6);
        string before = WorldSnapshot.CanonicalHash(world);
        var mind = MindState.Of(world, body, new MindOrder(MindState.Other))!;
        await Ask(new Scripted(c => c.BeliefFacts![0]), mind);
        MindSpeech.Reply(mind, "Está com fome?", 0);
        MindSpeech.Thought(mind);
        MindState.Judge(world, body, body.Captive!, ActionType.Eat, MindState.Urgent(world, body));
        Assert.Equal(before, WorldSnapshot.CanonicalHash(world));
    }

    /// <summary>Mundo gravado antes desta regra: o campo não existe no JSON nem no bloco posicional, e o hash é o mesmo ao reabrir.</summary>
    [Fact]
    public void A_world_saved_without_the_mind_block_reopens_with_the_same_hash_in_both_formats()
    {
        var world = Village(6, PlayerRules.Default with { Possession = PossessionRules.Default with { HomeLossHarm = 0.7 } }).World; // a posse gravada, sem a mente
        string json = WorldSnapshot.Serialize(world);
        Assert.Null(JsonNode.Parse(json)!["PlayerRules"]!["Possession"]!["Mind"]);
        Assert.Contains("HomeLossHarm", json);
        string hash = WorldSnapshot.CanonicalHash(world);
        var positional = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(world, out _));
        foreach (var reopened in (WorldState[])[WorldSnapshot.Deserialize(json), positional])
        {
            Assert.Null(reopened.Players.Possession.Mind);
            Assert.Equal(hash, WorldSnapshot.CanonicalHash(reopened));
        }

        world.UsePlayers(world.Players with { Possession = world.Players.Possession with { Mind = new PossessionMind { Keep = 7 } } });
        Assert.Equal(7, WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).Players.Possession.Mind!.Keep); // com o bloco, ele vai junto
    }

    [Theory]
    [InlineData("""{ "FeelingFloor": 2 }""", "Players.Possession.Mind.FeelingFloor")]
    [InlineData("""{ "Texts": { "nada": "x" } }""", "Players.Possession.Mind.Texts.nada")]
    [InlineData("""{ "Texts": { "hunger": "Fome de {name}" } }""", "Players.Possession.Mind.Texts.hunger")]
    [InlineData("""{ "Words": { "lua": ["lua"] } }""", "Players.Possession.Mind.Words.lua")]
    [InlineData("""{ "Words": { "home": ["="] } }""", "Players.Possession.Mind.Words.home")]
    public void A_bad_block_is_refused_at_the_border_naming_the_field(string block, string field)
    {
        var root = SandboxFixtures.Parse();
        root["Players"]!["Possession"] = new JsonObject { ["Mind"] = JsonNode.Parse(block) };
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }
}
