using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#1426: quem está ganhando poupa pelo que é e pelo que sente, e não porque o alvo está fraco.</summary>
public class MercyTests
{
    private const int Weak = 25;

    private static Personality Of(int kindness, int risk = 20) => Personality.Create(60, kindness, 50, 60, 60, 60, 80, kindness, 50, risk).Value!;

    /// <summary>O jogador, fraco, diante de quem porta (ou não) um raio; ninguém mais acordado, a não ser <paramref name="watchers"/>.</summary>
    private static PowerArena Scene(Personality temper, bool armed = true, int watchers = 0, int health = Weak)
    {
        var a = PowerArena.Of(3, Power("raio", "\"combat.beam:luz:40:20\""), "raio", apart: 1);
        ExtraordinaryStateSystem.RevokeAuthored(a.World, a.Ctx, a.Hero.Id, "raio");
        if (armed) Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, "raio").IsSuccess);
        a.Other.RewritePersonality(temper);
        foreach (var other in a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id)) other.SetCurrentActionAtMs(ActionType.Sleep, a.World.CurrentDate.TotalMilliseconds);
        var at = PlayerGround.PoseOf(a.World, a.Other);
        foreach (var other in a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.Household != a.Other.Household).Take(watchers))
        {
            Place(a.World, other, new CellCoord(at.X + 1, at.Y));
            other.SetCurrentActionAtMs(ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
        }
        a.Hero.SetHealth(health);
        a.Fast(0);
        a.Sink.Events.Clear();
        return a;
    }

    private static PowerArena Answered(PowerArena a)
    {
        PlayerCombat.ScheduleRetaliation(a.World, a.Other, a.Hero, a.World.CurrentDate.TotalMilliseconds);
        a.Fast(1500);
        return a;
    }

    private static void Loves(PowerArena a) => a.World.GetOrCreateRelationship(new RelationshipKey(a.Other.Id, a.Hero.Id), a.World.CurrentDate.TotalHours)
        .CopyAxesFrom(Relationship.FromAxes(90, 95, 50, 0, a.World.CurrentDate.TotalHours));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_kind_one_stops_the_cold_one_goes_on_and_the_cold_one_who_cares_stops(bool armed)
    {
        Assert.Equal(Weak, Answered(Scene(Of(80), armed)).Hero.Health);
        Assert.True(Answered(Scene(Of(15), armed)).Hero is { } hurt && (!hurt.IsAlive || hurt.Health < Weak));
        var cares = Scene(Of(15), armed);
        Loves(cares);
        Assert.Equal(Weak, Answered(cares).Hero.Health);
    }

    [Fact]
    public void The_death_it_leaves_is_a_killing_in_the_record()
    {
        var a = Answered(Scene(Of(15), health: 10));
        Assert.False(a.Hero.IsAlive);
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.Homicide);
    }

    [Fact]
    public void A_grudge_takes_mercy_away()
    {
        var a = Scene(Of(42));
        Assert.True(Mercy.Spares(a.World, a.Other, a.Hero));
        Violence.AddGrudge(a.World, a.Other.Id.Value, a.Hero.Id.Value, "agressao", 100, a.World.CurrentDate.TotalHours);
        Assert.False(Mercy.Spares(a.World, a.Other, a.Hero));
    }

    [Fact]
    public void Who_has_something_to_lose_fears_to_kill_before_witnesses_and_a_known_criminal_does_not()
    {
        var alone = Scene(Of(20, risk: 90));
        Assert.False(Mercy.Spares(alone.World, alone.Other, alone.Hero));
        var seen = Scene(Of(20, risk: 90), watchers: 1);
        Assert.True(Mercy.Spares(seen.World, seen.Other, seen.Hero));
        var bold = Scene(Of(20, risk: 5), watchers: 1);
        Assert.False(Mercy.Spares(bold.World, bold.Other, bold.Hero));
    }

    [Fact]
    public void Who_fights_for_his_own_life_spares_nobody()
    {
        var a = Scene(Of(80));
        a.Other.SetHealth(30);
        Assert.True(Mercy.Spares(a.World, a.Other, a.Hero)); // ninguém o atacou
        PowerCombat.NoteAttack(a.World, a.Hero, a.Other, a.World.CurrentDate.TotalMilliseconds);
        Assert.False(Mercy.Spares(a.World, a.Other, a.Hero));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_vowed_not_to_kill_stops_early_and_checks_the_blow_that_would_kill(bool spares)
    {
        var a = Scene(Of(15), health: 51);
        DoubleLife.Begin(a.World, a.Other, HiddenLife.Vigilant, "a Sombra", spares);
        int dealt = PowerCombat.Hit(a.World, a.Ctx, a.Other, a.Hero, "luz", 90, a.World.CurrentDate.TotalMilliseconds);
        Assert.Equal(spares, a.Hero.IsAlive);
        if (!spares) return;
        Assert.InRange(dealt, 1, 50);
        int left = a.Hero.Health;
        Assert.Equal(left, Answered(a).Hero.Health);
    }

    private static PowerArena Mighty(Personality temper, int strength)
    {
        var a = PowerArena.Of(3, Power("dom", $"\"attribute.strength:{strength}\"", mode: "Passive"), "dom", apart: 1);
        ExtraordinaryStateSystem.RevokeAuthored(a.World, a.Ctx, a.Hero.Id, "dom");
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, "dom").IsSuccess);
        a.Other.RewritePersonality(temper);
        a.Other.SetHealth(100);
        a.Hero.SetHealth(100);
        return a;
    }

    /// <summary>A mágoa que um soco de verdade deixa não faz do bondoso com força de doze um matador: o troco é de gente, no máximo dois socos comuns.</summary>
    [Fact]
    public void A_punch_and_its_grudge_do_not_make_the_kind_and_mighty_one_kill()
    {
        var a = Mighty(Of(82), 12);
        var rules = a.World.CrimeRules!.Violence;
        Assert.False(Violence.Fight(a.World, a.Ctx, a.Hero, a.Other, "raiva", a.Ctx.OneShot("soco")).Lethal);
        Assert.True(a.World.Crime!.GrudgeOf(a.Other.Id.Value, a.Hero.Id.Value) is { } grudge && Violence.Intensity(rules, grudge, a.Ctx.CurrentTick, a.World.Calendar.HoursPerDay) >= rules.AssaultGrudge);
        a.Hero.SetHealth(100);
        var (harm, lethal) = Violence.Fight(a.World, a.Ctx, a.Other, a.Hero, "revide", a.Ctx.OneShot("revide"), defense: true);
        Assert.False(lethal);
        Assert.InRange(harm, 1, 2 * rules.HarmMean);
    }

    /// <summary>Saúde baixa sozinha não é luta pela vida: quem ninguém atacou ainda mede o golpe.</summary>
    [Fact]
    public void Being_hurt_is_not_fighting_for_life()
    {
        var a = Mighty(Of(85), 10);
        a.Other.SetHealth(30);
        Assert.InRange(Violence.Fight(a.World, a.Ctx, a.Other, a.Hero, "raiva", a.Ctx.OneShot("teste")).Harm, 1, 2 * a.World.CrimeRules!.Violence.HarmMean);
    }

    /// <summary>Quem prometeu não matar não mata nem quem já está por um fio, no soco.</summary>
    [Fact]
    public void Who_vowed_not_to_kill_does_not_finish_who_is_at_the_last_breath()
    {
        var a = Mighty(Of(15), 10);
        DoubleLife.Begin(a.World, a.Other, HiddenLife.Vigilant, "a Sombra", spares: true);
        a.Hero.SetHealth(1);
        Assert.False(Violence.Fight(a.World, a.Ctx, a.Other, a.Hero, "revide", a.Ctx.OneShot("teste"), defense: true).Lethal);
        Assert.True(a.Hero.IsAlive);
    }

    /// <summary>Um soco de quem tem força de dez: o bondoso o mede, o frio não, e quem luta pela vida também não.</summary>
    [Theory]
    [InlineData(85, 100, true)]
    [InlineData(5, 100, false)]
    [InlineData(85, 30, false)]
    public void Who_is_far_stronger_than_people_measures_the_blow_if_he_would_stop(int kindness, int own, bool measures)
    {
        var a = PowerArena.Of(3, Power("dom", "\"attribute.strength:10\"", mode: "Passive"), "dom", apart: 1);
        ExtraordinaryStateSystem.RevokeAuthored(a.World, a.Ctx, a.Hero.Id, "dom");
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, "dom").IsSuccess);
        a.Other.RewritePersonality(Of(kindness));
        a.Other.SetHealth(own);
        a.Hero.SetHealth(100);
        if (own <= 40) PowerCombat.NoteAttack(a.World, a.Hero, a.Other, a.World.CurrentDate.TotalMilliseconds); // foi atacado: luta pela vida
        var (harm, lethal) = Violence.Fight(a.World, a.Ctx, a.Other, a.Hero, "revide", a.Ctx.OneShot("teste"), defense: true);
        Assert.Equal(measures, !lethal && harm < 60);
    }
}
