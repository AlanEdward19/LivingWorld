using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.NpcFetchesFurniture422Tests;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#503 (AD-362): uma pessoa ergue sozinha até <c>Home.haul.hands.liftKg</c> para pôr e tirar do porta-malas, a mesma regra para o jogador e para a casa do motor. A escolha da #422 passa a pesar o
/// ajudante: a peça pesada só vai de carro com alguém da casa junto (o vendedor ajuda a carregar na loja, mas não vem descarregar em casa), e o tempo dele também custa; sem ninguém, a entrega.</summary>
public class LiftHelper503Tests(ITestOutputHelper output)
{
    private const long DayMs = 24L * WorldMillis.PerHour;

    private static Npc Lucia(WorldState world) => world.Npcs.Single(n => n.Name == "Dona Lúcia");

    [Fact]
    public void The_sofa_goes_by_delivery_from_a_house_of_one_and_by_car_with_the_other_resident_from_a_house_of_two_and_the_light_piece_still_goes_alone()
    {
        var run = Couple(body: false, startHour: 10, seed: 4221);
        var world = run.World;
        long now = world.CurrentDate.TotalMilliseconds;
        var lucia = Lucia(world);
        Assert.Single(world.FindHousehold(lucia.Household!.Value)!.Members);
        HomeOf(world, lucia).Vehicle = new LivingWorld.Domain.Objects.OwnedVehicle("car", "5b7fa6", 0); // #1426: a regra medida é a de erguer; no veículo de quem mora só a poltrona não iria

        var alone = HomeHaulTrip.Choose(world, lucia, HomeOf(world, lucia), BuyAsPlan(world, lucia, "sofa"), now);
        var couple = HomeHaulTrip.Choose(world, run.Marina, HomeOf(world, run.Marina), BuyAsPlan(world, run.Marina, "sofa"), now);
        var light = HomeHaulTrip.Choose(world, lucia, HomeOf(world, lucia), BuyAsPlan(world, lucia, "armchair"), now);
        var bed = HomeHaulTrip.Choose(world, run.Marina, HomeOf(world, run.Marina), BuyAsPlan(world, run.Marina, "bed"), now);
        output.WriteLine($"sofá, sozinha: {alone}; sofá, casal: {couple}; poltrona, sozinha: {light}; cama, casal: {bed}");
        Assert.Equal(HomeHaulTrip.Way.Delivery, alone.Way); // 45 kg: ninguém em casa para ajudar a erguer
        Assert.Equal(HomeHaulTrip.Way.Car, couple.Way);
        Assert.Equal(run.Rafael.Id.Value, couple.Helper); // Rafael vai junto
        Assert.Equal((HomeHaulTrip.Way.Car, (long?)null), (light.Way, light.Helper)); // 18 kg: vai sozinha
        Assert.Equal(HomeHaulTrip.Way.Delivery, bed.Way); // 60 kg: nem dois erguem

        // o tempo do ajudante também custa: a mesma ida, contada para um só, sai mais barata
        var cheap = Couple(body: false, startHour: 10, seed: 4221, edit: Haul(h => h["hands"]!["liftKg"] = 0));
        var solo = HomeHaulTrip.Choose(cheap.World, cheap.Marina, HomeOf(cheap.World, cheap.Marina), BuyAsPlan(cheap.World, cheap.Marina, "sofa"), cheap.World.CurrentDate.TotalMilliseconds);
        Assert.Equal((HomeHaulTrip.Way.Car, (long?)null), (solo.Way, solo.Helper)); // sem o limite no dado: o mundo de antes, sozinho
        HomeOf(cheap.World, Lucia(cheap.World)).Vehicle = new LivingWorld.Domain.Objects.OwnedVehicle("car", "5b7fa6", 0);
        Assert.True(couple.TimeCost > solo.TimeCost, $"{couple.TimeCost} > {solo.TimeCost}");
        Assert.Equal(HomeHaulTrip.Way.Car, HomeHaulTrip.Choose(cheap.World, Lucia(cheap.World), HomeOf(cheap.World, Lucia(cheap.World)), BuyAsPlan(cheap.World, Lucia(cheap.World), "sofa"), cheap.World.CurrentDate.TotalMilliseconds).Way);
    }

    internal sealed record Ride(string Way, long Fee, bool Placed, long BothAwayMs, int Apart, bool HelperLoose);

    /// <summary>Compra <paramref name="objectId"/> pelo plano na casa de <paramref name="who"/> às 16 h e anda o mundo até o pedido sair dos pedidos (posto no lugar) ou 2 dias: como veio, quanto tempo
    /// os dois da casa ficaram fora juntos e se a carona andou sempre com o carro.</summary>
    private static Ride Follow(string who, string objectId, ulong seed = 4226)
    {
        var run = Couple(body: false, startHour: 16, seed: seed);
        var world = run.World;
        var buyer = world.Npcs.Single(n => n.Name == who);
        var home = HomeOf(world, buyer);
        home.Vehicle = new LivingWorld.Domain.Objects.OwnedVehicle("car", "5b7fa6", 0); // #1426: a regra medida é a de erguer; numa bicicleta o sofá não iria
        var parcel = BuyAsPlan(world, buyer, objectId);
        var members = world.FindHousehold(buyer.Household!.Value)!.Members.Select(m => world.FindNpc(m)!).ToList();
        string way = "";
        long fee = 0, both = 0, last = world.CurrentDate.TotalMilliseconds, stop = last + 2 * DayMs;
        int apart = 0;
        while (world.CurrentDate.TotalMilliseconds < stop && home.Edit!.Parcels.Any(p => p.Seq == parcel.Seq))
        {
            if (HomeFreight.Find(home, parcel.Seq) is { } p)
            {
                if (p.Where is "hands" or "car" or "courier") way = p.Where;
                if (p.Where == "courier") fee = p.Fee;
            }

            var away = members.Where(HomeHaulTrip.IsAway).ToList();
            if (away.Count == 2)
            {
                both += world.CurrentDate.TotalMilliseconds - last;
                if (away[0].CurrentLocation != away[1].CurrentLocation) apart++;
            }

            last = world.CurrentDate.TotalMilliseconds;
            run.Host.Cycle(run.Service);
        }

        bool placed = HomeFurniture.Of(home, world.ObjectCatalog!).Any(x => x.Spot is not null && x.Id == objectId) && home.Edit!.Parcels.All(p => p.Seq != parcel.Seq);
        return new Ride(way, fee, placed, both, apart, members.Any(m => m.BodyTask is { Action: HomeHaulTrip.RideAction }));
    }

    [Fact]
    public void The_two_residents_drive_together_to_fetch_the_sofa_and_the_one_resident_gets_it_delivered()
    {
        var two = Follow("Marina", "sofa");
        output.WriteLine($"casal: {two}");
        Assert.Equal("car", two.Way);
        Assert.Equal(0, two.Fee);
        Assert.True(two.Placed, "o sofá foi posto no lugar");
        Assert.True(two.BothAwayMs > 0, "os dois saíram juntos");
        Assert.Equal(0, two.Apart); // a carona anda com o carro
        Assert.False(two.HelperLoose, "a carona desceu do carro na volta");

        var one = Follow("Dona Lúcia", "sofa");
        output.WriteLine($"sozinha: {one}");
        Assert.Equal("courier", one.Way);
        Assert.True(one.Fee > 0);
        Assert.True(one.Placed);
        Assert.Equal(0, one.BothAwayMs);

        var light = Follow("Dona Lúcia", "armchair"); // a peça leve continua indo de carro, sozinha
        output.WriteLine($"poltrona, sozinha: {light}");
        Assert.Equal("car", light.Way);
        Assert.True(light.Placed);
    }

    /// <summary>A peça pesada que ficou no porta-malas em casa (quem ia ajudar se perdeu na ida) sai dele quando alguém da casa está lá para erguer junto, e vai para o lugar.</summary>
    [Fact]
    public void A_heavy_piece_left_in_the_trunk_at_home_is_unloaded_with_someone_from_home_and_put_in_place()
    {
        var run = Couple(body: false, startHour: 16, seed: 4226);
        var world = run.World;
        var home = HomeOf(world, run.Marina);
        var parcel = BuyAsPlan(world, run.Marina, "sofa");
        HomeFreight.Update(world, home, parcel, parcel with { Where = "car" }); // o carro está em frente de casa
        long stop = world.CurrentDate.TotalMilliseconds + DayMs;
        while (world.CurrentDate.TotalMilliseconds < stop && home.Edit!.Parcels.Any(p => p.Seq == parcel.Seq)) run.Host.Cycle(run.Service);
        Assert.DoesNotContain(home.Edit!.Parcels, p => p.Seq == parcel.Seq);
        Assert.Contains(HomeFurniture.Of(home, world.ObjectCatalog!), x => x.Spot is not null && x.Id == "sofa");
    }

    [Fact]
    public void The_same_seed_gives_the_same_world_with_the_helper()
    {
        static string Run()
        {
            var run = Couple(body: false, startHour: 16, seed: 4225);
            BuyAsPlan(run.World, run.Marina, "sofa");
            long stop = run.World.CurrentDate.TotalMilliseconds + DayMs;
            while (run.World.CurrentDate.TotalMilliseconds < stop) run.Host.Cycle(run.Service);
            return WorldSnapshot.CanonicalHash(run.World);
        }

        Assert.Equal(Run(), Run());
    }
}
