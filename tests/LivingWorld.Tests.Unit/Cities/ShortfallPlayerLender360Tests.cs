using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Shortfall360Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#360 (AD-306): o jogador como credor. A Dona Lúcia no aperto liga também para o corpo do jogador (Marina), pela mesma ordem de quem ela chama; quem decide é o jogador: a oferta "loan"
/// (emprestar, recusar) aparece na roda, e sem resposta em <c>ask.answerHours</c> conta como recusa. A dívida, a gratidão, o favor e a confiança na volta são os mesmos do empréstimo do NPC.</summary>
public class ShortfallPlayerLender360Tests
{
    /// <summary>A Dona Lúcia sem nada, o corpo da Marina conduzido e com moeda; com <paramref name="helena"/>, a Helena também tem laço com ela (abaixo do da Marina: é chamada depois). Todos aceitariam.</summary>
    private static (Broke B, Npc Marina, Npc Helena) Setup(bool helena, bool answer = true)
    {
        var b = Penniless(WithShortfall(s =>
        {
            s.Remove("tab");
            s["ask"]!["accept"]!["base"] = 1;
            if (!answer) s["ask"]!.AsObject().Remove("answerHours");
        }), body: true, hour: 15, seed: 275);
        var world = b.Run.World;
        long now = world.CurrentDate.TotalMilliseconds;
        world.RemoveRelationshipsOf(b.Lucia.Id);
        var marina = b.Run.Marina;
        var other = world.Npcs.Single(n => n.Name == "Helena");
        foreach (var (who, affection) in new[] { (marina, 60.0), (other, helena ? 50.0 : 0) })
        {
            who.CreditWallet(new Money(1000));
            who.SetCurrentActionAtMs(ActionType.Idle, now);
            if (affection > 0) world.GetOrCreateRelationship(new RelationshipKey(who.Id, b.Lucia.Id), world.CurrentDate.TotalHours).Shift(RelationshipAxis.Affection, affection);
        }

        return (b, marina, other);
    }

    private static InteractionOffer? Call(WorldState world, Npc marina, Npc lucia) =>
        PlayerInteractions.Offers(world, marina).SingleOrDefault(o => o.Kind == PlayerInteractions.LoanKind && o.Id == lucia.Id.Value);

    [Fact]
    public void She_calls_the_player_who_lends_and_the_same_debt_gratitude_and_repayment_follow()
    {
        var (b, marina, _) = Setup(helena: false);
        var (world, lucia) = (b.Run.World, b.Lucia);
        long now = world.CurrentDate.TotalMilliseconds, hers = marina.Wallet.Amount;

        Assert.Null(Shortfall.Ask(world, Ctx(world), lucia, b.Home, 30, now)); // ninguém emprestou ainda: o jogador decide
        var offer = Call(world, marina, lucia);
        Assert.NotNull(offer);
        Assert.Equal([PlayerInteractions.LendVerb, PlayerInteractions.RefuseVerb], offer!.Verbs);
        Assert.StartsWith("Emprestar ", offer.Uses![0].Name); // a frase do dado
        Assert.Null(world.Food!.Debts);
        Assert.Null(Shortfall.Ask(world, Ctx(world), lucia, b.Home, 30, now + 13 * WorldMillis.PerHour)); // esperando a resposta, ela não liga de novo
        Assert.Single(world.Food.Requests!);

        var lent = PlayerInteractions.Interact(world, Ctx(world), marina, PlayerInteractions.LoanKind, lucia.Id.Value, PlayerInteractions.LendVerb);
        Assert.True(lent.IsSuccess, lent.Error);
        long amount = lent.Value!.Value;
        Assert.InRange(amount, 1, 30);
        Assert.Equal((hers - amount, amount), (marina.Wallet.Amount, lucia.Wallet.Amount));
        Assert.Null(world.Food.Requests);
        Assert.Null(Call(world, marina, lucia)); // respondido, a oferta some
        var loan = Assert.Single(world.Food.Debts!);
        Assert.True(!loan.Tab && loan.Lender == marina.Id.Value && loan.Owed == amount);
        var ask = Shortfall.RulesOf(world)!.Ask!;
        var mine = world.Relationships[new RelationshipKey(lucia.Id, marina.Id)];
        Assert.Equal((ask.Gratitude, ask.Debt), (mine.Affection, mine.Debt)); // a mesma gratidão e o mesmo favor do empréstimo do NPC

        lucia.CreditWallet(new Money(500)); // a renda
        Shortfall.OnIncome(world, lucia, now + 14 * WorldMillis.PerHour);
        Assert.Null(world.Food.Debts);
        Assert.Equal(hers, marina.Wallet.Amount);
        Assert.Equal(ask.RepaidTrust, world.Relationships[new RelationshipKey(marina.Id, lucia.Id)].Trust); // pagou: o jogador passa a confiar mais nela
        Assert.Equal(0.0, mine.Debt);
    }

    [Fact]
    public void The_player_refuses_and_she_calls_the_next_who_lends()
    {
        var (b, marina, helena) = Setup(helena: true);
        var (world, lucia) = (b.Run.World, b.Lucia);
        long now = world.CurrentDate.TotalMilliseconds, mine = marina.Wallet.Amount;
        Assert.Null(Shortfall.Ask(world, Ctx(world), lucia, b.Home, 30, now));
        Assert.NotNull(Call(world, marina, lucia)); // a Marina tem o laço maior: é chamada primeiro

        var no = PlayerInteractions.Interact(world, Ctx(world), marina, PlayerInteractions.LoanKind, lucia.Id.Value, PlayerInteractions.RefuseVerb);
        Assert.True(no.IsSuccess, no.Error);
        Assert.Equal(mine, marina.Wallet.Amount);
        var loan = Assert.Single(world.Food!.Debts!);
        Assert.Equal(helena.Id.Value, loan.Lender); // a recusa do jogador vale como a de um NPC: a ligação segue
        Assert.False(PlayerInteractions.Interact(world, Ctx(world), marina, PlayerInteractions.LoanKind, lucia.Id.Value, PlayerInteractions.LendVerb).IsSuccess); // o pedido já caiu
    }

    [Fact]
    public void Without_an_answer_by_the_deadline_it_counts_as_a_refusal()
    {
        var (b, marina, helena) = Setup(helena: true);
        var (world, lucia) = (b.Run.World, b.Lucia);
        long now = world.CurrentDate.TotalMilliseconds;
        var ask = Shortfall.RulesOf(world)!.Ask!;
        Assert.True(ask.AnswerHours > 0);
        Assert.Null(Shortfall.Ask(world, Ctx(world), lucia, b.Home, 30, now));

        Shortfall.Hourly(world, now + (long)(ask.AnswerHours * WorldMillis.PerHour) - WorldMillis.PerHour);
        Assert.NotNull(Call(world, marina, lucia)); // dentro do prazo, ainda espera
        Assert.Null(world.Food!.Debts);

        Shortfall.Hourly(world, now + (long)(ask.AnswerHours * WorldMillis.PerHour));
        Assert.Null(Call(world, marina, lucia));
        Assert.Null(world.Food.Requests);
        Assert.Equal(helena.Id.Value, Assert.Single(world.Food.Debts!).Lender);
    }

    [Fact]
    public void Without_the_answer_deadline_in_the_data_the_player_is_not_asked()
    {
        var (b, marina, helena) = Setup(helena: true, answer: false);
        var (world, lucia) = (b.Run.World, b.Lucia);
        var lent = Shortfall.Ask(world, Ctx(world), lucia, b.Home, 30, world.CurrentDate.TotalMilliseconds);
        Assert.Equal(helena.Id, lent!.Value.Lender.Id); // controle: o corpo do jogador fica de fora, como antes
        Assert.Null(Call(world, marina, lucia));
        Assert.Null(world.Food!.Requests);
    }

    [Fact]
    public void A_bad_answer_deadline_fails_the_load_and_the_pending_call_survives_the_snapshot()
    {
        var root = SandboxFixtures.Parse();
        WithShortfall(s => s["ask"]!["answerHours"] = 0)(root);
        Assert.Contains("Shopping.shortfall.ask.answerHours", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);

        var (b, _, _) = Setup(helena: false);
        var world = b.Run.World;
        Assert.Null(Shortfall.Ask(world, Ctx(world), b.Lucia, b.Home, 30, world.CurrentDate.TotalMilliseconds));
        var loaded = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Single(loaded.Food!.Requests!);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(loaded));
    }
}
