using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#455 (AD-342): as falas da conversa do jogador vêm do motor, derivadas do estado (relação, metas, o que a pessoa sabe, hora), com o texto do catálogo
/// (<c>Social.dialogue</c>). Cada fala mapeia uma interação do catálogo social ou nenhuma; escolher é o interact de sempre (kind <c>dialogue</c>), pelo mesmo caminho dos NPCs.</summary>
public class DialogueOffers455Tests
{
    private const int Fine = 250;

    /// <summary>O sandbox inteiro (o casal, o comerciante, o marceneiro, Helena e Marcos, Dona Lúcia); o jogador é Marina, na calçada de casa, com <paramref name="name"/> ao lado.</summary>
    private static (WorldState World, PlayerService Service, Npc Body, Npc Other) Playing(string name, ulong seed = 455, Action<JsonObject>? edit = null)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        edit?.Invoke(root);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, _) = loaded.Value;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        var service = new PlayerService(new AllEvents());
        Assert.True(service.SetTickDelta(world, "alan", Fine).IsSuccess);
        var body = world.Npcs.Single(n => n.Name == "Marina");
        var other = world.Npcs.Single(n => n.Name == name);
        Assert.True(service.Incarnate(world, body.Id, "alan", PossessionMode.Full).IsSuccess);
        var door = PlayerGround.DoorOf(world.FindBuilding(world.FindHousehold(body.Household!.Value)!.Dwelling!.Value)!)!.Value;
        body.MoveTo(door.Door, 0);
        body.SetFine(new FinePose(door.Door.X * FinePose.PerCell + 500, door.Door.Y * FinePose.PerCell + 500, 0, 0, world.CurrentDate.TotalMilliseconds));
        if (other.Interior is not null) other.ExitBuilding();
        other.MoveTo(door.Door, 0);
        body.SetHunger(100, world.CurrentDate.TotalHours);
        Set(world, other, body, 0, 0);
        return (world, service, body, other);
    }

    private static void Set(WorldState world, Npc from, Npc to, double affection, double trust)
    {
        var rel = world.GetOrCreateRelationship(new RelationshipKey(from.Id, to.Id), 0);
        rel.Shift(RelationshipAxis.Affection, affection - rel.Affection);
        rel.Shift(RelationshipAxis.Trust, trust - rel.Trust);
    }

    private static IReadOnlyList<DialogueChoice> Offer(WorldState world, Npc body, Npc other) => DialogueOffers.For(world, body, other);

    private static string[] Ids(IReadOnlyList<DialogueChoice> choices) => choices.Select(c => c.Id).ToArray();

    [Fact]
    public void The_offer_changes_with_the_state_and_each_line_maps_one_catalog_interaction_or_none()
    {
        var (world, _, body, helena) = Playing("Dona Lúcia"); // a vizinha que não trabalha (sem vaga a oferecer)
        var catalog = world.ObjectCatalog!.Social!;

        var stranger = Offer(world, body, helena);
        Assert.Equal(["greet-morning", "news", "chat", "compliment", "bye"], Ids(stranger)); // 7h da manhã, desconhecida, sem fome, sem vaga onde ela trabalha
        Assert.StartsWith("Bom dia, Dona Lúcia", stranger[0].Text);
        Assert.True(stranger[^1].End);

        body.SetHunger(5, world.CurrentDate.TotalHours); // com fome: pedir comida (o convite para comer do catálogo)
        var hungry = Offer(world, body, helena);
        var food = hungry.Single(c => c.Id == "ask-food");
        Assert.Equal("eat-together", food.Interaction);
        Assert.Equal(DialogueOffers.Social, food.Effect);
        Assert.True(food.Available || !string.IsNullOrEmpty(food.Reason), "a que não vale traz o motivo do motor");

        Set(world, helena, body, 50, 35); // amigos: as opções de amizade (piada, abraço); o beijo, não
        var friends = Ids(Offer(world, body, helena));
        Assert.Contains("hug", friends);
        Assert.Contains("joke", friends);
        Assert.DoesNotContain("kiss", friends);

        foreach (var choice in Offer(world, body, helena))
        {
            Assert.True(choice.Interaction is null || catalog.Find(choice.Interaction) is not null, $"{choice.Id}: {choice.Interaction}");
            Assert.Equal(choice.Interaction is not null, choice.Effect == DialogueOffers.Social); // a interação social é o efeito só de quem tem uma
            Assert.True(choice.Available == choice.Reason is null, choice.Id);
        }
    }

    [Fact]
    public void Without_a_job_and_with_a_vacancy_where_the_other_works_the_offer_asks_for_work_and_choosing_applies()
    {
        var (world, service, body, marcos) = Playing("Marcos"); // Marcos é vigia no escritório (empregador 1), onde ainda há vaga de escritório
        Assert.Null(world.Careers!.JobOf(body.Id.Value));

        var work = Offer(world, body, marcos).Single(c => c.Id == "ask-work");
        Assert.Null(work.Interaction); // não é interação do catálogo social: é a candidatura
        Assert.Equal(DialogueOffers.Apply, work.Effect);
        Assert.Contains("Escritório", work.Text);
        Assert.DoesNotContain(Offer(world, body, world.Npcs.Single(n => n.Name == "Dona Lúcia")), c => c.Id == "ask-work"); // quem não trabalha não tem vaga a oferecer

        var chosen = service.Interact(world, "alan", DialogueOffers.Kind, marcos.Id.Value, "ask-work");
        Assert.True(chosen.IsSuccess, chosen.Error);
        Assert.Contains(chosen.Value!.Outcome, new[] { "going", "hired", "refused", "later", "interview", "done" });
        Assert.NotNull(world.Careers.SearchOf(body.Id.Value)); // a candidatura de sempre (a do jornal), pelo que ele contou
        if (world.Careers.SearchOf(body.Id.Value)!.PendingCareer is not null) // a caminho do empregador ou com entrevista marcada: não se pede a vaga duas vezes
            Assert.DoesNotContain(Offer(world, body, marcos), c => c.Id == "ask-work");
    }

    [Fact]
    public void Choosing_a_line_runs_the_social_interaction_the_npcs_use_and_an_unavailable_line_sends_nothing()
    {
        var (world, service, body, helena) = Playing("Helena");
        var compliment = Offer(world, body, helena).Single(c => c.Id == "compliment");
        Assert.Equal("compliment", compliment.Interaction);

        var said = service.Interact(world, "alan", DialogueOffers.Kind, helena.Id.Value, "compliment");
        Assert.True(said.IsSuccess, said.Error);
        Assert.Contains(said.Value!.Outcome, new[] { "done", "refused" });
        Assert.False(string.IsNullOrEmpty(said.Value.Note)); // a frase do catálogo, como na roda do E
        if (said.Value.Outcome == "done") Assert.Equal("compliment", body.BodyTask?.Use); // o corpo vai até ela e faz o gesto do catálogo: o mesmo SocialInteractions.Start da roda do E e dos NPCs

        var news = service.Interact(world, "alan", DialogueOffers.Kind, helena.Id.Value, "news");
        Assert.True(news.IsSuccess);
        Assert.Equal("said", news.Value!.Outcome); // só conversa: nada muda no mundo

        Assert.False(service.Interact(world, "alan", DialogueOffers.Kind, helena.Id.Value, "kiss").IsSuccess); // fora da oferta (desconhecida): 409

        var (w2, s2, b2, h2) = Playing("Helena");
        h2.SetCurrentAction(ActionType.Sleep, w2.CurrentDate.TotalHours);
        var chat = Offer(w2, b2, h2).Single(c => c.Id == "chat");
        Assert.False(chat.Available);
        Assert.Contains("dormindo", chat.Reason);
        var refused = s2.Interact(w2, "alan", DialogueOffers.Kind, h2.Id.Value, "chat");
        Assert.False(refused.IsSuccess);
        Assert.Contains("dormindo", refused.Error);
        Assert.Null(b2.BodyTask);
    }

    [Fact]
    public void A_debt_between_the_two_offers_paying_or_collecting_and_settles_by_the_income_rule()
    {
        var (world, service, body, helena) = Playing("Helena");
        world.FoodLedger().Debts = [new FoodDebt { Borrower = body.Id.Value, Lender = helena.Id.Value, Owed = 10, Lent = 10, SinceMs = 0 }];
        var pay = Offer(world, body, helena).Single(c => c.Id == "pay-debt");
        Assert.Contains("10 moedas", pay.Text);
        Assert.Equal(DialogueOffers.Repay, pay.Effect);
        long before = helena.Wallet.Amount, mine = body.Wallet.Amount;
        Assert.True(mine >= 10);

        var paid = service.Interact(world, "alan", DialogueOffers.Kind, helena.Id.Value, "pay-debt");
        Assert.True(paid.IsSuccess, paid.Error);
        Assert.Equal(before + 10, helena.Wallet.Amount);
        Assert.Equal(mine - 10, body.Wallet.Amount);
        Assert.Null(world.Food!.Debts);
        Assert.DoesNotContain(Offer(world, body, helena), c => c.Id is "pay-debt" or "collect-debt");

        world.FoodLedger().Debts = [new FoodDebt { Borrower = helena.Id.Value, Lender = body.Id.Value, Owed = 7, Lent = 7, SinceMs = 0 }];
        Assert.Contains("7 moedas", Offer(world, body, helena).Single(c => c.Id == "collect-debt").Text);
        var asked = service.Interact(world, "alan", DialogueOffers.Kind, helena.Id.Value, "collect-debt");
        Assert.True(asked.IsSuccess, asked.Error);
        Assert.Contains(asked.Value!.Outcome, new[] { "done", "refused" }); // ela paga só o que a renda pagaria (sem descer da reserva da casa)
    }

    [Fact]
    public void A_hurtful_last_interaction_offers_the_apology()
    {
        var (world, _, body, helena) = Playing("Helena");
        Assert.DoesNotContain(Offer(world, body, helena), c => c.Id == "apologize");
        world.GetOrCreateRelationship(new RelationshipKey(helena.Id, body.Id), 0).NoteSocial("argue", world.CurrentDate.TotalMilliseconds, accepted: true, actor: false);
        Assert.Equal("apologize", Offer(world, body, helena).Single(c => c.Id == "apologize").Interaction);
    }

    [Fact]
    public void Asking_for_a_relative_needs_one_living_elsewhere_that_the_other_person_knows()
    {
        var (world, _, body, helena) = Playing("Helena");
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        Assert.DoesNotContain(Offer(world, body, helena), c => c.Id == "ask-relative"); // o marido mora com ela
        var away = world.Households.Single(h => h.Members.Contains(world.Npcs.Single(n => n.Name == "Dona Lúcia").Id));
        world.FindHousehold(body.Household!.Value)!.RemoveMember(rafael.Id);
        away.AddMember(rafael.Id);
        rafael.JoinHousehold(away.Id);
        world.RemoveRelationship(new RelationshipKey(helena.Id, rafael.Id));
        Assert.DoesNotContain(Offer(world, body, helena), c => c.Id == "ask-relative"); // ela nunca o viu: não sabe dele

        world.GetOrCreateRelationship(new RelationshipKey(helena.Id, rafael.Id), 0);
        var ask = Offer(world, body, helena).Single(c => c.Id == "ask-relative");
        Assert.Contains("Rafael", ask.Text);
        Assert.Null(ask.Interaction); // só conversa: a resposta é do provedor de conversa, pelo que ela sabe
        Assert.Null(ask.Effect);
    }

    [Fact]
    public void The_same_situation_gives_the_same_list_and_reading_it_never_changes_the_world()
    {
        var (a, _, bodyA, otherA) = Playing("Rafael");
        var (b, _, bodyB, otherB) = Playing("Rafael");
        bodyA.SetHunger(5, a.CurrentDate.TotalHours);
        bodyB.SetHunger(5, b.CurrentDate.TotalHours);
        string hash = WorldSnapshot.CanonicalHash(a);

        var first = Offer(a, bodyA, otherA);
        Assert.Equal(first, Offer(a, bodyA, otherA));
        Assert.Equal(first, Offer(b, bodyB, otherB));
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(a)); // só lê
        Assert.Contains(first, c => c.Id == "kiss"); // o cônjuge: com a lista cheia, o que só a relação permite fica (o beijo) e sai o genérico
        Assert.Contains(first, c => c.Id == "ask-food");
        Assert.Contains(first, c => c.Id == "ask-work");
        Assert.Equal(a.ObjectCatalog!.Social!.Dialogue!.Max, first.Count);
        Assert.True(first[^1].End);
    }

    [Fact]
    public void A_world_without_the_dialogue_block_keeps_plain_lines_and_a_bad_line_names_the_field()
    {
        var (world, _, body, helena) = Playing("Helena", edit: r => LivingWorld.Tests.Unit.Cities.SandboxFixtures.WithoutFaith(r)["CatalogExtends"] = new JsonArray("home-life", "moods", "careers", "home-build", "clothes")); // sem vida social (nem a fé, #305)
        Assert.Null(world.ObjectCatalog!.Social);
        var plain = Offer(world, body, helena);
        Assert.Equal(["greet", "news", "offer-help", "tease", "bye"], Ids(plain)); // #1462: as falas padrão do dado (scenarios/catalog/dialogue.json), só conversa
        Assert.All(plain, c => Assert.True(c.Interaction is null && c.Effect is null or DialogueOffers.Talk));
        Assert.Single(plain, c => c.Text.StartsWith("Oi", StringComparison.Ordinal)); // uma saudação só
        Assert.InRange(plain.Count(c => !c.More), 3, 5);

        var bad = SandboxFixtures.Parse();
        bad["Social"] = JsonNode.Parse("""{"dialogue":{"lines":[{"id":"x","say":"Oi","topic":"nada"},{"id":"bye","say":"Tchau","end":true}]}}""");
        var loaded = ScenarioLoaderV2.LoadWorld(bad.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains("Social.dialogue.lines[0].topic", loaded.Error);
    }
}
