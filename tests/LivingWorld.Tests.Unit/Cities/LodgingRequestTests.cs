using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#941: quem se conduz e não tem família é quem decide alugar o quarto da pensão e sair dela; a regra (vaga, carteira, aluguel, carência) é a do morador.</summary>
public class LodgingRequestTests
{
    private const int InnTypeId = 12;
    private const long Rent = 100;

    private sealed record Play(WorldState World, PlayerService Service, Npc Me, Building Inn)
    {
        public Household Home => World.FindHousehold(Me.Household!.Value)!;
        public Result<InteractionResult> Do(string verb) => Service.Interact(World, "ana", LifeRequests.Kind, LifeRequests.Self, verb);
        public string? Offer => LifeRequests.ForSelf(World, Me).FirstOrDefault(u => u.Id == $"room:{Inn.Id.Value}")?.Name;
        public void Month() => new LodgingSystem().Tick(World, new TickContext(World, World.Rng, World.Scheduler));
        public Workplace Landlord => World.Workplaces.Single(w => w.Building == Inn.Id);
    }

    private static Play Start(long money, int beds = 3)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "default.json")))!;
        root["BuildingRecipes"]![InnTypeId.ToString()] = new JsonObject
        {
            ["Inputs"] = new JsonObject { ["3"] = 1 },
            ["TicksToBuild"] = 1,
            ["HousingCapacityProvided"] = beds,
            ["Lodging"] = new JsonObject { ["RentPerMonth"] = Rent, ["GraceMonths"] = 1 },
        };
        ((JsonArray)root["Workplaces"]!).Add(new JsonObject
        {
            ["LocationTypeId"] = InnTypeId,
            ["X"] = 69,
            ["Y"] = 72,
            ["MaxVacancies"] = 2,
            ["Treasury"] = 0,
            ["Stock"] = new JsonObject(),
            ["Prices"] = new JsonObject(),
        });
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        var inn = world.Buildings.Single(b => b.BuildingTypeId == InnTypeId);
        var me = world.FindNpc(world.Households.OrderBy(h => h.Id.Value).First().Head)!;
        world.FindHousehold(me.Household!.Value)!.RemoveMember(me.Id);
        foreach (var other in world.Households.ToList()) world.RemoveHousehold(other.Id); // ninguém mais disputa a vaga
        foreach (var someone in world.Npcs) someone.LeaveHousehold(world.CurrentDate);
        SoloHousehold.Found(world, me).Evict(world.CurrentDate.TotalHours);
        me.TryDebitWallet(me.Wallet);
        me.CreditWallet(new Money(money));
        (world.CareersLedger().Rentals ??= []).AddRange(world.Buildings.Where(b => b.BuildingTypeId == -1) // as casas que sobraram têm dono: sem contrato ninguém entra
            .Select(b => new LivingWorld.Simulation.Careers.Rental { Building = b.Id.Value, Name = "Casa", Rent = 1000 }));
        var service = new PlayerService(new LivingWorld.Tests.Unit.Players.PlayerAbsenceTests.AllEvents());
        Assert.True(service.Incarnate(world, me.Id, "ana", PossessionMode.Full).IsSuccess);
        return new Play(world, service, me, inn);
    }

    private static Play AtTheInn(long money, int beds = 3)
    {
        var p = Start(money, beds);
        p.Me.MoveTo(PlayerGround.DoorOf(p.Inn)!.Value.Doorstep, p.World.CurrentDate.TotalHours);
        return p;
    }

    [Fact]
    public void The_inn_no_longer_takes_in_who_a_player_conducts_and_the_goal_points_to_the_room()
    {
        var p = Start(10 * Rent);

        p.Month();

        Assert.True(p.Home.IsHomeless);
        var goal = PlayerGoals.Of(p.World, p.Me).Single(g => g.Kind == "home.homeless");
        Assert.Contains($"{Rent} moedas por mês", goal.Reason);
        Assert.Null(p.Offer); // só na porta da pensão

        p.Me.MoveTo(PlayerGround.DoorOf(p.Inn)!.Value.Doorstep, p.World.CurrentDate.TotalHours);
        Assert.Equal($"Alugar quarto ({Rent} por mês)", p.Offer);
        Assert.Contains(PlayerGoals.Of(p.World, p.Me), g => g.Kind == "home.homeless" && g.Step is { } s && s.ToString().Contains("room:", StringComparison.Ordinal));
    }

    [Fact]
    public void A_newcomer_rents_pays_every_month_falls_behind_and_is_out()
    {
        var p = AtTheInn(2 * Rent);

        var taken = p.Do($"room:{p.Inn.Id.Value}");

        Assert.True(taken.IsSuccess, taken.Error);
        Assert.Equal(p.Inn.Id, p.Home.Dwelling);
        Assert.Null(p.Offer);
        long till = p.Landlord.Treasury.Amount, wallet = p.Me.Wallet.Amount;
        p.Month();
        Assert.Equal((till + Rent, wallet - Rent), (p.Landlord.Treasury.Amount, p.Me.Wallet.Amount));
        p.Me.TryDebitWallet(p.Me.Wallet);
        p.Month();
        Assert.False(p.Home.IsHomeless); // a carência
        for (int m = 0; m < 3; m++) p.Month();
        Assert.True(p.Home.IsHomeless);
    }

    [Fact]
    public void Leaving_stops_the_rent()
    {
        var p = AtTheInn(10 * Rent);
        Assert.False(p.Do("leave-room").IsSuccess);
        Assert.True(p.Do($"room:{p.Inn.Id.Value}").IsSuccess);

        Assert.True(p.Do("leave-room").IsSuccess);

        long wallet = p.Me.Wallet.Amount;
        p.Month();
        Assert.Equal(wallet, p.Me.Wallet.Amount);
        Assert.Null(p.Home.Dwelling);
    }

    [Fact]
    public void Without_money_or_without_a_bed_the_refusal_says_why()
    {
        var poor = AtTheInn(Rent - 1);
        Assert.Contains("moedas", poor.Do($"room:{poor.Inn.Id.Value}").Error);
        Assert.True(poor.Home.IsHomeless);

        var house = poor.World.Buildings.First(b => b.BuildingTypeId == -1); // quem já aluga e pede sem poder pagar não perde a casa
        poor.World.MoveHousehold(poor.Home, house.Id, poor.Me.CurrentLocation);
        poor.World.CareersLedger().SetTenancy(poor.Home.Id.Value, -1);
        Assert.Contains("moedas", poor.Do($"room:{poor.Inn.Id.Value}").Error);
        Assert.Equal(house.Id, poor.Home.Dwelling);
        Assert.NotNull(poor.World.Careers!.TenancyOf(poor.Home.Id.Value));

        var full = AtTheInn(10 * Rent, beds: 1);
        var other = full.World.Npcs.First(n => n.IsAlive && n.Id != full.Me.Id && n.AgeYears(full.World.CurrentDate) >= 20);
        other.CreditWallet(new Money(10 * Rent));
        Assert.Null(LodgingSystem.Lodge(full.World, SoloHousehold.Found(full.World, other), full.Inn.Id.Value, Rent));
        Assert.Null(full.Offer);
        Assert.False(full.Do($"room:{full.Inn.Id.Value}").IsSuccess);
        Assert.True(full.Home.IsHomeless);
    }
}
