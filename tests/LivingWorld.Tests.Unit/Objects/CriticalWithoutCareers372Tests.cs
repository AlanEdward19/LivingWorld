using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#372 (achado na #363): o cuidado crítico ao acordar (<see cref="CriticalNeeds.OnWake"/>) voltava cedo sem o bloco <c>Careers</c> do catálogo, de que ele só tira o livro dos avisos.
/// Um mundo de catálogo sem carreiras nunca cuidava de quem acordava com a bexiga a zero. Agora cuida, sem avisar; com carreiras, tudo como antes.</summary>
public class CriticalWithoutCareers372Tests
{
    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static (WorldState World, WorldClock Clock, Npc Who) Load(bool careers, bool player, int hour = 14)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 11;
        root["StartHour"] = hour;
        if (!careers)
        {
            Assert.True(HomeLifeLoader.Extend(root).IsSuccess); // o catálogo inteiro (o jornal da mobília vem com as carreiras), menos o bloco delas
            foreach (var key in new[] { "Careers", "CareerStart", "Tenancies", "Making" }) root.Remove(key); // #304: sem cargo não há bancada onde inventar
        }

        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        var (world, clock) = result.Value;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        Assert.Equal(careers, CareerWork.CatalogOf(world) is not null);
        var who = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        ObjectUsage.Stop(world, Ctx(world), who);
        who.SetUseQueue(null);
        if (player) Assert.True(PlayerCommands.Incarnate(world, Ctx(world), who.Id, "alan").IsSuccess);
        who.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        return (world, clock, who);
    }

    private static void Set(WorldState world, Npc npc, string need, double level)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        HomeLife.Add(world, npc, need, level - HomeLife.Value(world, npc, need, now)!.Value, now);
    }

    /// <summary>O aceite, na decisão: a bexiga crítica leva ao vaso, com e sem carreiras, para quem ninguém conduz e para o corpo do jogador com livre-arbítrio. O aviso só existe com o livro das carreiras.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Whoever_wakes_with_a_critical_need_takes_care_of_it_with_or_without_careers(bool careers, bool player)
    {
        var (world, _, who) = Load(careers, player);
        foreach (var need in new[] { "hunger", "thirst", "sleep", "hygiene" }) Set(world, who, need, 95);
        Set(world, who, "bladder", 3);
        int before = world.Careers?.Notices.Count ?? 0;

        Assert.True(CriticalNeeds.OnWake(world, Ctx(world), who, world.CurrentDate.TotalMilliseconds));

        Assert.True(who.BodyTask is { Action: ObjectUsage.Action, Use: { } use } task
            && ObjectUsage.Resolve(world, task.Building, task.Piece, use).Value!.Use.Effects.Any(e => e.Need == "bladder" && e.PerHour > 0), $"fez {who.BodyTask?.Use ?? "nada"}");
        if (careers) Assert.Equal(player, world.Careers!.Notices.Count > before); // o livro só conta o corpo do jogador, como antes
        else Assert.Null(world.Careers); // e o mundo sem carreiras não ganha um livro delas
    }

    /// <summary>O aceite, no mundo que anda: de madrugada, dormindo, a bexiga chega ao crítico; a pessoa levanta, usa o vaso e em menos de uma hora está atendida, com e sem carreiras. Só o cuidado crítico
    /// levanta quem dorme (a procura de quem está à toa não roda no sono).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Asleep_at_night_the_critical_bladder_gets_the_person_up_and_served_within_the_hour(bool careers)
    {
        var (world, clock, who) = Load(careers, player: false, hour: 23);
        clock.Tick(world, 60_000);
        foreach (var need in new[] { "hunger", "thirst", "hygiene" }) Set(world, who, need, 95);
        Set(world, who, "sleep", 50);
        Set(world, who, "bladder", 3);
        long start = world.CurrentDate.TotalMilliseconds;
        who.SetCurrentActionAtMs(ActionType.Sleep, start);
        PlayerCommands.WakeNow(world, who);
        double Bladder() => HomeLife.Value(world, who, "bladder", world.CurrentDate.TotalMilliseconds)!.Value;
        while (world.CurrentDate.TotalMilliseconds < start + WorldMillis.PerHour && Bladder() < 60) clock.Tick(world, 60_000);
        Assert.True(Bladder() >= 60, $"uma hora depois a bexiga crítica segue sem cuidado: {who.CurrentAction}/{who.BodyTask?.Use} {Bladder():F0}");
    }
}
