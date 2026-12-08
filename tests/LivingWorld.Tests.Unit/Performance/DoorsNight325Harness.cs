using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Performance;

/// <summary>#325: medição (sem asserção) de 14 dias do casal do sandbox nas sementes 275, 11 e 280: os despertares do barulho (de noite, 22 h às 6 h, e no total), as violações de privacidade (alguém no mesmo cômodo
/// de quem está num uso privado: banho, vaso, banheira, vômito) e as horas de sono por pessoa e dia. Só roda com <c>LW_DOORS_MEASURE=1</c> (saída em <c>LW_DOORS_MEASURE_OUT</c>). Mede o antes e o depois do mesmo jeito.</summary>
[Trait("Category", "Perf")]
public class DoorsNight325Harness
{
    private static readonly string[] Private = ["shower", "bath", "toilet", "vomit"];

    private static long HomeOf(LivingWorld.Simulation.Core.WorldState world, Npc npc) => world.FindHousehold(npc.Household!.Value)?.Dwelling?.Value ?? -1;

    [Fact]
    public void Measure_fourteen_nights_of_doors_and_footsteps()
    {
        if (Environment.GetEnvironmentVariable("LW_DOORS_MEASURE") != "1") return;
        var lines = new List<string>();
        foreach (ulong seed in new ulong[] { 275, 11, 280 })
        {
            var run = Couple(body: false, startHour: 7, seed: seed);
            var world = run.World;
            var couple = new[] { run.Marina, run.Rafael };
            long stop = world.CurrentDate.TotalMilliseconds + 14 * 24L * WorldMillis.PerHour, last = world.CurrentDate.TotalMilliseconds;
            var interrupted = new Dictionary<long, long>();
            var violations = new HashSet<(long, long, long)>();
            int night = 0, total = 0;
            double sleptMs = 0, frontOpenMs = 0, innerClosedMs = 0;
            var knocks = new HashSet<(long, long, long)>();
            while (world.CurrentDate.TotalMilliseconds < stop)
            {
                run.Host.Cycle(run.Service);
                long now = world.CurrentDate.TotalMilliseconds, dt = now - last;
                last = now;
                foreach (var npc in couple)
                    if (npc.CurrentAction == ActionType.Sleep) sleptMs += dt;
                if (world.DoorStates is { } doors) // #325: só existe depois da mudança (antes, o livro não existe e tudo fica em zero)
                {
                    long home = HomeOf(world, run.Marina);
                    foreach (var m in doors.Marks.Where(m => m.Building == home))
                    {
                        if (m.State == 0) frontOpenMs += dt;
                        else if (m.Floor == 0 && m.Why is "awake" or "mate" or "cold" or "noise") innerClosedMs += dt;
                    }
                    foreach (var m in doors.Marks)
                        foreach (var k in m.Knocks ?? []) knocks.Add((m.Building, m.SinceMs, k));
                }
                foreach (var npc in world.Npcs.Where(n => n.IsAlive).OrderBy(n => n.Id.Value))
                {
                    long ms = world.Careers?.Rhythms?.FirstOrDefault(r => r.Npc == npc.Id.Value)?.InterruptedMs ?? 0;
                    if (ms > 0 && interrupted.GetValueOrDefault(npc.Id.Value) != ms)
                    {
                        interrupted[npc.Id.Value] = ms;
                        total++;
                        long hour = ms / WorldMillis.PerHour % 24;
                        if (hour >= 22 || hour < 6) night++;
                    }

                    if (npc.BodyTask is not { Action: ObjectUsage.Action, Doing: true, Use: { } use } task || !Private.Contains(use)
                        || world.FindBuilding(new BuildingId(task.Building)) is not { } building || world.ObjectCatalog is not { } catalog
                        || ObjectUsage.Resolve(world, task.Building, task.Piece, use) is not { IsSuccess: true } target) continue;
                    var rooms = BuildingRooms.Of(building, catalog);
                    var origin = building.Position!.Value;
                    var room = rooms.RoomAt(target.Value!.Floor, new LivingWorld.Domain.Geography.CellCoord(target.Value.Cell.X - origin.X, target.Value.Cell.Y - origin.Y));
                    foreach (var other in world.AliveNpcIndex.InsideOf(building.Id.Value) ?? [])
                        if (other.Id != npc.Id && other.Interior is { } at && at.Floor.Value == target.Value.Floor && room is not null && ReferenceEquals(rooms.RoomAt(at.Floor.Value, at.LocalCell), room))
                            violations.Add((npc.Id.Value, task.StartedAtMs, other.Id.Value));
                }
            }

            lines.Add(string.Create(CultureInfo.InvariantCulture,
                $"seed={seed} noise_wakes_night={night} noise_wakes_total={total} privacy_violations={violations.Count} sleep_h_per_person_day={sleptMs / WorldMillis.PerHour / couple.Length / 14:F2} front_open_h={frontOpenMs / WorldMillis.PerHour:F1} bedroom_shut_h={innerClosedMs / WorldMillis.PerHour:F1} knocks={knocks.Count}"));
        }

        var text = string.Join('\n', lines) + '\n';
        if (Environment.GetEnvironmentVariable("LW_DOORS_MEASURE_OUT") is { Length: > 0 } path) File.AppendAllText(path, text);
        else Console.WriteLine(text);
    }
}
