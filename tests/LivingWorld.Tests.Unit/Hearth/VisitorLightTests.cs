using LivingWorld.Domain.Hearth;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities.Visits;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hearth;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Hearth;

/// <summary>#1338: a luz que manda no sono é a de onde a pessoa está: quem chega de visita (#204) ou volta muda de luz na hora, e o mundo salvo e
/// reaberto no meio da visita segue igual ao que não parou.</summary>
public sealed class VisitorLightTests
{
    /// <summary>A rotina de cada pessoa viva, hora a hora, de hoje e de amanhã.</summary>
    private static string[] Plans(WorldState world)
    {
        var rules = world.ActionCatalog.Rhythm!;
        long hour = world.CurrentDate.TotalHours;
        return [.. world.Npcs.Where(n => n.IsAlive).OrderBy(n => n.Id.Value).Select(n =>
        {
            var stage = world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate));
            var job = n.Profession == ProfessionType.None ? (ProfessionType?)null : n.Profession;
            return string.Concat(Enumerable.Range(0, 48).Select(h => (int)PersonalRhythm.At(world, n, rules, job, stage, hour + h)));
        })];
    }

    private static WorldState Reopen(WorldState world) => WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

    private static void Dark(WorldState world)
    {
        foreach (var home in world.Households.Where(h => !h.IsEmpty))
        {
            var house = world.Hearth!.HouseOrNew(home.Id.Value);
            (house.LampOn, house.BurnedMilli) = (false, 0);
        }
    }

    /// <summary>A mesma hora, a mesma casa às escuras: só a visita começa, e depois acaba.</summary>
    [Fact]
    public void Who_arrives_on_a_visit_or_comes_back_has_the_light_of_where_they_are()
    {
        var s = CityVisitTests.Set();
        var world = s.World;
        world.UseHearth(HearthRules.Default, new HearthLedger());
        while (world.CurrentDate.Hour != 12) world.CurrentDate = world.CurrentDate.AddHours(1);
        Dark(world);
        var atHome = Plans(world); // o plano de casa fica guardado
        var visits = world.Ground!.Visits ??= new VisitLedger();
        foreach (var npc in world.Npcs.Where(n => n.IsAlive).ToList())
            visits.Put(new CityVisit(npc.Id.Value, s.Hamlet.Id.Value, s.Town.Id.Value, VisitPhase.There, s.Town.Location.X, s.Town.Location.Y, s.Now, s.Now, s.Now + 48, 1_000));

        var away = Plans(world);
        var expected = Plans(Reopen(world));
        Assert.True(expected.Zip(atHome).Count(p => p.First != p.Second) > 5, "a visita não muda a luz de ninguém: o teste não mede nada");
        Assert.Equal(expected, away);

        Plans(world);
        visits.Now.Clear();
        Assert.Equal(atHome, Plans(world));
        Assert.Equal(Plans(Reopen(world)), Plans(world));
    }

    /// <summary>Uma visita de verdade, com as casas às escuras, salva a cada poucas horas entre a chegada e a volta.</summary>
    [Fact]
    public void A_world_saved_in_the_middle_of_a_visit_from_a_dark_house_goes_on_the_same()
    {
        var s = CityVisitTests.Set();
        CityVisitTests.Free(s);
        CityVisitTests.Meet(s, 4);
        // nem candeia (nenhum estoque chega a uma noite) nem fogo (ninguém o acende neste calor): a luz da casa não muda, só a pessoa sai dela
        s.World.UseHearth(HearthRules.Default with { LampGramsPerHour = 1_000_000, ComfortC = 1 }, new HearthLedger());
        for (int h = 0; h < 40 * 24 && s.Events.Visits.Count == 0; h++) s.Clock.Run(s.World, 1);
        var visit = Assert.Single(s.World.Ground!.Visits!.Now, v => v.Phase == VisitPhase.There);
        Assert.False(s.World.Hearth!.House(s.Family.Id.Value)!.LampOn);
        Assert.Contains(new NpcId(visit.Npc), s.Family.Members);

        // o que não parou anda primeiro, sem que outro mundo na mesma thread lhe apague o que guardou; os reabertos, depois
        const int hours = 36;
        var saved = new List<(int At, string Json)>();
        for (int h = 0; h < hours; h++)
        {
            if (h % 6 == 0) saved.Add((h, WorldSnapshot.Serialize(s.World)));
            s.Clock.Run(s.World, 1);
        }
        string goneOn = WorldSnapshot.CanonicalHash(s.World);
        foreach (var (at, json) in saved)
        {
            var copy = WorldSnapshot.Deserialize(json);
            new WorldClock(s.Clock.Systems, s.Clock.MaxIterationsPerTick, new CityVisitTests.Sink()).Run(copy, hours - at);
            Assert.True(goneOn == WorldSnapshot.CanonicalHash(copy), $"salvo {at} h depois da chegada, o mundo reaberto divergiu");
        }
    }
}
