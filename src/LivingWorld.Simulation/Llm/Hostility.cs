using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Llm;

/// <summary>#1295: por que uma pessoa não quer conversa com outra. Só com motivo que o mundo guardou: a mágoa do livro de crimes, a lembrança de um
/// mal sofrido, o medo de um poder visto, a ofensa recente. Confiança baixa não é motivo: quem mal se conhece conversa. Só leitura, sem sorteio.</summary>
public static class Hostility
{
    /// <summary>O motivo, na frase que a tela mostra; nulo se não há.</summary>
    public static string? Against(WorldState world, Npc npc, Npc other, LlmRules rules)
    {
        if (npc.Id == other.Id) return null;
        long now = world.CurrentDate.TotalHours;
        if (world.CrimeOn && world.Crime!.GrudgeOf(npc.Id.Value, other.Id.Value) is { } grudge
            && Violence.Intensity(world.CrimeRules!.Violence, grudge, now, world.Calendar.HoursPerDay) >= rules.HostileGrudge)
            return OfGrudge(grudge.Motive);
        return OfMemory(world, npc, other.Id.Value, rules, now) ?? OfOffense(world, npc, other, rules);
    }

    private static string OfGrudge(string motive) => motive switch
    {
        "agressao" => "não esquece a agressão que sofreu de você",
        "vinganca" => "você fez mal a alguém da família",
        "denuncia" => "guarda mágoa da sua denúncia",
        "divida" => "você não pagou o que deve",
        "traicao" => "você traiu a confiança que havia",
        "furto" => "você furtou o que não era seu",
        "ciume" => "tem ciúme de você",
        "dano" => "você estragou o que não era seu",
        "heranca" => "guarda mágoa pela herança",
        "medo_de_poder" => "tem medo do seu poder",
        "violencia_sexual" or "sequestro" => "tem medo de você",
        _ => "guarda mágoa de você",
    };

    /// <summary>A lembrança mais forte de um mal vindo desta pessoa. Ter visto um poder só afasta quem ainda está com medo.</summary>
    private static string? OfMemory(WorldState world, Npc npc, long other, LlmRules rules, long now)
    {
        var psyche = world.NeedsRules.Psyche;
        if (!psyche.Enabled || npc.Psyche is not { Memories.Count: > 0 } mind) return null;
        string? why = null;
        double strongest = rules.HostileGrudge;
        foreach (var memory in mind.Memories)
        {
            if (memory.Other != other || OfEvent(memory.Kind) is not { } text) continue;
            double strength = PsycheMechanic.StrengthOf(psyche, memory, now, world.Calendar.HoursPerDay);
            if (strength < strongest || (why is not null && strength == strongest)) continue;
            if (memory.Kind == LifeEventKind.SawPower && PsycheMechanic.EmotionOf(world, npc, Emotion.Fear, now) * 100 < rules.HostileGrudge) continue;
            (why, strongest) = (text, strength);
        }
        return why;
    }

    private static string? OfEvent(LifeEventKind kind) => kind switch
    {
        LifeEventKind.Violence => "não esquece a agressão que sofreu de você",
        LifeEventKind.Betrayed => "você traiu a confiança que havia",
        LifeEventKind.Robbed => "você furtou o que não era seu",
        LifeEventKind.Abandoned => "não esquece que você foi embora",
        LifeEventKind.SexualAssault or LifeEventKind.Kidnapped => "tem medo de você",
        LifeEventKind.KinMurdered or LifeEventKind.KinAssaulted => "você fez mal a alguém da família",
        LifeEventKind.SawViolence => "viu você fazer mal a alguém", // #1460
        LifeEventKind.SawPower => "tem medo do seu poder",
        _ => null,
    };

    /// <summary>A última interação social do par, se foi a outra pessoa quem a fez, há pouco, e o catálogo diz que ela magoa.</summary>
    private static string? OfOffense(WorldState world, Npc npc, Npc other, LlmRules rules)
    {
        if (!world.Relationships.TryGetValue(new RelationshipKey(npc.Id, other.Id), out var bond) || bond is not { LastSocial: { } id, LastSocialActor: false }
            || world.CurrentDate.TotalMilliseconds - bond.LastSocialMs > rules.OffenseHours * WorldMillis.PerHour
            || SocialInteractions.CatalogOf(world)?.Find(id) is not { } def) return null;
        var felt = (bond.LastSocialAccepted ? def.Effects : def.OnRefuse ?? def.Effects).Target;
        return felt.Affection + felt.Trust <= -rules.OffenseFrom ? "ainda sente a sua ofensa" : null;
    }
}
