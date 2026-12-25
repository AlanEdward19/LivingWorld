using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Economy.Mining;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Llm;

/// <summary>#1295: recusar conversa pede um motivo que o mundo guardou. Confiança zero (acabaram de se conhecer, ou moram juntos desde o começo) não é
/// hostilidade; agressão, traição e medo são, e a recusa diz qual.</summary>
[Trait("Speed", "Slow")]
public class Hostility1295Tests
{
    private static readonly LlmRules Rules = ConversationAvailabilityPolicy.PlayerRules;

    private static ConversationAvailabilityPolicy.Decision Ask(WorldState w, Npc other, Npc me) =>
        ConversationAvailabilityPolicy.Evaluate(other, w.NeedsRules, Rules, Hostility.Against(w, other, me, Rules), w.CurrentDate.TotalHours);

    [Fact]
    public void In_twenty_mountain_villages_the_awake_family_talks_on_the_first_day()
    {
        int asked = 0, strangersByTrust = 0;
        for (int seed = 1; seed <= 20; seed++)
        {
            int s = seed;
            var (world, clock) = MountainVillage.Load(root => root["Seed"] = s);
            var me = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 18 && n.Household is not null)
                .OrderByDescending(n => world.Npcs.Count(o => o.Household == n.Household)).ThenBy(n => n.Id.Value).First();
            Assert.True(new PlayerService(new AllEvents()).Incarnate(world, me.Id, "p").IsSuccess);
            for (int hour = 0; hour < 24; hour += 4)
            {
                clock.Run(world, 4);
                foreach (var kin in world.Npcs.Where(n => n.IsAlive && n.Id != me.Id && n.Household == me.Household && n.CurrentAction != ActionType.Sleep))
                {
                    var answer = Ask(world, kin, me);
                    Assert.True(answer.Result == ConversationStartDecision.Accepted, $"semente {seed}, hora {hour}: {kin.Name} {answer.Result} {answer.Why}");
                    asked++;
                    if (world.Relationships.TryGetValue(new RelationshipKey(kin.Id, me.Id), out var bond) && bond.Trust < 10) strangersByTrust++;
                }
            }
        }

        Assert.True(asked >= 100, $"só {asked} conversas pedidas");
        Assert.True(strangersByTrust > 0, "a cena não tem a confiança baixa que antes recusava");
    }

    [Fact]
    public void Whoever_was_struck_by_the_player_refuses_and_says_why()
    {
        var (arm, npc, _) = Body(1);
        var w = arm.World;
        var victim = w.Npcs.First(n => n.IsAlive && n.Id != npc.Id && n.Household != npc.Household && n.AgeYears(w.CurrentDate) >= 18);
        Assert.Null(Hostility.Against(w, victim, npc, Rules));

        Violence.AddGrudge(w, victim.Id.Value, npc.Id.Value, "agressao", w.CrimeRules!.Violence.AssaultGrudge, w.CurrentDate.TotalHours);
        victim.SetCurrentAction(ActionType.Idle, w.CurrentDate.TotalHours);

        var answer = Ask(w, victim, npc);
        Assert.Equal((ConversationStartDecision.RejectedHostile, "não esquece a agressão que sofreu de você"), (answer.Result, answer.Why));
        Assert.Null(Hostility.Against(w, npc, victim, Rules)); // a mágoa é de quem apanhou, não de quem bateu
    }

    [Theory]
    [InlineData(LifeEventKind.Betrayed, "você traiu a confiança que havia")]
    [InlineData(LifeEventKind.Robbed, "você furtou o que não era seu")]
    [InlineData(LifeEventKind.Kidnapped, "tem medo de você")]
    public void A_remembered_harm_is_a_reason_only_while_it_is_strong_and_only_against_who_did_it(LifeEventKind kind, string why)
    {
        var (arm, npc, _) = Body(1);
        var w = arm.World;
        var others = w.Npcs.Where(n => n.IsAlive && n.Id != npc.Id).Take(2).ToList();
        PsycheMechanic.Remember(w, others[0], kind, npc.Id.Value, w.CurrentDate.TotalHours, 60);

        Assert.Equal(why, Hostility.Against(w, others[0], npc, Rules));
        Assert.Null(Hostility.Against(w, others[0], others[1], Rules));
        Assert.Null(Hostility.Against(w, others[0], npc, Rules with { HostileGrudge = 90 }));
    }
}
