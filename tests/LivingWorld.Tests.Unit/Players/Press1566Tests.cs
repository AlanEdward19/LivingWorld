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

    /// <summary>Fecha a edição, e quem lê a lê (no mundo, ao longo da manhã).</summary>
    private static void Close(PowerArena a, PressDesk desk)
    {
        var (rules, outlet, no) = (a.World.PressRules!, a.World.PressRules!.Outlets[0], desk.No);
        PressEditor.Close(a.World, a.Ctx, rules, outlet, desk, []);
        if (desk.No > no) PressReaders.Spread(a.World, a.Ctx, rules, outlet, desk, desk.Editions[^1]);
    }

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
        Assert.Contains(a.Hero.Name, PressWriter.Of(a.World, Gazette, three).Body.En); // o modo de dizer muda; o nome, não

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
        Assert.Equal((null, PressLevel.Face, 0L, false), (face.Who, face.Level, face.Before, face.First)); // salvou de cara limpa: é notícia, mas ninguém sabe que é o mesmo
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

    /// <summary>#1504: o avião caiu fora do mapa: ninguém vai a pé até lá, e o mundo segue.</summary>
    [Theory]
    [InlineData(5, -3)]
    [InlineData(-1, 2)]
    [InlineData(10_000, 2)]
    public void Nobody_walks_to_a_place_outside_the_map(int x, int y)
    {
        var a = Arena();
        Is(a.Other);
        var lead = Lead(a, "power", a.Hero, PressLevel.Face, 8, power: true);
        (lead.X, lead.Y) = (x, y);
        a.Other.SetBodyTask(null);
        a.Other.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, a.Ctx.CurrentMs);
        PressTrips.Step(a.World, a.Ctx, a.World.PressRules! with { WalkCells = int.MaxValue }, Gazette, lead, a.Other, PressSystem.Trip, a.Ctx.CurrentMs);
        Assert.False(PressTrips.OnCall(a.Other));
        Assert.NotEmpty(LivingWorld.Simulation.Fire.FireExit.Path(a.World, a.Other, a.Other.CurrentLocation, new CellCoord(x, y))); // e a rota até lá não quebra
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
        var (one, two, rumor) = (Apart(a, 0), Apart(a, 1), Apart(a, 2));
        foreach (var eye in new[] { one, two }) DoubleLife.Clue(a.World, a.Ctx, a.Hero, eye, 100, null);
        DoubleLife.Clue(a.World, a.Ctx, a.Hero, rumor, 100, one.Id.Value); // só ouviu dizer
        var rules = a.World.PressRules!;
        for (int i = 0; i < 3; i++) PressSecrets.Clue(a.World, a.Ctx, rules, Gazette, a.Other, a.Hero, names: true, one.Id.Value); // a mesma boca, três vezes
        PressSecrets.Clue(a.World, a.Ctx, rules, Gazette, a.Other, a.Hero, names: true, rumor.Id.Value);
        Assert.Equal([one.Id.Value], a.World.Press!.ProbeOf(Gazette.Id, a.Hero.Id.Value)!.Sources);
        Assert.Empty(a.World.Press!.Deals);
        PressSecrets.Clue(a.World, a.Ctx, rules, Gazette, a.Other, a.Hero, names: true, two.Id.Value);
        Assert.True(DoubleLife.Knows(a.World, a.Hero, a.Other));
        Assert.Equal(PressDeal.Decide, Assert.Single(a.World.Press.Deals).Kind);
        Assert.Equal([two.Id.Value], PressSecrets.Chain(DoubleLife.Knowers(a.World, a.Hero), a.Other.Id.Value));
    }

    /// <summary>O enésimo adulto que não é da casa do herói, do repórter nem dos outros.</summary>
    private static Npc Apart(PowerArena a, int at) =>
        a.World.Npcs.Where(n => n.IsAlive && n.ControllerId is null && n.AgeYears(a.World.CurrentDate) >= 18 && n.Household is not null && n.Household != a.Hero.Household && n.Household != a.Other.Household).DistinctBy(n => n.Household!.Value.Value).ElementAt(at);

    [Fact]
    public void Nobody_is_paid_or_counted_twice_for_the_same_secret()
    {
        var a = Arena();
        Mask(a);
        var who = Apart(a, 0);
        DoubleLife.Clue(a.World, a.Ctx, a.Hero, who, 100, null);
        Assert.True(PressSecrets.Asks(a.World, Gazette.Id, a.Hero, who));
        Assert.False(PressSecrets.Asks(a.World, Gazette.Id, a.Hero, who));
        int clues = a.World.Press!.ProbeOf(Gazette.Id, a.Hero.Id.Value)!.Sources.Count;
        Is(who, loyal: 0, honest: 0, kind: 0, ambitious: 100, outgoing: 100, rash: 100);
        for (int i = 0; i < 20; i++) PressTalk.Ask(a.World, a.Ctx, a.World.PressRules!, Gazette, null, a.Other, who, a.Hero);
        Assert.Equal(clues, a.World.Press.ProbeOf(Gazette.Id, a.Hero.Id.Value)!.Sources.Count);
    }

    [Fact]
    public void Weeks_of_work_reach_the_name_without_any_witness()
    {
        var a = Arena();
        Mask(a);
        var rules = a.World.PressRules!;
        int slips = 0;
        while (a.World.Press!.Deals.Count == 0 && slips < 99)
        {
            PressSecrets.Clue(a.World, a.Ctx, rules, Gazette, a.Other, a.Hero, names: false, Apart(a, 0).Id.Value);
            slips++;
        }
        Assert.InRange(slips, 8, 20);
        Assert.True(DoubleLife.Knows(a.World, a.Hero, a.Other));
    }

    [Fact]
    public void A_masked_hero_of_fifteen_carries_the_same_weight_found_charged_sold_and_printed()
    {
        var a = Arena();
        Mask(a);
        var desk = Desk(a);
        Young(a.World, a.Hero, 15);
        var rules = a.World.PressRules!;
        foreach (int i in new[] { 0, 1 })
        {
            DoubleLife.Clue(a.World, a.Ctx, a.Hero, Apart(a, i), 100, null);
            PressSecrets.Clue(a.World, a.Ctx, rules, Gazette, a.Other, a.Hero, names: true, Apart(a, i).Id.Value);
        }
        var found = Assert.Single(a.World.Press!.Deals);
        a.Hero.CreditWallet(new Money(1000));
        Assert.Null(PressSecrets.Blocked(a.World, rules, found, a.Other, a.Hero, PressDeal.Blackmail));
        PressSecrets.Choose(a.World, a.Ctx, rules, found, a.Other, a.Hero, PressDeal.Blackmail);
        Assert.Equal(PressDeal.Blackmail, found.Kind);
        Assert.True(found.Amount > 0);
        Lead(a, "power", a.Hero, PressLevel.Suit, 2, power: true);
        Close(a, desk);
        PressSecrets.Choose(a.World, a.Ctx, rules, found, a.Other, a.Hero, PressDeal.Publish);
        Close(a, desk);
        var article = desk.Editions[^1].Articles.Single(x => x.Topic == "identity");
        Assert.Equal((PressLevel.Name, a.Hero.Name), (article.Level, article.Who));
        Assert.True(article.BeforeMs > 0); // cita o que o jornal já contou do mascarado
        Assert.Contains(a.Hero.Name, PressWriter.Of(a.World, Gazette, article).Body.Pt);
        Assert.True(a.World.Press.Exposed(a.Hero.Id.Value));
    }

    [Fact]
    public void A_minor_without_a_double_life_is_never_named_and_leaves_no_trail()
    {
        var a = Arena();
        var desk = Desk(a);
        Young(a.World, a.Hero, 15);
        PressSecrets.Choose(a.World, a.Ctx, a.World.PressRules!, new PressDeal { Outlet = Gazette.Id, Reporter = a.Other.Id.Value, Actor = a.Hero.Id.Value }, a.Other, a.Hero, PressDeal.Publish);
        Assert.Empty(a.World.Press!.Leads);
        for (int i = 0; i < 2; i++)
        {
            Lead(a, "power", a.Hero, PressLevel.Name, 2, power: true);
            Close(a, desk);
        }
        foreach (var article in desk.Editions.SelectMany(e => e.Articles))
        {
            Assert.Equal((PressLevel.Face, null, 0L), (article.Level, article.Who, article.BeforeMs));
            Assert.DoesNotContain(a.Hero.Name, PressWriter.Of(a.World, Gazette, article) is var p ? p.Title.Pt + p.Body.Pt : "");
        }
        Assert.Equal(2, desk.Editions.Count);
    }

    [Fact]
    public void A_kind_reporter_weighs_that_the_hero_is_a_kid_and_a_cold_one_does_not()
    {
        var a = Arena();
        Mask(a);
        double Guard(int kind)
        {
            Is(a.Other, kind: kind);
            var l = PressSecrets.Of(a.World, new PressVoices(), a.Other, a.Hero, buyer: false);
            return l.Guard / (l.Guard + l.Publish + l.Blackmail + l.Sale);
        }
        var (warm, cold) = (Guard(95), Guard(0));
        Young(a.World, a.Hero, 15);
        Assert.InRange(Guard(95), warm * 1.3, 0.95); // pesa, e não impede
        Assert.Equal(cold, Guard(0), 3);
    }

    [Fact]
    public void A_somber_paper_tells_the_same_fact_in_its_own_voice_and_a_look_must_be_readable()
    {
        var a = Arena();
        var somber = Gazette with { Style = PressOutlet.Somber };
        foreach (var topic in PressWords.Default.Styles[PressOutlet.Somber].Voice.Keys)
            for (int way = 0; way < PressWords.Default.Ways(somber, topic).Count; way++)
            {
                var article = new PressArticle { Topic = topic, Way = way, Level = PressLevel.Name, Who = a.Hero.Name, Actor = a.Hero.Id.Value, City = a.Hero.City.Value, Age = 30, Seers = 2 };
                var (own, common) = (PressWriter.Of(a.World, somber, article), PressWriter.Of(a.World, Gazette, article));
                Assert.NotEqual(common.Title.Pt, own.Title.Pt);
                Assert.DoesNotContain('{', own.Title.Pt + own.Title.En + own.Body.Pt + own.Body.En);
            }
        var ok = new PressPage("ffffff", "101010", "1f4e8c");
        Assert.Null(new PressRules { Outlets = [somber with { Look = new PressLook(ok, ok) }] }.Problem());
        foreach (var bad in new[] { ok with { Ink = "aaaaaa" }, ok with { Name = "dddddd" }, ok with { Back = "branco" } })
            Assert.Contains("Look", new PressRules { Outlets = [somber with { Look = new PressLook(ok, bad) }] }.Problem());
    }

    [Fact]
    public void After_a_name_comes_out_the_town_keeps_its_mouth_shut_for_about_a_year()
    {
        var a = Arena();
        Mask(a);
        var desk = Desk(a);
        var second = Apart(a, 3);
        DoubleLife.Begin(a.World, second, HiddenLife.Vigilant, "Brisa");
        var who = Apart(a, 0);
        Is(who, loyal: 20, honest: 20, kind: 20, ambitious: 90, outgoing: 90, rash: 90);
        double Chance() => PressTalk.Of(a.World, new PressVoices(), who, second, pays: false).Chance;
        double calm = Chance();
        PressSecrets.Choose(a.World, a.Ctx, a.World.PressRules!, new PressDeal { Outlet = Gazette.Id, Reporter = a.Other.Id.Value, Actor = a.Hero.Id.Value }, a.Other, a.Hero, PressDeal.Guard);
        Assert.Equal(calm, Chance()); // descobrir e guardar não assusta ninguém
        PressSecrets.Choose(a.World, a.Ctx, a.World.PressRules!, new PressDeal { Outlet = Gazette.Id, Reporter = a.Other.Id.Value, Actor = a.Hero.Id.Value }, a.Other, a.Hero, PressDeal.Publish);
        Close(a, desk);
        double hushed = Chance();
        Assert.True(hushed < calm * 0.3, $"{calm} {hushed}");
        string city = who.City.Value.ToString();
        long year = (long)a.World.Calendar.HoursPerYear * WorldMillis.PerHour;
        a.World.Press!.Scandals![city] -= year / 2;
        Assert.InRange(Chance(), hushed * 1.01, calm * 0.99);
        a.World.Press.Scandals[city] -= year;
        Assert.Equal(calm, Chance());
    }

    [Fact]
    public void A_player_who_reports_or_who_tells_is_never_stopped_by_the_scandal_and_hears_the_truth()
    {
        var a = Arena(player: true); // o jogador é a fonte
        var desk = Desk(a);
        DoubleLife.Begin(a.World, a.Other, HiddenLife.Vigilant, "Brisa");
        desk.Stories.Add(new PressStory { Actor = a.Other.Id.Value, LastLevel = PressLevel.Suit });
        var (reporter, eye) = (Apart(a, 0), Apart(a, 1));
        a.World.Press!.Scandals = new(StringComparer.Ordinal) { [a.Hero.City.Value.ToString()] = a.Ctx.CurrentMs };
        desk.Voice = reporter.Id.Value;
        Place(a.World, reporter, new CellCoord(a.Hero.CurrentLocation.X + 1, a.Hero.CurrentLocation.Y));
        foreach (var one in new[] { a.Hero, eye }) DoubleLife.Clue(a.World, a.Ctx, a.Other, one, 100, null);
        PressSecrets.Clue(a.World, a.Ctx, a.World.PressRules!, Gazette, reporter, a.Other, names: true, eye.Id.Value);
        Assert.Empty(a.World.Press.Deals);
        var told = PlayerInteractions.Interact(a.World, a.Ctx, a.Hero, PressViews.Kind, a.Other.Id.Value, $"{PressTips.TellSecret}:{Gazette.Id}");
        Assert.True(told.IsSuccess, told.Error);
        Assert.Equal(reporter.Id.Value, Assert.Single(a.World.Press.Deals).Reporter);

        a = Arena(player: true); // o jogador é o repórter
        DoubleLife.Begin(a.World, a.Other, HiddenLife.Vigilant, "Brisa");
        a.World.Press!.Scandals = new(StringComparer.Ordinal) { [a.Hero.City.Value.ToString()] = a.Ctx.CurrentMs };
        foreach (int i in new[] { 0, 1 })
        {
            DoubleLife.Clue(a.World, a.Ctx, a.Other, Apart(a, i), 100, null);
            PressSecrets.Clue(a.World, a.Ctx, a.World.PressRules!, Gazette, a.Hero, a.Other, names: true, Apart(a, i).Id.Value);
        }
        var deal = Assert.Single(a.World.Press.Deals);
        Assert.Equal((a.Hero.Id.Value, PressDeal.Decide), (deal.Reporter, deal.Kind));
        PressSecrets.Daily(a.World, a.Ctx, a.World.PressRules!, 99);
        Assert.Equal(PressDeal.Decide, deal.Kind); // e ninguém decide por ele
    }

    [Fact]
    public void News_of_the_hidden_folk_carries_its_mark()
    {
        var a = Arena();
        PressReaders.Know(a.World, a.Other, new PressArticle { Topic = "cup", Fact = 999, Score = 60 }, a.Ctx.CurrentTick, folk: true);
        Assert.True(Assert.Single(a.Other.Psyche!.Heard!, h => h.Fact == 999).Folk);
    }

    private static void Young(WorldState world, Npc npc, int years) =>
        typeof(Npc).GetProperty(nameof(Npc.BirthDate))!.SetValue(npc, world.CurrentDate.AddYears(-years));

    // ---------------- de que se trata, onde e quem ----------------

    [Fact]
    public void A_theft_names_only_who_somebody_points_to()
    {
        var a = Arena();
        a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        var (victim, eye, wrong) = (Apart(a, 0), Apart(a, 1), Apart(a, 2));
        string Told(long id, int seers = 1) => $"{a.Hero.Id.Value}|{victim.Id.Value}|pessoa|fome|moeda|50|50|levou|{seers}|{id}";
        PressIntake.OnEvent(a.World, a.Ctx, WorldEventKind.TheftCommitted, Told(-1), "crime");
        var unseen = Assert.Single(a.World.Press!.Leads);
        Assert.Equal((-1L, victim.Id.Value, 50L), (unseen.Actor, unseen.Victim, unseen.Count)); // ninguém viu: a vítima só sabe o que sumiu
        Assert.Equal((victim.Id.Value, PressLevel.None), (Assert.Single(unseen.Seers).Npc, unseen.Seers[0].Level));

        a.World.Press.Leads.Clear();
        var book = a.World.Crime!;
        var open = new CrimeCase { Id = 5, Kind = CrimeKind.Theft, Accused = wrong.Id.Value, Victim = victim.Id.Value };
        open.Knowers.Add(new CaseKnower { Npc = eye.Id.Value, Accused = wrong.Id.Value });
        book.Cases.Add(open);
        PressIntake.OnEvent(a.World, a.Ctx, WorldEventKind.TheftCommitted, Told(5), "crime");
        Assert.Equal(wrong.Id.Value, Assert.Single(a.World.Press.Leads).Actor); // o apontado, e não quem foi

        a.World.Press.Leads.Clear();
        PressIntake.OnEvent(a.World, a.Ctx, WorldEventKind.TheftCommitted, Told(5, seers: 0), "crime");
        Assert.Equal(-1, Assert.Single(a.World.Press.Leads).Actor); // ninguém viu: é só a desconfiança da vítima
    }

    [Fact]
    public void The_story_belongs_to_the_city_where_it_happened()
    {
        var a = Arena();
        var start = a.Hero.CurrentLocation;
        Place(a.World, a.Other, new CellCoord(start.X + 2, start.Y));
        var home = a.Hero.City;
        var away = new LivingWorld.Domain.Cities.City(a.World.NextCityId(), new CellCoord(start.X + 1, start.Y), 0, null, LivingWorld.Domain.Cities.AggregatePopulationPool.Empty);
        a.World.AddCity(away);
        PressIntake.Shown(a.World, a.Ctx, a.Hero);
        Assert.NotEqual(home, away.Id);
        Assert.Equal(away.Id.Value, Assert.Single(a.World.Press!.Leads).City);

        a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        a.World.Crime!.Cases.Add(new CrimeCase { Id = 8, Kind = CrimeKind.Theft, City = away.Id.Value, Accused = a.Other.Id.Value });
        Place(a.World, a.Hero, new CellCoord(start.X + 1, start.Y));
        a.World.Press.Leads.Clear();
        PressIntake.OnEvent(a.World, a.Ctx, WorldEventKind.Verdict, $"{a.Other.Id.Value}|{a.Hero.Id.Value}|8|furto|culpado|multa|0|1", "crime"); // a corte que julgou
        PressIntake.OnEvent(a.World, a.Ctx, WorldEventKind.OfficeTaken, $"{a.Other.Id.Value}|{away.Id.Value}|juiz|eleito", "crime"); // a cidade do cargo
        PressIntake.OnEvent(a.World, a.Ctx, WorldEventKind.Marriage, $"{a.Hero.Id.Value}|{Apart(a, 0).Id.Value}", "family"); // onde se casaram
        Assert.Equal(["verdict", "office", "wedding"], a.World.Press.Leads.Select(l => l.Topic));
        Assert.All(a.World.Press.Leads, l => Assert.Equal(away.Id.Value, l.City));
    }

    [Fact]
    public void A_kidnapping_is_told_from_where_it_happened_and_never_from_the_hiding_place()
    {
        foreach (string motive in new[] { "resgate", "posse" })
        {
            var a = Arena();
            a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
            var (taken, taker) = (Apart(a, 0), Apart(a, 1));
            var from = new CellCoord(a.Hero.CurrentLocation.X + 3, a.Hero.CurrentLocation.Y + 1);
            Place(a.World, taken, from);
            Kidnapping.Abduct(a.World, a.Ctx, taker, taken, motive, 0, new WorldRng(3));
            var held = a.World.Crime!.CaptivityOf(taken.Id.Value)!;
            a.World.Press!.Leads.Clear();
            PressIntake.Taken(a.World, a.Ctx, taken, motive, from); // como quando alguém viu
            var lead = Assert.Single(a.World.Press.Leads);
            Assert.Equal(("kidnap", from.X, from.Y, motive == "posse"), (lead.Topic, lead.X, lead.Y, lead.Nameless));
            Assert.NotEqual((held.HoldX, held.HoldY), (lead.X, lead.Y));
            var desk = Desk(a);
            lead.Known.Add(new PressKnown { Outlet = Gazette.Id, Reporter = a.Other.Id.Value, Stage = PressKnown.Reported, There = true });
            Close(a, desk);
            Assert.Equal(motive == "posse", Assert.Single(desk.Editions[0].Articles).Whom is null);

            PressIntake.OnEvent(a.World, a.Ctx, WorldEventKind.KidnappingEnded, $"{taken.Id.Value}|{taker.Id.Value}|soltura|3|0|-1", "crime");
            Assert.Equal(motive == "posse", Assert.Single(a.World.Press.Leads, l => l.Topic == "kidnap-end").Nameless); // a volta herda o silêncio
        }
    }

    [Fact]
    public void Who_vanishes_unseen_is_missed_hours_later_by_who_lives_with_them()
    {
        var a = Arena();
        a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        bool Adult(Npc n) => n.IsAlive && n.AgeYears(a.World.CurrentDate) >= 18;
        var taken = a.World.Npcs.First(n => Adult(n) && n.Household is { } h && n.Household != a.Hero.Household && a.World.FindHousehold(h)!.Members.Any(m => m != n.Id && a.World.FindNpc(m) is { } k && Adult(k)));
        var taker = a.World.Npcs.First(n => Adult(n) && n.Household is not null && n.Household != taken.Household && n.Household != a.Hero.Household);
        Place(a.World, taken, new CellCoord(a.Hero.CurrentLocation.X + 30, a.Hero.CurrentLocation.Y + 30));
        Kidnapping.Abduct(a.World, a.Ctx, taker, taken, "resgate", 0, new WorldRng(3));
        a.World.Press!.Leads.Clear();
        a.World.Press.Agenda.Clear();
        PressIntake.Missed(a.World, a.Ctx);
        Assert.Empty(a.World.Press.Leads); // ainda é cedo
        a.World.Crime!.CaptivityOf(taken.Id.Value)!.StartTick -= 8;
        PressIntake.Missed(a.World, a.Ctx);
        PressIntake.Missed(a.World, a.Ctx);
        var home = a.World.FindHousehold(taken.Household!.Value)!.Location;
        var lead = Assert.Single(a.World.Press.Leads);
        Assert.Equal(("missing", home.X, home.Y), (lead.Topic, lead.X, lead.Y));
    }

    [Fact]
    public void A_wedding_with_a_minor_is_no_news()
    {
        var a = Arena();
        var (one, two) = (Apart(a, 0), Apart(a, 1));
        Young(a.World, two, 16);
        PressIntake.OnEvent(a.World, a.Ctx, WorldEventKind.Marriage, $"{one.Id.Value}|{two.Id.Value}", "family");
        Assert.Empty(a.World.Press!.Leads);
    }

    [Fact]
    public void Who_is_held_or_asleep_reads_nothing_and_a_paper_by_a_resident_pays_the_town()
    {
        var a = Arena(Gazette with { Price = 2, Channels = [PressOutlet.Paper] });
        var desk = Desk(a);
        foreach (var npc in a.World.Npcs.Where(n => n.IsAlive)) npc.CreditWallet(new Money(100));
        var sleeper = Apart(a, 0);
        foreach (var npc in a.World.Npcs.Where(n => n.Household == sleeper.Household)) npc.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Sleep, a.Ctx.CurrentMs);
        var town = a.World.FindCity(a.Hero.City)!;
        long all = town.Treasury.Amount + a.World.Npcs.Sum(n => n.Wallet.Amount), till = town.Treasury.Amount;
        Lead(a, "fire", null, PressLevel.None, 0, dead: 2);
        Close(a, desk);
        Assert.DoesNotContain(sleeper.Psyche?.Heard ?? [], h => h.What == WorldEventKind.NewsPublished);
        Assert.Contains(a.World.Npcs, n => n.Psyche?.Heard?.Any(h => h.What == WorldEventKind.NewsPublished) == true);
        Assert.True(town.Treasury.Amount > till);
        Assert.Equal(all, town.Treasury.Amount + a.World.Npcs.Sum(n => n.Wallet.Amount));
    }

    [Fact]
    public void A_printed_secret_is_a_mark_and_not_a_list_of_everybody()
    {
        var a = Arena();
        Mask(a);
        var far = Guid.NewGuid();
        DoubleLife.Publish(a.World, a.Hero, far);
        Assert.False(DoubleLife.Knows(a.World, a.Hero, a.Other)); // saiu noutra cidade, e ele não leu
        PressReaders.Know(a.World, a.Other, new PressArticle { Topic = "office", Actor = a.Hero.Id.Value, Who = a.Hero.Name, Fact = 998, Score = 60 }, a.Ctx.CurrentTick);
        Assert.False(DoubleLife.Knows(a.World, a.Hero, a.Other)); // outra notícia com o nome dele não revela nada
        PressReaders.Know(a.World, a.Other, new PressArticle { Topic = "identity", Actor = a.Hero.Id.Value, Who = a.Hero.Name, Fact = 999, Score = 60 }, a.Ctx.CurrentTick);
        Assert.True(DoubleLife.Knows(a.World, a.Hero, a.Other)); // leu
        var neighbour = Apart(a, 0);
        Assert.False(DoubleLife.Knows(a.World, a.Hero, neighbour));
        DoubleLife.Publish(a.World, a.Hero, neighbour.City.Value);
        Assert.True(DoubleLife.Knows(a.World, a.Hero, neighbour)); // mora onde saiu
        Assert.Equal(2, a.World.DoubleLifeOf(a.Hero.Id.Value)!.Public!.Count);
        Assert.Empty(a.World.DoubleLifeOf(a.Hero.Id.Value)!.Knowers ?? []);
    }

    [Fact]
    public void The_player_who_saw_it_tells_the_paper_only_if_he_wants_to()
    {
        var a = Arena(player: true);
        Desk(a);
        var lead = Lead(a, "power", a.Other, PressLevel.Face, 1, power: true); // sem ninguém que visse não há pista
        lead.Known.Clear();
        lead.Seers.Clear();
        lead.Seers.Add(new PressSeer(a.Hero.Id.Value, PressLevel.Face));
        var known = new PressKnown { Outlet = Gazette.Id, Reporter = a.Other.Id.Value };
        lead.Known.Add(known);
        var reporter = Apart(a, 0);
        PressTalk.Interview(a.World, a.Ctx, a.World.PressRules!, Gazette, lead, known, reporter, there: true);
        Assert.Equal(PressLevel.None, known.Level);
        a.World.Press!.Desks[0].Voice = reporter.Id.Value;
        Place(a.World, reporter, new CellCoord(a.Hero.CurrentLocation.X + 1, a.Hero.CurrentLocation.Y));
        var told = PlayerInteractions.Interact(a.World, a.Ctx, a.Hero, PressViews.Kind, lead.Id, $"{PressTips.TellScene}:{Gazette.Id}");
        Assert.True(told.IsSuccess, told.Error);
        Assert.Equal(PressLevel.Face, known.Level);
        Assert.False(PlayerInteractions.Interact(a.World, a.Ctx, a.Hero, PressViews.Kind, lead.Id, $"{PressTips.TellScene}:{Gazette.Id}").IsSuccess);
    }

    [Fact]
    public void A_holdup_says_when_where_what_was_taken_and_who_told_it_and_the_wording_changes()
    {
        var a = Arena();
        var article = new PressArticle { Topic = "holdup", Actor = -1, Whom = "Rui Alves", City = a.Hero.City.Value, Count = 1, Spot = "near", SpotOf = 7, Ms = 21L * 3_600_000, Recent = true };
        string Text(bool en) => PressWriter.Of(a.World, Gazette, article, _ => "Padaria Central") is var p && en ? p.Title.En + " " + p.Body.En : PressWriter.Of(a.World, Gazette, article, _ => "Padaria Central").Title.Pt + " " + PressWriter.Of(a.World, Gazette, article, _ => "Padaria Central").Body.Pt;
        foreach (string part in new[] { "21h", "perto da Padaria Central", "Levaram 1 moeda.", "Rui Alves contou" }) Assert.Contains(part, Text(false));
        foreach (string part in new[] { "9 pm", "near Padaria Central", "Rui Alves told" }) Assert.Contains(part, Text(true));
        article.Persona = "o Capitão Geada";
        (article.Actor, article.Level, article.Topic, article.Whom, article.Count) = (a.Hero.Id.Value, PressLevel.Suit, "rescue-plane", null, 0);
        article.Way = 1;
        Assert.Contains("graças ao Capitão Geada", Text(false));

        var desk = Desk(a);
        var ways = new List<int>();
        for (int i = 0; i < 4; i++)
        {
            Lead(a, "fire", null, PressLevel.None, 0);
            Close(a, desk);
            ways.Add(desk.Editions[^1].Articles[0].Way % 3);
        }
        for (int i = 1; i < 4; i++) Assert.NotEqual(ways[i - 1], ways[i]);
    }

    [Fact]
    public void A_trial_with_a_sentence_and_an_acquittal_are_different_stories()
    {
        foreach (int days in new[] { 0, 30 })
        {
            var a = Arena();
            PressIntake.OnEvent(a.World, a.Ctx, WorldEventKind.PowerTrialHeld, $"{a.Other.Id.Value}|corredor|2|{days}", "study");
            var lead = Assert.Single(a.World.Press!.Leads);
            Assert.Equal((days > 0 ? "trial" : "trial-free", (long)days), (lead.Topic, lead.Count));
            var text = PressWriter.Of(a.World, Gazette, new PressArticle { Topic = lead.Topic, Actor = lead.Actor, Who = a.Other.Name, Level = PressLevel.Name, Count = lead.Count, City = lead.City });
            Assert.Contains(a.Other.Name, text.Title.Pt);
            Assert.Equal(days > 0, text.Body.Pt.Contains("30 dias", StringComparison.Ordinal) && text.Body.En.Contains("30 days", StringComparison.Ordinal));
        }
    }

    /// <summary>Um caso, noutra hora que o anterior, e os assuntos da edição que saiu (nenhum, se não saiu).</summary>
    private static string[] Out(PowerArena a, string topic, Npc? actor = null, int dead = 0, Npc? victim = null, bool tipped = false, Npc? seer = null)
    {
        var desk = a.World.Press!.Desks[0];
        int before = desk.No;
        a.World.Press.Leads.Clear();
        var lead = Lead(a, topic, actor, actor is null ? PressLevel.None : PressLevel.Suit, actor is null ? 0 : 3, dead);
        lead.Victim = victim?.Id.Value ?? -1;
        lead.Known[0].Tipped = tipped;
        if (seer is not null) lead.Seers.Add(new PressSeer(seer.Id.Value, PressLevel.Face));
        Close(a, desk);
        return desk.No == before ? [] : [.. desk.Editions[^1].Articles.Select(x => x.Topic)];
    }

    [Fact]
    public void After_three_holdups_in_a_month_the_next_ones_come_out_as_a_single_story()
    {
        var a = Arena();
        var desk = Desk(a);
        for (int i = 0; i < 3; i++) Assert.Equal(["holdup"], Out(a, "holdup"));
        Assert.Empty(Out(a, "holdup"));
        Assert.Empty(Out(a, "robbery"));
        Assert.Equal([PressWaves.Holdups], Out(a, "holdup"));
        Assert.Equal(3, desk.Editions[^1].Articles[0].Count);
        var text = PressWriter.Of(a.World, Gazette, desk.Editions[^1].Articles[0]);
        foreach (string said in new[] { text.Title.Pt + text.Body.Pt, text.Title.En + text.Body.En }) Assert.Contains("3", said);
        Assert.Empty(Out(a, "holdup")); // a conta recomeça
        Assert.Equal(["holdup"], Out(a, "holdup", dead: 1)); // com morte, é notícia sozinha
        Mask(a);
        Assert.Equal(["holdup"], Out(a, "holdup", a.Hero)); // um mascarado que assalta, também
    }

    [Fact]
    public void What_happens_to_a_player_or_what_he_tells_is_never_lost_in_the_wave()
    {
        var a = Arena(player: true);
        Desk(a);
        Assert.NotNull(a.Hero.ControllerId);
        for (int i = 0; i < 3; i++) Assert.Equal(["holdup"], Out(a, "holdup"));
        Assert.Empty(Out(a, "holdup"));
        Assert.Equal(["holdup"], Out(a, "holdup", victim: a.Hero));
        Assert.Equal(["holdup"], Out(a, "holdup", tipped: true));
        Assert.Equal(["robbery"], Out(a, "robbery", victim: a.Other, seer: a.Hero)); // refém ou testemunha: ainda pode contar
        Mask(a);
        for (int i = 0; i < 5; i++) Assert.Equal(["rescue-holdup"], Out(a, "rescue-holdup", a.Hero));
    }

    [Fact]
    public void The_same_masked_hero_stopping_holdups_becomes_one_story_with_his_name()
    {
        var a = Arena();
        var desk = Desk(a);
        Mask(a);
        for (int i = 0; i < 3; i++) Assert.Equal(["rescue-holdup"], Out(a, "rescue-holdup", a.Hero));
        Assert.Empty(Out(a, "rescue-holdup", a.Hero));
        Assert.Empty(Out(a, "rescue-holdup", a.Hero));
        Assert.Equal([PressWaves.Rescues], Out(a, "rescue-holdup", a.Hero));
        var whole = desk.Editions[^1].Articles[0];
        Assert.Equal((3L, a.Hero.Id.Value, PressLevel.Suit), (whole.Count, whole.Actor, whole.Level));
        var text = PressWriter.Of(a.World, Gazette, whole);
        Assert.Contains("Raio", text.Title.Pt + text.Body.Pt);
        Assert.DoesNotContain(a.Hero.Name, text.Title.Pt + text.Body.Pt + text.Title.En + text.Body.En);
    }

    [Fact]
    public void The_count_of_the_wave_survives_a_save_and_a_quiet_month()
    {
        var a = Arena();
        var desk = Desk(a);
        for (int i = 0; i < 3; i++) Out(a, "holdup");
        Assert.Empty(Out(a, "holdup"));
        Assert.Empty(Out(a, "holdup"));
        var again = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(again));
        Assert.Equal(a.World.Press!.Agenda, again.Press!.Agenda);
        Assert.Contains(again.Press.Agenda, c => c.Key.StartsWith("wave|", StringComparison.Ordinal) && c.Value == 2);

        foreach (var edition in desk.Editions) edition.Ms -= 31L * 24 * 3_600_000;
        for (int i = 0; i < 3; i++) Assert.Equal(["holdup"], Out(a, "holdup")); // voltou a ser raro: um por um
        Assert.Equal([PressWaves.Holdups], Out(a, "holdup")); // e os dois de antes entram na conta
        Assert.Equal(3, desk.Editions[^1].Articles[0].Count);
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
        for (int i = 0; i < 60; i++) a.World.Press.Probes.Add(new PressProbe { Outlet = Gazette.Id, Actor = 9000 + i, Days = i, Sources = [1, 2], Asked = [1, 2, 3] });
        for (int i = 0; i < 40; i++) a.World.Press.Agenda[$"weather|{i}"] = i;
        a.World.Press.Scandals = new(StringComparer.Ordinal) { ["a"] = 5 };
        a.World.PressChanged();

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
        var offer = Assert.Single(PlayerInteractions.Offers(a.World, a.Hero), o => o.Kind == PressViews.Kind && o.Id == deal.Id);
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
        PressIntake.Taken(a.World, a.Ctx, child, "resgate", child.CurrentLocation);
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

    /// <summary>#1436: o jornal noticia a condenação e o banimento por estes casos como os de qualquer crime, nas duas línguas e sem dizer de quem era a criança.</summary>
    [Theory]
    [InlineData(CrimeKind.EndedPregnancy, "aborto", "abortion")]
    [InlineData(CrimeKind.Infanticide, "infanticídio", "infanticide")]
    public void The_paper_tells_of_a_refused_birth_that_went_to_court_like_any_other_crime(CrimeKind kind, string pt, string en)
    {
        var a = Arena();
        var desk = Desk(a);
        string crime = Justice.KindName(kind);
        PressIntake.OnEvent(a.World, a.Ctx, WorldEventKind.Verdict, $"{a.Hero.Id.Value}|{a.Other.Id.Value}|4|{crime}|culpado|banimento|0|1", "crime");
        PressIntake.OnEvent(a.World, a.Ctx, WorldEventKind.Banished, $"{a.Hero.Id.Value}|4|{crime}|sentenca", "crime");
        Assert.Equal(["verdict", "banished"], a.World.Press!.Leads.Select(l => l.Topic));
        foreach (var lead in a.World.Press.Leads) lead.Known.Add(new PressKnown { Outlet = Gazette.Id, Reporter = a.Hero.Id.Value, Stage = PressKnown.Reported, There = true, Level = PressLevel.Name });
        Close(a, desk);
        var told = desk.Editions[0].Articles.Select(x => PressWriter.Of(a.World, Gazette, x)).ToList();
        Assert.Contains(pt, string.Join(' ', told.Select(p => p.Title.Pt + p.Body.Pt)));
        Assert.Contains(en, string.Join(' ', told.Select(p => p.Title.En + p.Body.En)));
        Assert.Contains(a.Hero.Name, string.Join(' ', told.Select(p => p.Body.Pt)));
        Assert.DoesNotContain(a.Other.Name, string.Join(' ', told.Select(p => p.Title.Pt + p.Body.Pt + p.Title.En + p.Body.En)));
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
        for (article.Way = 0; article.Way < 8; article.Way++) titles.Add(PressWriter.Of(a.World, Gazette, article).Title.En);
        Assert.Equal(4, titles.Count);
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
