using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Unit.Population;

/// <summary>#144: os vínculos dos adultos vivos no fim de uma corrida, e quantos ligam gente que nunca dividiu casa nem oficina (olhado mês
/// a mês; quem dividiu por menos de um mês pode escapar). Só observa.</summary>
public sealed class TieWatch
{
    /// <param name="PerAdult">Vínculos por adulto, em centésimos.</param>
    /// <param name="OutsidePerThousand">A parte deles entre quem nunca dividiu casa nem oficina, por mil.</param>
    public sealed record Ties(int PerAdult, int OutsidePerThousand);

    private readonly HashSet<(long, long)> _together = [];

    public Ties? Final { get; private set; }

    public void AfterMonth(WorldState world)
    {
        var alive = world.Npcs.Where(n => n.IsAlive).ToList();
        foreach (var group in alive.Where(n => n.Household is not null).GroupBy(n => n.Household!.Value.Value)) Join(group);
        foreach (var group in alive.Where(n => n.Employer is not null).GroupBy(n => n.Employer!.Value.Value)) Join(group);
    }

    private void Join(IEnumerable<Npc> group)
    {
        var ids = group.Select(n => n.Id.Value).ToList();
        foreach (long a in ids)
            foreach (long b in ids)
                if (a != b) _together.Add((a, b));
    }

    public void Close(WorldState world)
    {
        int adults = 0, ties = 0, outside = 0;
        foreach (var npc in world.Npcs)
        {
            if (!npc.IsAlive || npc.AgeYears(world.CurrentDate) < 18) continue;
            adults++;
            foreach (long other in TiesOf(world, npc))
            {
                ties++;
                if (!_together.Contains((npc.Id.Value, other))) outside++;
            }
        }
        Final = new Ties(adults == 0 ? 0 : ties * 100 / adults, ties == 0 ? 0 : outside * 1000 / ties);
    }

    /// <summary>Os vivos com quem a pessoa tem vínculo (o registro que o motor guarda até esfriar e ser esquecido).</summary>
    public static IEnumerable<long> TiesOf(WorldState world, Npc npc)
    {
        var targets = world.RelationshipTargetsOf(npc.Id);
        for (int i = 0; i < targets.Count; i++)
            if (world.FindNpc(targets[i]) is { IsAlive: true }) yield return targets[i].Value;
    }
}
