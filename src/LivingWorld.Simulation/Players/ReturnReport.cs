using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

/// <summary>Uma pessoa no relatório da volta: quem é e o laço dela com quem voltou ("cônjuge", "mãe", "filho", "amigo"...).</summary>
public sealed record ReturnPerson(long Id, string Name, string Tie);

/// <summary>#63 (AD-366): o que mudou enquanto o personagem próprio estava fora, do jeito que o jogador precisa ver ao voltar: quanto
/// tempo passou (o do mundo; o corpo dele não andou), se o deram por morto e quando, quem o chorou, quem casou de novo, o trabalho, e
/// quem já sabe que ele voltou e quem ainda o crê sumido ou morto. Só leitura: monta cópias, não muda o mundo.</summary>
public sealed record ReturnReport(
    long NpcId, string Name, long AwayMs, int DaysAway, int AgeYears, long? DeclaredDeadDaysAfter, string? DeclaredDeadBy, bool Employed,
    IReadOnlyList<ReturnPerson> Mourned, IReadOnlyList<ReturnPerson> Remarried, IReadOnlyList<ReturnPerson> Know,
    IReadOnlyList<ReturnPerson> StillUnaware)
{
    public static ReturnReport Of(WorldState world, Npc npc, long awayMs, long disappearedAtTick)
    {
        long id = npc.Id.Value;
        var mourned = new List<ReturnPerson>();
        var remarried = new List<ReturnPerson>();
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            if (other.Psyche?.Memories is not { } memories) continue;
            foreach (var m in memories)
            {
                if (m.Other != id || Mourning(m.Kind, other.Sex) is not { } tie) continue;
                mourned.Add(new ReturnPerson(other.Id.Value, other.Name, tie));
                if (m.Kind == LifeEventKind.SpouseDied && other.Spouse is { } now && now != npc.Id && world.FindNpc(now) is { } partner)
                    remarried.Add(new ReturnPerson(other.Id.Value, other.Name, partner.Name));
                break;
            }
        }

        var unaware = ReturnNews.StillUnaware(world, npc.Id).Select(u => u.Id).ToHashSet();
        var know = new List<ReturnPerson>();
        var still = new List<ReturnPerson>();
        foreach (var (otherId, _) in Disappearance.CloseBonds(world, npc, world.Players))
            if (world.FindNpc(otherId) is { } other)
                (unaware.Contains(otherId.Value) ? still : know).Add(new ReturnPerson(otherId.Value, other.Name, TieOf(world, npc, other)));

        int hoursPerDay = world.Calendar.HoursPerDay;
        long? declared = npc.PresumedDeadAtTick is { } at ? (at - disappearedAtTick) / hoursPerDay : null;
        // quem o deu por morto: a comunidade da cidade dele, pela lei declarada no cenário (AbandonmentPolicy.DeclareDead), não um juiz inventado
        string? declaredBy = declared is null ? null : world.FindCity(npc.City) is { } city ? $"a comunidade de {city.Name}" : "a comunidade";
        return new ReturnReport(id, npc.Name, awayMs, (int)(awayMs / WorldMillis.PerHour / hoursPerDay), npc.AgeYears(world.CurrentDate),
            declared, declaredBy, npc.Employer is not null, mourned, remarried, know, still);
    }

    /// <summary>O laço de quem chorou, pela forma do luto (o pai chora o filho: "pai"/"mãe"). #593: no sexo de quem chorou (<paramref name="sex"/>), pelas duas formas escritas.</summary>
    private static string? Mourning(LifeEventKind kind, Sex sex) => kind switch
    {
        LifeEventKind.SpouseDied => "cônjuge",
        LifeEventKind.ChildDied => Gendered.Pick("pai", "mãe", sex),
        LifeEventKind.ParentDied => Gendered.Pick("filho", "filha", sex),
        LifeEventKind.SiblingDied => Gendered.Pick("irmão", "irmã", sex),
        LifeEventKind.FriendDied => Gendered.Pick("amigo", "amiga", sex),
        _ => null,
    };

    /// <summary>O laço de <paramref name="other"/> com quem voltou; #593: no sexo dele ou dela.</summary>
    private static string TieOf(WorldState world, Npc npc, Npc other)
    {
        if (npc.Spouse == other.Id || other.Spouse == npc.Id) return "cônjuge";
        if (npc.MotherId == other.Id || npc.FatherId == other.Id) return Gendered.Pick("pai", "mãe", other.Sex);
        if (other.MotherId == npc.Id || other.FatherId == npc.Id) return Gendered.Pick("filho", "filha", other.Sex);
        if (npc.Household is { } home && other.Household == home) return "da casa";
        return Gendered.Pick("amigo", "amiga", other.Sex);
    }
}
