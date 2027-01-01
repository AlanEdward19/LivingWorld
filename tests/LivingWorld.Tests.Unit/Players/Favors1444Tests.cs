using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Favors;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1444: os pedidos entre moradores nascem de uma necessidade real, têm prazo e mudam a vida dos dois; quem o jogador conduz segue a mesma regra.</summary>
public class Favors1444Tests
{
    private static readonly FavorRules Rules = FavorBook.Rules;

    /// <summary>Quem o jogador conduz e um vizinho crescido, de outra casa, lado a lado e amigos; ninguém mais no mundo precisa de nada.</summary>
    private static (Arm Arm, Npc Me, Npc Friend, Household Theirs) Pair(ulong seed = 1)
    {
        var (arm, me, _) = PlayerControlTests.Body(seed, null, PlayerRules.Default);
        var w = arm.World;
        foreach (var home in w.Households) Fill(w, home, 5000);
        foreach (var npc in w.AliveNpcIndex.Alive) npc.SetSocial(100, w.CurrentDate.TotalHours);
        w.RestoreFavors(null); // os pedidos dos dias da vila antes do teste
        var theirs = w.Households.First(h => h is { IsEmpty: false } && h.Id != me.Household && h.City == me.City && w.FindNpc(h.Head) is { IsAlive: true, ControllerId: null } head
            && FavorNeeds.Grown(w, head));
        var friend = w.FindNpc(theirs.Head)!;
        friend.MoveTo(me.CurrentLocation, w.CurrentDate.TotalHours);
        friend.RewritePersonality(Personality.Create(80, 80, 80, 80, 80, 80, 80, 80, 80, 80).Value!); // leal: o laço vale por inteiro
        Befriend(w, friend, me);
        Befriend(w, me, friend);
        return (arm, me, friend, theirs);
    }

    private static void Befriend(WorldState w, Npc a, Npc b)
    {
        foreach (var other in w.RelationshipTargetsOf(a.Id).ToList()) if (other != b.Id) w.RemoveRelationship(new RelationshipKey(a.Id, other));
        var bond = w.GetOrCreateRelationship(new RelationshipKey(a.Id, b.Id), w.CurrentDate.TotalHours);
        for (int i = 0; i < 30; i++) bond.ApplyEvent(RelationshipEventType.Help, w.FamilyRules);
    }

    private static void Fill(WorldState w, Household home, long food)
    {
        var type = new ResourceType(w.EconomyRules.FoodResourceId);
        home.Withdraw(type, home.Stock.GetValueOrDefault(type));
        if (food > 0) home.Deposit(type, food);
    }

    private static long Food(WorldState w, Household home) => home.Stock.GetValueOrDefault(new ResourceType(w.EconomyRules.FoodResourceId));

    /// <summary>A casa sem comida, seca ou guardada, e sem moeda.</summary>
    private static void Starve(WorldState w, Household home)
    {
        foreach (var good in home.Stock.Keys.ToList()) home.Withdraw(good, home.Stock[good]);
        foreach (var id in home.Members) if (w.FindNpc(id) is { } n) n.TryDebitWallet(n.Wallet);
    }

    private static Favor Asked(Arm arm, Npc from, string kind)
    {
        FavorBook.Daily(arm.World, arm.Ctx);
        return Assert.Single(arm.World.Favors!.Entries, f => f.From == from.Id.Value && f.Kind == kind);
    }

    private static Result<InteractionResult> Say(Arm arm, Npc me, long id, string verb) => PlayerInteractions.Interact(arm.World, arm.Ctx, me, FavorBook.Kind, id, verb);

    private static void Later(Arm arm, int days)
    {
        for (int h = 0; h < days * arm.World.Calendar.HoursPerDay; h++) { foreach (var home in arm.World.Households) if (Food(arm.World, home) > 0) Fill(arm.World, home, 5000); arm.Clock.Run(arm.World, 1); }
    }

    [Fact]
    public void Without_a_real_need_nobody_asks_for_anything()
    {
        var (arm, _, friend, _) = Pair();
        Assert.DoesNotContain(FavorNeeds.All(arm.World, Rules, friend), n => n.Kind == FavorKinds.Food);
        FavorBook.Daily(arm.World, arm.Ctx);
        Assert.DoesNotContain(arm.World.Favors?.Entries ?? [], f => f.Kind == FavorKinds.Food);
    }

    [Fact]
    public void Hunger_makes_a_neighbour_ask_and_keeping_the_promise_moves_the_food_and_the_bond()
    {
        var (arm, me, friend, theirs) = Pair();
        var w = arm.World;
        Starve(w, theirs);
        var favor = Asked(arm, friend, FavorKinds.Food);
        Assert.Equal(OathState.Asked, favor.Of(me.Id.Value)!.State); // quem o jogador conduz não responde sozinho
        var card = Assert.Single(FavorsView.For(w, me).Cards);
        Assert.Equal("open", card.State);
        Assert.Contains($"{favor.Amount} porções", card.Text, StringComparison.Ordinal);

        Assert.True(Say(arm, me, favor.Id, FavorBook.Accept).IsSuccess);
        var goal = Assert.Single(PlayerGoals.Of(w, me), g => g.Kind == $"favor.{favor.Id}");
        Assert.NotNull(goal.Step);
        long mine = Food(w, w.FindHousehold(me.Household!.Value)!), asked = favor.Amount, before = Food(w, theirs);
        Assert.Contains(LifeRequests.WithPerson(w, me, friend), u => u.Id == $"favor:{favor.Id}");
        Assert.True(LifeRequests.Do(w, arm.Ctx, me, friend.Id.Value, $"favor:{favor.Id}").IsSuccess);
        Assert.Equal(mine - asked, Food(w, w.FindHousehold(me.Household!.Value)!)); // a comida saiu da despensa dele
        Assert.Equal(before + asked, Food(w, theirs));
        Assert.False(favor.Open);
        Assert.Equal(OathState.Kept, favor.Of(me.Id.Value)!.State);
        Assert.Contains(arm.Sink.Events, e => e.Kind == WorldEventKind.AidGiven && e.Payload.StartsWith($"{me.Id.Value}|{friend.Id.Value}|", StringComparison.Ordinal));
        Assert.DoesNotContain(PlayerGoals.Of(w, me), g => g.Kind == $"favor.{favor.Id}");
    }

    [Fact]
    public void A_broken_promise_leaves_a_grudge_and_a_bad_name_and_giving_notice_does_not()
    {
        foreach (bool notice in new[] { false, true })
        {
            var (arm, me, friend, theirs) = Pair();
            Starve(arm.World, theirs);
            var favor = Asked(arm, friend, FavorKinds.Food);
            Assert.True(Say(arm, me, favor.Id, FavorBook.Accept).IsSuccess);
            if (notice) Assert.True(Say(arm, me, favor.Id, FavorBook.Quit).IsSuccess);
            var oath = favor.Of(me.Id.Value)!;
            oath.ByTick = arm.Ctx.CurrentTick;
            FavorBook.Daily(arm.World, arm.Ctx);
            Assert.Equal(notice ? OathState.Refused : OathState.Broken, oath.State);
            Assert.Equal(notice, arm.World.Crime?.GrudgeOf(friend.Id.Value, me.Id.Value) is null);
        }
    }

    [Fact]
    public void Someone_else_can_solve_it_first_and_the_promise_is_released_without_blame()
    {
        var (arm, me, friend, theirs) = Pair();
        Starve(arm.World, theirs);
        var favor = Asked(arm, friend, FavorKinds.Food);
        Assert.True(Say(arm, me, favor.Id, FavorBook.Accept).IsSuccess);
        Fill(arm.World, theirs, 500);
        FavorBook.Daily(arm.World, arm.Ctx);
        Assert.False(favor.Open);
        Assert.Equal(OathState.Freed, favor.Of(me.Id.Value)!.State);
        Assert.Equal("over", Assert.Single(FavorsView.For(arm.World, me).Cards).State);
        Assert.Null(arm.World.Crime?.GrudgeOf(friend.Id.Value, me.Id.Value));
    }

    [Fact]
    public void A_lie_pays_at_once_and_comes_out_when_the_need_is_still_there()
    {
        var (arm, me, friend, _) = Pair();
        var w = arm.World;
        w.Crime!.Grudges.Clear();
        var target = w.Npcs.First(n => n.IsAlive && n.City == friend.City && n.Id != me.Id && n.Id != friend.Id && n.Household != friend.Household && n.Household != me.Household && FavorNeeds.OfAge(w, n));
        Violence.AddGrudge(w, friend.Id.Value, target.Id.Value, "vinganca", 90, arm.Ctx.CurrentTick);
        friend.CreditWallet(new Money(1000));
        var favor = Asked(arm, friend, FavorKinds.Revenge);
        Assert.Contains(target.Name, Assert.Single(FavorsView.For(w, me).Cards).Text, StringComparison.Ordinal);
        long reward = favor.Of(me.Id.Value)!.Reward;
        Assert.True(Say(arm, me, favor.Id, FavorBook.Haggle).IsSuccess);
        Assert.True(favor.Of(me.Id.Value)!.Reward > reward); // negociar sobe a oferta, uma vez só
        Assert.False(Say(arm, me, favor.Id, FavorBook.Haggle).IsSuccess);
        reward = favor.Of(me.Id.Value)!.Reward;
        long wallet = me.Wallet.Amount;
        Assert.True(Say(arm, me, favor.Id, FavorBook.Accept).IsSuccess);
        Assert.True(Say(arm, me, favor.Id, FavorBook.Claim).IsSuccess);
        Assert.Equal(wallet + reward, me.Wallet.Amount);
        FavorBook.Daily(w, arm.Ctx);
        Assert.Equal(OathState.Caught, favor.Of(me.Id.Value)!.State);
        Assert.Equal(wallet, me.Wallet.Amount);
        Assert.NotNull(w.Crime.GrudgeOf(friend.Id.Value, me.Id.Value));
        Assert.True(favor.Open); // ainda precisa: procura outra pessoa
    }

    [Fact]
    public void The_blow_that_was_asked_for_is_seen_whoever_strikes_and_children_are_never_part_of_revenge()
    {
        var (arm, me, friend, _) = Pair();
        var w = arm.World;
        w.Crime!.Grudges.Clear();
        var target = w.Npcs.First(n => n.IsAlive && n.City == friend.City && n.Id != me.Id && n.Id != friend.Id && n.Household != friend.Household && n.Household != me.Household && FavorNeeds.OfAge(w, n));
        var child = w.Npcs.First(n => n.IsAlive && n.AgeYears(w.CurrentDate) < 14);
        Violence.AddGrudge(w, friend.Id.Value, child.Id.Value, "vinganca", 95, arm.Ctx.CurrentTick);
        Assert.DoesNotContain(FavorNeeds.All(w, Rules, friend), n => n.Kind == FavorKinds.Revenge);
        Violence.AddGrudge(w, friend.Id.Value, target.Id.Value, "vinganca", 90, arm.Ctx.CurrentTick);
        var favor = Asked(arm, friend, FavorKinds.Revenge);
        Strike(arm, me, target);
        Assert.True(favor.Open); // sem promessa, o golpe é só um golpe
        Assert.True(Say(arm, me, favor.Id, FavorBook.Accept).IsSuccess);
        Strike(arm, me, target);
        Assert.Equal(OathState.Kept, favor.Of(me.Id.Value)!.State);
    }

    /// <summary>A vila trata alguém como adulto aos 15; na vingança contam os 18 anos de quem pede, de quem ajuda e do alvo.</summary>
    [Theory]
    [InlineData("from", 15)]
    [InlineData("from", 17)]
    [InlineData("helper", 15)]
    [InlineData("helper", 17)]
    [InlineData("target", 15)]
    [InlineData("target", 17)]
    public void Nobody_under_eighteen_asks_for_revenge_takes_it_or_is_its_target(string who, int age)
    {
        var (arm, me, friend, _) = Pair();
        var w = arm.World;
        w.Crime!.Grudges.Clear();
        var target = Stranger(w, friend, me);
        var young = who switch { "from" => friend, "helper" => me, _ => target };
        foreach (var npc in new[] { me, friend, target }) Aged(w, npc, 30);
        Violence.AddGrudge(w, friend.Id.Value, target.Id.Value, "vinganca", 90, arm.Ctx.CurrentTick);
        var of = new Favor { Kind = FavorKinds.Revenge, From = friend.Id.Value, Subject = target.Id.Value };
        bool Possible() => FavorNeeds.All(w, Rules, friend).Exists(n => n.Kind == FavorKinds.Revenge) && FavorBook.CanAsk(w, of, friend, me);
        Assert.True(Possible());
        Aged(w, young, 18);
        Assert.True(Possible());
        Aged(w, young, age);
        Assert.True(FavorNeeds.Grown(w, young)); // adulto para a vila
        Assert.False(Possible());
        FavorBook.Daily(w, arm.Ctx);
        Assert.DoesNotContain(w.Favors?.Entries ?? [], f => f.Kind == FavorKinds.Revenge && (who != "helper" || f.Of(me.Id.Value) is not null));

    }

    /// <summary>Um poder pode devolver anos a alguém com o pedido já de pé: daí em diante ninguém aceita, mente, bate ou recebe por ele, e quem prometeu fica livre sem culpa.</summary>
    [Theory]
    [InlineData("from", 15)]
    [InlineData("from", 17)]
    [InlineData("helper", 15)]
    [InlineData("helper", 17)]
    [InlineData("target", 15)]
    [InlineData("target", 17)]
    public void A_standing_revenge_falls_when_any_of_the_three_is_under_eighteen_again(string who, int age)
    {
        foreach (bool promised in new[] { false, true })
        {
            var (arm, me, friend, _) = Pair();
            var w = arm.World;
            w.Crime!.Grudges.Clear();
            var target = Stranger(w, friend, me);
            foreach (var npc in new[] { me, friend, target }) Aged(w, npc, 30);
            friend.CreditWallet(new Money(1000));
            Violence.AddGrudge(w, friend.Id.Value, target.Id.Value, "vinganca", 90, arm.Ctx.CurrentTick);
            var favor = Asked(arm, friend, FavorKinds.Revenge);
            var oath = favor.Of(me.Id.Value)!;
            if (promised) Assert.True(Say(arm, me, favor.Id, FavorBook.Accept).IsSuccess);
            target.MoveTo(me.CurrentLocation, w.CurrentDate.TotalHours);
            Aged(w, who switch { "from" => friend, "helper" => me, _ => target }, age);
            long wallet = me.Wallet.Amount;
            var before = oath.State;

            Assert.Empty(Assert.Single(FavorsView.For(w, me).Cards).Choices);
            foreach (string verb in new[] { FavorBook.Accept, FavorBook.Haggle, FavorBook.Claim }) Assert.False(Say(arm, me, favor.Id, verb).IsSuccess);
            Assert.DoesNotContain(PlayerGoals.Of(w, me), g => g.Kind == $"favor.{favor.Id}");
            Strike(arm, me, target);
            Assert.Equal(before, oath.State);
            if (who == "helper") Assert.NotNull(FavorBook.Fulfil(w, arm.Ctx, Rules, favor, oath, friend, me)); // nos outros, quem encerra é a conferência do dia

            oath.ByTick = arm.Ctx.CurrentTick; // venceu: não é promessa quebrada
            FavorBook.Daily(w, arm.Ctx);
            Assert.Equal(OathState.Freed, oath.State);
            Assert.Equal(wallet, me.Wallet.Amount);
            Assert.Null(w.Crime.Grudges.Find(g => g.Holder == friend.Id.Value && g.Target == me.Id.Value && g.Motive == "promessa"));
        }
    }

    /// <summary>Dois jogadores: o pedido espera a resposta do outro, e só o dono da carteira sobe a própria oferta.</summary>
    [Fact]
    public void Between_two_players_the_answer_is_still_to_come_and_nobody_raises_the_others_offer()
    {
        var (arm, me, friend, _) = Pair();
        var w = arm.World;
        w.Crime!.Grudges.Clear();
        var target = Stranger(w, friend, me);
        foreach (var npc in new[] { me, friend, target }) Aged(w, npc, 30);
        friend.CreditWallet(new Money(1000));
        Violence.AddGrudge(w, friend.Id.Value, target.Id.Value, "vinganca", 90, arm.Ctx.CurrentTick);
        Assert.True(friend.Incarnate("other-player").IsSuccess);
        string said = FavorBook.PlayerAsks(w, arm.Ctx, friend, me, FavorBook.Paying + FavorKinds.Revenge).Value!;
        Assert.StartsWith("done|", said, StringComparison.Ordinal);
        Assert.Contains("ainda vai responder", said, StringComparison.Ordinal);
        var favor = Assert.Single(w.Favors!.Entries, f => f.Kind == FavorKinds.Revenge);
        var oath = favor.Of(me.Id.Value)!;
        Assert.Equal(OathState.Asked, oath.State);
        long offer = oath.Reward;
        Assert.True(offer > 0);
        Assert.DoesNotContain(Assert.Single(FavorsView.For(w, me).Cards).Choices, c => c.Verb == FavorBook.Haggle);
        Assert.False(Say(arm, me, favor.Id, FavorBook.Haggle).IsSuccess);
        Assert.Equal(offer, oath.Reward);
    }

    private static void Aged(WorldState w, Npc npc, int years) =>
        typeof(Npc).GetProperty(nameof(Npc.BirthDate))!.SetValue(npc, w.CurrentDate.AddHours(-(years * (long)w.Calendar.HoursPerYear + w.Calendar.HoursPerDay)));

    /// <summary>O golpe da luta de sempre: é ela que avisa o livro dos pedidos.</summary>
    private static void Strike(Arm arm, Npc who, Npc whom) => Violence.Wound(arm.World, arm.Ctx, who, whom, "vinganca", 1, false, arm.Ctx.OneShot("favor-test"), false);

    private static Npc Stranger(WorldState w, params Npc[] not) => w.Npcs.First(n => n.IsAlive && n.City == not[0].City && not.All(x => x.Id != n.Id && x.Household != n.Household) && FavorNeeds.Grown(w, n));

    /// <summary>Uma morte que <paramref name="knower"/> já sabe e <paramref name="waiting"/> ainda não.</summary>
    private static Npc Unheard(WorldState w, Npc knower, LifeEventKind kind, params Npc[] waiting)
    {
        var dead = Stranger(w, [knower, .. waiting]);
        w.DeathNewsBook().Entries.Add(new Simulation.Cognition.UnheardDeath
        {
            Dead = dead.Id.Value,
            Tick = w.CurrentDate.TotalHours,
            Found = true,
            Knowers = [knower.Id.Value],
            Waiting = [.. waiting.Select(n => new Simulation.Cognition.DeathMourner { Id = n.Id.Value, Kind = kind, Scale = 1 })]
        });
        return dead;
    }

    [Fact]
    public void The_news_is_carried_once_paid_once_and_never_asked_of_who_is_waiting_for_it()
    {
        var (arm, me, friend, _) = Pair();
        var w = arm.World;
        var waiter = Stranger(w, me, friend);
        Unheard(w, friend, LifeEventKind.FriendDied, waiter);
        friend.CreditWallet(new Money(1000));
        var favor = Asked(arm, friend, FavorKinds.News);
        long reward = favor.Of(me.Id.Value)!.Reward, wallet = me.Wallet.Amount;
        Assert.True(reward > 0);
        Assert.True(Say(arm, me, favor.Id, FavorBook.Accept).IsSuccess);
        Assert.True(Say(arm, me, favor.Id, FavorBook.Claim).IsSuccess); // mente, recebe...
        Simulation.Cognition.DeathNews.HeardOf(w, arm.Ctx, favor.Subject, waiter, me.Id.Value); // ...e depois conta de verdade
        Assert.Equal(OathState.Kept, favor.Of(me.Id.Value)!.State);
        Assert.Equal(wallet + reward, me.Wallet.Amount);

        var (other, mine, asker, _) = Pair();
        Unheard(other.World, asker, LifeEventKind.SiblingDied, Stranger(other.World, mine, asker), mine);
        FavorBook.Daily(other.World, other.Ctx);
        Assert.All(other.World.Favors!.Entries, f => Assert.Null(f.Of(mine.Id.Value)));
    }

    [Fact]
    public void Giving_all_one_has_keeps_the_promise_and_the_coins_close_the_need_at_once()
    {
        var (arm, me, friend, theirs) = Pair();
        var w = arm.World;
        Starve(w, theirs);
        var favor = Asked(arm, friend, FavorKinds.Food);
        Assert.True(Say(arm, me, favor.Id, FavorBook.Accept).IsSuccess);
        Fill(w, w.FindHousehold(me.Household!.Value)!, 1);
        Assert.True(LifeRequests.Do(w, arm.Ctx, me, friend.Id.Value, $"favor:{favor.Id}").IsSuccess);
        Assert.Equal((true, OathState.Kept), (favor.Open, favor.Of(me.Id.Value)!.State)); // deu o que tinha; falta o resto, com outra pessoa
        Assert.False(LifeRequests.Do(w, arm.Ctx, me, friend.Id.Value, $"favor:{favor.Id}").IsSuccess);

        (arm, me, friend, theirs) = Pair();
        w = arm.World;
        Starve(w, theirs);
        Fill(w, theirs, 1);
        favor = Asked(arm, friend, FavorKinds.Food);
        Assert.True(Say(arm, me, favor.Id, FavorBook.Accept).IsSuccess);
        Fill(w, w.FindHousehold(me.Household!.Value)!, 0);
        me.CreditWallet(new Money(100_000));
        long wallet = me.Wallet.Amount, missing = favor.Amount;
        Assert.True(LifeRequests.Do(w, arm.Ctx, me, friend.Id.Value, $"favor:{favor.Id}").IsSuccess);
        Assert.False(favor.Open);
        Assert.Equal(missing * FavorNeeds.UnitPrice(w), wallet - me.Wallet.Amount);
    }

    [Fact]
    public void A_false_excuse_can_come_out_after_the_answer_and_a_true_one_never_does()
    {
        foreach (bool could in new[] { true, false })
        {
            bool caught = false;
            for (int day = 0; day < 12 && !caught; day++) // cada volta é outro dia: outro sorteio
            {
                var (arm, me, friend, theirs) = Pair();
                Starve(arm.World, theirs);
                var favor = Asked(arm, friend, FavorKinds.Food);
                favor.Id = 1000 + day;
                Assert.True(Say(arm, me, favor.Id, FavorBook.Excuse).IsSuccess);
                favor.Of(me.Id.Value)!.AtTick -= 100; // demorou a responder: a janela conta da resposta
                if (!could) { Fill(arm.World, arm.World.FindHousehold(me.Household!.Value)!, 0); me.TryDebitWallet(me.Wallet); }
                FavorBook.Daily(arm.World, arm.Ctx);
                caught = favor.Of(me.Id.Value)!.State == OathState.Caught;
            }
            Assert.Equal(could, caught);
        }
    }

    [Fact]
    public void The_player_pays_only_if_he_offers_and_can_ask_again_after_a_few_days()
    {
        var (arm, me, friend, _) = Pair();
        var w = arm.World;
        me.CreditWallet(new Money(1000));
        w.AddInfection(new Domain.Health.Infection(me.Id, 1, arm.Ctx.CurrentTick) { Symptomatic = true, Bedridden = true });
        var uses = LifeRequests.WithPerson(w, me, friend).Select(u => u.Id).ToList();
        Assert.Contains("ask-favor:sick", uses);
        Assert.Contains("ask-favor:pay-sick", uses);
        LifeRequests.Do(w, arm.Ctx, me, friend.Id.Value, "ask-favor:sick");
        var favor = Assert.Single(w.Favors!.Entries, f => f.From == me.Id.Value);
        Assert.Equal(0, favor.Of(friend.Id.Value)!.Reward);
        Assert.DoesNotContain(FavorsView.For(w, me).Needs, n => n.Kind == FavorKinds.Sick);

        favor.EndTick = favor.UntilTick = arm.Ctx.CurrentTick; // ninguém veio
        Assert.DoesNotContain(LifeRequests.WithPerson(w, me, friend), u => u.Id.StartsWith("ask-favor:sick", StringComparison.Ordinal)); // não oferece o que recusaria
        var view = FavorsView.For(w, me);
        Assert.Contains(view.Needs, n => n.Kind == FavorKinds.Sick); // a falta continua à vista
        Assert.Contains("há pouco", view.Hint, StringComparison.Ordinal);
        Assert.Equal("Ninguém ajudou a tempo", Assert.Single(view.Cards, c => c.Mine).Status);
        favor.EndTick -= Rules.RetryDays * w.Calendar.HoursPerDay;
        Assert.Contains(LifeRequests.WithPerson(w, me, friend), u => u.Id == "ask-favor:pay-sick");
    }

    [Fact]
    public void My_story_does_not_tell_what_the_character_has_not_heard()
    {
        var (arm, me, friend, _) = Pair();
        var w = arm.World;
        string before = Lines();
        var dead = Unheard(w, friend, LifeEventKind.ChildDied, me);
        dead.Die(w.CurrentDate);
        Assert.NotEqual(before, Lines()); // o filho que morreu longe ainda conta como vivo
        w.DeathNews!.Entries.Clear();
        Assert.Equal(before, Lines());

        string Lines() => string.Join("|", LifeStory.Of(w, me).First(c => c.Id == "family").Lines);
    }

    [Fact]
    public void Company_eases_the_grief()
    {
        var (arm, me, friend, _) = Pair();
        var w = arm.World;
        long now = arm.Ctx.CurrentTick;
        var dead = w.Npcs.First(n => n.IsAlive && n.Id != me.Id && n.Id != friend.Id && n.Household != me.Household);
        for (int i = 0; i < 3; i++) Simulation.Cognition.PsycheMechanic.Experience(w, friend, LifeEventKind.ChildDied, dead.Id.Value, now, 1);
        double grief = Simulation.Cognition.PsycheMechanic.EmotionOf(w, friend, Emotion.Grief, now);
        var favor = Asked(arm, friend, FavorKinds.Loss);
        Assert.Contains(dead.Name, Assert.Single(FavorsView.For(w, me).Cards, c => c.Kind == FavorKinds.Loss).Text, StringComparison.Ordinal);
        Assert.True(Say(arm, me, favor.Id, FavorBook.Accept).IsSuccess);
        Assert.True(LifeRequests.Do(w, arm.Ctx, me, friend.Id.Value, $"favor:{favor.Id}").IsSuccess);
        Assert.True(Simulation.Cognition.PsycheMechanic.EmotionOf(w, friend, Emotion.Grief, now) < grief);
        Assert.False(favor.Open);
    }

    /// <summary>Ajudar sempre a mesma pessoa cansa; quem devolve a ajuda é ajudado de novo.</summary>
    [Fact]
    public void Who_already_helped_and_got_nothing_back_is_less_willing()
    {
        var (arm, me, friend, theirs) = Pair();
        var w = arm.World;
        Starve(w, theirs);
        var favor = Asked(arm, friend, FavorKinds.Food);
        double Will() => FavorBook.Will(w, arm.Ctx, FavorBook.Rules, favor, new FavorOath { Npc = me.Id.Value }, friend, me);
        void Help(Npc who, Npc whom) => arm.Ctx.LogEvent(WorldEventKind.AidGiven, $"{who.Id.Value}|{whom.Id.Value}|10", sourceSystem: FavorSystem.SystemName);
        double fresh = Will();
        Help(me, friend);
        double tired = Will();
        Assert.InRange(tired, 0, 0.9 * fresh);
        Help(friend, me);
        Assert.True(Will() >= fresh, $"{fresh:F2} → {tired:F2} → {Will():F2}");
    }

    [Fact]
    public void A_debt_is_only_paid_by_who_has_the_coins_and_the_lender_gets_them()
    {
        var (arm, me, friend, _) = Pair();
        var w = arm.World;
        Assert.True(w.CreditOn);
        var lender = w.Npcs.First(n => n.IsAlive && n.Household != me.Household && n.Household != friend.Household && FavorNeeds.Grown(w, n));
        friend.TryDebitWallet(friend.Wallet);
        var loan = w.CreditBook.Add(new LivingWorld.Simulation.Economy.Credit.Loan { Lender = lender.Id.Value, Borrower = friend.Id.Value, Principal = 40, Balance = 40, Installment = 10, Missed = 3 });
        var favor = Asked(arm, friend, FavorKinds.Debt);
        Assert.Equal(10, favor.Amount);
        Assert.True(Say(arm, me, favor.Id, FavorBook.Accept).IsSuccess);
        me.TryDebitWallet(me.Wallet);
        Assert.False(LifeRequests.Do(w, arm.Ctx, me, friend.Id.Value, $"favor:{favor.Id}").IsSuccess); // sem moeda não há milagre
        Assert.True(favor.Open);

        me.CreditWallet(new LivingWorld.Domain.Shared.Money(100));
        long had = lender.Wallet.Amount;
        Assert.True(LifeRequests.Do(w, arm.Ctx, me, friend.Id.Value, $"favor:{favor.Id}").IsSuccess);
        Assert.Equal((90, had + 10, 30, 0), (me.Wallet.Amount, lender.Wallet.Amount, loan.Balance, loan.Missed));
        Assert.False(favor.Open);
    }

    [Fact]
    public void Who_is_in_bed_alone_asks_for_care_and_whoever_promises_becomes_the_carer()
    {
        var (arm, me, friend, _) = Pair();
        var w = arm.World;
        w.AddInfection(new Domain.Health.Infection(friend.Id, 1, arm.Ctx.CurrentTick) { Symptomatic = true, Bedridden = true });
        var favor = Asked(arm, friend, FavorKinds.Sick);
        Assert.True(Say(arm, me, favor.Id, FavorBook.Accept).IsSuccess);
        Assert.True(LifeRequests.Do(w, arm.Ctx, me, friend.Id.Value, $"favor:{favor.Id}").IsSuccess);
        Assert.Equal(me.Id, FavorNeeds.Case(w, friend, 1)!.Caregiver);
        Assert.False(favor.Open);
    }

    [Fact]
    public void A_broken_house_asks_for_the_coins_of_the_repair()
    {
        var (arm, me, friend, theirs) = Pair();
        var w = arm.World;
        Assert.True(w.StreetsOn);
        w.FindBuilding(theirs.Dwelling!.Value)!.TakeDamage(900);
        foreach (var id in theirs.Members) if (w.FindNpc(id) is { } n) n.TryDebitWallet(n.Wallet);
        var favor = Asked(arm, friend, FavorKinds.Repair);
        me.CreditWallet(new LivingWorld.Domain.Shared.Money(favor.Amount));
        Assert.True(Say(arm, me, favor.Id, FavorBook.Accept).IsSuccess);
        Assert.True(LifeRequests.Do(w, arm.Ctx, me, friend.Id.Value, $"favor:{favor.Id}").IsSuccess);
        Assert.Equal(favor.Amount, friend.Wallet.Amount);
        Assert.False(favor.Open);
    }

    [Fact]
    public void Who_was_attacked_asks_for_someone_close_and_never_the_attacker()
    {
        var (arm, me, friend, _) = Pair();
        var w = arm.World;
        long now = arm.Ctx.CurrentTick;
        var brute = w.FindNpc(new NpcId(0))!; // o número 0 é uma pessoa como as outras
        for (int i = 0; i < 3; i++) Simulation.Cognition.PsycheMechanic.Experience(w, friend, LifeEventKind.Violence, brute.Id.Value, now, 1);
        double fear = Simulation.Cognition.PsycheMechanic.EmotionOf(w, friend, Emotion.Fear, now);
        var favor = Asked(arm, friend, FavorKinds.Fear);
        Assert.Equal(brute.Id.Value, favor.Subject);
        Assert.False(FavorBook.CanAsk(w, favor, friend, brute));
        Assert.Null(favor.Of(me.Id.Value)); // aqui foi quem o jogador conduz que bateu
        FavorDeeds.Do(w, arm.Ctx, Rules, favor, Stranger(w, me, friend), friend, Rules.Find(FavorKinds.Fear)!, 1);
        Assert.True(Simulation.Cognition.PsycheMechanic.EmotionOf(w, friend, Emotion.Fear, now) < fear);
    }

    [Fact]
    public void A_lonely_neighbour_asks_for_a_visit_and_both_are_less_alone()
    {
        var (arm, me, friend, _) = Pair();
        long now = arm.Ctx.CurrentTick;
        friend.SetSocial(5, now);
        me.SetSocial(30, now);
        var favor = Asked(arm, friend, FavorKinds.Company);
        Assert.Equal(0, me.Id.Value); // o número da pessoa não se confunde com o assunto do pedido
        Assert.True(Say(arm, me, favor.Id, FavorBook.Accept).IsSuccess);
        Assert.True(LifeRequests.Do(arm.World, arm.Ctx, me, friend.Id.Value, $"favor:{favor.Id}").IsSuccess);
        Assert.Equal((100, 100), (friend.SocialAt(now), me.SocialAt(now)));
        Assert.False(favor.Open);
        Assert.DoesNotContain(arm.Sink.Events, e => e.Kind == WorldEventKind.AidGiven && e.Payload.StartsWith($"{me.Id.Value}|{friend.Id.Value}|", StringComparison.Ordinal));
    }

    /// <summary>Quem não tem laço com ninguém ainda pede comida ao vizinho mais perto; companhia no luto, só a quem lhe é querido.</summary>
    [Fact]
    public void Without_anyone_dear_the_nearest_neighbour_is_asked_for_what_can_be_asked_of_anyone()
    {
        var (arm, me, friend, theirs) = Pair();
        var w = arm.World;
        foreach (var other in w.RelationshipTargetsOf(friend.Id).ToList()) w.RemoveRelationship(new RelationshipKey(friend.Id, other));
        for (int i = 0; i < 3; i++) Simulation.Cognition.PsycheMechanic.Experience(w, friend, LifeEventKind.ChildDied, 1, arm.Ctx.CurrentTick, 1);
        Starve(w, theirs);
        FavorBook.Daily(w, arm.Ctx);
        var asked = w.Favors!.Entries.Where(f => f.From == friend.Id.Value).ToList();
        Assert.Equal(friend.CurrentLocation, w.FindNpc(new NpcId(Assert.Single(Assert.Single(asked, f => f.Kind == FavorKinds.Food).Oaths).Npc))!.CurrentLocation);
        Assert.Empty(Assert.Single(asked, f => f.Kind == FavorKinds.Loss).Oaths);
    }

    [Fact]
    public void Neighbours_answer_each_other_by_the_same_rule_and_the_player_can_ask_too()
    {
        int promised = 0, refused = 0;
        foreach (ulong seed in new ulong[] { 1, 2, 3, 4, 5, 6 })
        {
            var (arm, me, friend, _) = Pair(seed);
            var w = arm.World;
            friend.RewritePersonality(Personality.Create(50, 50, 50, 50, 50, 50, 50, seed % 2 == 0 ? 95 : 1, 50, 50).Value!);
            Starve(w, w.FindHousehold(me.Household!.Value)!);
            FavorBook.Daily(w, arm.Ctx);
            Assert.DoesNotContain(w.Favors?.Entries ?? [], f => f.From == me.Id.Value); // o personagem do jogador não pede sozinho
            Assert.NotEmpty(FavorsView.For(w, me).Needs);
            Assert.Contains(LifeRequests.WithPerson(w, me, friend), u => u.Id == "ask-favor:food");
            Assert.True(LifeRequests.Do(w, arm.Ctx, me, friend.Id.Value, "ask-favor:food").IsSuccess);
            var state = Assert.Single(w.Favors!.Entries, f => f.From == me.Id.Value).Of(friend.Id.Value)!.State;
            if (state == OathState.Promised) promised++; else refused++;
            Assert.DoesNotContain(LifeRequests.WithPerson(w, me, friend), u => u.Id == "ask-favor:food"); // uma vez a cada pessoa
        }
        Assert.True(promised > 0 && refused > 0, $"{promised} prometeram, {refused} recusaram");
    }

    [Fact]
    public void The_book_saves_and_opens_the_same_and_an_older_world_has_none()
    {
        var (arm, me, friend, theirs) = Pair();
        string older = WorldSnapshot.Serialize(arm.World);
        Assert.False(System.Text.Json.Nodes.JsonNode.Parse(older)!.AsObject().ContainsKey("Favors")); // o do mundo: as regras de obra (#205) têm um bloco com o mesmo nome
        Assert.Null(WorldSnapshot.Deserialize(older).Favors);
        Starve(arm.World, theirs);
        var favor = Asked(arm, friend, FavorKinds.Food);
        Assert.True(Say(arm, me, favor.Id, FavorBook.Accept).IsSuccess);
        string saved = WorldSnapshot.Serialize(arm.World);
        var again = WorldSnapshot.Deserialize(saved);
        Assert.Equal(saved, WorldSnapshot.Serialize(again));
        Assert.Equal(OathState.Promised, again.Favors!.Entries.Single(f => f.Id == favor.Id).Of(me.Id.Value)!.State);
    }

    /// <summary>Ninguém mexe no mundo: em um ano de vila os moradores se pedem ajuda, uns cumprem, outros recusam, e a mesma semente dá o mesmo mundo.</summary>
    [Fact, Trait("Speed", "Slow")]
    public void A_village_left_alone_lives_its_own_favors_and_the_same_seed_repeats_them()
    {
        var (a, b) = (Village(1, null), Village(1, null));
        foreach (var arm in new[] { a, b }) arm.Clock.Run(arm.World, arm.World.Calendar.HoursPerYear);
        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(b.World));
        var answers = a.Sink.Events.Where(e => e.Kind == WorldEventKind.FavorAnswered).Select(e => e.Payload.Split('|')[^1]).ToList();
        Assert.Contains("Kept", answers);
        Assert.Contains("Refused", answers);
        Assert.All(a.Sink.Events.Where(e => e.Kind == WorldEventKind.FavorAsked), e => Assert.All(e.Payload.Split('|').Take(2),
            id => Assert.True(FavorNeeds.Grown(a.World, a.World.FindNpc(new NpcId(long.Parse(id, System.Globalization.CultureInfo.InvariantCulture)))!))));
    }

    [Fact]
    public void My_story_is_only_what_the_past_left()
    {
        var (arm, me, friend, _) = Pair();
        var w = arm.World;
        me.MarkPlayerCharacter(me.ControllerId!); // a história é a do personagem próprio, que sabe quem é quem (#1462)
        w.Crime!.Grudges.Clear();
        Assert.DoesNotContain(LifeStory.Of(w, me), c => c.Id is "rival" or "power");
        Violence.AddGrudge(w, me.Id.Value, friend.Id.Value, "agressao", 60, arm.Ctx.CurrentTick);
        Assert.Equal([$"{friend.Name}: já feriu você."], Assert.Single(LifeStory.Of(w, me), c => c.Id == "rival").Lines);
        Assert.Single(LifeStory.Of(w, me), c => c.Id == "family");
    }

    [Fact]
    public void The_catalog_refuses_a_kind_it_does_not_know()
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse("""{ "Kinds": [ { "Id": "dance", "Name": "x", "Text": "x", "Days": 1 } ] }""")!;
        Assert.ThrowsAny<Exception>(() => FavorLoader.Parse(node));
        Assert.Equal(FavorKinds.All.Count, Rules.Kinds.Count);
    }
}
