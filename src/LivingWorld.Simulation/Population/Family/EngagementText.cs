using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>#1186: o noivo espera por este corpo, ou desistiu dele: quem é, até onde foi (<see cref="EngagementStage"/>) e a frase da tela.</summary>
public sealed record EngagementNoticeView(long NpcId, string Name, string Stage, string Text);

/// <summary>A espera de um noivo em palavras (#1186): o que ele diz na conversa, o que o jogador vê chegar e o que fica no registro. Só leitura.</summary>
public static class EngagementText
{
    /// <summary>Dias em que o fim do noivado ainda é notícia na tela de quem foi deixado.</summary>
    private const int NewsDays = 7;

    /// <summary>O que a pessoa diz da espera a quem está falando com ela; nulo se não esperou ninguém ou ainda não reclamou.</summary>
    public static string? Said(WorldState world, Npc npc, long? speakerBody)
    {
        if (npc.Engagement is not { } wait || (!wait.Over && npc.CourtingWith?.Value != wait.With)) return null;
        string time = Span(world, wait.WaitedDays);
        if (speakerBody == wait.With)
            return wait.Stage switch
            {
                EngagementStage.Asked => $"Quando é que vamos nos casar? Já espero há {time}.",
                EngagementStage.Pressed => $"Você prometeu casar comigo, e já se foram {time}. Preciso que decida.",
                EngagementStage.Hurt => $"Esperei {time} por você, e você nem fala do casamento. Isso me magoou.",
                EngagementStage.Ultimatum => "Não espero mais. Ou nos casamos agora, ou está tudo acabado.",
                EngagementStage.GaveUp => $"Esperei {time} por você e desisti do casamento: {Reason(wait.Motive)}.",
                EngagementStage.WasLeft => "O nosso noivado acabou. Foi você quem desistiu.",
                _ => null,
            };
        string whom = NameOf(world, wait.With);
        return wait.Stage switch
        {
            EngagementStage.Asked or EngagementStage.Pressed => $"Espero o casamento com {whom} há {time}.",
            EngagementStage.Hurt or EngagementStage.Ultimatum => $"Espero o casamento com {whom} há {time}, e já não sei se vale a pena.",
            EngagementStage.GaveUp => $"Desisti de me casar com {whom} depois de {time}: {Reason(wait.Motive)}.",
            EngagementStage.WasLeft => $"{whom} desistiu de se casar comigo.",
            _ => null,
        };
    }

    /// <summary>O que o jogador vê chegar: o degrau em que está quem espera por este corpo, ou o fim, por uns dias.</summary>
    public static EngagementNoticeView? NoticeOf(WorldState world, Npc body)
    {
        if (body.CourtingWith is { } betrothed)
        {
            if (world.FindNpc(betrothed) is not { IsAlive: true, ControllerId: null, Engagement: { } wait } other || wait.With != body.Id.Value) return null;
            string? text = wait.Stage switch
            {
                EngagementStage.Asked => $"{other.Name} pergunta quando vocês se casam",
                EngagementStage.Pressed => $"{other.Name} cobra o casamento: já espera há {Span(world, wait.WaitedDays)}",
                EngagementStage.Hurt => $"{other.Name} se magoou com a sua demora em casar",
                EngagementStage.Ultimatum => $"Ultimato de {other.Name}: ou vocês se casam logo, ou o noivado acaba",
                _ => null,
            };
            return text is null ? null : new EngagementNoticeView(other.Id.Value, other.Name, wait.Stage.ToString(), text);
        }
        if (body.Engagement is not { Stage: EngagementStage.WasLeft } end
            || world.CurrentDate.TotalHours - end.StageTick > (long)NewsDays * world.Calendar.HoursPerDay) return null;
        string name = NameOf(world, end.With);
        return new EngagementNoticeView(end.With, name, end.Stage.ToString(), end.Motive is null ? $"{name} não quis casar com você" : $"{name} desistiu do casamento: {Reason(end.Motive)}");
    }

    /// <summary>O fato no registro; nulo para o que não é da espera.</summary>
    public static string? OfEvent(WorldEventKind kind, string payload)
    {
        var f = payload.Split('|');
        if (kind == WorldEventKind.CourtshipRejected)
            return f is [nameof(CourtshipRejectionReason.SemResposta), _, _, var why] && Enum.TryParse(why, out EngagementMotive end)
                ? $"Um noivado acabou porque quem esperava desistiu: {Reason(end)}" : null;
        if (kind != WorldEventKind.EngagementStrained || f.Length < 4 || !Enum.TryParse(f[2], out EngagementStage stage)) return null;
        return stage switch
        {
            EngagementStage.Asked => "Quem espera o casamento perguntou quando seria",
            EngagementStage.Pressed => "Quem espera o casamento cobrou a promessa",
            EngagementStage.Hurt => "Quem espera o casamento se magoou com a demora",
            EngagementStage.Ultimatum => "Quem espera o casamento deu um ultimato",
            EngagementStage.GaveUp when f.Length > 4 && Enum.TryParse(f[4], out EngagementMotive motive)
                => $"Quem esperava o casamento desistiu: {Reason(motive)}",
            _ => null,
        };
    }

    public static string Reason(EngagementMotive? motive) => motive switch
    {
        EngagementMotive.PoucoAfeto => "o amor não era tanto",
        EngagementMotive.Temperamento => "nunca foi de esperar",
        EngagementMotive.Ambicao => "queria mais da vida do que esperar",
        EngagementMotive.Idade => "a idade não deixa esperar mais",
        EngagementMotive.Gravidez => "há uma criança a caminho",
        EngagementMotive.Aperto => "a casa passa aperto",
        EngagementMotive.Familia => "a família pressionou",
        EngagementMotive.Magoa => "a mágoa ficou grande demais",
        _ => "cansou de esperar",
    };

    private static string Span(WorldState world, int days)
    {
        int month = world.Calendar.DaysPerMonth, year = month * world.Calendar.MonthsPerYear;
        return days >= year ? Count(days / year, "ano", "anos") : days >= month ? Count(days / month, "mês", "meses")
            : days >= 7 ? Count(days / 7, "semana", "semanas") : Count(Math.Max(1, days), "dia", "dias");
    }

    private static string Count(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";

    private static string NameOf(WorldState world, long id) =>
        world.FindNpc(new NpcId(id))?.Name ?? world.ColdArchive.Lookup(id)?.Name ?? "alguém";
}
