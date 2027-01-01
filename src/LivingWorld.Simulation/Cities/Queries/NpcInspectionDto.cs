using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Queries;

public enum NpcInspectionLod
{
    Materialized = 0,
    Archived = 1,
    // membro do pool agregado com NpcId reservado (City.PoolNpcIds) mas ainda não
    // materializado — sem atributos reais pra devolver (não existem até sortear), o DTO só
    // carrega id/cidade de verdade; o resto vem com valor placeholder (mesmo espírito de
    // FromNpcSummary pra Archived). Cliente usa este Lod pra oferecer "Materializar" em vez de
    // mostrar um erro genérico de "não encontrado".
    Pooled = 2,
}

public sealed record NpcActionTargetDto(string Kind, string Id);

public sealed record NpcRestStatusDto(
    RestPlaceKind Kind,
    double Quality,
    CellCoord Location,
    long RemainingHours,
    bool Blocked);

public sealed record NpcFoodStatusDto(
    int ResourceId,
    PreparationState Preparation,
    long RemainingHours,
    bool Blocked);

/// <summary>Retrato somente-leitura de um NPC vivo para inspeção —
/// identidade, família, profissão, atributos e rotina. "Memórias" é sempre lista vazia: sistema
/// de memória individual ainda não existe (design.md Tech Decisions); o campo
/// existe como contrato futuro-compatível, sem inventar dado que o motor ainda não produz.</summary>
public sealed record NpcInspectionDto(
    NpcId Id,
    string Name,
    Sex Sex,
    int AgeYears,
    CultureId Culture,
    CityId City,
    HouseholdId? Household,
    NpcId? MotherId,
    NpcId? FatherId,
    NpcId? Spouse,
    ProfessionType Profession,
    WorkplaceId? Employer,
    int Health,
    int Hunger,
    int Thirst,
    int Sleep,
    int Social,
    Personality Personality,
    SkillSet Skills,
    CellCoord CurrentLocation,
    ActionType? CurrentAction,
    long ActionStartedAtTick,
    NpcActionTargetDto? ActionTarget,
    NpcInspectionLod Lod,
    IReadOnlyList<string> Beliefs,
    IReadOnlyList<string> Memories,
    IReadOnlyList<string> PowerIds,
    // Bug "seguir NPC entre escopos"): mesmo critério geométrico de
    // GlobalProjector/LivingScopeProjector (NpcScopeResolver), agora também aqui — cliente usa
    // pra saber que o NPC seguido cruzou de cidade pro mundo (ou vice-versa) e trocar de tela.
    NpcScope CurrentScope,
    // Rastro de decisão do side-store — leitura pura,
    // lista vazia explícita quando não há entradas; nunca recalculado aqui.
    IReadOnlyList<TraceEntry> CognitionTrace,
    NpcRestStatusDto? Rest = null,
    NpcFoodStatusDto? Food = null,
    // #46 fatia 2: genes de aparência; nulo (omitido) em mundo sem AppearanceRules
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Appearance? Appearance = null,
    // AD-170 (ADR-0047 etapa 2), só acréscimo: filhos vivos, o prédio onde a casa mora e o emprego legível (o `employer` segue id)
    IReadOnlyList<NpcId>? ChildIds = null,
    BuildingId? HouseholdBuildingId = null,
    NpcEmploymentDto? Employment = null,
    // #222, só acréscimo: o dinheiro da pessoa (a carteira) e o que ela leva agora (recurso e quantidade); omitidos no morador
    // anônimo do pool, que não tem esse estado
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? Money = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] NpcCarryDto? Carrying = null,
    // #255, só acréscimo: as necessidades do catálogo do cenário (higiene, diversão, bexiga...) como a pessoa as sente agora e a dica da mais urgente
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LivingWorld.Simulation.Objects.NeedReading>? CatalogNeeds = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Objects.NeedHint? NeedHint = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? NeedRates = null,
    // #259, só acréscimo: o último fato social (texto do catálogo, quando, com quem, ganho de afeto) e se o corpo está numa interação agora
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Objects.SocialEvent? SocialNote = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool SocialBusy = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Players.CustodyView? Custody = null,
    // #208, só acréscimo: o ritual sobre este corpo, ou o que ele pediu para alguém: quem vem, o que começou e como (e por que) acabou
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Players.RiteNote? RiteNote = null,
    // #262, só acréscimo: o humor (nota, emoção dominante, momentos com causa e tempo, aspiração, desejos); omitido sem catálogo de humor
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Objects.MoodView? Mood = null,
    // #263, só acréscimo: o emprego (cargo, salário, horário, próximo turno, desempenho), as contas abertas da casa, os avisos e as vagas achadas; omitido sem carreira no mundo
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Careers.CareerView? Career = null,
    // #265, só acréscimo: o móvel nas mãos, as entregas que chegaram e as a caminho; omitido sem nada disso
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Objects.HomeFreightSheet? Home = null,
    // #271, só acréscimo: o que o motor diz que a pessoa faz ou vai fazer agora (o uso do catálogo, a conversa, o "ir até"), para o balão sobre a cabeça; omitido sem tarefa
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Thought = null,
    // #320/#321/#316, só acréscimo: o corpo na ficha — os sintomas sentidos agora, a doença em curso (depois do sintoma, com contágio e atestado) e a roupa vestida; omitidos sem nada disso
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LivingWorld.Simulation.Objects.SymptomReading>? Symptoms = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] NpcIllnessDto? Illness = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Objects.OutfitView? Outfit = null,
    // #316, só acréscimo: o varal da casa (as peças dos moradores que ainda secam e a hora de cada uma secar); omitido sem nada secando
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LivingWorld.Simulation.Objects.DryingView>? Clothesline = null,
    // #456 (AD-341), só acréscimo: o que a pessoa leva de verdade (o recipiente ou as mãos, a capacidade e o uso, cada conteúdo);
    // omitido em quem não tem esse estado (pool, arquivado) e no mundo sem o livro das invenções quando nada vai nas mãos
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] NpcPackDto? Pack = null,
    // #449 (AD-348), só acréscimo: o ofício que a pessoa deixou e desde quando tem o atual; omitido em quem nunca trocou de ofício
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] NpcTradeHistoryDto? TradeHistory = null,
    // #305, só acréscimo: a fé da pessoa (a faixa, o nível de 0 a 100) e os dons que ela oferece a quem está doente; omitido no mundo sem o bloco Faith
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Objects.FaithView? Faith = null,
    // #534, só acréscimo: o nome do ofício no gênero da pessoa ("Lavradora"), pelos nomes do período; a API o põe, omitido sem nome
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ProfessionName = null);

/// <summary>#449 (AD-348): a troca de ofício guardada pelo motor (<see cref="Npc.PreviousProfession"/>): o ofício de antes, o tick da
/// troca e a data (ano a partir de 0, mês e dia a partir de 1, como o relógio do cliente). <see cref="Summary"/> é o texto pronto
/// ("ex-artesã, lavradora desde ..."), com os nomes do período e o gênero da pessoa (a API preenche).</summary>
public sealed record NpcTradeHistoryDto(int PreviousProfessionId, long SinceTick, long Year, int Month, int Day,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Summary = null)
{
    /// <summary>A troca guardada da pessoa; nula em quem nunca trocou de ofício adulto.</summary>
    public static NpcTradeHistoryDto? Of(WorldState world, Npc npc)
    {
        if (npc.PreviousProfession is not { } previous || npc.ProfessionSinceTick is not { } since) return null;
        var date = WorldDate.FromHours(world.CurrentDate.Calendar, since);
        return new NpcTradeHistoryDto(previous.Id, since, date.Year, date.Month + 1, date.Day + 1);
    }
}

/// <summary>#456 (AD-341): o que a pessoa leva. <see cref="Container"/> é "hands" (mãos nuas), "carrier" (o recipiente que levou
/// de casa; <see cref="Worn"/> se vai preso ao corpo), "jar" (o cântaro simples da casa, com a água da fonte) ou "hauler" (o veículo que puxa); o item e o design só fora das mãos.
/// Capacidade e uso em gramas e mililitros (0 = sem medida, o cliente esconde a barra). Leitura pura do motor.</summary>
public sealed record NpcPackDto(
    string Container, bool Worn, long CapacityG, long LoadG, long VolumeMl, long FilledMl, IReadOnlyList<NpcPackItemDto> Contents,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? ItemId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? DesignId = null);

/// <summary>#456: um conteúdo do que a pessoa leva: o recurso, a quantidade, o peso e o volume (pela unidade do dado), se escorre e
/// se vai nas mãos (a carga da obra ou do frete) em vez do recipiente; <see cref="Name"/> pelo catálogo do período (a API preenche);
/// <see cref="Kind"/> (#1452): o papel que o recurso tem nas regras do mundo ("food", "drink", "fuel"…), para o desenho; ausente sem papel.</summary>
public sealed record NpcPackItemDto(int ResourceId, long Quantity, long Grams, long Ml, bool Liquid, bool InHands,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Kind = null);

/// <summary>#321 na ficha: a doença (id e nome do perfil do dado), desde quando a pessoa a sente, se ainda contagia, se já foi ao posto e até quando vale o atestado (nulo sem atestado).</summary>
public sealed record NpcIllnessDto(string Profile, string Name, long OnsetMs, bool Contagious, bool SawDoctor, long? SickNoteUntilMs);

/// <summary>#222: o que a pessoa leva nas mãos ou no recipiente agora: o recurso (nome pelo catálogo do período) e a quantidade.</summary>
public sealed record NpcCarryDto(int ResourceId, long Quantity);

/// <summary>Emprego legível (AD-170): a oficina, o tipo de local, o prédio e o dono; <see cref="Name"/> é o nome do tipo de local no
/// período (preenchido pela API; nulo sem período).</summary>
public sealed record NpcEmploymentDto(WorkplaceId Id, int LocationTypeId, BuildingId? BuildingId, NpcId? OwnerId, string? Name = null);
