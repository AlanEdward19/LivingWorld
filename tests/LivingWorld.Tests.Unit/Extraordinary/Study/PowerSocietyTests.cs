using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Study;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;
using StudySociety = LivingWorld.Domain.Extraordinary.StudySociety;

namespace LivingWorld.Tests.Unit.Extraordinary.Study;

/// <summary>#1371: a sociedade do povo com dom: família, escola, casa, prova, taça, jogo, dinheiro, conselho, círculo, mal da lua, lareira, varinha e jornal.</summary>
public partial class PowerStudyTests
{
    private static StudySociety Society(WorldState w) => w.Extraordinary.Study!.Society!;

    private static Npc Named(WorldState w, string name) => w.Npcs.First(n => n.Name == name);

    private static long Money(WorldState w) => w.Npcs.Sum(n => n.Wallet.Amount) + w.Workplaces.Sum(p => p.Treasury.Amount) + w.ActiveCities().Sum(c => c.Treasury.Amount);

    [Fact]
    public void The_society_opens_with_families_schools_houses_wands_a_dark_circle_and_a_wolf()
    {
        var w = new Scene().World;
        var folk = w.Npcs.Where(n => w.CarrierOf(n.Id)?.PowerIds.Contains("dom-de-dentro") == true).ToList();
        Assert.All(folk, n => Assert.InRange(StudyPeople.Of(w, n.Id)!.Kin, 1, 3));
        Assert.Equal(StudyFamilies.First, StudyPeople.Of(w, new(0))!.Kin); // Pedro é o primeiro da família
        Assert.Equal(2, folk.Select(n => StudyPeople.Of(w, n.Id)!.School).OfType<string>().Distinct().Count());
        Assert.True(folk.Select(n => StudyPeople.Of(w, n.Id)!.House).OfType<string>().Distinct().Count() >= 4);
        Assert.All(folk.Where(n => PowerArtifacts.Bears(w, n.Id, Wand)), n => Assert.NotNull(StudyPeople.Of(w, n.Id)!.Wand));
        Assert.Equal("Bento", Assert.Single(folk, n => StudyPeople.Of(w, n.Id)!.Circle).Name);
        Assert.Equal("mal-da-lua", StudyPeople.Of(w, Named(w, "Edgar").Id)!.Curse);
        Assert.Contains(w.PowerOrigins!.Artifacts, a => a.ArtifactId == "carro-alado");
        foreach (var child in folk.Where(n => n.MotherId is not null && StudyPeople.Of(w, n.Id)!.School is not null && StudyPeople.Of(w, n.MotherId.Value)?.School is not null)) // a escola da mãe ou a do pai
            Assert.Contains(StudyPeople.Of(w, child.Id)!.School, new[] { child.MotherId, child.FatherId }.OfType<LivingWorld.Domain.Shared.NpcId>().Select(p => StudyPeople.Of(w, p)?.School));
    }

    [Fact]
    public void The_family_comes_from_the_parents()
    {
        var s = new Scene();
        var w = s.World;
        var child = w.Npcs.First(n => n.MotherId is not null && n.FatherId is not null && n.AgeYears(w.CurrentDate) < 18 && s.Has(n, "dom-de-dentro") && s.Has(w.FindNpc(n.MotherId.Value)!, "dom-de-dentro") && s.Has(w.FindNpc(n.FatherId.Value)!, "dom-de-dentro"));
        Npc mother = w.FindNpc(child.MotherId!.Value)!, father = w.FindNpc(child.FatherId!.Value)!;
        Assert.Equal(StudyFamilies.Old, Again());
        w.RemoveExtraordinaryCarrier(father.Id);
        w.PowerStudy!.People.Remove(father.Id.Value);
        Assert.Equal(StudyFamilies.Mixed, Again());
        w.RemoveExtraordinaryCarrier(mother.Id);
        w.PowerStudy.People.Remove(mother.Id.Value);
        Assert.Equal(StudyFamilies.First, Again());

        int Again()
        {
            StudyPeople.Edit(w, child.Id).Kin = 0;
            StudyFamilies.Settle(w, s.Ctx, w.Extraordinary.Study!, Society(w), child);
            return StudyPeople.Of(w, child.Id)!.Kin;
        }
    }

    [Fact]
    public void Scorn_hurts_leaves_a_grudge_and_costs_trust()
    {
        var s = new Scene();
        var w = s.World;
        var bond = w.GetOrCreateRelationship(new(s.Hero.Id, s.Folk.Id), s.Ctx.CurrentTick);
        for (int i = 0; i < 5; i++) bond.ApplyEvent(Domain.Population.Family.RelationshipEventType.Help, w.FamilyRules);
        double trust = bond.Trust;
        StudyFamilies.Humble(w, s.Ctx, Society(w).Kin!, s.Folk, s.Hero);
        Assert.True(bond.Trust < trust);
        Assert.NotNull(w.Crime!.GrudgeOf(s.Hero.Id.Value, s.Folk.Id.Value));
        Assert.True(s.Hero.Psyche!.Shame > 0);
    }

    [Fact]
    public void Own_money_is_changed_spent_and_changed_back_without_making_or_losing_any()
    {
        var s = new Scene();
        var w = s.World;
        var coin = Society(w).Coin!;
        Assert.Equal("1 sol, 2 luas e 3 cobres", StudyMoney.Text(coin, 267));
        s.Hero.Incarnate("jogo");
        s.Hero.CreditWallet(new(500));
        long all = Money(w);
        Assert.Null(StudyMoney.Buy(w, coin, s.Hero, 100));
        Assert.Equal(100 * 24 * 98 / 100, StudyPeople.Of(w, s.Hero.Id)!.Purse);
        var shop = w.Workplaces.First(p => p.LocationType.Id == 10);
        long till = shop.Treasury.Amount;
        Assert.False(StudyMoney.Pay(w, coin, s.Hero, 100 * 24, shop)); // quem joga troca antes; a parte de quem trocou falta
        Assert.True(StudyMoney.Pay(w, coin, s.Hero, 60 * 24, shop));
        Assert.Equal(till + 60, shop.Treasury.Amount);
        Assert.Null(StudyMoney.Sell(w, coin, s.Hero));
        Assert.InRange(StudyPeople.Of(w, s.Hero.Id)!.Purse, 0, 23);
        Assert.Equal(all, Money(w));

        s.Folk.CreditWallet(new(500));
        all = Money(w);
        Assert.True(StudyMoney.Pay(w, coin, s.Folk, 60 * 24, shop)); // morador troca o que falta
        Assert.Equal(all, Money(w));
    }

    [Fact]
    public void Exams_grade_what_was_learned_and_the_house_with_more_points_takes_the_cup()
    {
        var s = new Scene(study: b => { b["Society"]!["Exams"]!["EveryDays"] = 1; b["Society"]!["Exams"]!["CupEvery"] = 1; });
        var w = s.World;
        s.Clock.Run(w, 26); // o dia zero não tem prova
        var pupils = w.Npcs.Where(n => n.AgeYears(w.CurrentDate) is >= 13 and < 24 && StudyPeople.Of(w, n.Id)?.School is not null).ToList();
        Assert.True(pupils.Count >= 3);
        foreach (var npc in pupils)
        {
            var page = StudyPeople.Edit(w, npc.Id);
            page.LessonHours = 10;
            foreach (string matter in Teaches(w)) page.Skill[matter] = npc == pupils[0] ? 1000 : 0;
        }
        w.PowerStudy!.Commons!.Points.Clear(); // as aulas do primeiro dia já deram pontos
        StudySchools.Exams(w, s.Ctx, w.Extraordinary.Study!, Society(w), pupils);
        Assert.Contains(StudyPeople.Of(w, pupils[0].Id)!.Grade, new[] { "brilhante", "firme" });
        Assert.All(pupils.Skip(1), n => Assert.Contains(StudyPeople.Of(w, n.Id)!.Grade, new[] { "apagado", "fraco" }));
        Assert.Equal((1, 0), (StudyPeople.Of(w, pupils[0].Id)!.Passed, StudyPeople.Of(w, pupils[1].Id)!.Passed));
        Assert.Equal(StudyPeople.Of(w, pupils[0].Id)!.House, w.PowerStudy!.Commons!.CupHouse);
        Assert.Contains(w.PowerStudy.Commons.News, n => n.Text.Contains("Taça das Casas"));

        static IEnumerable<string> Teaches(WorldState w) => w.Extraordinary.Study!.Classes.SelectMany(c => c.Teaches).Distinct();
    }

    [Fact]
    public void A_class_belongs_to_its_school()
    {
        var w = new Scene().World;
        var study = w.Extraordinary.Study!;
        var pupil = w.Npcs.First(n => n.AgeYears(w.CurrentDate) is >= 13 and < 24 && StudyPeople.Of(w, n.Id)?.School is not null);
        string own = StudyPeople.Of(w, pupil.Id)!.School!;
        foreach (var lesson in study.Classes) Assert.Equal(Society(w).School(own)!.Classes.Contains(lesson.Id), StudySchools.Admits(w, lesson, pupil));
    }

    [Theory]
    [InlineData(8, true)]
    [InlineData(0, false)]
    public void Who_is_seen_casting_the_forbidden_is_judged_and_jailed(int seers, bool jailed)
    {
        var s = new Scene();
        var w = s.World;
        var dark = Named(w, "Bento");
        s.Face(dark, s.Outsider, 4);
        if (seers > 0) Place(w, s.Folk, new CellCoord(s.Start.X + 2, s.Start.Y));
        s.Folk.SetCurrentActionAtMs(ActionType.Idle, w.CurrentDate.TotalMilliseconds);
        s.Cast(dark, "espinho-fundo", s.Outsider);
        Assert.Equal(1, StudyPeople.Of(w, dark.Id)!.Taint);
        Assert.Equal(seers > 0 ? 1 : 0, w.PowerStudy!.Commons?.Charges.Count ?? 0);
        if (seers > 0) w.PowerStudy.Commons!.Charges[0].Seers = seers;
        StudyCouncils.Judge(w, s.Ctx, Society(w).Council!);
        Assert.Equal(jailed, w.IsHeld(dark.Id));
        if (!jailed) return;
        Assert.Contains(s.Sink.Events, e => e.Kind == WorldEventKind.PowerTrialHeld);
        Assert.True(Society(w) is not null && w.Extraordinary.Study!.Hidden[2] is var isle && isle.X <= dark.CurrentLocation.X && dark.CurrentLocation.X < isle.X + isle.Width);

        var held = w.Crime!.Court!.Custody.Single(c => c.Npc == dark.Id.Value);
        Assert.Equal(s.Ctx.CurrentTick + Society(w).Council!.JailDays * w.Calendar.HoursPerDay, held.UntilTick);
        StudyCouncils.Judge(w, s.Ctx, Society(w).Council!);
        Assert.True(w.IsHeld(dark.Id)); // ainda falta pena
        held.UntilTick = s.Ctx.CurrentTick;
        StudyCouncils.Judge(w, s.Ctx, Society(w).Council!); // o conselho solta, haja ou não corte na cidade
        Assert.False(w.IsHeld(dark.Id));
    }

    [Fact]
    public void The_dead_leave_their_own_money_to_the_heirs_and_an_empty_vault_pays_no_one()
    {
        var s = new Scene();
        var w = s.World;
        var coin = Society(w).Coin!;
        s.Hero.Incarnate("jogo");
        s.Hero.CreditWallet(new(500));
        long all = Money(w), had = s.Hero.Wallet.Amount;
        Assert.Null(StudyMoney.Buy(w, coin, s.Hero, 100));
        StudyMoney.Leave(w, s.Hero);
        Assert.Equal(had - 2, s.Hero.Wallet.Amount); // só a parte de quem trocou
        Assert.InRange(StudyPeople.Of(w, s.Hero.Id)!.Purse, 0, coin.PerCoin - 1);
        Assert.Equal(all, Money(w));

        Assert.Null(StudyMoney.Buy(w, coin, s.Hero, 100));
        long purse = StudyPeople.Of(w, s.Hero.Id)!.Purse;
        var shop = w.Workplaces.First(p => p.LocationType.Id == 10);
        foreach (var bank in w.Workplaces.Where(p => p.LocationType.Id == coin.Place)) Assert.True(bank.TryDebitTreasury(bank.Treasury).IsSuccess);
        Assert.False(StudyMoney.Pay(w, coin, s.Hero, 24, shop));
        Assert.Equal(purse, StudyPeople.Of(w, s.Hero.Id)!.Purse);
    }

    [Fact]
    public void The_dark_circle_strikes_a_grown_person_it_hates_and_never_a_child()
    {
        var s = new Scene(study: b => b["Society"]!["Circle"]!["DeedPm"] = 1000);
        var w = s.World;
        var dark = Named(w, "Bento");
        s.Face(dark, s.Hero, 3); // 17 anos
        dark.SetCurrentActionAtMs(ActionType.Idle, w.CurrentDate.TotalMilliseconds);
        int before = StudyPeople.Of(w, dark.Id)!.Taint;
        StudyCircles.Hourly(w, s.Ctx, w.Extraordinary.Study!, Society(w), [dark]);
        Assert.Equal(before, StudyPeople.Of(w, dark.Id)!.Taint);
        s.Face(dark, s.Outsider, 3);
        StudyCircles.Hourly(w, s.Ctx, w.Extraordinary.Study!, Society(w), [dark]);
        Assert.True(StudyPeople.Of(w, dark.Id)!.Taint > before);
    }

    [Fact]
    public void Under_the_full_moon_the_cursed_body_changes_bites_and_the_draught_holds_it()
    {
        var s = new Scene(study: b => b["Society"]!["Curses"]![0]!["BitePm"] = 1000);
        var w = s.World;
        var wolf = Named(w, "Edgar");
        for (int h = 0; h < 40 * 24 && !(StudyCurses.MoonPm(w) >= 970 && w.CurrentDate.TotalMilliseconds / 3_600_000 % 24 == 23); h++) s.Clock.Run(w, 1);
        Assert.True(StudyCurses.MoonPm(w) >= 970);
        StudyPeople.Edit(w, wolf.Id).Vials = null;
        StudyPeople.Edit(w, wolf.Id).RemedyUntilMs = 0;
        s.Face(wolf, s.Outsider, 1);
        StudyCurses.Hourly(w, s.Ctx, Society(w), 23);
        Assert.Equal("lobo-de-lua", w.CarrierOf(wolf.Id)!.Runtime!.FormId);
        Assert.True(s.Outsider.Health < 100);
        Assert.Equal("mal-da-lua", StudyPeople.Of(w, s.Outsider.Id)!.Curse); // de fora também pega
        StudyCurses.Hourly(w, s.Ctx, Society(w), 9);
        Assert.Null(w.CarrierOf(wolf.Id)!.Runtime!.FormId);

        StudyPeople.Edit(w, wolf.Id).Vials = [new("cha-de-lua-mansa", 900, 0)];
        StudyCurses.Hourly(w, s.Ctx, Society(w), 23);
        Assert.Null(w.CarrierOf(wolf.Id)!.Runtime!.FormId);
        Assert.True(StudyPeople.Of(w, wolf.Id)!.RemedyUntilMs > s.Ctx.CurrentMs);
    }

    [Fact]
    public void The_hearth_takes_from_home_to_the_street_and_charges()
    {
        var s = new Scene();
        var w = s.World;
        var study = w.Extraordinary.Study!;
        s.Hero.Incarnate("jogo");
        var home = w.FindHousehold(s.Hero.Household!.Value)!.Location;
        Place(w, s.Hero, home);
        Assert.Contains("falta dinheiro", StudyChimneys.Go(w, s.Ctx, study, s.Hero, 11));
        StudyPeople.Edit(w, s.Hero.Id).Purse = 100;
        Assert.Contains(LifeRequests.ForSelf(w, s.Hero), u => u.Id == "study-go:11");
        Assert.True(LifeRequests.Do(w, s.Ctx, s.Hero, -1, "study-go:11").IsSuccess);
        Assert.Equal(94, StudyPeople.Of(w, s.Hero.Id)!.Purse);
        Assert.True(StudyChimneys.From(w, Society(w).Passages!, s.Hero).Count > 0);
        Assert.Null(StudyChimneys.Go(w, s.Ctx, study, s.Hero, StudyChimneys.Home));
        Place(w, s.Hero, s.Start);
        if (StudyChimneys.From(w, Society(w).Passages!, s.Hero).Count == 0) Assert.NotNull(StudyChimneys.Go(w, s.Ctx, study, s.Hero, 11));
    }

    [Fact]
    public void The_wand_that_fits_helps_loses_trust_in_a_duel_and_can_break()
    {
        var s = new Scene(study: b => b["Society"]!["Wands"]!["BreakPm"] = 1000);
        var w = s.World;
        var spell = w.Extraordinary.Study!.Spell("mao-vazia")!;
        s.Face(s.Folk, s.Hero, 3);
        StudyPeople.Edit(w, s.Hero.Id).Wand = new() { Wood = "cedro", Core = "x", Fit = 1000, Trust = 1000 };
        Assert.Equal(100, StudyWands.Help(w, s.Hero, spell));
        s.Land(s.Folk, "mao-vazia", s.Hero);
        Assert.Equal(750, StudyPeople.Of(w, s.Hero.Id)!.Wand!.Trust);
        Assert.True(StudyWands.Help(w, s.Hero, spell) < 100);
        StudyWands.Used(w, s.Ctx, s.Hero, spell, missed: true);
        Assert.Null(StudyPeople.Of(w, s.Hero.Id)!.Wand);
        Assert.False(PowerArtifacts.Bears(w, s.Hero.Id, Wand));
    }

    [Fact]
    public void Compelling_holds_and_takes_the_guard_frees_and_the_veil_hides()
    {
        var s = new Scene();
        var w = s.World;
        var dark = Named(w, "Bento");
        s.Face(dark, s.Folk, 3);
        s.Folk.CreditWallet(new(400));
        long all = Money(w), purse = s.Folk.Wallet.Amount;
        for (int i = 0; i < 12 && !PowerCombat.IsHeld(w, s.Folk); i++) { SpellDark.Compel(w, s.Ctx, dark, s.Folk, 20_000); if (!PowerCombat.IsHeld(w, s.Folk)) s.Wait(1); }
        Assert.True(PowerCombat.IsHeld(w, s.Folk));
        Assert.True(s.Folk.Wallet.Amount < purse);
        Assert.Equal(all, Money(w));
        SpellDark.Guard(w, s.Ctx, s.Folk, 14, 180_000);
        Assert.False(PowerCombat.IsHeld(w, s.Folk));
        Assert.True(StudyPeople.Of(w, s.Folk.Id)!.GuardUntilMs > s.Ctx.CurrentMs);

        s.Folk.SetCurrentActionAtMs(ActionType.Idle, w.CurrentDate.TotalMilliseconds);
        Assert.Contains(PowerWitness.Watching(w, dark), n => n.Id == s.Folk.Id);
        SpellDark.Veil(w, dark, 90_000);
        Assert.DoesNotContain(PowerWitness.Watching(w, dark), n => n.Id == s.Folk.Id);
        s.Wait(91);
        Assert.False(SpellDark.Veiled(w, dark));
    }

    [Fact]
    public void The_dark_spell_that_kills_costs_the_caster()
    {
        var s = new Scene();
        var dark = Named(s.World, "Bento");
        s.Face(dark, s.Outsider, 3);
        for (int i = 0; i < 8 && s.Outsider.IsAlive; i++)
        {
            s.Fill(dark);
            s.Cast(dark, "apaga-lume", s.Outsider);
            s.Wait(5);
            Assert.True(!s.Outsider.IsAlive || dark.Health < 100);
            s.Clock.Tick(s.World, 60_000);
            if (s.Outsider.IsAlive) s.Face(dark, s.Outsider, 3);
        }
        Assert.False(s.Outsider.IsAlive);
        Assert.True(dark.Health < 100);
    }

    [Fact]
    public void Weeks_of_the_wizard_world_have_matches_and_exams_and_repeat_and_survive_the_save()
    {
        Scene a = new(study: Quick), b = new(study: Quick);
        a.Clock.Run(a.World, 21 * 24);
        b.Clock.Run(b.World, 21 * 24);
        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(b.World));
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.PowerExamHeld);
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.PowerMatchPlayed);
        Assert.NotEmpty(a.World.PowerStudy!.Commons!.News);
        foreach (string creature in new[] { "lebre-de-lume", "potro-de-neblina", "serpe-do-telhado" }) Assert.Contains(a.World.Fauna, f => f.IsAlive && f.Species == creature); // os bichos do lugar seguem vivos

        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(a.World.PowerStudy.Commons.News.Count, back.PowerStudy!.Commons!.News.Count);
        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(back));

        static void Quick(JsonObject b) => b["Society"]!["Exams"]!["EveryDays"] = 14;
    }

    [Theory]
    [InlineData("Curses[0].Form", "\"nada\"", "Society.Curses[0].Form")]
    [InlineData("Council.Forbidden", "[\"faisca\"]", "Society.Council.Forbidden")]
    [InlineData("Match.Kit", "\"varinha\"", "Society.Match.Kit")]
    [InlineData("Wands.Woods[0].Trait", "\"altura\"", "Society.Wands.Woods[0].Trait")]
    [InlineData("Coin.Pieces", "[{\"Name\":\"sol\",\"Worth\":5}]", "Society.Coin.Pieces")]
    [InlineData("Circle.FromAgeYears", "12", "Society.Circle.FromAgeYears")]
    [InlineData("Schools[0].Classes", "[\"nada\"]", "Society.Schools[0].Classes")]
    public void A_wrong_field_of_the_society_is_refused_by_name(string path, string value, string expected) =>
        A_wrong_field_is_refused_by_name($"Society.{path}", value, expected);
}
