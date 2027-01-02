using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities.Pool;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Construction;

// SPEC_DEVIATION: "líder de assentamento" (papel formal citado no design/roadmap)
// não tem campo nenhum em City (nenhum CityGovernment/Leader declarado). Papel formal checado
// aqui é só o que já existe no domínio: chefe de household (Household.Head) e mestre de ofício
// (alguém referenciado como Mentor por outro Npc). Adicionar liderança de cidade exigiria um
// campo novo em City fora do escopo deste sistema.

/// <summary>Materializa/desmaterializa NPCs entre o <see cref="AggregatePopulationPool"/> de uma
/// cidade e uma linha real em <c>WorldState.Npcs</c>.
/// <see cref="Tick"/> (Daily) desmaterializa por ociosidade quem não ocupa papel formal.</summary>
[LivingCapability("MATERIALIZATION", Consumers = ["hud.materialization"])]
public sealed class MaterializationSystem : ISimulationSystem
{
    public const string SystemName = "cities-materialization";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    public void Tick(WorldState world, TickContext ctx)
    {
        SyncCosmeticLayers(world, ctx.CurrentTick);

        if (!world.CityRules.Enabled) return;
        var rules = world.CityRules;

        // ToList: Dematerialize remove de world.Npcs — nunca mutar a coleção sendo enumerada.
        var candidates = world.Npcs
            .Where(n => n.IsAlive && n.MaterializedAtTick is not null)
            .OrderBy(n => n.Id.Value)
            .ToList();

        if (world.PoolLife?.Families is not null)
        {
            PoolFamilies.ReturnIdle(world, candidates, ctx.CurrentTick, rules.MaterializationIdleTicksBeforeEligible);
            return;
        }

        foreach (var npc in candidates)
        {
            long idleTicks = ctx.CurrentTick - npc.MaterializedAtTick!.Value;
            if (idleTicks < rules.MaterializationIdleTicksBeforeEligible) continue;
            if (HasFormalRole(world, npc.Id)) continue;

            Dematerialize(world, npc.Id);
        }
    }

    /// <summary>LOD observacional: detalhe cosmético pleno só com
    /// escopo <see cref="ScopeKind.World"/> ou <see cref="ScopeKind.Building"/> do prédio
    /// ocupado; NPC em rua com escopo de cidade; prédio não enquadrado numa cidade observada
    /// fica aproximado. Fora de qualquer escopo: agregado (sem camada cosmética ativa).</summary>
    public static bool HasFullCosmeticDetail(WorldState world, Npc npc)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(npc);

        var scopes = world.ObservationRegistry.ActiveScopes;
        if (scopes.Length == 0)
            return false;

        bool worldScope = false;
        foreach (var scope in scopes)
            if (scope.Kind == ScopeKind.World) { worldScope = true; break; }
        if (worldScope)
            return world.ObservationRegistry.IsObserved(npc, world);

        if (!world.ObservationRegistry.IsObserved(npc, world))
            return false;

        if (npc.Interior is not { Building: var buildingId })
            return true;

        foreach (var scope in scopes)
            if (scope.Kind == ScopeKind.Building && scope.CityId == npc.City && scope.BuildingId == buildingId)
                return true;
        return false;
    }

    private static void SyncCosmeticLayers(WorldState world, long tick)
    {
        foreach (var npc in world.Npcs.Where(n => n.IsAlive).OrderBy(n => n.Id.Value))
            ApplyCosmeticLayer(world, npc, tick);
    }

    private static void ApplyCosmeticLayer(WorldState world, Npc npc, long tick)
    {
        world.CosmeticDetail.EnsureNpc(npc, world, tick);

        if (!world.CosmeticDetail.TryGetState(npc.Id, out var state))
            return;

        bool wantFull = HasFullCosmeticDetail(world, npc);
        bool observed = world.ObservationRegistry.IsObserved(npc, world);

        if (!wantFull && !observed)
        {
            if (state.Layer == CosmeticDetailLayer.FullDetail)
                world.CosmeticDetail.OnDemoted(npc, tick);
            return;
        }

        if (wantFull && state.Layer == CosmeticDetailLayer.Approximate)
            world.CosmeticDetail.OnPromoted(npc, world, tick);
        else if (!wantFull && state.Layer == CosmeticDetailLayer.FullDetail)
            world.CosmeticDetail.OnDemoted(npc, tick);
    }

    /// <summary>Papel formal — ver SPEC_DEVIATION acima sobre liderança de
    /// cidade não modelada.</summary>
    public static bool HasFormalRole(WorldState world, NpcId npcId) =>
        world.Households.Any(h => h.Head == npcId)
        || world.Npcs.Any(n => n.Mentor == npcId)
        || world.ExtraordinaryCarriers.Any(carrier => carrier.CarrierId == npcId)
        || LivingWorld.Simulation.Organizations.OrganizationMechanic.Leads(world, npcId); // #116

    /// <summary>Materializa 1 NPC do pool agregado de <paramref name="cityId"/>: debita
    /// exatamente 1 do <see cref="AggregatePopulationPool"/> e cria exatamente 1 linha de <see
    /// cref="Npc"/>. Atributos pela amostragem condicionada do agregado da cidade (<see cref="MaterializationPrior"/>, AD-197q):
    /// riqueza e saúde por cabeça, ofício e cultura dos adultos da cidade, nascimento na cidade-mãe de quem é mais velho que ela.
    /// <paramref name="specificId"/> materializa exatamente aquele id reservado (clique do
    /// usuário num membro específico do pool); omitido, materializa qualquer um (o último
    /// reservado) — comportamento de sempre pra quem só quer "materialize alguém desta cidade".</summary>
    public static Result<Npc> MaterializeOne(WorldState world, TickContext ctx, CityId cityId, NpcId? specificId = null)
    {
        var city = world.FindActiveCity(cityId);
        if (city is null) return Result<Npc>.Fail("City: não existe");
        if (city.PoolNpcIds.Count == 0) return Result<Npc>.Fail("AggregatePool: nenhum NPC agregado disponível para materializar");

        var id = specificId ?? city.PoolNpcIds[^1];

        // AD-197q: o perfil é o mesmo da prévia do criador de personagem (amostragem condicionada pelo agregado da cidade)
        var prior = MaterializationPrior.Of(world, city);
        if (world.PoolLife?.Families is not null)
        {
            if (!city.PoolNpcIds.Contains(id)) return Result<Npc>.Fail("AggregatePool: id não está reservado neste pool agregado");
            var home = PoolFamilies.Bring(world, ctx, city, prior.BuildHome(prior.Profile(id), ctx.CurrentTick)); // #212: vem a casa toda
            foreach (var member in home) ApplyCosmeticLayer(world, member, ctx.CurrentTick);
            Remind(world, city, home);
            return Result<Npc>.Ok(home.First(n => n.Id == id));
        }
        var profile = prior.Profile(id);
        var materialized = city.Materialize(id, profile.Wealth, profile.Health);
        if (!materialized.IsSuccess) return Result<Npc>.Fail(materialized.Error!);

        var npc = prior.Build(profile, ctx.CurrentTick);
        npc.MoveTo(ArrivalSpot.For(world, npc).Cell, ctx.CurrentTick); // #225: quem sai do agregado aparece na rua, como quem chega (a mesma regra para NPC e jogador)

        world.AddNpc(npc);
        ApplyCosmeticLayer(world, npc, ctx.CurrentTick);
        Remind(world, city, [npc]);
        return Result<Npc>.Ok(npc);
    }

    /// <summary>#908: a pessoa volta ao agregado dentro de um dia, pela varredura diária (<see cref="Tick"/>), e um domicílio dela a seguraria aqui? Com as famílias do
    /// agregado (#212) não segura: a casa volta com ela.</summary>
    internal static bool ReturnsToPoolToday(WorldState world, Npc npc) =>
        world.CityRules.Enabled && world.PoolLife?.Families is null && npc is { MaterializedAtTick: { } since, Development: null, ControllerId: null }
        && world.CurrentDate.TotalHours + world.Calendar.HoursPerDay - since >= world.CityRules.MaterializationIdleTicksBeforeEligible
        && !HasFormalRole(world, npc.Id);

    /// <summary>#212: o que a cidade viveu vira lembrança de quem tinha idade.</summary>
    private static void Remind(WorldState world, City city, IReadOnlyList<Npc> people)
    {
        if (world.PoolLife?.Memories is { } memories) CityMemories.Give(world, memories, city, people);
    }

    /// <summary>Desmaterializa: devolve riqueza/saúde ao pool e remove a linha. Só
    /// aceita NPC nascido do próprio pool (<see cref="Npc.MaterializedAtTick"/> não nulo) — NPC
    /// original (seed/nascimento) pode ter laços históricos (pai/mãe/cônjuge) que virariam
    /// ponteiro solto se removido (invariante de <c>WorldState.Npcs</c>), então nunca é
    /// elegível aqui.</summary>
    public static Result<Unit> Dematerialize(WorldState world, NpcId npcId)
    {
        var npc = world.FindNpc(npcId);
        if (npc is null || !npc.IsAlive) return Result<Unit>.Fail("Npc: não existe ou está morto");
        if (npc.MaterializedAtTick is null) return Result<Unit>.Fail("Npc: não veio do pool agregado, não elegível");
        if (npc.ControllerId is not null) return Result<Unit>.Fail("Npc: conduzido por um jogador, não elegível"); // #908: a pessoa sumia do mundo com o jogador nela
        if (npc.Development is not null) return Result<Unit>.Fail("Npc: criança em desenvolvimento não vai ao pool agregado (Fase 21)");
        if (npc.Service is not null) return Result<Unit>.Fail("Npc: serve na casa de outra família, não elegível"); // #192: o contrato e a casa ficariam sem ele
        if (world.PoolLife?.Families is not null) return PoolFamilies.Return(world, npc); // #212: a casa volta inteira ou não volta
        if (HasFormalRole(world, npcId)) return Result<Unit>.Fail("Npc: ocupa papel formal, não elegível");

        var city = world.FindCity(npc.City);
        if (city is null) return Result<Unit>.Fail("City: não existe");

        city.Dematerialize(npcId, npc.Wallet.Amount, npc.Health);
        world.RemoveNpc(npcId);
        return Result<Unit>.Ok(Unit.Value);
    }

    // DESIGN: approach A (design.md) não atribuía NpcId a membro do AggregatePopulationPool — só existia
    // contagem+somas, nunca identidade individual, tornando "consultar um NPC agregado por id"
    // estruturalmente impossível.
    //
    // Uma primeira tentativa (rejeitada, comentário histórico removido) tentou uma FAIXA
    // contígua de NpcId por cidade — quebra porque o contador global é consumido por dois fluxos
    // intercalados (nascimentos a cada tick, materialização sob demanda), então um range simples
    // não fecha. Escolha final: cada cidade guarda uma LISTA de ids já reservados (<see
    // cref="City.PoolNpcIds"/>, não um range) — cresce só nos 3 pontos que já mexiam no pool
    // (carga de cenário em lote, desmaterialização devolvendo o próprio id de quem saiu, fundação
    // de assentamento transferindo a lista inteira) e encolhe nos que já existiam (materializar,
    // emigrar). Nenhum range pra "fechar", intercalação não importa mais.
    public static Result<Unit> EnsureMaterialized(WorldState world, NpcId npcId)
    {
        var npc = world.FindNpc(npcId);
        if (npc is not null)
            return npc.IsAlive ? Result<Unit>.Ok(Unit.Value) : Result<Unit>.Fail("Npc: não existe ou está morto");

        var city = world.ActiveCities().FirstOrDefault(c => c.PoolNpcIds.Contains(npcId));
        if (city is null)
        {
            var met = Background.BackgroundPromotion.Bring(world, new TickContext(world, world.Rng, world.Scheduler), npcId); // #257
            if (!met.IsSuccess) return Result<Unit>.Fail("Npc: não existe ou está morto");
            ApplyCosmeticLayer(world, met.Value!, world.CurrentDate.TotalHours);
            return Result<Unit>.Ok(Unit.Value);
        }

        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var materialized = MaterializeOne(world, ctx, city.Id, npcId);
        if (!materialized.IsSuccess)
            return Result<Unit>.Fail(materialized.Error!);

        ApplyCosmeticLayer(world, materialized.Value!, ctx.CurrentTick);
        return Result<Unit>.Ok(Unit.Value);
    }
}
