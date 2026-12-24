using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#272 (rodada 10): o dinheiro tem destino na casa. Pelo modo construção (#264) o casal amplia a casa no próprio lote, um anexo de uma vez, com o custo em dado
/// (<c>Home.build.cell</c> por célula) e recusa clara sem dinheiro ou sem espaço; o anexo se junta ao cômodo vizinho (o banheiro ampliado comporta a banheira) ou vira cômodo novo com parede e porta.</summary>
public class HomeExtension272Tests
{
    private static (WorldState World, WorldClock Clock, PlayerService Service, Npc Marina, Building House) Setup(long money = 500, Action<System.Text.Json.Nodes.JsonObject>? edit = null)
    {
        var (world, clock, service, marina, _) = Round9Tests.Playing(edit: r => { SmallMaps.OldNeighborhood(r); edit?.Invoke(r); }); // #468: as células do teste são as da casa do bairro antigo; no novo ela é virada para a travessa
        if (money > marina.Wallet.Amount) marina.CreditWallet(new Money(money - marina.Wallet.Amount)); else marina.TryDebitWallet(new Money(marina.Wallet.Amount - money));
        var house = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        return (world, clock, service, marina, house);
    }

    private static Result<InteractionResult> Home(WorldState world, PlayerService service, Building house, string verb) =>
        service.Interact(world, "alan", "home", house.Id.Value, verb);

    private static long Coins(WorldState world) =>
        world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.ActiveCities().Sum(c => c.Treasury.Amount);

    private static string RoomKindAt(WorldState world, Building house, CellCoord cell) =>
        BuildingRooms.Of(house, world.ObjectCatalog).RoomAt(0, cell)?.Kind ?? "";

    [Fact]
    public void The_bathtub_only_fits_after_the_bathroom_is_extended_and_the_sink_stays()
    {
        var (world, clock, service, marina, house) = Setup();
        var catalog = world.ObjectCatalog!;
        Assert.Contains("amplie a casa", HomeFit.WhyNot(house, catalog, catalog.Home!, "bathtub")); // hoje não há onde: o motor diz o que fazer

        var bought = Home(world, service, house, "buy:bathtub");
        Assert.True(bought.IsSuccess, bought.Error);
        var parcel = house.Edit!.Parcels[^1];
        Assert.True(Home(world, service, house, $"deliver:{parcel.Seq}").IsSuccess);
        for (int h = 0; h < 72 && house.Edit.Parcels.Any(p => p.Seq == parcel.Seq && p.Where != "depot"); h++) clock.Tick(world, WorldMillis.PerHour);
        var noRoom = Home(world, service, house, $"autoplace:{parcel.Seq}");
        Assert.False(noRoom.IsSuccess); // o banheiro está cheio
        Assert.Contains("amplie a casa", noRoom.Error);

        long price = catalog.Home!.Build.Cell * 2;
        long wallet = marina.Wallet.Amount, coins = Coins(world);
        var check = LivingWorld.Simulation.Objects.HomeCommands.Check(world, marina, house.Id.Value, "extend:-1:4:1:2");
        Assert.True(check.IsSuccess, check.Error);
        Assert.Equal(price, check.Value!.Price); // o custo é do dado: preço da célula × células
        var extended = Home(world, service, house, "extend:-1:4:1:2"); // uma coluna de duas células a oeste do banheiro
        Assert.True(extended.IsSuccess, extended.Error);
        Assert.Equal(wallet - price, marina.Wallet.Amount);
        Assert.Equal(coins, Coins(world)); // a moeda só mudou de mão: carteira → caixa da loja
        Assert.Equal("banheiro", RoomKindAt(world, house, new CellCoord(-1, 4))); // o anexo é do cômodo vizinho

        var put = Home(world, service, house, $"autoplace:{parcel.Seq}");
        Assert.True(put.IsSuccess, put.Error);
        var pieces = HomeFurniture.Of(house, catalog);
        Assert.Contains(pieces, p => p.Id == "sink" && p.Spot is not null); // a pia ficou
        var tub = pieces.Last(p => p.Id == "bathtub");
        Assert.Equal("banheiro", RoomKindAt(world, house, tub.Spot!.Value.Cell));
    }

    [Fact]
    public void Extending_refuses_with_the_reason_and_changes_nothing_without_money_or_without_room()
    {
        var (world, _, service, marina, house) = Setup(money: 5);
        long coins = Coins(world);
        int cells = house.Edit?.Cells.Count ?? 0;

        var broke = Home(world, service, house, "extend:-1:4:1:2");
        Assert.False(broke.IsSuccess);
        Assert.Contains("falta dinheiro", broke.Error);
        Assert.Contains("a ampliação de 2 células", broke.Error);

        marina.CreditWallet(new Money(500));
        var street = Home(world, service, house, "extend:0:6:3:1"); // a frente da casa dá para a rua e a calçada
        Assert.False(street.IsSuccess);
        Assert.Matches("rua|frente da porta|lote", street.Error!);
        var inside = Home(world, service, house, "extend:1:1:1:1");
        Assert.False(inside.IsSuccess);
        Assert.Contains("já é casa", inside.Error);
        var far = Home(world, service, house, "extend:-4:4:1:1"); // longe da casa: não encosta
        Assert.False(far.IsSuccess);
        Assert.Contains("encostada na casa", far.Error);
        var huge = Home(world, service, house, "extend:-1:0:13:1");
        Assert.False(huge.IsSuccess);
        Assert.Contains("de uma vez", huge.Error);

        Assert.Equal(cells, house.Edit?.Cells.Count ?? 0);
        Assert.Equal(coins + 500, Coins(world)); // só os 500 que o teste deu
        Assert.Equal(505, marina.Wallet.Amount);
    }

    [Fact]
    public void The_annex_becomes_a_new_room_with_a_wall_and_a_door_and_the_price_follows_the_data()
    {
        // #316: medido na casa de antes do guarda-roupa: com a peça nova no quarto, a terceira parede deixaria um canto da casa sem caminho até a porta e o motor a recusa (com razão).
        // O teste mede a obra do anexo, não a mobília
        var (world, _, service, marina, house) = Setup(money: 1000, edit: root => SandboxFixtures.WithoutClothes(root));
        var catalog = world.ObjectCatalog!;
        int rooms = BuildingRooms.Of(house, catalog).Floors[0].Rooms.Count;
        long cell = catalog.Home!.Build.Cell;

        var annex = Home(world, service, house, "extend:-2:0:2:4"); // duas colunas por quatro linhas a oeste do quarto
        Assert.True(annex.IsSuccess, annex.Error);
        Assert.Equal(rooms, BuildingRooms.Of(house, catalog).Floors[0].Rooms.Count); // sem parede, é parte do quarto
        Assert.Equal(1000 - 8 * cell, marina.Wallet.Amount);

        // a porta primeiro (parede e porta na mesma ligação livre), depois fecha o resto: nunca deixa o anexo sem caminho até a porta da casa
        foreach (var verb in new[] { "wall:0:-1:0:0:0", "door:0:-1:0:0:0", "wall:0:-1:1:0:1", "wall:0:-1:2:0:2", "wall:0:-1:3:0:3" })
        {
            var built = Home(world, service, house, verb);
            Assert.True(built.IsSuccess, $"{verb}: {built.Error}");
        }

        var after = BuildingRooms.Of(house, catalog).Floors[0].Rooms;
        Assert.Equal(rooms + 1, after.Count); // o cômodo novo, separado do quarto, com a porta dele
        Assert.Contains(after, r => r.Cells.Contains(new CellCoord(-2, 1)) && r.Cells.Count == 8 && !r.Cells.Contains(new CellCoord(0, 0)));
        Assert.Single(BuildingRooms.Of(house, catalog).Floors[0].Doors, d => d.Edge == WallEdge.Between(new CellCoord(-1, 0), new CellCoord(0, 0)));
        var refused = Home(world, service, house, "wall:0:-1:0:0:0"); // onde há porta não se levanta parede: feche a porta antes (e o motor recusaria se prendesse o anexo)
        Assert.False(refused.IsSuccess);
    }
}
