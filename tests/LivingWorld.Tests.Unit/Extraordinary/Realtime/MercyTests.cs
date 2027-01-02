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
        var (harm, lethal) = Violence.Fight(a.World, a.Ctx, a.Other, a.Hero, "revide", a.Ctx.OneShot("teste"), defense: true);
        Assert.Equal(measures, !lethal && harm < 60);
    }
}
