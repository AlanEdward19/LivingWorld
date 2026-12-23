using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Performance;

/// <summary>#147: os atalhos da conversa e da folga (quem a pessoa mais gosta, a pessoa do outro lado) dizem o mesmo que a
/// definição direta, com o mundo andando, gente morrendo e relação que sobe, desce e some.</summary>
public class KnownPeopleTests
{
    [Fact]
    public void The_shortcuts_answer_like_the_plain_definitions()
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", 5);
        for (int day = 0; day < 4; day++)
        {
            clock.Run(world, 23);
            Check(world);
        }

        var one = world.AliveNpcIndex.Alive.First(n => world.RelationshipTargetsOf(n.Id).Count > 3);
        var targets = world.RelationshipTargetsOf(one.Id).ToList();
        var rows = world.RelationshipsFrom(one.Id)!;
        Like(rows[1], 90); // sobe
        Assert.Same(rows[1], world.DearestOf(one.Id));
        Like(rows[2], 90); // empate: o de menor id
        Assert.Same(rows[1], world.DearestOf(one.Id));
        Like(rows[0], 90); // empate com um id menor: ele passa à frente
        Assert.Same(rows[0], world.DearestOf(one.Id));
        Like(rows[0], 1); // o mais querido cai
        Assert.Same(rows[1], world.DearestOf(one.Id));
        rows[3].CopyAxesFrom(rows[1]); // empate com um id maior: fica o de menor id
        Like(rows[1], 2);
        Check(world);

        world.RemoveNpc(targets[1]); // sai do mundo: a relação não aponta para quem não está mais
        Check(world);
        clock.Run(world, 24);
        Check(world);
    }

    private static void Like(Relationship relationship, double affection) => relationship.CopyAxesFrom(Relationship.FromAxes(0, affection, 0, 0, 0));

    private static void Check(WorldState world)
    {
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            Relationship? dearest = null;
            foreach (var to in world.RelationshipTargetsOf(npc.Id))
            {
                var bond = world.Relationships[new RelationshipKey(npc.Id, to)];
                Assert.Same(world.FindNpc(to), world.OtherOf(bond));
                if (bond.Affection > (dearest?.Affection ?? 0)) dearest = bond;
            }
            Assert.Same(dearest, world.DearestOf(npc.Id));
        }
    }
}
