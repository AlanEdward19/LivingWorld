using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Study;
using LivingWorld.Simulation.Packs;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;
using StudyFigures = LivingWorld.Simulation.Extraordinary.Study.StudyFigures;
using Who = LivingWorld.Simulation.Extraordinary.Culture.PowerLegendsLoader.Who;

namespace LivingWorld.Tests.Unit.Extraordinary.Study;

/// <summary>#1371: o que o povo veste, as três peças de que há uma só, o grande mestre e quem chefia o círculo.</summary>
public partial class PowerStudyTests
{
    private const string First = "vara-primeira", Echo = "pedra-do-eco", Cloak = "manto-sem-hora";

    [Fact]
    public void The_world_opens_with_a_grand_master_with_the_first_wand_a_dark_lord_and_two_relics_in_old_families()
    {
        var s = new Scene();
        var w = s.World;
        var head = StudyFigures.Of(w, Who.Head)!;
        var lord = StudyFigures.Of(w, Who.Lord)!;
        Assert.NotEqual(head.Id, lord.Id);
        Assert.True(StudyPeople.Of(w, lord.Id)!.Circle);
        Assert.False(StudyPeople.Of(w, head.Id)!.Circle);
        Assert.True(head.AgeYears(w.CurrentDate) >= 60);
        Assert.Equal(head.Id, PowerArtifacts.BearerOf(w, First)!.Id);
        Assert.DoesNotContain(head.Id, new[] { PowerArtifacts.BearerOf(w, Echo)!.Id, PowerArtifacts.BearerOf(w, Cloak)!.Id });
        Assert.All(new[] { First, Echo, Cloak }, id => Assert.Single(w.PowerOrigins!.Artifacts, a => a.ArtifactId == id));
        Assert.Equal(0, StudyPeople.Skill(w, head.Id, "apaga-lume")); // o proibido ele não pratica
        Assert.Contains("Dom Sem-Rosto", StudyLegends.Tale(w, Society(w)));
        Assert.DoesNotContain(lord.Name + " chefia", StudyLegends.Tale(w, Society(w))); // ninguém sabe quem é
    }

    [Fact]
    public void Each_wears_what_he_is_and_outsiders_never_do()
    {
        var s = new Scene();
        var w = s.World;
        s.Folk.SetCurrentActionAtMs(ActionType.Idle, w.CurrentDate.TotalMilliseconds);
        foreach (var npc in w.Npcs) if (npc.CurrentAction == ActionType.Sleep) npc.SetCurrentActionAtMs(ActionType.Idle, w.CurrentDate.TotalMilliseconds);
        var robes = Society(w).Robes!;
        Assert.Null(StudyRobes.Of(w, s.Outsider));
        Place(w, StudyFigures.Of(w, Who.Head)!, new CellCoord(w.Extraordinary.Study!.Hidden[0].X + 1, w.Extraordinary.Study.Hidden[0].Y + 1)); // entre os seus: na rua da cidade ele anda de roupa comum
        Assert.Equal(robes.Styles.First(x => x.Who == Who.Head).Cloth, StudyRobes.Of(w, StudyFigures.Of(w, Who.Head)!)!.Cloth);
        var page = StudyPeople.Edit(w, s.Hero.Id);
        var school = Society(w).Schools[0];
        StudyRobes.Hand(w, s.Ctx, robes, s.Hero, opening: false);
        var seen = new HashSet<string>();
        var ground = w.Extraordinary.Study!.Hidden[0];
        foreach (var house in school.Houses)
        {
            (page.School, page.House) = (school.Id, house.Id);
            Place(w, s.Hero, new CellCoord(ground.X + 1, ground.Y + 1));
            var garb = StudyRobes.Of(w, s.Hero)!;
            Assert.Equal(robes.Uniform.Cloth, garb.Cloth);
            Assert.NotNull(garb.Scarf);
            Assert.True(seen.Add(garb.Trim), "duas casas com a mesma cor");
        }
        Place(w, s.Hero, new CellCoord(1, 1)); // entre os de fora, com a avó que nada sabe: roupa comum
        Assert.Null(StudyRobes.Of(w, s.Hero));
        Place(w, s.Hero, new CellCoord(ground.X + 1, ground.Y + 1));
        page.RobeUntilTick = w.CurrentDate.TotalHours; // gastou-se
        Assert.Null(StudyRobes.Of(w, s.Hero));
    }

    [Fact]
    public void A_new_robe_is_paid_to_the_shop_and_no_coin_is_made()
    {
        var s = new Scene();
        var w = s.World;
        var kit = StudyRobes.Kit(w.Extraordinary.Study!)!;
        s.Folk.CreditWallet(new(500));
        StudyMoney.Buy(w, Society(w).Coin!, s.Folk, 400);
        StudyPeople.Edit(w, s.Folk.Id).RobeUntilTick = 0;
        Assert.True(StudyKits.Lacks(w, s.Folk, kit));
        long all = Money(w);
        var bank = StudyMoney.Bank(w, Society(w).Coin!, s.Folk.City)!;
        long vault = bank.Treasury.Amount, till = StudyKits.ShopOf(w, kit)!.Treasury.Amount;
        Assert.Null(StudyKits.Buy(w, s.Ctx, s.Folk, kit));
        Assert.False(StudyKits.Lacks(w, s.Folk, kit));
        Assert.Equal(all, Money(w));
        Assert.True(StudyKits.ShopOf(w, kit)!.Treasury.Amount + bank.Treasury.Amount >= till + vault);
    }

    [Fact]
    public void Who_disarms_or_kills_the_holder_gains_the_first_wand_and_it_serves_as_a_wand()
    {
        var s = new Scene();
        var w = s.World;
        var head = StudyFigures.Of(w, Who.Head)!;
        var winner = Named(w, "Edgar");
        s.Face(winner, head, 3);
        for (int i = 0; i < 12 && PowerArtifacts.BearerOf(w, First)!.Id == head.Id; i++) { s.Land(winner, "mao-vazia", head); s.Wait(13); s.Face(winner, head, 3); }
        Assert.Equal(winner.Id, PowerArtifacts.BearerOf(w, First)!.Id);
        Assert.Contains(w.PowerStudy!.Commons!.News, n => n.Text.Contains("mudou de mão"));
        Assert.True(StudyLegends.Help(w, winner.Id, Wand) > 0);
        Assert.Equal(0, StudyLegends.Help(w, head.Id, Wand));
        w.SetPowerOrigins(w.PowerOrigins! with { Artifacts = [.. w.PowerOrigins.Artifacts.Where(a => a.ArtifactId != Wand)] });
        Assert.True(StudyLegends.Conducts(w, winner.Id, Wand));
        Assert.False(StudyLegends.Conducts(w, head.Id, Wand));
    }

    [Fact]
    public void The_stone_eases_grief_only_for_who_lost_someone()
    {
        var s = new Scene();
        var w = s.World;
        var holder = PowerArtifacts.BearerOf(w, Echo)!;
        s.Fill(holder);
        string first = s.Cast(holder, "voz-do-eco");
        Assert.NotEqual("", first); // não perdeu ninguém
        PsycheMechanic.Remember(w, holder, LifeEventKind.FriendDied, s.Outsider.Id.Value, s.Ctx.CurrentTick, 80);
        PsycheMechanic.Feel(w, holder, s.Ctx.CurrentTick, new LifeEventImpact(80, Grief: 0.8));
        double before = PsycheMechanic.AffectOf(w, holder, s.Ctx.CurrentTick).Grief;
        s.Fill(holder);
        Assert.Equal("", s.Cast(holder, "voz-do-eco"));
        Assert.True(PsycheMechanic.AffectOf(w, holder, s.Ctx.CurrentTick).Grief < before);
    }

    [Fact]
    public void The_cloak_hides_from_a_hurt_duel_and_who_is_hidden_cannot_be_aimed_at()
    {
        var s = new Scene();
        var w = s.World;
        var holder = PowerArtifacts.BearerOf(w, Cloak)!;
        var foe = Named(w, "Bento");
        s.Face(holder, foe, 3);
        holder.SetHealth(20);
        Assert.True(StudyLegends.Vanish(w, s.Ctx, holder));
        Assert.True(StudyVeil.Covers(w, holder));
        s.Fill(foe);
        Assert.NotEqual("", s.Cast(foe, "mao-vazia", holder));
    }

    [Fact]
    public void When_a_figure_dies_another_takes_the_place()
    {
        var s = new Scene();
        var w = s.World;
        var (head, lord) = (StudyFigures.Of(w, Who.Head)!, StudyFigures.Of(w, Who.Lord)!);
        var heir = Named(w, "Edgar");
        StudyCircles.Join(w, s.Ctx, Society(w).Council!, heir, null);
        foreach (var npc in new[] { head, lord }) npc.Die(w.CurrentDate);
        StudyFigures.Settle(w, s.Ctx, w.Extraordinary.Study!, Society(w), StudyPeople.All(w, w.Extraordinary.Study!));
        Assert.NotEqual(head.Id, StudyFigures.Of(w, Who.Head)!.Id);
        var next = StudyFigures.Of(w, Who.Lord)!;
        Assert.NotEqual(lord.Id, next.Id);
        Assert.True(StudyPeople.Of(w, next.Id)!.Circle);
    }

    [Theory]
    [InlineData("Robes", """{"Name":"veste","Shop":18,"Price":1,"Uniform":{"Name":"u","Cloth":"azul","Trim":"ffffff"},"Styles":[{"Name":"a","Cloth":"111111","Trim":"222222","Trait":"Openness"}],"Palette":["111111/222222"]}""", "Robes.Uniform.Cloth")]
    [InlineData("Relics", """{"Name":"x","Story":"y","Items":[{"Artifact":"nada","Name":"z","Holder":"old"}]}""", "Relics.Items[0].Artifact")]
    [InlineData("Figures", """{"Lord":{"Title":"x","Idade":3}}""", "Figures.Lord")]
    public void A_wrong_legend_is_refused_with_the_field(string block, string json, string field)
    {
        var made = WorldPackMerger.Apply(Period(), [Pack(study => study["Society"]![block] = JsonNode.Parse(json))]);
        string error = made.IsSuccess ? LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(made.Value!.Json).Error ?? "" : made.Error!;
        Assert.Contains(field, error);
    }

    [Fact]
    public void A_people_without_robes_relics_and_figures_lives_as_before()
    {
        var s = new Scene(study: b => { foreach (string key in new[] { "Robes", "Relics", "Figures" }) b["Society"]!.AsObject().Remove(key); });
        Assert.Null(StudyRobes.Of(s.World, s.Folk));
        Assert.Null(StudyFigures.Of(s.World, Who.Head));
        Assert.All(StudyPeople.All(s.World, s.World.Extraordinary.Study!), n => Assert.Null(StudyPeople.Of(s.World, n.Id)?.RobeUntilTick is > 0 ? "veste" : null));
    }
}
