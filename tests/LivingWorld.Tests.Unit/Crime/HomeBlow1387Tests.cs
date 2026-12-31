using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#1387: a agressão dentro de casa passa pela mesma resposta do corpo que a briga: pode derrubar, nunca tira do chão.</summary>
public class HomeBlow1387Tests
{
    private const int Blows = 60;

    private static PowerArena Arena(bool on = true)
    {
        var a = Of(3, Power("estouro", "\"combat.burst:fogo:6:40:20\""), "estouro", 1, player: false,
            rules: r => r with { Impact = on ? new BodyImpactRules { BlowMps = 3.2, ElderFooting = 0.8 } : null });
        // o mesmo dano nas duas: a escala da casa em 1, e nenhum golpe mata
        a.World.UseCrime(CrimeRules.Default with
        {
            Violence = CrimeRules.Default.Violence with { LethalChance = 0 },
            Domestic = CrimeRules.Default.Domestic! with { HarmScale = 1, LethalChance = 0 },
        });
        a.Fast(0); // no passo fino o corpo leva tempo para cair e se levantar
        return a;
    }

    /// <summary>O mesmo golpe, com o mesmo sorteio, em corpos de todo tamanho: como o corpo respondeu a cada um.</summary>
    private static List<ThrownHow?> Struck(PowerArena a, bool atHome)
    {
        var (from, to) = (a.Hero.CurrentLocation, a.Other.CurrentLocation);
        var answers = new List<ThrownHow?>();
        for (int i = 0; i < Blows; i++)
        {
            foreach (var (npc, cell) in new[] { (a.Hero, from), (a.Other, to) })
            {
                npc.SetCombat(null);
                npc.SetHealth(100);
                Place(a.World, npc, cell);
            }

            a.Hero.SetBody(1.8, 85, 30 + i % 3 * 10);
            a.Other.SetBody(1.6, 45 + i, 15 + i % 5 * 5);
            var rng = a.World.Rng.OneShot($"golpe-{i}");
            if (atHome) DomesticViolence.Assault(a.World, a.Ctx, a.Hero, a.Other, "ciume", rng);
            else Violence.Fight(a.World, a.Ctx, a.Hero, a.Other, "ofensa", rng);
            answers.Add(a.Other.Combat?.Thrown?.How);
        }

        return answers;
    }

    [Fact]
    public void The_blow_at_home_knocks_down_as_often_as_the_same_blow_in_a_fight_and_lifts_nobody()
    {
        var home = Struck(Arena(), atHome: true);
        Assert.Equal(Struck(Arena(), atHome: false), home);
        Assert.InRange(home.Count(h => h == ThrownHow.Fall), 1, Blows - 1);
        Assert.DoesNotContain(ThrownHow.Throw, home);
    }

    [Fact]
    public void Who_holds_a_baby_falls_with_it_in_arms()
    {
        var a = Arena();
        var child = Baby(a, a.Other);
        a.Other.SetBody(1.6, 50, 15);
        a.Hero.SetBody(1.9, 100, 60);
        for (int i = 0; i < Blows && a.Other.Combat?.Thrown?.How != ThrownHow.Fall; i++)
        {
            a.Other.SetHealth(100);
            a.Other.SetCombat(null);
            DomesticViolence.Assault(a.World, a.Ctx, a.Hero, a.Other, "ciume", a.World.Rng.OneShot($"golpe-{i}"));
        }

        Assert.Equal(ThrownHow.Fall, a.Other.Combat?.Thrown?.How);
        Assert.Null(child.Combat?.Thrown);
        a.Fast(3000);
        Assert.Equal((a.Other.CurrentLocation, (long?)a.Other.Id.Value), (child.CurrentLocation, child.CarriedBy));
    }

    /// <summary>A criança no colo de quem bate: o empurrão iria para quem a leva, isto é, para ele mesmo.</summary>
    [Fact]
    public void Who_strikes_the_child_in_his_own_arms_does_not_knock_himself_down()
    {
        var a = Arena();
        var child = Baby(a, a.Hero);
        DomesticViolence.Assault(a.World, a.Ctx, a.Hero, child, "temperamento", a.World.Rng.OneShot("golpe"));
        Assert.Null(a.Hero.Combat?.Thrown);
    }

    [Fact]
    public void Without_the_rule_of_the_body_nobody_moves()
    {
        var a = Arena(on: false);
        Assert.All(Struck(a, atHome: true), Assert.Null);
        Assert.DoesNotContain("Thrown", WorldSnapshot.Serialize(a.World), StringComparison.Ordinal);
    }

    private static Npc Baby(PowerArena a, Npc bearer)
    {
        var world = a.World;
        world.FamilyRules = world.FamilyRules with { SmallChild = SmallChildRules.Default };
        var home = world.FindHousehold(bearer.Household!.Value)!;
        var child = new Npc(world.NextNpcIdAndAdvance(), "pequena", Sex.Female, world.CurrentDate.AddYears(-1), bearer.Culture, bearer.CurrentLocation,
            null, null, household: null, health: 100, personality: bearer.Personality, profession: bearer.Profession, currentLocation: bearer.CurrentLocation, city: bearer.City);
        child.SetBody(0.75, 9, 3);
        world.AddNpc(child);
        home.AddMember(child.Id);
        child.JoinHousehold(home.Id);
        bearer.SetArms(new ArmsLoad([child.Id.Value], 9000));
        child.SetCarriedBy(bearer.Id.Value);
        return child;
    }
}
