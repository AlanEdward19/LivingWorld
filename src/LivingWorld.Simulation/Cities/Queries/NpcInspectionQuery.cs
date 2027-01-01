using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Queries;
using LivingWorld.Simulation.Population.Archive;

namespace LivingWorld.Simulation.Cities.Queries;

// SPEC_DEVIATION: design.md pede este tipo em src/LivingWorld.Domain/Cities/ — mesmo
// SPEC_DEVIATION já registrado em CityPopulationQuery.cs: LivingWorld.Domain não referencia
// LivingWorld.Simulation, e WorldState só existe em Simulation. Vive aqui.

/// <summary>Único ponto de consulta de inspeção de NPC. <see
/// cref="Inspect"/> é leitura pura — nunca materializa, nunca
/// muta hash/pool/tick/eventos; falha para um id ainda anônimo no pool agregado (não existe DTO
/// individual pra devolver — só a coleta de <see cref="AggregatePopulationPool"/>, sem identidade
/// própria até materializar). <see cref="MaterializeAndInspect"/> é o comando explícito e
/// nomeado que resolve isso, separado do GET.</summary>
public static class NpcInspectionQuery
{
    /// <summary>Leitura pura: idempotente, chamável quantas vezes quiser sem efeito
    /// colateral — mesmo NPC vivo/arquivado devolve sempre o mesmo DTO.</summary>
    public static Result<NpcInspectionDto> Inspect(WorldState world, NpcId id)
    {
        var npc = world.FindNpc(id);
        if (npc is not null && npc.IsAlive)
            return Result<NpcInspectionDto>.Ok(FromLiveNpc(world, npc));

        if (world.ColdArchive.Lookup(id.Value) is { } summary)
            return Result<NpcInspectionDto>.Ok(FromNpcSummary(world, summary));

        // id reservado num AggregatePopulationPool (City.PoolNpcIds) — leitura pura, nunca
        // materializa (isso é MaterializeAndInspect); antes disso existir, qualquer id de pool
        // clicado caía sempre no Fail genérico abaixo.
        var pooledCity = world.ActiveCities().FirstOrDefault(c => c.PoolNpcIds.Contains(id));
        if (pooledCity is not null)
            return Result<NpcInspectionDto>.Ok(FromPooledMember(world, id, pooledCity));

        return Result<NpcInspectionDto>.Fail("Npc: não existe, está morto sem registro arquivado, ou ainda não foi materializado");
    }

    /// <summary>Comando explícito: materializa sob demanda (<see
    /// cref="MaterializationSystem.EnsureMaterialized"/>, mesmas invariantes de sempre — só muta
    /// quando o id está pendente no pool agregado) e então devolve o mesmo DTO de <see
    /// cref="Inspect"/>. Nunca chamado implicitamente por um GET.</summary>
    public static Result<NpcInspectionDto> MaterializeAndInspect(WorldState world, NpcId id)
    {
        var ensured = MaterializationSystem.EnsureMaterialized(world, id);
        if (!ensured.IsSuccess)
        {
            if (world.ColdArchive.Lookup(id.Value) is { } summary)
                return Result<NpcInspectionDto>.Ok(FromNpcSummary(world, summary));

            return Result<NpcInspectionDto>.Fail(ensured.Error!);
        }

        return Result<NpcInspectionDto>.Ok(FromLiveNpc(world, world.FindNpc(id)!));
    }

    private static NpcInspectionDto FromLiveNpc(WorldState world, Npc npc)
    {
        long nowMs = world.CurrentDate.TotalMilliseconds;
        return new NpcInspectionDto(
            npc.Id, npc.Name, npc.Sex, npc.AgeYears(world.CurrentDate), npc.Culture, npc.City,
            npc.Household, npc.MotherId, npc.FatherId, npc.Spouse,
            npc.Profession, npc.Employer,
            npc.Health, MsRead(npc.HungerNeed, nowMs), MsRead(npc.ThirstNeed, nowMs), MsRead(npc.SleepNeed, nowMs), MsRead(npc.SocialNeed, nowMs), npc.Personality, npc.Skills,
            npc.CurrentLocation, LivingWorld.Simulation.Players.Talks.ShownAction(world, npc), npc.ActionStartedAtTick,
            TargetOf(npc), NpcInspectionLod.Materialized,
            Beliefs: NpcBeliefQuery.BeliefsOf(world, npc.Id),
            Memories: [],
            PowerIds: PowerIdsOf(world, npc.Id),
            CurrentScope: ResolveScope(world, npc),
            CognitionTrace: CognitionTraceOf(world, npc.Id),
            Rest: RestPresentation.Of(world, npc),
            Food: FoodPresentation.Of(world, npc),
            Appearance: npc.Appearance,
            ChildIds: world.Npcs.Where(child => child.IsAlive && (child.MotherId == npc.Id || child.FatherId == npc.Id))
                .Select(child => child.Id).OrderBy(child => child.Value).ToList(),
            HouseholdBuildingId: npc.Household is { } home ? world.FindHousehold(home)?.Dwelling : null,
            Employment: npc.Employer is { } employer && world.FindWorkplace(employer) is { } workplace
                ? new NpcEmploymentDto(workplace.Id, workplace.LocationType.Id, workplace.Building, workplace.Owner)
                : null,
            Money: npc.Wallet.Amount,
            Carrying: LivingWorld.Simulation.Invention.Hands.Of(world, npc) is { Quantity: > 0 } hands ? new NpcCarryDto(hands.ResourceId, hands.Quantity) : null,
            CatalogNeeds: LivingWorld.Simulation.Objects.HomeLife.Readings(world, npc, nowMs) is { Count: > 0 } readings ? readings : LivingWorld.Simulation.Behavior.Needs.InnerNeeds.Readings(world, npc, nowMs), // #147: o que falta por dentro
            NeedHint: LivingWorld.Simulation.Objects.HomeLife.Hint(world, npc, nowMs) ?? LivingWorld.Simulation.Behavior.Needs.InnerNeeds.Hint(world, npc, nowMs),
            NeedRates: world.ObjectCatalog?.Needs is not null ? LivingWorld.Simulation.Objects.HomeLife.Rates(world, npc) : null,
            SocialNote: LivingWorld.Simulation.Objects.SocialInteractions.LastFor(world, npc, 5 * 60_000),
            SocialBusy: LivingWorld.Simulation.Objects.SocialInteractions.Active(npc),
            Custody: LivingWorld.Simulation.Players.PlayerCustody.View(world, npc), // #165: preso, por quê e quanto falta
            RiteNote: LivingWorld.Simulation.Players.PlayerRite.NoteFor(world, npc), // #208
            Mood: LivingWorld.Simulation.Objects.MoodMechanic.ViewOf(world, npc, nowMs),
            Career: LivingWorld.Simulation.Careers.CareerViews.Of(world, npc),
            Home: LivingWorld.Simulation.Objects.HomeFreightViews.SheetOf(world, npc),
            Thought: LivingWorld.Simulation.Players.PlayerTasks.ThoughtOf(world, npc) ?? LivingWorld.Simulation.Behavior.Decision.RoutineWhy.Text(world, npc),
            Symptoms: LivingWorld.Simulation.Objects.BodySymptoms.Readings(world, npc, nowMs),
            Illness: IllnessOf(world, npc, nowMs),
            Outfit: LivingWorld.Simulation.Objects.Wardrobe.View(world, npc, nowMs),
            Clothesline: LivingWorld.Simulation.Objects.Wardrobe.Clothesline(world, npc, nowMs),
            Pack: NpcPackView.Of(world, npc),
            TradeHistory: NpcTradeHistoryDto.Of(world, npc),
            Faith: LivingWorld.Simulation.Objects.FaithMechanic.ViewOf(world, npc, nowMs));
    }

    /// <summary>#321: a doença na ficha, do sintoma até a cura (na incubação a pessoa ainda não sabe); nula sem doença ou sem o perfil no dado.</summary>
    internal static NpcIllnessDto? IllnessOf(WorldState world, Npc npc, long nowMs)
    {
        if (LivingWorld.Simulation.Objects.Illness.CaseOf(world, npc) is not { } c || nowMs < c.OnsetMs || nowMs >= c.EndMs || LivingWorld.Simulation.Objects.Illness.RulesOf(world)?.Find(c.Profile) is not { } profile) return null;
        return new NpcIllnessDto(profile.Id, profile.Name, c.OnsetMs, LivingWorld.Simulation.Objects.Illness.Contagious(profile, c, nowMs), c.DoctorMs > 0, c.NoteUntilMs > nowMs ? c.NoteUntilMs : null);
    }

    /// <summary>O nível no instante de agora (#255): com o corpo gastando e recuperando energia e comida no meio da hora, ler no começo dela dava um valor que o
    /// motor nunca teve. Na hora cheia é a conta de sempre.</summary>
    private static int MsRead(LazyNeed need, long nowMs) => (int)Math.Round(need.ValueAtMs(nowMs), MidpointRounding.AwayFromZero);

    /// <summary>Mesmo critério geométrico de <c>GlobalProjector</c>/<c>LivingScopeProjector</c>
    /// (via <see cref="NpcScopeResolver"/>) — cidade não encontrada (não deveria acontecer
    /// pra um NPC vivo) cai em World, nunca lança.</summary>
    private static NpcScope ResolveScope(WorldState world, Npc npc)
    {
        var city = world.FindCity(npc.City);
        if (city is null) return new NpcScope(NpcScopeKind.World, null);

        // ResolveGrownBounds realimenta os boxes de overflow das
        // próprias buildings da cidade pra que os bounds usados aqui reflitam o crescimento real,
        // mesma fonte que GlobalProjector/LivingScopeProjector já usam.
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, npc.City)).Bounds;
        return NpcScopeResolver.Resolve(npc, bounds);
    }

    private static NpcInspectionDto FromNpcSummary(WorldState world, ColdTierArchive.NpcSummary summary)
    {
        var placeholderPersonality = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;
        return new NpcInspectionDto(
            summary.Id, summary.Name, summary.Sex, 0, summary.Culture, default,
            Household: null, MotherId: null, FatherId: null, Spouse: null,
            summary.Profession, Employer: null,
            0, 0, 0, 0, 0, placeholderPersonality, SkillSet.Empty,
            new CellCoord(0, 0), CurrentAction: null, 0,
            ActionTarget: null, Lod: NpcInspectionLod.Archived,
            Beliefs: [],
            Memories: [],
            PowerIds: PowerIdsOf(world, summary.Id),
            CurrentScope: new NpcScope(NpcScopeKind.World, null),
            CognitionTrace: CognitionTraceOf(world, summary.Id),
            ChildIds: []);
    }

    /// <summary>DTO mínimo pra um id ainda no pool agregado — mesmo espírito de placeholder
    /// de <see cref="FromNpcSummary"/>: atributos reais não existem até materializar, então vêm
    /// com valor neutro; só <see cref="NpcInspectionDto.Id"/>/<see cref="NpcInspectionDto.City"/>/
    /// <see cref="NpcInspectionDto.Lod"/> são de verdade.</summary>
    private static NpcInspectionDto FromPooledMember(WorldState world, NpcId id, City city)
    {
        var placeholderPersonality = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;
        return new NpcInspectionDto(
            id, Name: "", Sex.Female, AgeYears: 0, Culture: default, city.Id,
            Household: null, MotherId: null, FatherId: null, Spouse: null,
            Profession: default, Employer: null,
            0, 0, 0, 0, 0, placeholderPersonality, SkillSet.Empty,
            city.Location, CurrentAction: null, 0,
            ActionTarget: null, Lod: NpcInspectionLod.Pooled,
            Beliefs: [],
            Memories: [],
            PowerIds: PowerIdsOf(world, id),
            CurrentScope: new NpcScope(NpcScopeKind.City, city.Id),
            CognitionTrace: CognitionTraceOf(world, id),
            ChildIds: []);
    }

    private static IReadOnlyList<TraceEntry> CognitionTraceOf(WorldState world, NpcId id) =>
        world.CognitionLog.RecentEntries(id, int.MaxValue);

    private static IReadOnlyList<string> PowerIdsOf(WorldState world, NpcId id) =>
        world.CarrierOf(id)?.PowerIds
        ?? [];

    /// <summary>#144: com quem a pessoa está conversando, nesta ação; sem conversa anotada (mundo recém-carregado), o cônjuge, como antes.</summary>
    internal static NpcId? TalkPartnerOf(Npc npc) => npc.LastTalk is { } talk && talk.Tick >= npc.ActionStartedAtTick ? talk.With : npc.Spouse;

    internal static NpcActionTargetDto? TargetOf(Npc npc) => npc.CurrentAction switch
    {
        ActionType.Work when npc.Employer is { } workplace => new("workplace", workplace.Value.ToString()),
        ActionType.Sleep when npc.Household is { } household => new("household", household.Value.ToString()),
        ActionType.Socialize when TalkPartnerOf(npc) is { } partner => new("npc", partner.Value.ToString()),
        _ => null,
    };
}
