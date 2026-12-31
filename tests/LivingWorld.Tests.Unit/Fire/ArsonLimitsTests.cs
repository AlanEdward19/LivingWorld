using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#1338: quem não pode sair de onde está não põe fogo na casa de ninguém: o preso, o de cama, o velho que depende de quem o cuide, a criança.</summary>
public sealed class ArsonLimitsTests
{
    private static (FireWorlds V, Npc Author, Npc Victim) Feud(ulong seed)
    {
        var v = new FireWorlds(seed);
        var victim = v.World.AliveNpcIndex.Alive.First(n => n.Household is { } h && v.World.FindHousehold(h)!.Dwelling is not null);
        var target = v.World.FindHousehold(victim.Household!.Value)!.Dwelling;
        var author = v.World.AliveNpcIndex.Alive.First(n => n.AgeYears(v.World.CurrentDate) is > 20 and < 60 && !FireCrew.Bound(v.World, n) && n.City == victim.City
            && v.World.FindHousehold(n.Household!.Value)!.Dwelling is { } own && own != target);
        return (v, author, victim);
    }

    private static CellCoord Limit(FireWorlds v, Npc npc, string why)
    {
        long now = v.World.CurrentDate.TotalHours;
        switch (why)
        {
            case "preso":
                npc.ExitBuilding();
                CourtCustody.Put(v.World, npc, CustodyKind.Sentence, -1, npc.CurrentLocation, null, now);
                break;
            case "acamado":
                v.World.AddInfection(new Infection(npc.Id, 1, now + 500) { Symptomatic = true, Bedridden = true });
                break;
            case "dependente":
                v.World.HouseholdCareBook.EnsureElder(npc.Id.Value, 0).Dependent = true;
                break;
        }

        return npc.CurrentLocation;
    }

    [Theory]
    [InlineData("preso")]
    [InlineData("acamado")]
    [InlineData("dependente")]
    [InlineData("criança")]
    public void Who_cannot_leave_does_not_set_a_house_on_fire(string why)
    {
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var (v, author, victim) = Feud(seed);
            if (why == "criança")
                author = v.World.AliveNpcIndex.Alive.First(n => n.AgeYears(v.World.CurrentDate) is >= 5 and < 14 && n.Household != victim.Household && n.City == victim.City
                    && v.World.FindHousehold(n.Household!.Value)!.Dwelling != v.World.FindHousehold(victim.Household!.Value)!.Dwelling);
            var at = Limit(v, author, why);
            for (int i = 0; i < 5; i++) Violence.AddGrudge(v.World, author.Id.Value, victim.Id.Value, "agressao", 90, v.World.CurrentDate.TotalHours);
            Arson.Draw(v.World, v.Ctx, v.World.FireRules!, new("criminoso", FireCause.Arson), 1000);
            Arson.Set(v.World, v.Ctx, v.World.FireRules!, "criminoso", author.Id.Value, victim.Id.Value, 200);
            Assert.False(Fires.Holds(author), $"{why} saiu com a tocha na semente {seed}");
            v.Clock.Run(v.World, 6);
            Assert.Equal(0, v.World.Fire!.Total);
            if (why == "preso") Assert.Equal(at, author.CurrentLocation);
        }
    }

    /// <summary>Prenderam-no no caminho: a tocha não chega, e ele fica na cela.</summary>
    [Fact]
    public void Who_is_jailed_on_the_way_does_not_light_it()
    {
        int walked = 0;
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var (v, author, victim) = Feud(seed);
            Arson.Set(v.World, v.Ctx, v.World.FireRules!, "criminoso", author.Id.Value, victim.Id.Value, 200);
            if (!Fires.Holds(author)) continue;
            walked++;
            var cell = new CellCoord(author.CurrentLocation.X, author.CurrentLocation.Y);
            CourtCustody.Put(v.World, author, CustodyKind.Sentence, -1, cell, null, v.World.CurrentDate.TotalHours);
            v.Clock.Run(v.World, 6);
            Assert.Equal(0, v.World.Fire!.Total);
            Assert.False(Fires.Holds(author));
            Assert.Equal(cell, author.CurrentLocation);
        }

        Assert.True(walked > 0);
    }

    /// <summary>#1338: brasa e telha ferem de verdade quem apaga: o corpo já fraco pode não resistir, e a morte tem causa.</summary>
    [Fact]
    public void A_neighbour_fighting_the_fire_may_die_of_it()
    {
        var v = new FireWorlds(5, FireWorlds.Quiet with { HelperHurtPerStep = 1, HelperFatalShare = 1, SpreadPerStep = 0 });
        var house = v.SleepingHouse();
        var inside = v.World.AliveNpcIndex.Alive.Where(n => PlayerGround.InsideBuilding(v.World, n) == house.Id.Value).Select(n => n.Id).ToHashSet();
        Assert.NotNull(Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 900));
        for (int i = 0; i < 12 * 6 && v.World.Fire!.Burning; i++) v.Clock.Tick(v.World, 300_000);
        var dead = v.Of(WorldEventKind.Accident).Where(p => p[^1] == "fogo").Select(p => new NpcId(long.Parse(p[0]))).Where(id => !inside.Contains(id)).ToList();
        Assert.NotEmpty(dead); // ninguém deles estava na casa: morreu ajudando
        Assert.All(dead, id => Assert.False(v.World.FindNpc(id)!.IsAlive));
        var usual = new FireRules();
        Assert.InRange(usual.HelperHurtPerStep * usual.HelperFatalShare, 1e-6, 1e-3);
    }
}
