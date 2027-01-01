using LivingWorld.Domain.History;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Players;

/// <summary>#908: um perigo de vida do corpo conduzido, agora: <c>thirst</c>, <c>hunger</c> ou <c>cold</c>, com a frase que o cliente mostra.</summary>
public sealed record BodyDangerView(string Id, string Text,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Early = false);

/// <summary>#908: a morte do corpo que o jogador conduzia: quem, por quê (o id da causa e a frase, "morreu de sede") e quando.</summary>
public sealed record BodyLossView(long NpcId, string Cause, string Text, long AtMs);

/// <summary>#908: o que ameaça e o que matou o corpo do jogador, lidos do estado do motor (só leitura, só quando o cliente pergunta).</summary>
public static class BodyPeril
{
    /// <summary>Os perigos de agora, a linha da sede e da fome é a que já acorda quem dorme acelerado (<c>TimeRules.CriticalNeedDeficit</c>); o frio é a noite ao
    /// relento que pode matar (<see cref="WeatherSystem"/>). O que o catálogo de necessidades já avisa não se repete. Nulo sem perigo.</summary>
    public static IReadOnlyList<BodyDangerView>? Of(WorldState world, Npc npc)
    {
        long now = world.CurrentDate.TotalHours;
        int line = world.Players.Time.CriticalNeedDeficit;
        List<BodyDangerView>? list = null;
        if (100 - npc.ThirstAt(now) >= line && !CatalogWarns(world, npc, "thirst"))
            (list ??= []).Add(new("thirst", "Perigo: você está morrendo de sede. Beba água já."));
        if (100 - npc.HungerAt(now) >= line && !CatalogWarns(world, npc, "hunger"))
            (list ??= []).Add(new("hunger", "Perigo: você está morrendo de fome. Coma já."));
        if (WeatherSystem.RoughNightC(world, npc) is < 0)
            (list ??= []).Add(new("cold", "Perigo de frio: a noite está abaixo de zero e você não tem casa. Dormir ao relento assim pode matar."));
        if (npc.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Sleep && LivingWorld.Simulation.Fire.Fires.Burning(world)) // #1338: o corpo não foge sozinho sem o jogador deixar
            if (LivingWorld.Simulation.Fire.Fires.Threatens(world, npc))
                (list ??= []).Add(new("fire", LivingWorld.Simulation.Fire.FireCrew.Locked(world, npc) ? "Perigo: há fogo onde você está e a porta está trancada. Só alguém de fora pode abrir."
                    : "Perigo: há fogo onde você está. Saia já."));
            else if (LivingWorld.Simulation.Fire.Fires.IsNear(world, npc)) (list ??= []).Add(new("fire", "Há fogo perto de você. Afaste-se ou ajude a apagar.", true));
        if (CareWatch.OfSun(world, world.CurrentDate.TotalMilliseconds) is > CareLevel.None and var sun) // #739: mata também dentro de casa
            (list ??= []).Add(sun == CareLevel.Early ? new("radiation", "O céu ainda se refaz da estrela que explodiu perto. O sol faz mal, com um risco pequeno de vida.", true) : new("radiation", "Perigo: uma estrela que explodiu perto tirou a proteção do céu. O sol pode matar, até de quem fica em casa, enquanto o céu não se refizer."));
        if (Extraordinary.Realtime.PowerSickness.Feels(world, npc) is { } sick) (list ??= []).Add(new("sick", sick)); // #1323
        foreach (var (id, level) in CareWatch.Of(world, npc)) // #1187: o corpo que espera a ordem é avisado antes do perigo
            if (Heads(id, level == CareLevel.Early) is { } text && !CatalogWarns(world, npc, id) && list?.Any(d => d.Id == id) != true) (list ??= []).Add(new(id, text, level == CareLevel.Early));
        return list;
    }

    private static string? Heads(string id, bool early) => (id, early) switch
    {
        ("thirst", true) => "Você está com sede. Beba água logo.",
        ("hunger", true) => "Você está com fome. Coma logo.",
        ("sleep", true) => "Você está com sono. Procure uma cama.",
        ("cold", true) => "A noite vai esfriar e você não tem casa. Procure um teto ou um agasalho.",
        ("sleep", false) => "Perigo: o seu corpo está no limite do sono. Durma já.",
        _ => null,
    };

    private static bool CatalogWarns(WorldState world, Npc npc, string need) =>
        npc.ExtraNeeds is not null && world.Careers is not null && CriticalNeeds.RulesOf(world) is { } rules && rules.Below.ContainsKey(need);

    /// <summary>A morte do último corpo de <paramref name="playerId"/>; nulo se ele conduz alguém vivo ou não perdeu ninguém.</summary>
    public static BodyLossView? LossOf(WorldState world, string playerId)
    {
        Npc? lost = null;
        foreach (var npc in world.Npcs)
        {
            if (npc.ControllerId != playerId || npc.Emigrated) continue;
            if (npc.DeathDate is not { } died) return null; // conduz alguém (ou o personagem dele está fora do mundo)
            if (lost is null || died > lost.DeathDate!.Value) lost = npc;
        }
        if (lost is null) return null;
        var (cause, text) = CauseOf(world, lost);
        return new BodyLossView(lost.Id.Value, cause, text, lost.DeathDate!.Value.TotalMilliseconds);
    }

    /// <summary>A causa pelo fato da morte; no mundo cuja história não guarda essa morte (limiar alto), pelo que o corpo tinha: a sede ou a fome no zero.</summary>
    internal static (string Id, string Text) CauseOf(WorldState world, Npc dead)
    {
        long tick = dead.DeathDate!.Value.TotalHours;
        foreach (var id in world.HistoryIndex.ByEntity(dead.Id).Reverse()) // só os dele: a lista do mundo não está na ordem do tempo (#827, o fato do ano)
            if (world.FindFact(id) is { } fact && fact.Tick >= tick && Told(dead, fact.Kind, fact.Payload) is { } told) return told;
        if (dead.Combat?.Thrown is { By: null } moved) return Told(dead, WorldEventKind.Death, "|" + Impacts.DeathOf(moved))!.Value; // #1361: morreu com o corpo ainda levado pela queda
        if (dead.ThirstNeed.ValueAt(tick) <= 0) return Told(dead, WorldEventKind.Dehydration, "")!.Value;
        if (dead.HungerZeroSinceTick is not null) return Told(dead, WorldEventKind.Starvation, "")!.Value;
        return ("unknown", "morreu");
    }

    private static (string Id, string Text)? Told(Npc dead, WorldEventKind kind, string payload)
    {
        string Gender(string him, string her) => Gendered.Pick(him, her, dead.Sex);
        string id = kind.ToString();
        return kind switch
        {
            WorldEventKind.Dehydration => (id, "morreu de sede"),
            WorldEventKind.Starvation => (id, "morreu de fome"),
            WorldEventKind.Exhaustion => (id, "morreu de exaustão"),
            WorldEventKind.Disease => (id, "morreu de doença"),
            WorldEventKind.MaternalDeath => (id, "morreu no parto"),
            WorldEventKind.Accident when payload.EndsWith("|fogo", StringComparison.Ordinal) => ("fogo", "morreu no incêndio"),
            WorldEventKind.Accident => (id, "morreu em um acidente"),
            WorldEventKind.OldAge => (id, "morreu de velhice"),
            WorldEventKind.Homicide when payload.EndsWith("|fogo", StringComparison.Ordinal) => (id, "morreu num incêndio que alguém pôs"),
            WorldEventKind.Homicide => (id, Gender("foi morto por alguém", "foi morta por alguém")),
            WorldEventKind.Executed => (id, Gender("foi executado", "foi executada")),
            WorldEventKind.PresumedDead => (id, Gender("foi dado como morto", "foi dada como morta")),
            WorldEventKind.Death when payload.IndexOf('|') is var bar && bar >= 0 => (payload[(bar + 1)..], Named(payload[(bar + 1)..])),
            WorldEventKind.Death => ("unknown", "morreu"),
            _ => null,
        };
    }

    /// <summary>O nome que a morte leva no payload (AD-164, AD-180, #688) em português corrente; nome que ninguém traduziu fica só "morreu".</summary>
    private static string Named(string label) => label switch
    {
        "frio" => "morreu de frio",
        "calor" => "morreu de calor",
        "combate" => "morreu em combate",
        "fraqueza" => "morreu do que o enfraquecia",
        Extraordinary.Realtime.PowerToll.UseCause => "morreu por usar o próprio poder",
        Extraordinary.Realtime.PowerToll.WearCause => "morreu do desgaste do poder que portava",
        Extraordinary.Realtime.PowerSickness.DeathCause => "morreu de uma doença que foi piorando",
        "impacto" => "morreu no impacto",
        "radiacao" => "morreu da radiação que veio do céu",
        "queda" => "morreu de uma queda",
        HighSpeed.Crash => "morreu de uma batida",
        "fim-do-mundo" => "morreu no fim do mundo",
        "debilidade" => "morreu de debilidade",
        "convulsoes" => "morreu de convulsões",
        "denticao" => "morreu na dentição",
        "lombrigas" => "morreu de lombrigas",
        "hidropisia" => "morreu de hidropisia",
        "apoplexia" => "morreu de apoplexia",
        _ => "morreu",
    };
}
