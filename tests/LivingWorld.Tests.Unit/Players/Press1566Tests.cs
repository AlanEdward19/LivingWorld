using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Press;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Press;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1566: o que acontece e alguém vê vira matéria, com o que cada um viu e quis contar; quem lê fica sabendo, e o segredo de um mascarado tem preço.</summary>
public class Press1566Tests
{
    private static readonly PressOutlet Gazette = new("gazeta", "Gazeta") { Voice = true, Slots = 4, PerStaff = 4, Readers = 1, TipPay = 0 };

    private static PowerArena Arena(PressOutlet? outlet = null, bool player = false)
    {
        var a = Of(3, Power("corredor", "\"movement.sprint:60\"", mode: "Passive"), "corredor", player: player, rules: r => r with { Impact = new BodyImpactRules(), Fast = FastBodyRules.NewWorld }, history: HistoryRules.Default);
        a.World.UsePress(new PressRules { Outlets = [outlet ?? Gazette] });
        var open = Clearing(a, 48, 16);
        var start = new CellCoord(open.X + 1, open.Y + 2);
        a.ClearOutdoors(start, 400);
        Place(a.World, a.Other, new CellCoord(1, 1));
        Place(a.World, a.Hero, start);
        a.Fast(Fine);
        return a;
    }

    /// <summary>Roda até a edição de amanhã sair.</summary>
    private static PressEdition? NextEdition(PowerArena a)
    {
        int before = a.World.Press!.Desks.Sum(d => d.No);
        long day = a.World.CurrentDate.TotalHours / 24;
        while (a.World.CurrentDate.TotalHours < (day + 1) * 24 + 8) a.Clock.Run(a.World, 1);
        return a.World.Press.Desks.Sum(d => d.No) > before ? a.World.Press.Desks[0].Editions[^1] : null;
    }

    private static PressDesk Desk(PowerArena a)
    {
        var desk = new PressDesk { Outlet = Gazette.Id, City = a.Hero.City.Value, Voice = a.Other.Id.Value };
        a.World.Press!.Desks.Add(desk);
        return desk;
    }

    private static PressLead Lead(PowerArena a, string topic, Npc? actor, PressLevel level, int seers, int dead = 0, bool power = false)
    {
        var lead = new PressLead { Topic = topic, Actor = actor?.Id.Value ?? -1, Official = actor is null, Dead = dead, Power = power };
        foreach (var npc in a.World.Npcs.Where(n => n.IsAlive && n.Id != actor?.Id).Take(seers)) lead.Seers.Add(new PressSeer(npc.Id.Value, level));
        PressIntake.Put(a.World, a.Ctx, lead, a.Hero.City, new CellCoord(5 + a.World.Press!.Leads.Count, 5));
        lead.Known.Add(new PressKnown { Outlet = Gazette.Id, Reporter = a.Other.Id.Value, Stage = PressKnown.Reported, There = true, Level = level });
        return lead;
    }

    private static void Close(PowerArena a, PressDesk desk) => PressEditor.Close(a.World, a.Ctx, a.World.PressRules!, a.World.PressRules!.Outlets[0], desk, []);

    private static void Is(Npc npc, int loyal = 50, int honest = 50, int kind = 50, int ambitious = 50, int fears = 50, int rash = 50, int outgoing = 50) =>
        npc.ImprintPersonality(npc.Personality with { Loyalty = loyal, Conscientiousness = honest, Altruism = kind, Agreeableness = kind, Ambition = ambitious, RiskAversion = fears, Impulsivity = rash, Extroversion = outgoing });

    private static void Mask(PowerArena a)
    {
        DoubleLife.Begin(a.World, a.Hero, HiddenLife.Vigilant, "Raio");
        a.World.SetDoubleLife(a.World.DoubleLifeOf(a.Hero.Id.Value)! with { Masked = true });
    }

    // ---------------- testemunho ----------------

    [Fact]
    public void What_somebody_sees_is_a_story_in_the_paper_of_that_city_and_what_nobody_sees_is_not()
    {
        foreach (bool seen in new[] { true, false })
        {
            var a = Arena();
            var start = a.Hero.CurrentLocation;
            if (seen) Place(a.World, a.Other, new CellCoord(start.X + 2, start.Y));
            PressIntake.Shown(a.World, a.Ctx, a.Hero);
            Assert.Equal(seen ? 1 : 0, a.World.Press!.Leads.Count(l => l.Topic == "power"));
            var desk = Desk(a);
            new PressSystem().Tick(a.World, a.Ctx);
            Close(a, desk);
            Assert.Equal(seen, desk.Editions.SelectMany(e => e.Articles).Any(x => x.Actor == a.Hero.Id.Value && x.City == a.Hero.City.Value));
        }
    }

    [Fact]
    public void A_blur_becomes_a_costume_and_the_costume_a_name_and_each_story_cites_the_one_before()
    {
        var a = Arena();
        var desk = Desk(a);
        var start = a.Hero.CurrentLocation;
        Mask(a);
        Place(a.World, a.Other, new CellCoord(start.X + 22, start.Y + 4));
        HighSpeed.Passed(a.World, a.Ctx, a.Hero, [.. Enumerable.Range(0, 45).Select(i => new CellCoord(start.X + i, start.Y))], 55);
        var lead = Assert.Single(a.World.Press!.Leads);
        Assert.Equal(PressLevel.Blur, Assert.Single(lead.Seers, s => s.Npc == a.Other.Id.Value).Level);
        Article(lead, PressLevel.Blur);

        a.Fast(Fine);
        Place(a.World, a.Hero, new CellCoord(start.X + 24, start.Y));
        HighSpeed.Stop(a.World, a.Ctx, a.Hero, 1, 0, 55);
        var second = a.World.Press.Leads[^1];
        Assert.NotEqual(lead.Id, second.Id);
        Assert.Contains(second.Seers, s => s.Npc == a.Other.Id.Value && s.Level == PressLevel.Suit);
        Article(second, PressLevel.Suit);

        PressSecrets.Choose(a.World, a.Ctx, a.World.PressRules!, new PressDeal { Outlet = Gazette.Id, Reporter = a.Other.Id.Value, Actor = a.Hero.Id.Value }, a.Other, a.Hero, PressDeal.Publish);
        Close(a, desk);

        var (one, two, three) = (Of(0), Of(1), Of(2));
        Assert.Equal((PressLevel.Blur, PressLevel.Suit, PressLevel.Name), (one.Level, two.Level, three.Level));
        Assert.Equal((0, one.Id, two.Id), (one.Before, two.Before, three.Before));
        Assert.DoesNotContain("Raio", Text(one));
        Assert.Contains("vulto", Text(one));
        Assert.Contains("Raio", Text(two));
        Assert.Contains("só se via um vulto", Text(two));
        Assert.DoesNotContain(a.Hero.Name, Text(one) + Text(two));
        Assert.Contains(a.Hero.Name, Text(three));
        Assert.Contains("Agora se sabe o nome", Text(three));
        Assert.Contains("everyday life", PressWriter.Of(a.World, Gazette, three).Body.En);

        void Article(PressLead l, PressLevel level)
        {
            l.Known.Add(new PressKnown { Outlet = Gazette.Id, Reporter = a.Other.Id.Value, Stage = PressKnown.Reported, There = true, Level = level });
            Close(a, desk);
        }
        PressArticle Of(int at) => desk.Editions.SelectMany(e => e.Articles).Where(x => x.Actor == a.Hero.Id.Value).ElementAt(at);
        string Text(PressArticle x) => PressWriter.Of(a.World, Gazette, x) is var p ? p.Title.Pt + " " + p.Body.Pt : "";
    }

    [Fact]
    public void The_face_without_the_mask_is_never_tied_to_the_story_of_the_mask()
    {
        var a = Arena();
        var desk = Desk(a);
        Mask(a);
        Lead(a, "rescue-holdup", a.Hero, PressLevel.Suit, 4, power: true);
        Close(a, desk);
        a.World.SetDoubleLife(a.World.DoubleLifeOf(a.Hero.Id.Value)! with { Masked = false });
        Lead(a, "rescue-holdup", a.Hero, PressLevel.Name, 4, power: true);
        Close(a, desk);
        var (suit, face) = (desk.Editions[0].Articles[0], desk.Editions[1].Articles[0]);
        Assert.Equal((a.Hero.Name, 0L, false), (face.Who, face.Before, face.First)); // salvou de cara limpa: é notícia, mas ninguém sabe que é o mesmo
        Assert.Equal((suit.Id, PressLevel.Suit), (Assert.Single(desk.Stories).Article, desk.Stories[0].LastLevel));
        Assert.False(a.World.Press!.Exposed(a.Hero.Id.Value));
    }

    [Fact]
    public void A_name_already_printed_is_no_secret_and_is_printed_once_by_each_paper()
    {
        var a = Arena();
        var desk = Desk(a);
        Mask(a);
        var deal = new PressDeal { Outlet = Gazette.Id, Reporter = a.Other.Id.Value, Actor = a.Hero.Id.Value };
        PressSecrets.Choose(a.World, a.Ctx, a.World.PressRules!, deal, a.Other, a.Hero, PressDeal.Publish);
        Close(a, desk);
        Assert.True(a.World.Press!.Exposed(a.Hero.Id.Value));
        int leads = a.World.Press.Leads.Count;
        PressSecrets.Choose(a.World, a.Ctx, a.World.PressRules!, deal, a.Other, a.Hero, PressDeal.Publish);
        Assert.Equal(leads, a.World.Press.Leads.Count);
    }

    [Fact]
    public void Someone_the_engine_moves_looks_for_a_corner_to_change_and_the_player_is_on_their_own()
    {
        int Knowers(bool player)
        {
            var a = Arena(player: player);
            Mask(a);
            var at = PlayerGround.PoseOf(a.World, a.Hero);
            Place(a.World, a.Other, new CellCoord(at.X + 2, at.Y)); // olhando, a dois passos
            for (int i = 0; i < 20; i++) DoubleLife.Wear(a.World, a.Ctx, a.Hero, i % 2 == 1);
            return a.World.DoubleLifeOf(a.Hero.Id.Value)!.Knowers?.Count ?? 0;
        }
        Assert.Equal(0, Knowers(player: false));
        Assert.True(Knowers(player: true) > 0);
    }

    // ---------------- a capa ----------------

    [Fact]
    public void The_same_debut_takes_the_cover_on_a_slow_day_and_not_on_the_day_of_a_tragedy()
    {
        foreach (bool tragedy in new[] { false, true })
        {
            var a = Arena();
            var desk = Desk(a);
            Lead(a, "wedding", null, PressLevel.None, 0);
            Lead(a, "power", a.Hero, PressLevel.Face, 10, power: true);
            if (tragedy) Lead(a, "fire", null, PressLevel.None, 0, dead: 9);
            Close(a, desk);
            var page = Assert.Single(desk.Editions).Articles;
            Assert.Equal(tragedy ? "fire" : "power", page[0].Topic);
            Assert.Contains(page, x => x.Topic == "power" && x.First); // quem perde a capa sai por dentro
        }
    }

    [Fact]
    public void A_debut_weighs_by_how_it_was_seen_by_how_many_came_before_and_by_the_taste_of_the_paper()
    {
        var a = Arena();
        var desk = Desk(a);
        double Score(PressLevel level, int seers, double sensation = 0.4) => PressEditor.Score(a.World, a.World.PressRules!, Gazette with { Sensation = sensation }, desk, new PressLead
        {
            Topic = "power",
            Actor = a.Hero.Id.Value,
            City = desk.City,
            Power = true,
            Ms = a.Ctx.CurrentMs,
            Seers = [.. Enumerable.Range(0, seers).Select(i => new PressSeer(1000 + i, level))]
        }, new PressKnown { Level = level }, a.Ctx.CurrentMs);
        double face = Score(PressLevel.Face, 10);
        Assert.True(face > Score(PressLevel.Blur, 1) + 15);
        Assert.True(Score(PressLevel.Face, 10, 1) > Score(PressLevel.Face, 10, 0));
        desk.Debuts = 9;
        Assert.True(face > Score(PressLevel.Face, 10) + 15);
    }

    // ---------------- a redação ----------------

    [Fact]
    public void A_newsroom_without_people_prints_nothing_and_with_few_prints_less()
    {
        var a = Arena(Gazette with { Voice = false, Career = "redacao", PerStaff = 1 });
        var desk = Desk(a);
        foreach (string topic in new[] { "fire", "office", "wedding", "venture" }) Lead(a, topic, null, PressLevel.None, 0);
        Close(a, desk);
        Assert.Empty(desk.Editions);
        PressEditor.Close(a.World, a.Ctx, a.World.PressRules!, a.World.PressRules!.Outlets[0], desk, [a.Other]);
        Assert.Single(Assert.Single(desk.Editions).Articles);
        PressEditor.Close(a.World, a.Ctx, a.World.PressRules!, a.World.PressRules!.Outlets[0], desk, [.. a.World.Npcs.Take(3)]);
        Assert.Equal(3, desk.Editions[^1].Articles.Count);
    }

    [Fact]
    public void The_reporter_walks_to_the_place_and_hears_more_people_there()
    {
        var a = Arena();
        var at = a.Hero.CurrentLocation;
        Place(a.World, a.Other, new CellCoord(at.X + 10, at.Y));
        Is(a.Other);
        var lead = Lead(a, "power", a.Hero, PressLevel.Face, 8, power: true);
        (lead.X, lead.Y) = (at.X + 2, at.Y);
        lead.Known.Clear();
        lead.Known.Add(new PressKnown { Outlet = Gazette.Id, Reporter = a.Other.Id.Value, Stage = PressKnown.Sent });
        a.Other.SetBodyTask(null);
        a.Other.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, a.Ctx.CurrentMs);
        PressTrips.Step(a.World, a.Ctx, a.World.PressRules!, Gazette, lead, a.Other, PressSystem.Trip, a.Ctx.CurrentMs);
        Assert.True(PressTrips.OnCall(a.Other));
        Desk(a);
        a.Fast(20_000);
        Assert.True(lead.Known[0].There);
        Assert.Equal(new CellCoord(lead.X, lead.Y), a.Other.CurrentLocation);
        Assert.Equal(PressLevel.Face, lead.Known[0].Level);
        PressTrips.Step(a.World, a.Ctx, a.World.PressRules!, Gazette, lead, a.Other, PressSystem.Back, a.Ctx.CurrentMs);
        Assert.False(PressTrips.OnCall(a.Other));
    }

    // ---------------- quem lê ----------------

    [Fact]
    public void Who_reads_knows_and_who_does_not_read_does_not_and_the_fame_follows_the_readers()
    {
        foreach (double readers in new[] { 1.0, 0.0 })
        {
            var a = Arena(Gazette with { Readers = readers });
            var desk = Desk(a);
            a.Hero.TryDebitWallet(new Money(0));
            double honor = a.World.Honor?.RecordOf(a.Hero.Id.Value)?.Honor ?? 0;
            Lead(a, "rescue-holdup", a.Hero, PressLevel.Name, 6, power: true);
            Close(a, desk);
            int know = a.World.Npcs.Count(n => n.IsAlive && n.Id != a.Hero.Id && n.Psyche?.Heard?.Any(h => h.What == WorldEventKind.NewsPublished && h.Who == a.Hero.Id.Value && h.From == -1 && h.Hops == 1) == true);
            Assert.Equal(readers > 0, know > 10);
            Assert.Equal(readers > 0, desk.Stories[0].Fame > 0);
            Assert.Equal(readers > 0, (a.World.Honor?.RecordOf(a.Hero.Id.Value)?.Honor ?? 0) > honor);
        }
    }

    [Fact]
    public void A_paper_sold_moves_the_coin_from_the_reader_to_the_newsroom()
    {
        var a = Arena();
        var shop = a.World.Workplaces[0];
        a.Other.CreditWallet(new Money(100));
        long before = a.Other.Wallet.Amount + shop.Treasury.Amount;
        long coin = a.Other.Wallet.Amount;
        Assert.True(PressReaders.Pay(a.Other, shop, 2));
        Assert.Equal((coin - 2, before), (a.Other.Wallet.Amount, a.Other.Wallet.Amount + shop.Treasury.Amount));
    }

    // ---------------- o que cada um conta ----------------

    [Fact]
    public void The_loyal_one_keeps_it_the_hurt_one_gives_it_and_the_one_in_debt_sells_it()
    {
        var a = Arena();
        Mask(a);
        Is(a.Other, loyal: 95, honest: 80, kind: 80, outgoing: 40, rash: 10);
        Tie(a, a.Other, a.Hero, 80);
        Assert.True(Told(PressAnswer.Gives) + Told(PressAnswer.Sells) <= 10, "leal");

        a = Arena();
        Mask(a);
        a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        Is(a.Other, loyal: 20, honest: 40, kind: 20);
        Violence.AddGrudge(a.World, a.Other.Id.Value, a.Hero.Id.Value, "ofensa", 90, a.Ctx.CurrentTick);
        Assert.True(Told(PressAnswer.Gives) >= 140, $"magoada {Told(PressAnswer.Gives)}");

        a = Arena();
        Mask(a);
        a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        Is(a.Other, loyal: 20, honest: 30, kind: 30, outgoing: 20, rash: 20);
        a.Other.TryDebitWallet(a.Other.Wallet);
        var debt = Owe(a);
        Assert.True(PressTalk.Need(a.World, a.Other) > 0.3, "sem dinheiro");
        int poor = Told(PressAnswer.Sells), rich;
        a.Other.CreditWallet(new Money(100_000));
        debt.Balance = 0;
        rich = Told(PressAnswer.Sells);
        Assert.True(poor >= 60 && rich == 0, $"endividada {poor} {rich}");

        int Told(PressAnswer what) => Enumerable.Range(0, 200).Count(i => PressTalk.AboutSecret(a.World, new PressVoices(), a.Other, a.Hero, pays: true, new WorldRng((ulong)(i * 7919 + 1))) == what);
    }

    /// <summary>Deve, e a parcela já venceu.</summary>
    private static LivingWorld.Simulation.Economy.Credit.Loan Owe(PowerArena a) =>
        a.World.CreditBook.Add(new() { Lender = a.Hero.Id.Value, Borrower = a.Other.Id.Value, Principal = 300, Balance = 300, Installment = 30, Missed = 2 });

    private static void Tie(PowerArena a, Npc from, Npc to, double affection)
    {
        var tie = a.World.GetOrCreateRelationship(new RelationshipKey(from.Id, to.Id), a.Ctx.CurrentTick);
        for (int i = 0; i < 400 && tie.Affection < affection; i++) tie.ApplyEvent(RelationshipEventType.Help, a.World.FamilyRules);
    }

    [Fact]
    public void One_mouth_proves_nothing_and_two_reveal_the_name_to_the_reporter()
    {
        var a = Arena();
        Mask(a);
        Assert.False(DoubleLife.Knows(a.World, a.Hero, a.Other));
        PressSecrets.Clue(a.World, a.Ctx, Gazette, a.Other, a.Hero, 55, 900);
        Assert.Empty(a.World.Press!.Deals);
        PressSecrets.Clue(a.World, a.Ctx, Gazette, a.Other, a.Hero, 55, 901);
        Assert.True(DoubleLife.Knows(a.World, a.Hero, a.Other));
        Assert.Equal(PressDeal.Decide, Assert.Single(a.World.Press.Deals).Kind);
        Assert.Equal([901L], PressSecrets.Chain(DoubleLife.Knowers(a.World, a.Hero), a.Other.Id.Value));
    }

    // ---------------- o que o repórter faz ----------------

    [Fact]
    public void Three_reporters_with_the_same_secret_choose_by_who_they_are()
    {
        var a = Arena();
        Mask(a);
        a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        var w = new PressVoices();
        a.Other.CreditWallet(new Money(100_000));
        Is(a.Other, honest: 90, kind: 80, ambitious: 50);
        var upright = PressSecrets.Of(a.World, w, a.Other, a.Hero, buyer: true);
        Assert.Equal((0, 0), (upright.Blackmail, upright.Sale));

        a.Other.TryDebitWallet(a.Other.Wallet);
        var debt = Owe(a);
        Is(a.Other, honest: 20, kind: 20, ambitious: 40, fears: 20);
        var broke = PressSecrets.Of(a.World, w, a.Other, a.Hero, buyer: false);
        Assert.True(broke.Blackmail > broke.Guard && broke.Blackmail > 0.5, $"{broke}");

        a.Other.CreditWallet(new Money(100_000));
        debt.Balance = 0;
        Is(a.Other, honest: 5, kind: 5, ambitious: 95, fears: 80);
        var greedy = PressSecrets.Of(a.World, w, a.Other, a.Hero, buyer: true);
        Assert.True(greedy.Sale > greedy.Blackmail && greedy.Blackmail > 0, $"{greedy}");

        Tie(a, a.Other, a.Hero, 90); // quem gosta dele guarda
        Is(a.Other, honest: 60, kind: 60, ambitious: 20);
        var fond = PressSecrets.Of(a.World, w, a.Other, a.Hero, buyer: true);
        Assert.True(fond.Guard > fond.Publish, $"{fond}");
    }

    private static (PowerArena A, PressDeal Deal) Blackmail()
    {
        var a = Arena();
        Mask(a);
        a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        Desk(a);
        a.Hero.TryDebitWallet(a.Hero.Wallet);
        a.Hero.CreditWallet(new Money(400));
        var deal = new PressDeal { Id = 77, Outlet = Gazette.Id, Reporter = a.Other.Id.Value, Actor = a.Hero.Id.Value };
        a.World.Press!.Deals.Add(deal);
        PressSecrets.Choose(a.World, a.Ctx, a.World.PressRules!, deal, a.Other, a.Hero, PressDeal.Blackmail);
        Assert.Equal(100, deal.Amount);
        return (a, deal);
    }

    [Fact]
    public void Paying_moves_the_coin_and_refusing_or_denouncing_has_its_price()
    {
        var (a, deal) = Blackmail();
        long all = a.Hero.Wallet.Amount + a.Other.Wallet.Amount;
        PressSecrets.Answer(a.World, a.Ctx, a.World.PressRules!, deal, a.Other, a.Hero, PressSecrets.Pay, new WorldRng(1));
        Assert.Equal((300, all, 1), (a.Hero.Wallet.Amount, a.Hero.Wallet.Amount + a.Other.Wallet.Amount, deal.Paid));
        Assert.Contains(a.World.Crime!.Grudges, g => g.Holder == a.Hero.Id.Value && g.Target == a.Other.Id.Value);
        Assert.Empty(a.World.Crime.Cases);

        (a, deal) = Blackmail();
        PressSecrets.Answer(a.World, a.Ctx, a.World.PressRules!, deal, a.Other, a.Hero, PressSecrets.Report, new WorldRng(1));
        var open = Assert.Single(a.World.Crime!.Cases);
        Assert.Equal((CrimeKind.Extortion, a.Other.Id.Value, a.Hero.Id.Value), (open.Kind, open.Accused, open.ReportedBy));

        var ends = new HashSet<string>();
        for (ulong i = 0; i < 12; i++)
        {
            (a, deal) = Blackmail();
            PressSecrets.Answer(a.World, a.Ctx, a.World.PressRules!, deal, a.Other, a.Hero, PressSecrets.Refuse, new WorldRng(i * 977));
            Assert.Equal(400, a.Hero.Wallet.Amount);
            ends.Add(deal.Kind);
        }
        Assert.Contains(PressDeal.Publish, ends);
        Assert.Contains(PressDeal.Guard, ends);
    }

    [Fact]
    public void A_world_saved_in_the_middle_of_a_blackmail_and_of_a_story_goes_on_as_if_never_saved()
    {
        var (a, deal) = Blackmail();
        var desk = a.World.Press!.Desks[0];
        Lead(a, "rescue-holdup", a.Hero, PressLevel.Suit, 4, power: true);
        Close(a, desk);
        Lead(a, "rescue-fall", a.Hero, PressLevel.Suit, 4, power: true); // a continuação espera na mesa
        Assert.True(deal is { Amount: > 0, DueMs: > 0 } && desk.Stories.Count == 1);

        var again = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(again));
        foreach (var world in new[] { a.World, again }) new WorldClock(ScenarioRunner.DefaultSystems()).Run(world, 24 * 5);
        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(again));
        Assert.NotEqual(1, again.Press!.Desks[0].No); // saiu edição depois de abrir
        Assert.DoesNotContain(again.Press.Deals, d => d.Id == 77 && d.Kind == PressDeal.Blackmail && d.Paid == 0); // e a cobrança teve resposta
        again.Press.Deals.Clear();
        again.PressChanged();
        Assert.NotEqual(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(again));
    }

    [Fact]
    public void A_secret_is_sold_to_an_enemy_he_knows_and_the_hero_can_follow_it_back()
    {
        var a = Arena();
        Mask(a);
        a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        var desk = Desk(a);
        var enemy = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.Household != a.Hero.Household && n.AgeYears(a.World.CurrentDate) >= 18);
        enemy.CreditWallet(new Money(1000));
        Violence.AddGrudge(a.World, enemy.Id.Value, a.Hero.Id.Value, "ofensa", 80, a.Ctx.CurrentTick);
        var deal = new PressDeal { Id = 77, Outlet = Gazette.Id, Reporter = a.Other.Id.Value, Actor = a.Hero.Id.Value };
        a.World.Relationships.Keys.Where(k => k.From == a.Other.Id && k.To == enemy.Id).ToList().ForEach(k => a.World.RemoveRelationship(k));
        Assert.Null(PressSecrets.Buyer(a.World, deal, a.Other, a.Hero)); // não o conhece
        a.World.GetOrCreateRelationship(new RelationshipKey(a.Other.Id, enemy.Id), a.Ctx.CurrentTick);
        long all = enemy.Wallet.Amount + a.Other.Wallet.Amount;
        PressSecrets.Choose(a.World, a.Ctx, a.World.PressRules!, deal, a.Other, a.Hero, PressDeal.Sale);
        Assert.Equal(enemy.Id.Value, deal.Buyer);
        Assert.Equal(all, enemy.Wallet.Amount + a.Other.Wallet.Amount);
        Assert.True(DoubleLife.Knows(a.World, a.Hero, enemy));
        Assert.Equal([a.Other.Id.Value], PressSecrets.Chain(DoubleLife.Knowers(a.World, a.Hero), enemy.Id.Value));

        PressSecrets.Betrayed(a.World, a.Hero, a.Other, a.Ctx.CurrentTick);
        Assert.Contains(a.World.Crime!.Grudges, g => g.Holder == a.Hero.Id.Value && g.Target == a.Other.Id.Value && g.Motive == "traicao");
        Assert.NotNull(desk);
    }

    [Fact]
    public void The_player_answers_a_blackmail_by_an_offer_and_reads_the_paper_he_buys()
    {
        var a = Arena(Gazette with { Price = 3 }, player: true);
        var desk = Desk(a);
        Lead(a, "fire", null, PressLevel.None, 0, dead: 2);
        Close(a, desk);
        a.Hero.CreditWallet(new Money(500));
        var view = PressViews.Of(a.World, a.Hero)!;
        var edition = Assert.Single(Assert.Single(view.Outlets).Editions);
        Assert.False(edition.Read);
        Assert.Null(edition.Articles[0].Body);
        long coin = a.Hero.Wallet.Amount;
        Assert.True(PlayerInteractions.Interact(a.World, a.Ctx, a.Hero, PressViews.Kind, edition.No, $"{PressViews.ReadVerb}:gazeta").IsSuccess);
        Assert.Equal(coin - 3, a.Hero.Wallet.Amount);
        Assert.NotNull(PressViews.Of(a.World, a.Hero)!.Outlets[0].Editions[0].Articles[0].Body);
        Assert.Contains(a.Hero.Psyche!.Heard!, h => h.What == WorldEventKind.NewsPublished);

        Mask(a);
        var deal = new PressDeal { Id = 77, Outlet = Gazette.Id, Reporter = a.Other.Id.Value, Actor = a.Hero.Id.Value };
        a.World.Press!.Deals.Add(deal);
        PressSecrets.Choose(a.World, a.Ctx, a.World.PressRules!, deal, a.Other, a.Hero, PressDeal.Blackmail);
        var offer = Assert.Single(PlayerInteractions.Offers(a.World, a.Hero), o => o.Kind == PressViews.Kind);
        Assert.Equal(5, offer.Verbs.Count);
        long before = a.Hero.Wallet.Amount, asked = deal.Amount;
        Assert.True(PlayerInteractions.Interact(a.World, a.Ctx, a.Hero, offer.Kind, offer.Id, PressSecrets.Pay).IsSuccess);
        Assert.Equal(before - asked, a.Hero.Wallet.Amount);
    }

    // ---------------- limites ----------------

    [Fact]
    public void No_child_is_named_and_a_sexual_crime_is_only_an_assault_without_the_victim()
    {
        var a = Arena();
        var desk = Desk(a);
        var child = a.World.Npcs.First(n => n.IsAlive && n.AgeYears(a.World.CurrentDate) < 14);
        PressIntake.OnEvent(a.World, a.Ctx, WorldEventKind.Kidnapped, $"{a.Hero.Id.Value}|{child.Id.Value}|resgate|crianca|10|0|1", "crime");
        PressIntake.OnEvent(a.World, a.Ctx, WorldEventKind.Verdict, $"{a.Hero.Id.Value}|{a.Other.Id.Value}|4|violencia_sexual|culpado|cadeia|0|1", "crime");
        PressIntake.OnEvent(a.World, a.Ctx, WorldEventKind.SexualAssault, $"{a.Hero.Id.Value}|{a.Other.Id.Value}|adulto", "crime");
        Assert.Equal(["kidnap", "verdict"], a.World.Press!.Leads.Select(l => l.Topic));
        foreach (var lead in a.World.Press.Leads) lead.Known.Add(new PressKnown { Outlet = Gazette.Id, Reporter = a.Hero.Id.Value, Stage = PressKnown.Reported, There = true, Level = lead.Actor >= 0 ? PressLevel.Name : PressLevel.None });
        Close(a, desk);
        string all = string.Join(' ', desk.Editions[0].Articles.Select(x => PressWriter.Of(a.World, Gazette, x)).Select(p => p.Title.Pt + p.Body.Pt + p.Title.En + p.Body.En));
        Assert.DoesNotContain(child.Name, all);
        Assert.DoesNotContain(a.Other.Name, all);
        Assert.DoesNotContain("sexual", all);
        Assert.Contains("agressão", all);
    }

    [Fact]
    public void The_hidden_paper_is_neither_shown_to_outsiders_nor_read_by_them()
    {
        var a = Arena(Gazette with { Folk = true, Style = PressOutlet.FolkStyle }, player: true);
        Desk(a);
        Assert.Empty(PressViews.Of(a.World, a.Hero)!.Outlets);
        Assert.False(PlayerInteractions.Interact(a.World, a.Ctx, a.Hero, PressViews.Kind, 1, "read:gazeta").IsSuccess);
    }

    [Fact]
    public void Only_the_hidden_paper_has_moving_photos_and_only_of_who_it_names()
    {
        var a = Arena(Gazette with { Folk = true, Style = PressOutlet.FolkStyle });
        var desk = Desk(a);
        Lead(a, "secret-broken", a.Hero, PressLevel.Name, 3);
        Close(a, desk);
        Assert.Equal([a.Hero.Id.Value], PressViews.Pictured(a.World));
        desk.Editions[0].Articles[0].Who = null; // o jornal não diz quem foi
        Assert.Empty(PressViews.Pictured(a.World));

        var b = Arena();
        Lead(b, "fire", b.Hero, PressLevel.Name, 3);
        Close(b, Desk(b));
        Assert.Empty(PressViews.Pictured(b.World));
    }

    [Fact]
    public void The_crier_never_speaks_like_a_newspaper_and_the_same_news_has_more_than_one_headline()
    {
        var a = Arena();
        var crier = Gazette with { Style = PressOutlet.Crier };
        var article = new PressArticle { Id = 3, Topic = "rescue-holdup", Actor = a.Hero.Id.Value, Who = a.Hero.Name, Level = PressLevel.Name, BeforeLevel = PressLevel.Name, BeforeMs = 1, Seers = 3, There = true, Wild = true };
        Assert.Contains("este jornal", PressWriter.Of(a.World, Gazette, article).Body.Pt, StringComparison.OrdinalIgnoreCase);
        string said = PressWriter.Of(a.World, crier, article).Body.Pt;
        Assert.DoesNotContain("jornal", said, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("reportagem", said, StringComparison.OrdinalIgnoreCase);
        var titles = new HashSet<string>();
        for (article.Id = 3; article.Id < 9; article.Id++) titles.Add(PressWriter.Of(a.World, Gazette, article).Title.En);
        Assert.Equal(3, titles.Count);
    }

    [Fact]
    public void Two_runs_are_equal_a_snapshot_keeps_it_all_and_without_the_block_nothing_exists()
    {
        var (a, b) = (Arena(), Arena());
        foreach (var x in new[] { a, b })
        {
            Lead(x, "fire", null, PressLevel.None, 0, dead: 2).Known.Clear();
            Assert.NotNull(NextEdition(x));
        }
        Assert.Equal(a.Hash(), b.Hash());
        var again = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(again));
        Assert.Equal(a.World.Press!.Desks[0].Editions.Count, again.Press!.Desks[0].Editions.Count);

        var none = Of(3, Power("corredor", "\"movement.sprint:60\"", mode: "Passive"), "corredor", player: false);
        Assert.Null(none.World.Press);
        string hash = none.Hash();
        none.World.UsePress(new PressRules { Enabled = false, Outlets = [Gazette] });
        Assert.Equal(hash, none.Hash());
        Assert.Null(PressViews.Of(none.World, none.Hero));
    }

    [Fact]
    public void The_archive_keeps_only_the_last_editions()
    {
        var a = Arena();
        a.World.UsePress(a.World.PressRules! with { Keep = 3 }, a.World.Press);
        var desk = Desk(a);
        for (int i = 0; i < 6; i++)
        {
            Lead(a, "fire", null, PressLevel.None, 0);
            Close(a, desk);
        }
        Assert.Equal([4, 5, 6], desk.Editions.Select(e => e.No));
    }

    [Fact]
    public void Every_word_exists_in_both_languages_and_every_topic_can_be_written()
    {
        var words = PressWords.Default;
        foreach (var text in words.Topics.Values.SelectMany(t => new[] { t.Title, t.Body }).Concat(words.Lines.Values).Concat(words.Who.Values).Concat(words.Words.Values)) Assert.True(text.Pt.Length > 0 && text.En.Length > 0);
        var a = Arena();
        foreach (var (id, _) in words.Topics)
            foreach (PressLevel level in Enum.GetValues<PressLevel>())
            {
                var piece = PressWriter.Of(a.World, Gazette, new PressArticle { Topic = id, Level = level, Actor = a.Hero.Id.Value, Who = a.Hero.Name, City = a.Hero.City.Value, Age = 30, Seers = 3, BeforeMs = 1, BeforeLevel = PressLevel.Blur });
                Assert.DoesNotContain('{', piece.Title.Pt + piece.Title.En + piece.Body.Pt + piece.Body.En);
            }
    }
}
