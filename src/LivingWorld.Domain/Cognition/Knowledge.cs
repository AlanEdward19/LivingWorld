using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;

namespace LivingWorld.Domain.Cognition;

/// <summary>#145: o tipo do que a pessoa lembra ou crê. É o que o motor lê; o texto da memória é só apresentação. Valor novo entra no fim.</summary>
public enum KnowledgeKind : byte
{
    /// <summary>Sem tipo: a decisão não lê (a conversa cotidiana, o sumiço, o reencontro).</summary>
    None = 0,

    /// <summary>Perigo, com o lugar e, se sabe, quem o causou.</summary>
    Danger = 1,

    /// <summary>Falta de comida, com a estação quando se repetiu nela.</summary>
    Scarcity = 2,

    /// <summary>Traição, furto ou abandono por alguém: não é de confiança.</summary>
    Betrayal = 3,

    /// <summary>Ajuda recebida de alguém.</summary>
    Aid = 4,

    /// <summary>Sabe de um mercado com comida.</summary>
    FoodMarket = 5,

    /// <summary>Sabe de uma vaga de trabalho.</summary>
    JobOpening = 6,
}

/// <summary>#145: o que a decisão recebe de uma memória ou crença: tipo, pessoa, lugar, importância e quando. Não carrega texto de
/// propósito: sem texto aqui, a decisão não tem como voltar a procurar palavras.</summary>
public readonly record struct Knowledge(KnowledgeKind Kind, long Person = Knowledge.Nobody, CellCoord? Place = null, int Importance = 0, long Tick = 0)
{
    /// <summary>Sem pessoa (a pessoa 0 existe, AD-143).</summary>
    public const long Nobody = -1;
}

/// <summary>#145: crença pessoal nascida da fusão, por regra, de lembranças fracas e repetidas ("fulano não é de confiança", "falta comida
/// no inverno", "aquele lugar é perigoso"). <see cref="Season"/> é o quarto do ano (0–3; −1 = qualquer), <see cref="Strength"/> a força
/// (0–100) no <see cref="Tick"/> e <see cref="Evidence"/> quantas vezes aquilo foi vivido.</summary>
public readonly record struct PersonalBelief(
    KnowledgeKind Kind,
    long Person,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] CellCoord? Place,
    int Season,
    int Strength,
    int Evidence,
    long Tick);

/// <summary>#145: de onde sai o tipo. Só o motor decide: do fato da história, do acontecimento vivido ou da intenção validada da conversa.</summary>
public static class KnowledgeCatalog
{
    public static KnowledgeKind Of(WorldEventKind fact) => fact switch
    {
        WorldEventKind.Starvation => KnowledgeKind.Scarcity,
        WorldEventKind.Homicide or WorldEventKind.Assault or WorldEventKind.Kidnapped or WorldEventKind.SexualAssault => KnowledgeKind.Danger,
        WorldEventKind.TheftDiscovered or WorldEventKind.AffairDiscovered => KnowledgeKind.Betrayal,
        WorldEventKind.AidGiven => KnowledgeKind.Aid,
        _ => KnowledgeKind.None,
    };

    public static KnowledgeKind Of(LifeEventKind lived) => lived switch
    {
        LifeEventKind.Violence or LifeEventKind.SexualAssault or LifeEventKind.Kidnapped or LifeEventKind.KinMurdered
            or LifeEventKind.KinAssaulted or LifeEventKind.HouseFire or LifeEventKind.SawViolence => KnowledgeKind.Danger,
        LifeEventKind.Famine => KnowledgeKind.Scarcity,
        LifeEventKind.Betrayed or LifeEventKind.Robbed or LifeEventKind.Abandoned => KnowledgeKind.Betrayal,
        LifeEventKind.AidReceived => KnowledgeKind.Aid,
        _ => KnowledgeKind.None,
    };

    /// <summary>A intenção já validada de um turno de conversa. O aplicador ainda confere se a pessoa sabe mesmo de algo desse tipo: a LLM
    /// não cria perigo que ninguém viu.</summary>
    public static KnowledgeKind OfIntent(string intent) => intent == "warn" ? KnowledgeKind.Danger : KnowledgeKind.None;
}

/// <summary>#145: números do conhecimento por tipo (lugar de perigo e crença por fusão). Escolhas do modelo. O bloco ausente em
/// <see cref="PsycheRules.Knowledge"/> vale <see cref="Default"/>; <see cref="Disabled"/> não grava lugar, não funde e não evita.</summary>
public sealed record KnowledgeRules
{
    public bool Enabled { get; init; } = true;

    /// <summary>Até quantas células (Chebyshev) do lugar lembrado o perigo ainda pesa, caindo com a distância.</summary>
    public int DangerCells { get; init; } = 3;

    /// <summary>Fração do peso de um destino de folga que o perigo lembrado pleno (1,0) tira.</summary>
    public double DangerAvoidance { get; init; } = 0.9;

    /// <summary>Perigo (0–1) a partir do qual a pessoa não vai ali atrás de companhia.</summary>
    public double DangerRefuses { get; init; } = 0.3;

    /// <summary>Meia-vida (dias) do medo que um susto deixa de um lugar: um golpe de saliência 75 deixa de afastar em cerca de dois meses.</summary>
    public double PlaceFearHalfLifeDays { get; init; } = 45;

    /// <summary>Quantas vezes mais dura o medo do que se repetiu ou devastou.</summary>
    public double LastingFearFactor { get; init; } = 4;

    /// <summary>Meia-vida (horas) da vontade de sair de perto depois de uma ameaça ou traição.</summary>
    public double AlarmHalfLifeHours { get; init; } = 72;

    /// <summary>Alarme (0–1) abaixo do qual a pessoa já segue a vida.</summary>
    public double FleeFrom { get; init; } = 0.3;

    /// <summary>Força (0–100) abaixo da qual a lembrança é fraca o bastante para se fundir em crença quando a memória está cheia.</summary>
    public int WeakBelow { get; init; } = 40;

    /// <summary>Crenças pessoais guardadas; a mais fraca dá lugar à nova.</summary>
    public int BeliefCapacity { get; init; } = 4;

    /// <summary>Força somada à crença por vivência repetida.</summary>
    public int BeliefBoost { get; init; } = 10;

    /// <summary>A crença dura tantas vezes a meia-vida da lembrança de mesma força: o detalhe some, a lição fica.</summary>
    public double BeliefHalfLifeFactor { get; init; } = 3;

    /// <summary>Quanto a crença presa a uma estação pesa fora dela.</summary>
    public double OffSeasonWeight { get; init; } = 0.5;

    public static KnowledgeRules Default { get; } = new();

    public static KnowledgeRules Disabled { get; } = new() { Enabled = false };

    public string? Validate() =>
        DangerCells < 0 ? "Psyche.Knowledge.DangerCells: deve ser >= 0"
        : DangerAvoidance is < 0 or > 1 ? "Psyche.Knowledge.DangerAvoidance: deve estar em 0..1"
        : DangerRefuses is not (>= 0 and <= 1) ? "Psyche.Knowledge.DangerRefuses: deve estar em 0..1"
        : FleeFrom is not (>= 0 and <= 1) ? "Psyche.Knowledge.FleeFrom: deve estar em 0..1"
        : PlaceFearHalfLifeDays <= 0 || LastingFearFactor <= 0 || AlarmHalfLifeHours <= 0 ? "Psyche.Knowledge: meia-vida do medo deve ser > 0"
        : BeliefCapacity < 0 ? "Psyche.Knowledge.BeliefCapacity: deve ser >= 0"
        : BeliefHalfLifeFactor <= 0 ? "Psyche.Knowledge.BeliefHalfLifeFactor: deve ser > 0"
        : null;
}
