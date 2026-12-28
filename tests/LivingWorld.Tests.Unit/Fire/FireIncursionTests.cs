using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Multiverse.Incursions;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#210 com a #691: a fenda que queima acende a casa em vez de apagá-la do mapa, e quem está dentro sai pelo fogo ou se fere.</summary>
public class FireIncursionTests
{
    private const int Step = 300_000;

    /// <summary>A vila à meia-noite, com a região toda sob uma fenda que só queima (ou só derruba); o dia da incursão já correu.</summary>
    private static (FireWorlds V, Dictionary<long, List<Npc>> Inside) Touch(ulong seed, double fall, double burn, Action<FireWorlds>? before = null)
    {
        var v = new FireWorlds(seed, FireWorlds.Quiet with { MaxActive = 1000 }, hours: 47); // a hora seguinte é a meia-noite
        var rules = IncursionRules.Default with { Stages = [new() { Id = "toque", Name = "O toque", Days = 5, Dread = 0.5, Radius = 1000, Fall = fall, Burn = burn }] };
        v.World.UseMultiverse(new MultiverseRules { Incursions = rules });
        v.World.TouchMultiverse().Reflect(new WorldIncursion("incursion-1", "ordem", "a ordem", 4242, "O outro mundo", v.World.CurrentDate.TotalMilliseconds,
            IncursionReaction.SpotFor(v.World, "incursion-1"), rules.Stages));
        before?.Invoke(v);
        var inside = v.World.AliveNpcIndex.Alive.Select(n => (Npc: n, At: PlayerGround.InsideBuilding(v.World, n))).Where(x => x.At is not null)
            .GroupBy(x => x.At!.Value).ToDictionary(g => g.Key, g => g.Select(x => x.Npc).ToList());
        return (v, inside);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public void Who_is_in_a_house_the_rift_sets_on_fire_gets_out_or_is_hurt(ulong seed)
    {
        var (v, inside) = Touch(seed, fall: 0, burn: 1);
        var health = v.World.AliveNpcIndex.Alive.ToDictionary(n => n.Id.Value, n => n.Health);
        v.Clock.Run(v.World, 1);
        var lit = v.Of(WorldEventKind.FireStarted).Where(p => p[5] == "incursao").Select(p => long.Parse(p[4])).ToHashSet();
        var people = inside.Where(h => lit.Contains(h.Key)).SelectMany(h => h.Value.Select(n => (House: h.Key, Npc: n))).ToList();
        Assert.True(lit.Count > 0 && people.Count >= 10, $"{lit.Count} casas acesas com {people.Count} pessoas");
        Assert.Empty(v.Of(WorldEventKind.HouseDestroyed)); // acesa, não apagada do mapa

        var met = new HashSet<long>();
        for (int i = 0; i < 24 * 12 && v.World.Fire!.Burning; i++)
        {
            v.Clock.Tick(v.World, Step);
            foreach (var (house, npc) in people)
                if (!npc.IsAlive || npc.Health < health[npc.Id.Value] || PlayerGround.InsideBuilding(v.World, npc) != house) met.Add(npc.Id.Value);
        }

        Assert.False(v.World.Fire!.Burning);
        Assert.Equal([], people.Select(p => p.Npc.Id.Value).Where(id => !met.Contains(id))); // ninguém ficou dentro do fogo como se nada fosse
        Assert.DoesNotContain(v.World.AliveNpcIndex.Alive, Fires.Holds); // e ninguém ficou preso na cena
        Assert.All(v.Log.Events.Where(e => e.Kind == WorldEventKind.FireStarted), e => Assert.NotNull(e.CauseEventId)); // a causa é a etapa da incursão
    }

    [Fact]
    public void A_house_already_burning_keeps_burning_and_one_that_falls_still_buries_who_is_inside()
    {
        ActiveFire? before = null;
        var (v, _) = Touch(3, fall: 0, burn: 1, before: v => before = Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", v.SleepingHouse(), 500));
        v.Clock.Run(v.World, 1);
        Assert.Empty(v.Of(WorldEventKind.HouseDestroyed));
        Assert.Single(v.Of(WorldEventKind.FireStarted), p => long.Parse(p[4]) == before!.Target);

        var (fallen, _) = Touch(3, fall: 1, burn: 1);
        fallen.Clock.Run(fallen.World, 1);
        Assert.NotEmpty(fallen.Of(WorldEventKind.HouseDestroyed));
        Assert.Empty(fallen.Of(WorldEventKind.FireStarted));
        Assert.Contains(fallen.Log.Events, e => e.Kind == WorldEventKind.Death && e.Payload.Contains("incursao"));
    }
}
