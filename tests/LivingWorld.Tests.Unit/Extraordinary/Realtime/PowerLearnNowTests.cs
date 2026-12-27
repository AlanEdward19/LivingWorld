using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#825: a forma se aprende no instante em que o treino ou a emoção passa do limite, sem esperar a hora cheia. Vale igual para o jogador e para o NPC.</summary>
public class PowerLearnNowTests
{
    private static string Taught(string learn, string energy = "", string extra = "") => Power("p", "\"attribute.strength:2\"", costs: "\"energy.spend:1\"",
        extra: $"\"Energy\": {{ \"Max\": 100, \"Start\": 0.1{energy} }}, \"Forms\": [ {{ \"Id\": \"alta\", \"Learn\": [{learn}]{extra} }} ]");

    private static bool Knows(PowerArena a) => a.State.Runtime?.LearnedForms?.Contains("alta") == true;

    private static void SameHour(PowerArena a, long hour) => Assert.Equal(hour, a.World.CurrentDate.TotalHours);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_use_that_reaches_the_mastery_teaches_the_form_at_once(bool player)
    {
        var a = Of(3, Taught("\"training:20\"", ", \"MasteryPerUse\": 10"), "p", player: player);
        long hour = a.World.CurrentDate.TotalHours;
        for (int use = 1; use <= 2; use++)
        {
            Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, "p", null, null).Value!.Applied);
            a.Fast(100);
            Assert.Equal(use == 2, Knows(a));
        }
        Assert.Single(a.Sink.Events, e => e.Kind == WorldEventKind.PowerFormLearned && e.Payload.EndsWith("|training:20", StringComparison.Ordinal));
        SameHour(a, hour);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Charging_teaches_the_form_in_the_second_the_mastery_reaches_it(bool player)
    {
        var a = Of(3, Taught("\"training:20\"", ", \"ChargePerSecond\": 1, \"MasteryPerChargeSecond\": 4"), "p", player: player);
        if (!player) a.Hero.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
        Assert.True(PowerCommands.Charge(a.World, a.Ctx, a.Hero, true).IsSuccess);
        a.Fast(4500);
        Assert.False(Knows(a));
        a.Fast(600); // 20 de domínio a 4 por segundo
        Assert.True(Knows(a));
        Assert.NotNull(a.State.Runtime!.ChargeFromMs); // segue carregando
    }

    [Fact]
    public void A_charge_that_stopped_before_teaches_nothing()
    {
        var a = Of(3, Taught("\"training:20\"", ", \"ChargePerSecond\": 1, \"MasteryPerChargeSecond\": 4"), "p");
        Assert.True(a.Service.Charge(a.World, "alan", true).IsSuccess);
        a.Fast(3000);
        Assert.True(a.Service.Charge(a.World, "alan", false).IsSuccess);
        a.Fast(3000);
        Assert.False(Knows(a));
        Assert.True(a.Service.Charge(a.World, "alan", true).IsSuccess);
        a.Fast(2100); // os dois segundos que faltavam
        Assert.True(Knows(a));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_strong_emotion_teaches_the_form_at_once_and_another_one_takes_it(bool player)
    {
        var a = Of(3, Taught("\"emotion:anger:50\"", extra: ", \"Loss\": [\"emotion:fear:60\"]"), "p", player: player);
        long hour = a.World.CurrentDate.TotalHours;
        void Feel(LifeEventImpact impact) => PsycheMechanic.Feel(a.World, a.Hero, hour, impact);
        Feel(new LifeEventImpact(50, Anger: 0.05));
        a.Fast(100);
        Assert.False(Knows(a));
        Feel(new LifeEventImpact(50, Anger: 1));
        a.Fast(100);
        Assert.True(Knows(a));
        Assert.True(PowerCommands.Form(a.World, a.Ctx, a.Hero, "alta").IsSuccess);
        Feel(new LifeEventImpact(50, Fear: 1));
        a.Fast(100);
        Assert.Null(a.State.Runtime!.FormId);
        SameHour(a, hour);
    }
}
