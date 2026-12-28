using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Crafts;
using LivingWorld.Simulation.Cities.Houses;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Tenure;
using LivingWorld.Simulation.Crime;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1339: a posse (#171) encontra a reforma (#218) e a casa aberta (#186): quem mora só mexe na casa com o direito ou a licença do dono.</summary>
public class HouseConsentTests
{
    private static (WorldState World, Household Home, Building House, HomeTitle Title, Npc Owner) Rented()
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", 4, edit: r => r["Tenure"] = new System.Text.Json.Nodes.JsonObject());
        clock.Run(world, 48);
        Assert.True(world.TenureOn, "a premissa é um mundo com posse");
        foreach (var home in world.Households.Where(h => !h.IsEmpty && h.Dwelling is not null).OrderBy(h => h.Id.Value))
        {
            if (!OpenHouseDecision.IsHost(world, home, home.Dwelling!.Value) || world.Titles!.HomeOf(home.Dwelling.Value.Value) is not { } title) continue;
            var owner = world.Npcs.Where(n => n is { IsAlive: true, IsAway: false } && Deeds.Grown(world, n) && Deeds.TieOf(world, n.Id.Value, home).Length == 0).OrderBy(n => n.Id.Value).First();
            title.Owner = owner.Id.Value;
            title.LeaveBy = 0;
            home.PayRent();
            return (world, home, world.FindBuilding(home.Dwelling.Value)!, title, owner);
        }
        throw new InvalidOperationException("a vila não tem casa assim");
    }

    private static bool Refits(WorldState world, Household home) =>
        BuildingCraftSystem.HomesOf(world, world.StreetRules.Crafts!, world.FindActiveCity(home.City)!).Any(h => h.Household.Id == home.Id);

    [Fact]
    public void A_tenant_changes_the_house_only_while_the_owner_can_and_would_say_yes()
    {
        var (world, home, house, title, owner) = Rented();
        Assert.True(HouseConsent.May(world, home, house));
        Assert.True(Refits(world, home));

        home.RecordUnpaidRent();
        Assert.False(HouseConsent.May(world, home, house)); // quem deve aluguel acerta antes
        home.PayRent();

        title.LeaveBy = world.CurrentDate.TotalHours + 100;
        Assert.False(HouseConsent.May(world, home, house)); // quem tem ordem de saída não investe na casa
        title.LeaveBy = 0;

        long now = world.CurrentDate.TotalHours;
        Violence.AddGrudge(world, owner.Id.Value, home.Head.Value, "agressao", 40, now);
        Assert.False(HouseConsent.May(world, home, house)); // quem guarda mágoa do inquilino não dá a licença
        Assert.False(Refits(world, home));
        world.Crime!.Grudges.Clear();
        Assert.True(HouseConsent.May(world, home, house));

        var crime = new CrimeCase { Id = world.Crime!.NextCaseId++, Kind = CrimeKind.Theft, Accused = owner.Id.Value, Offender = owner.Id.Value, Value = 10, City = owner.City.Value, Witnesses = 1 };
        world.Crime.Cases.Add(crime);
        CourtCustody.Put(world, owner, CustodyKind.Sentence, crime.Id, owner.CurrentLocation, now + 1440, now);
        Assert.False(HouseConsent.May(world, home, house)); // #165: da cadeia não se dá licença
        Assert.False(Refits(world, home));
    }

    [Fact]
    public void The_owner_the_commune_and_a_world_without_titles_need_nobodys_yes()
    {
        var (world, home, house, title, _) = Rented();
        title.Owner = home.Head.Value;
        Assert.True(HouseConsent.May(world, home, house));
        title.Owner = HomeTitle.Commune;
        Assert.True(HouseConsent.May(world, home, house));

        var (off, _) = MenuWorlds.Load("vila-pequena", 4);
        var free = off.Households.Where(h => !h.IsEmpty && h.Dwelling is not null).OrderBy(h => h.Id.Value).First();
        Assert.True(HouseConsent.May(off, free, off.FindBuilding(free.Dwelling!.Value)!));
    }

    [Fact]
    public void Where_a_player_leads_someone_of_the_house_the_order_is_theirs()
    {
        var (world, home, house, title, owner) = Rented();
        Assert.True(owner.Incarnate("p1").IsSuccess);
        Assert.False(HouseConsent.May(world, home, house)); // o dono conduzido não responde sozinho
        title.Owner = HomeTitle.Commune;
        Assert.True(HouseConsent.May(world, home, house));
        Assert.True(world.FindNpc(home.Head)!.Incarnate("p2").IsSuccess);
        Assert.False(HouseConsent.May(world, home, house));
    }
}
