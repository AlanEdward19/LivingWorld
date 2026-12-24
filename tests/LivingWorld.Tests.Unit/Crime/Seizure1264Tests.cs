using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#1264: quem está preso ou sequestrado não sai para nenhuma ida, e a que estava em curso acaba ali: o corpo não muda de célula até a soltura.</summary>
public class Seizure1264Tests
{
    private const long Minute = 60_000, Hour = WorldMillis.PerHour, Day = 24 * Hour;

    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);

    private static void Until(Run run, Func<bool> done, int hours = 48)
    {
        for (long stop = Now(run.World) + hours * Hour; !done(); run.Host.Cycle(run.Service)) Assert.True(Now(run.World) < stop, "não aconteceu no prazo");
    }

    private static CellCoord Taken(WorldState world, Npc npc, bool jail)
    {
        world.UseCrime(CrimeRules.Default with
        {
            Court = new CourtRules(), Kidnapping = new KidnappingRules { EscapePerDay = 0, SearchFindPerDay = 0 }, Justice = new JusticeRules { WitnessSeeChance = 0, SleepingSeeChance = 0 },
        });
        if (jail) CourtCustody.Put(world, npc, CustodyKind.Sentence, 0, world.FindActiveCity(npc.City)!.Location, world.CurrentDate.TotalHours + 60 * 24, world.CurrentDate.TotalHours);
        else Kidnapping.Abduct(world, Ctx(world), world.Npcs.Single(n => n.Name == "Dona Lúcia"), npc, "posse", 0, world.Rng.OneShot("k"));
        Assert.True(world.IsHeld(npc.Id));
        return npc.CurrentLocation;
    }

    /// <summary>O corpo fica na célula por <paramref name="hours"/>, no passo da hora ou no fino.</summary>
    private static void Stays(Run run, Npc npc, CellCoord cell, int hours, bool hourly)
    {
        long from = Now(run.World), held = from;
        for (long stop = Now(run.World) + hours * Hour; Now(run.World) < stop && run.World.IsHeld(npc.Id);)
        {
            if (hourly) run.Clock.Run(run.World, 1);
            else run.Host.Cycle(run.Service);
            if (!run.World.IsHeld(npc.Id)) return; // solta pela regra do crime: já pode andar
            held = Now(run.World);
            Assert.True(npc.CurrentLocation == cell, $"{Now(run.World) / (double)Hour:0.0} h: {npc.CurrentLocation} e não {cell}");
            Assert.False(CareerWork.IsAway(run.World, npc));
        }

        Assert.True(held - from >= Math.Min(hours, 24) * Hour - Hour, $"só ficou {(held - from) / (double)Hour:0.0} h presa");
    }

    public enum Trip { Shift, Market, Walk, Doctor }

    private static void Leave(Run run, Npc npc, Trip trip)
    {
        var world = run.World;
        bool Ready() => npc.CurrentAction != ActionType.Sleep && !CareerWork.IsAway(world, npc) && CriticalNeeds.AtHomeNow(world, npc);
        var walk = HomePlan.Of(world)!.Pastimes!.Items.Single(i => i.Id == "walk");
        npc.CreditWallet(new Money(5000));
        Until(run, () => trip switch
        {
            Trip.Shift => world.Careers!.JobOf(npc.Id.Value) is { ReturnMs: > 0 } job && Now(world) > job.ArriveMs + Hour,
            Trip.Market => Ready() && Groceries.PlayerGo(world, Ctx(world), npc, 5, Now(world)) is null,
            Trip.Walk => Ready() && PastimeOuting.Start(world, Ctx(world), npc, walk, 0, world.Rng.OneShot("t"), Now(world)),
            _ => Ready() && Illness.SeeDoctor(world, Ctx(world), npc, Now(world)),
        }, 72);
        Assert.True(CareerWork.IsAway(world, npc));
    }

    [Theory]
    [InlineData(Trip.Shift, true, true)]
    [InlineData(Trip.Shift, false, false)]
    [InlineData(Trip.Market, true, false)]
    [InlineData(Trip.Walk, false, true)]
    [InlineData(Trip.Doctor, true, false)]
    public void Who_is_taken_in_the_middle_of_a_trip_does_not_show_up_at_home(Trip trip, bool jail, bool hourly)
    {
        var run = Couple(body: false, 7, 275);
        var (world, marina) = (run.World, run.Marina);
        Leave(run, marina, trip);
        var cell = Taken(world, marina, jail);
        Assert.False(CareerWork.IsAway(world, marina));
        if (trip == Trip.Market)
        {
            Assert.Null(world.Food!.Of(marina.Household!.Value.Value)!.Trip); // a casa deixa de esperá-la
            Assert.Equal(0, world.Food!.Out);
        }

        Stays(run, marina, cell, 30, hourly);
    }

    /// <summary>O empregador paga as horas feitas, na hora da prisão, e só elas; os dias seguintes são faltas, até a regra dele o demitir.</summary>
    [Fact]
    public void The_shift_is_paid_up_to_the_arrest_and_the_next_days_are_absences()
    {
        var run = Couple(body: false, 7, 275);
        var (world, marina) = (run.World, run.Marina);
        Until(run, () => world.Careers!.JobOf(marina.Id.Value) is { ReturnMs: > 0 } j && Now(world) > j.ArriveMs + 2 * Hour, 72);
        var job = world.Careers!.JobOf(marina.Id.Value)!;
        var level = CareerWork.CatalogOf(world)!.Find(job.Career)!.Levels[job.Level];
        long earned = job.Earned, gross = (long)Math.Floor(level.WagePerHour * ((Now(world) - job.ArriveMs) / (double)Hour)), whole = (long)Math.Floor(level.WagePerHour * ((job.WorkEndMs - job.ArriveMs) / (double)Hour));
        var cell = Taken(world, marina, jail: true);
        Assert.Equal((0L, 0L), (job.ReturnMs, job.WorkEndMs));
        Assert.InRange(job.Earned - earned, 1, gross);
        Assert.True(gross < whole);
        earned = job.Earned;
        Stays(run, marina, cell, 4 * 24, hourly: false);
        Assert.Equal(earned, job.Earned);
        Assert.True(world.Careers!.JobOf(marina.Id.Value) is null || job.Absences > 0, "ninguém contou a falta");
    }

    /// <summary>Preso antes de qualquer ida: em trinta dias o corpo nunca muda de célula, e solto volta para casa.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [Trait("Speed", "Slow")]
    public void For_thirty_days_the_held_body_never_leaves_its_cell(bool jail, bool hourly)
    {
        var run = Couple(body: false, 3, 275);
        var (world, rafael) = (run.World, run.Rafael);
        var cell = Taken(world, rafael, jail);
        Stays(run, rafael, cell, 30 * 24, hourly);
        Assert.True(rafael.IsAlive);
        if (!jail) return;
        if (world.Crime!.Court!.CustodyOf(rafael.Id.Value) is { } held) CourtCustody.Release(world, Ctx(world), held, "teste");
        Until(run, () => CriticalNeeds.AtHomeNow(world, rafael), 48);
    }
}
