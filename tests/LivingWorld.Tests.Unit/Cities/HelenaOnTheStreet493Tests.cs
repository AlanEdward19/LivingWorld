using LivingWorld.Domain.Behavior;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#493 (AD-354): no sandbox a Helena ficava parada sozinha na rua. Uma das causas: a passada horária tira do prédio quem está à toa em casa entre um uso e outro, e o
/// passo à toa seguinte (que no sandbox não olhava a planta da casa, AD-345) atravessava a parede até a soleira, onde ela ficava até 110 min sem desistir (não era o destino de
/// uma saída). A outra (a ida de segundos que virava uma hora "andando" com o fim da estada vencido) está em <c>BladderWater301Tests</c> e <c>NpcWakeSecondsTests</c>.</summary>
public class HelenaOnTheStreet493Tests
{
    /// <summary>A maior espera seguida (min) da Helena sozinha na rua (acordada, fora do turno e das idas fora do mapa, fora de prédio e de casa, sem ninguém ao alcance) em <paramref name="days"/> dias.</summary>
    internal static long LongestAloneMin(ulong seed, bool paulo, int days)
    {
        var run = Couple(body: false, 7, seed, paulo ? null : r => SandboxFixtures.WithoutTradesman(r));
        var helena = run.World.Npcs.Single(n => n.Name == "Helena");
        long last = run.World.CurrentDate.TotalMilliseconds, since = -1, longest = 0;
        Live(run, days, world =>
        {
            var home = world.FindHousehold(helena.Household!.Value)!;
            bool alone = helena.IsAlive && helena.CurrentAction is not (ActionType.Sleep or ActionType.Work or ActionType.Travel) && !CareerWork.IsAway(world, helena)
                && PlayerGround.InsideBuilding(world, helena) is null && helena.CurrentLocation != home.Location && !SocialInteractions.AnyoneInReach(world, helena);
            if (alone && since < 0) since = last;
            else if (!alone && since >= 0) { longest = Math.Max(longest, last - since); since = -1; }
            last = world.CurrentDate.TotalMilliseconds;
        });
        return longest / 60_000;
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(123UL, true)]
    [InlineData(277UL, false)]
    public void Helena_never_stands_alone_at_her_own_doorstep_for_an_hour(ulong seed, bool paulo)
    {
        long longest = LongestAloneMin(seed, paulo, 40);
        Assert.True(longest <= 30, $"maior espera sozinha na rua: {longest} min"); // antes 85 (123, com o Paulo) e 110 (277, sem ele) à porta de casa; a desistência é aos 20 min
    }
}
