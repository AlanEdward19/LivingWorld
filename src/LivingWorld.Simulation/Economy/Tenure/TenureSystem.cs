using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Economy.Tenure;

/// <summary>Posse de casa e de terra (#171). A cada hora só confere se entrou prédio ou calçamento (o livro e as leiras acompanham no mesmo tick);
/// todo dia vê quem mora onde e quem tem de sair; todo mês cobra aluguel, troca casas e vende terra; todo ano paga a renda da terra.</summary>
[LivingCapability("TENURE", Events = [WorldEventKind.PropertyTransferred, WorldEventKind.HouseOccupied, WorldEventKind.LandRentPaid, WorldEventKind.DebtJudged],
    Consumers = ["timeline.lodging", "inspector.building"])]
[RunsAfter(typeof(WagePaymentSystem))]
[RunsAfter(typeof(ConstructionSystem))]
public sealed class TenureSystem : ISimulationSystem
{
    public const string SystemName = "economy-tenure";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Hourly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (!world.TenureOn) return;
        var book = world.TitleBook;
        var ground = world.Ground;
        var now = (world.BuildingsStamp, (ground?.BuildsDone ?? 0L) + (ground?.WorksDone ?? 0), (long)(ground?.SurfaceVersion ?? 0));
        bool day = ctx.CurrentTick % world.Calendar.HoursPerDay == 0;
        if (now != book.Seen || day)
        {
            if (now != book.Seen) Deeds.Register(world, ctx);
            if (day) Fields.Survey(world);
            Fields.Mark(world);
            book.Seen = now;
        }
        if (!day) return;
        Deeds.Daily(world, ctx);
        long month = ctx.CurrentTick / world.Calendar.HoursPerDay / world.Calendar.DaysPerMonth;
        if (ctx.CurrentTick / world.Calendar.HoursPerDay % world.Calendar.DaysPerMonth == 0)
        {
            HouseMarket.CollectRent(world, ctx);
            HouseMarket.Swap(world, ctx, month);
            HouseMarket.SellLand(world, ctx);
            if (month % world.Calendar.MonthsPerYear == 0) Fields.PayRent(world, ctx);
        }
        HouseMarket.Rehouse(world, ctx);
    }
}
