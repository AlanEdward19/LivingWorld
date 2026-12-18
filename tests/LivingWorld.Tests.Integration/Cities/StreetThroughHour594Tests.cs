using LivingWorld.Domain.Behavior;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>#594 (AD-403), o aceite da issue: em 1× (tempo real, passo de 1 s) numa janela qualquer de 30 s de dia na Vila (cidade-media,
/// semente 4242, a da gravação de gameplay), alguém anda na rua; e as idas saem pela hora inteira, não só na virada. Antes: 97% das janelas
/// vazias, quem andava só nos minutos 0–1 (o plano pessoal em horas inteiras e nenhum motivo para sair entre elas).</summary>
[Trait("Category", "Scenario")]
public class StreetThroughHour594Tests
{
    [Fact]
    public void At_1x_someone_walks_in_every_30_second_daylight_window_of_the_village_and_trips_spread_through_the_hour()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 4242);
        clock.Run(world, 24); // um dia de hora em hora: rotina assentada
        while (world.CurrentDate.Hour != 9) clock.Run(world, 1);
        var startMinutes = new HashSet<int>();
        int windows = 0, emptyWindows = 0, inWindow = 0;
        for (int s = 1; s <= 5 * 3600; s++) // 9 h às 14 h, de dia no inverno da vila
        {
            clock.Run(world, 1, 1000);
            long now = world.CurrentDate.TotalMilliseconds;
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (npc.CurrentAction != ActionType.Travel) continue;
                if (npc.ActionStartedAtMs > now - 1000) startMinutes.Add(world.CurrentDate.MillisecondOfHour / 60_000);
                if (npc.TravelLegTo is { } to && to != npc.CurrentLocation && npc.ActionStartedAtMs < now && now < npc.TravelLegEndMs) inWindow++;
            }
            if (s % 30 != 0) continue;
            windows++;
            if (inWindow == 0) emptyWindows++;
            inWindow = 0;
        }
        Assert.Equal(600, windows);
        Assert.True(emptyWindows == 0, $"{emptyWindows} de {windows} janelas de 30 s sem ninguém andando");
        Assert.True(startMinutes.Count >= 55, $"idas saindo em só {startMinutes.Count} minutos da hora");
    }
}
