using LivingWorld.Api.Multiverse;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Integration.Multiverse;

// Parte de TravelerTests: o que ele sabe (#145: tipo, quem e onde, o que a decisão lê) atravessa quando quer dizer o mesmo no destino.
public partial class TravelerTests
{
    private static readonly CellCoord Alley = new(2, 3);

    private static (Npc Me, Npc Foe) Wiser(WorldState world)
    {
        var me = Adult(world);
        var foe = world.Npcs.First(n => n.IsAlive && n.Id != me.Id);
        long now = world.CurrentDate.TotalHours;
        void Knows(string text, KnowledgeKind kind, NpcId? who) => world.AddNpcMemory(me.Id, MemoryCategory.Episodic, text, 90, now - 5, [foe.Id], Alley, 50, kind, who);
        Knows("o beco", KnowledgeKind.Danger, foe.Id);
        Knows("o furto", KnowledgeKind.Betrayal, foe.Id);
        Knows("a seca", KnowledgeKind.Scarcity, null);
        me.SetPsyche(new PsycheState([new EpisodicMemory(LifeEventKind.Violence, foe.Id.Value, now - 5, 80, now - 5, Alley)],
            Beliefs: [new PersonalBelief(KnowledgeKind.Betrayal, foe.Id.Value, null, -1, 60, 3, now - 5), new PersonalBelief(KnowledgeKind.Danger, Knowledge.Nobody, Alley, -1, 60, 3, now - 5),
                new PersonalBelief(KnowledgeKind.Scarcity, Knowledge.Nobody, null, 1, 60, 3, now - 5)]));
        return (me, foe);
    }

    private static string[] Known(WorldState world, NpcId id) =>
        [.. world.TypedMemoriesOf(id).Select(m => $"{m.Kind}|{m.Subject?.Value}|{m.Location}").Order(StringComparer.Ordinal)];

    private static string[] Believed(Npc npc) => [.. (npc.Psyche!.Beliefs ?? []).Select(b => $"{b.Kind}|{b.Person}|{b.Place}|{b.Season}").Order(StringComparer.Ordinal)];

    private static int Remembered(WorldState world, NpcId id) => world.CanonicalMemories.Concat(world.VolatileMemories).Count(m => m.OwnerId == id);

    /// <summary>Mesma história até ali: o beco é o mesmo beco, e o ladrão é o mesmo. Ir e voltar duas vezes não repete lembrança nenhuma.</summary>
    [Fact]
    public void What_the_traveler_knows_crosses_to_a_line_of_the_same_history_once()
    {
        using var host = new MultiverseHost(rules: Easy);
        host.Live(4);
        var (me, _) = Wiser(host.World);
        host.Library.Save(host.World);
        var home = host.Library.CurrentId;
        var (known, believed, count) = (Known(host.World, me.Id), Believed(me), Remembered(host.World, me.Id));
        var jump = host.Service.Jump(3 * DayMs, true, null, "admin", new Voyager(me.Id, ByOrder: true)).Value!;
        var (line, abroad) = (host.Library.CurrentId, new NpcId(jump.NpcId!.Value));
        Assert.Equal(known, Known(host.World, abroad));
        Assert.Equal(believed, Believed(host.World.FindNpc(abroad)!));
        Assert.Equal(Alley, Assert.Single(host.World.FindNpc(abroad)!.Psyche!.Memories).Place);
        host.World.AddNpcMemory(abroad, MemoryCategory.Episodic, "o que houve lá", 90, host.World.CurrentDate.TotalHours, [], Alley, 50);

        for (int trip = 0; trip < 2; trip++)
        {
            Assert.Equal(me.Id.Value, Send(host, line, abroad, home));
            Assert.Equal((count + 1, count + 1), (Remembered(host.World, me.Id), host.World.CanonicalMemories.Concat(host.World.VolatileMemories).Where(m => m.OwnerId == me.Id).Select(m => m.Content).Distinct().Count()));
            Assert.Equal(abroad.Value, Send(host, home, me.Id, line));
            Assert.Equal(count + 1, Remembered(host.World, abroad));
        }
    }

    /// <summary>Em outro mundo o lugar é outro e a gente é outra: ele lembra, mas não foge de um beco que não existe ali. Em casa, sabe tudo de novo.</summary>
    [Fact]
    public void Places_and_people_of_home_mean_nothing_in_a_foreign_universe_and_are_not_forgotten()
    {
        using var host = new MultiverseHost(rules: Easy);
        host.Live(4);
        var (me, _) = Wiser(host.World);
        host.Library.Save(host.World);
        var home = host.Library.CurrentId;
        var (known, believed, count) = (Known(host.World, me.Id), Believed(me), Remembered(host.World, me.Id));
        var there = Foreign(host, 1);

        var abroad = new NpcId(Send(host, home, me.Id, there));
        Assert.Equal(count, Remembered(host.World, abroad));
        Assert.Equal([$"Scarcity||{Alley}"], Known(host.World, abroad));
        Assert.Equal(["Scarcity|-1||1"], Believed(host.World.FindNpc(abroad)!));
        Assert.Null(Assert.Single(host.World.FindNpc(abroad)!.Psyche!.Memories).Place);

        Assert.Equal(me.Id.Value, Send(host, there, abroad, home));
        var back = host.World.FindNpc(me.Id)!;
        Assert.Equal((count, Alley), (Remembered(host.World, me.Id), Assert.Single(back.Psyche!.Memories).Place));
        Assert.Equal(known, Known(host.World, me.Id));
        Assert.Equal(believed, Believed(back));
    }
}
