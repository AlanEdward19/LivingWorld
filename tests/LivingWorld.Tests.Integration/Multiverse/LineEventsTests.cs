using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>#125: o log que a história da cidade lê é o da linha aberta (#690), também enquanto o save do dia (#156) ainda se codifica.</summary>
public class LineEventsTests
{
    private static List<long> Ids(MultiverseHost host) =>
        [.. host.Library.EventsWithCauses([WorldEventKind.Starvation]).Where(e => e.Kind == WorldEventKind.Starvation && e.Payload.EndsWith("|provado")).Select(e => e.EventId)];

    private static long Happened(MultiverseHost host, WorldEventKind kind = WorldEventKind.Starvation, long? cause = null)
    {
        long id = host.World.NextHistoryEventIdAndAdvance();
        host.Sink.Record(new WorldEvent(host.World.CurrentDate.TotalHours, kind, "7|fome|provado", id, cause, "NpcDeath"));
        return id;
    }

    [Fact]
    public void The_day_being_saved_is_never_missing_from_the_log()
    {
        using var host = new MultiverseHost();
        host.Live(1, wait: true);
        long id = Happened(host);
        Assert.Equal([id], Ids(host));
        host.Library.SaveDaily(host.World);
        Assert.Equal([id], Ids(host));
        long next = Happened(host, cause: id); // a causa já gravada é também um dos tipos pedidos: vem uma vez só
        Assert.Equal([id, next], Ids(host));
    }

    [Fact]
    public void A_derived_line_reads_what_it_lived_and_from_the_mother_only_what_came_before_the_split()
    {
        using var host = new MultiverseHost();
        host.Live(1, wait: true);
        long cause = Happened(host, WorldEventKind.RentUnpaid);
        long shared = Happened(host);
        host.Live(3, wait: true);
        Happened(host); // na hora da separação, mas depois do instante gravado: só da mãe
        host.LiveHours(5);
        Happened(host);
        host.Live(1, wait: true);
        var mother = host.Library.CurrentId;
        var told = Ids(host);
        Assert.Equal(3, told.Count);

        Assert.True(host.Service.Jump(4 * MultiverseHost.DayMs, enter: true, null, "admin").Ok);
        Assert.NotEqual(mother, host.Library.CurrentId);
        long own = Happened(host, cause: cause); // a causa ficou na linha da mãe
        Assert.Equal([shared, own], Ids(host));
        Assert.Contains(host.Library.EventsWithCauses([WorldEventKind.Starvation]), e => e.EventId == cause && e.Kind == WorldEventKind.RentUnpaid);
        host.Library.Save(host.World);
        Assert.Equal([shared, own], Ids(host));

        host.Live(2, wait: true);
        long later = Happened(host);
        host.Live(1, wait: true);
        Assert.True(host.Service.Jump(6 * MultiverseHost.DayMs, enter: true, null, "admin").Ok); // neta
        Assert.Equal([shared, own], Ids(host));
        Assert.True(own < later);

        host.Enter(mother);
        Assert.Equal(told, Ids(host));
    }

    /// <summary>O resumo do ruído do dia é gravado com número 0: ele não apaga da filha o que a cidade viveu na hora da separação.</summary>
    [Fact]
    public void What_happened_at_the_very_hour_of_the_split_stays_in_the_derived_line_after_its_first_day()
    {
        using var host = new MultiverseHost();
        host.Live(2, wait: true);
        long shared = Happened(host);
        host.Library.Save(host.World); // o instante gravado já tem o fato
        host.Live(1, wait: true);
        Assert.True(host.Service.Jump(2 * MultiverseHost.DayMs, enter: true, null, "admin").Ok);
        Assert.Equal([shared], Ids(host));

        host.LiveHours(1);
        Happened(host, WorldEventKind.ResourceLost);
        host.Library.Save(host.World);
        Assert.Equal(0, host.Library.Repository.LoadEvents(new BranchId(1))[0].EventId); // o ruído está gravado, e com número 0
        Assert.Equal([shared], Ids(host));
    }
}
