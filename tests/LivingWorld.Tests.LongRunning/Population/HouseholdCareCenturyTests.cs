using System.Text.Json;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.LongRunning.Population;

/// <summary>#151: horas de trabalho por dia, nos dez primeiros anos da vila padrão (amostra a cada 3 horas): gestante no primeiro e no
/// último terço, resguardo, quem cuida de um velho nos dias em que cuida e nos outros, e todo adulto.</summary>
public sealed record CareHours(
    ulong Seed, double FirstThird, double LastThird, double Confinement, double Caring, double SameCarersOtherDays, double Adult, int Retired, int TakenIn);

/// <summary>Conta as horas de <see cref="CareHours"/>; só lê o mundo.</summary>
internal sealed class CareHoursTally(WorldState world) : IWorldEventSink
{
    private const int First = 0, Last = 1, Confinement = 2, Adult = 3;
    private readonly long[] _samples = new long[4], _work = new long[4];
    private readonly Dictionary<long, (long CareN, long CareWork, long OtherN, long OtherWork)> _byAdult = [];
    private int _retired, _takenIn;

    public void Record(WorldEvent evt)
    {
        if (evt.Kind == WorldEventKind.RetiredFromWork) _retired++;
        else if (evt.Kind == WorldEventKind.ElderTakenIn) _takenIn++;
    }

    public void Sample()
    {
        long now = world.CurrentDate.TotalHours;
        double day = world.Calendar.HoursPerDay;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            int age = npc.AgeYears(world.CurrentDate);
            if (age is < 16 or > 64) continue;
            bool works = npc.CurrentAction == ActionType.Work;
            Count(Adult, works);
            if (npc.Reproduction?.Pregnancy is { } pregnancy)
            {
                double days = (now - pregnancy.ConceivedTick) / day;
                if (days < 90) Count(First, works);
                else if (days >= 180) Count(Last, works);
            }
            else if (npc.Reproduction?.LastBirthTick is { } birth && now - birth < 40 * day) Count(Confinement, works);
            else if (npc.Employer is not null) // o mesmo adulto empregado, com e sem velho para cuidar
            {
                var seen = _byAdult.GetValueOrDefault(npc.Id.Value);
                bool caring = world.HouseholdCare?.IsCaregiver(npc.Id.Value) == true;
                _byAdult[npc.Id.Value] = caring
                    ? (seen.CareN + 1, seen.CareWork + (works ? 1 : 0), seen.OtherN, seen.OtherWork)
                    : (seen.CareN, seen.CareWork, seen.OtherN + 1, seen.OtherWork + (works ? 1 : 0));
            }
        }
    }

    private void Count(int group, bool works)
    {
        _samples[group]++;
        if (works) _work[group]++;
    }

    public CareHours Result(ulong seed)
    {
        double Hours(int group) => PerDay(_work[group], _samples[group]);
        var carers = _byAdult.Values.Where(a => a.CareN > 0 && a.OtherN > 0).ToList();
        return new CareHours(seed, Hours(First), Hours(Last), Hours(Confinement),
            PerDay(carers.Sum(a => a.CareWork), carers.Sum(a => a.CareN)), PerDay(carers.Sum(a => a.OtherWork), carers.Sum(a => a.OtherN)),
            Hours(Adult), _retired, _takenIn);
    }

    private double PerDay(long work, long samples) => samples == 0 ? 0 : Math.Round(world.Calendar.HoursPerDay * (double)work / samples, 3);
}

/// <summary>#151 nas 20 seeds da corrida compartilhada. As horas medidas ficam em <c>tests/baselines/household-care-hours.json</c>.</summary>
[Trait("Category", "Century")]
public class HouseholdCareCenturyTests
{
    [Fact]
    public void Pregnancy_and_care_cost_hours_of_work_and_the_village_lives_on()
    {
        var runs = DefaultVillageCentury.Runs;
        string summary = string.Join("\n", runs.Select(r => JsonSerializer.Serialize(r.Care)));

        Assert.True(runs.All(r => r.Alive.Min() > 0), "vila extinta\n" + summary);
        Assert.True(runs.Count(r => r.Care.LastThird < r.Care.FirstThird) >= 18, "último terço não trabalha menos\n" + summary);
        Assert.True(runs.Average(r => r.Care.Confinement) < runs.Average(r => r.Care.LastThird), "resguardo\n" + summary);
        Assert.True(runs.Average(r => r.Care.Caring) < runs.Average(r => r.Care.SameCarersOtherDays), "quem cuida não perde trabalho\n" + summary);
        Assert.True(runs.Sum(r => r.Care.Retired) > 0, "ninguém largou o trabalho pesado\n" + summary);

        // horas por adulto e dia perto do medido: a regra não pode parar a vila
        var baseline = JsonSerializer.Deserialize<CareHours[]>(File.ReadAllText(RepoPath("tests", "baselines", "household-care-hours.json")))!;
        Assert.Equal(runs.Count, baseline.Length);
        double recorded = baseline.Average(b => b.Adult);
        Assert.InRange(runs.Average(r => r.Care.Adult), 0.9 * recorded, 1.1 * recorded);
    }

    private static string RepoPath(params string[] parts)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)?.FullName;
        return Path.Combine([dir ?? throw new InvalidOperationException("LivingWorld.sln não encontrado"), .. parts]);
    }
}
