using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Queries;
using LivingWorld.Simulation.Population;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>Fase 8, T21 (CITY-06): inspeção exaustiva por reflexão — mundo de 100 NPCs, itera
/// TODOS os vivos (sem sorteio), compara <see cref="NpcInspectionDto"/> campo a campo com o
/// estado do motor (<see cref="Npc"/>), mesmo padrão de sweep por reflexão de <see
/// cref="ReferentialIntegritySweepTests"/>/<see cref="MonotonicFieldsTests"/>: cada propriedade
/// do DTO precisa de uma entrada em <see cref="FieldCheckers"/>, e um campo novo sem entrada
/// reprova a própria checagem de cobertura (R5) em vez de passar em silêncio.</summary>
public class NpcInspectionDtoCoverageTests
{
    private const int PopulationCount = 100;

    /// <summary>Deriva o valor esperado de cada campo do DTO diretamente do <see cref="Npc"/>/
    /// <see cref="WorldState"/> — nunca relendo o próprio DTO — para que um bug de mapeamento em
    /// <see cref="NpcInspectionQuery.Inspect"/> (campo trocado, esquecido) derrube a
    /// comparação.</summary>
    private static readonly Dictionary<string, Func<NpcInspectionDto, Npc, WorldState, bool>> FieldCheckers = new()
    {
        [nameof(NpcInspectionDto.Id)] = (dto, npc, _) => dto.Id == npc.Id,
        [nameof(NpcInspectionDto.Name)] = (dto, npc, _) => dto.Name == npc.Name,
        [nameof(NpcInspectionDto.Sex)] = (dto, npc, _) => dto.Sex == npc.Sex,
        [nameof(NpcInspectionDto.AgeYears)] = (dto, npc, world) => dto.AgeYears == npc.AgeYears(world.CurrentDate),
        [nameof(NpcInspectionDto.Culture)] = (dto, npc, _) => dto.Culture == npc.Culture,
        [nameof(NpcInspectionDto.City)] = (dto, npc, _) => dto.City == npc.City,
        [nameof(NpcInspectionDto.Household)] = (dto, npc, _) => dto.Household == npc.Household,
        [nameof(NpcInspectionDto.MotherId)] = (dto, npc, _) => dto.MotherId == npc.MotherId,
        [nameof(NpcInspectionDto.FatherId)] = (dto, npc, _) => dto.FatherId == npc.FatherId,
        [nameof(NpcInspectionDto.Spouse)] = (dto, npc, _) => dto.Spouse == npc.Spouse,
        [nameof(NpcInspectionDto.Profession)] = (dto, npc, _) => dto.Profession.Equals(npc.Profession),
        [nameof(NpcInspectionDto.Employer)] = (dto, npc, _) => dto.Employer == npc.Employer,
        [nameof(NpcInspectionDto.Health)] = (dto, npc, _) => dto.Health == npc.Health,
        [nameof(NpcInspectionDto.Hunger)] = (dto, npc, world) => dto.Hunger == npc.HungerAt(world.CurrentDate.TotalHours),
        [nameof(NpcInspectionDto.Thirst)] = (dto, npc, world) => dto.Thirst == npc.ThirstAt(world.CurrentDate.TotalHours),
        [nameof(NpcInspectionDto.Sleep)] = (dto, npc, world) => dto.Sleep == npc.SleepAt(world.CurrentDate.TotalHours),
        [nameof(NpcInspectionDto.Social)] = (dto, npc, world) => dto.Social == npc.SocialAt(world.CurrentDate.TotalHours),
        [nameof(NpcInspectionDto.Personality)] = (dto, npc, _) => dto.Personality.Equals(npc.Personality),
        [nameof(NpcInspectionDto.Skills)] = (dto, npc, _) => dto.Skills.Equals(npc.Skills),
        [nameof(NpcInspectionDto.CurrentLocation)] = (dto, npc, _) => dto.CurrentLocation.Equals(npc.CurrentLocation),
        [nameof(NpcInspectionDto.CurrentAction)] = (dto, npc, _) => dto.CurrentAction == npc.CurrentAction,
        [nameof(NpcInspectionDto.ActionStartedAtTick)] = (dto, npc, _) => dto.ActionStartedAtTick == npc.ActionStartedAtTick,
        [nameof(NpcInspectionDto.ActionTarget)] = (dto, npc, _) => dto.ActionTarget == ExpectedTarget(npc),
        [nameof(NpcInspectionDto.Lod)] = (dto, _, _) => dto.Lod == NpcInspectionLod.Materialized,
        [nameof(NpcInspectionDto.Beliefs)] = (dto, npc, world) => dto.Beliefs.SequenceEqual(NpcBeliefQuery.BeliefsOf(world, npc.Id)),
        // Memórias é sempre lista vazia nesta fase (SPEC_DEVIATION do próprio DTO, Fase 10/11) —
        // não há campo de motor pra comparar contra; a checagem é o próprio contrato ("vazio").
        [nameof(NpcInspectionDto.Memories)] = (dto, _, _) => dto.Memories.Count == 0,
        [nameof(NpcInspectionDto.PowerIds)] = (dto, npc, world) => dto.PowerIds.SequenceEqual(
            world.ExtraordinaryCarriers.FirstOrDefault(carrier => carrier.CarrierId == npc.Id)?.PowerIds ?? []),
        // T50: mesmo critério geométrico de NpcScopeResolver — deriva independente do DTO, igual
        // a todo campo acima.
        [nameof(NpcInspectionDto.CurrentScope)] = (dto, npc, world) => dto.CurrentScope.Equals(ExpectedScope(npc, world)),
        [nameof(NpcInspectionDto.Rest)] = (dto, npc, world) => Equals(dto.Rest, RestPresentation.Of(world, npc)),
        [nameof(NpcInspectionDto.Appearance)] = (dto, npc, _) => Equals(dto.Appearance, npc.Appearance),
        [nameof(NpcInspectionDto.Food)] = (dto, npc, world) => Equals(dto.Food, FoodPresentation.Of(world, npc)),
        // AD-170: filhos vivos, prédio da casa e emprego legível, derivados do mundo sem reler o DTO
        [nameof(NpcInspectionDto.ChildIds)] = (dto, npc, world) => dto.ChildIds!.SequenceEqual(world.Npcs
            .Where(c => c.IsAlive && (c.MotherId == npc.Id || c.FatherId == npc.Id)).Select(c => c.Id).OrderBy(c => c.Value)),
        [nameof(NpcInspectionDto.HouseholdBuildingId)] = (dto, npc, world) =>
            dto.HouseholdBuildingId == world.Households.FirstOrDefault(h => h.Id == npc.Household)?.Dwelling,
        [nameof(NpcInspectionDto.Money)] = (dto, npc, _) => dto.Money == npc.Wallet.Amount, // #222
        [nameof(NpcInspectionDto.Carrying)] = (dto, npc, _) => npc.IsCarrying
            ? dto.Carrying is { } carry && carry.ResourceId == npc.CarriedResourceId && carry.Quantity == npc.CarriedQuantity
            : dto.Carrying is null,
        // #255: sem necessidades do catálogo no cenário (o mundo comum) o DTO não as traz
        [nameof(NpcInspectionDto.CatalogNeeds)] = (dto, _, world) => dto.CatalogNeeds is null && world.ObjectCatalog?.Needs is null,
        [nameof(NpcInspectionDto.NeedHint)] = (dto, _, world) => dto.NeedHint is null && world.ObjectCatalog?.Needs is null,
        [nameof(NpcInspectionDto.NeedRates)] = (dto, _, world) => dto.NeedRates is null && world.ObjectCatalog?.Needs is null, // #260: só com catálogo de necessidades
        [nameof(NpcInspectionDto.SocialNote)] = (dto, _, world) => dto.SocialNote is null && world.ObjectCatalog?.Social is null, // #259: só com catálogo social
        [nameof(NpcInspectionDto.SocialBusy)] = (dto, _, _) => !dto.SocialBusy, // #259: ninguém está numa interação social no cenário de comparação
        [nameof(NpcInspectionDto.Custody)] = (dto, npc, world) => (dto.Custody is not null) == (world.Crime?.Holds(npc.Id.Value) ?? false), // #165: só quem está preso, em asilo, escondido ou em cativeiro
        [nameof(NpcInspectionDto.RiteNote)] = (dto, _, world) => dto.RiteNote is null && world.Possession?.Rites is null, // #208: só com um ritual em curso ou recém-acabado
        [nameof(NpcInspectionDto.Mood)] = (dto, _, world) => dto.Mood is null && world.ObjectCatalog?.Moods is null, // #262: só com catálogo de humor
        [nameof(NpcInspectionDto.Career)] = (dto, _, world) => dto.Career is null && world.Careers is null, // #263: só com o livro de carreiras no mundo
        [nameof(NpcInspectionDto.Home)] = (dto, _, world) => dto.Home is null, // #265: só com móvel nas mãos ou entrega (o mundo sem modo comprar nunca tem)
        [nameof(NpcInspectionDto.Thought)] = (dto, npc, world) => dto.Thought == (LivingWorld.Simulation.Players.PlayerTasks.ThoughtOf(world, npc) ?? LivingWorld.Simulation.Behavior.Decision.RoutineWhy.Text(world, npc)), // #1198; #271: o que o motor diz que a pessoa faz (nulo sem tarefa)
        [nameof(NpcInspectionDto.Symptoms)] = (dto, npc, _) => dto.Symptoms is null && npc.Symptoms is null, // #320: só com o corpo do catálogo (o mundo de 100 NPCs não tem)
        [nameof(NpcInspectionDto.Illness)] = (dto, _, world) => dto.Illness is null && world.Illness is null, // #321: só com caso em curso
        [nameof(NpcInspectionDto.Faith)] = (dto, _, world) => dto.Faith is null && world.ObjectCatalog?.Needs is null, // #305: só com o catálogo da fé
        [nameof(NpcInspectionDto.Outfit)] = (dto, _, world) => dto.Outfit is null && world.ObjectCatalog?.Needs is null, // #316: só com o catálogo de roupa
        [nameof(NpcInspectionDto.Clothesline)] = (dto, _, world) => dto.Clothesline is null && world.ObjectCatalog?.Needs is null, // #316: o varal só com o catálogo de roupa (e algo secando)
        // #456: a mochila — sem o livro das invenções só a carga nas mãos; com ele, sempre (mãos ou recipiente) e um conteúdo por carga
        [nameof(NpcInspectionDto.Pack)] = (dto, npc, world) => world.Invention is null || world.InventionRules is null
            ? (npc.IsCarrying
                ? dto.Pack is { Contents: [var only] } && only.ResourceId == npc.CarriedResourceId && only.Quantity == npc.CarriedQuantity && only.InHands
                : dto.Pack is null)
            : dto.Pack is { } pack && pack.Contents.Count == world.Invention.Carried.Count(c => c.NpcId == npc.Id.Value && c.Quantity > 0) + (npc.IsCarrying ? 1 : 0),
        // #449: a troca de ofício guardada pelo motor, só em quem trocou
        [nameof(NpcInspectionDto.TradeHistory)] = (dto, npc, _) => npc.PreviousProfession is null
            ? dto.TradeHistory is null
            : dto.TradeHistory is { } trade && trade.PreviousProfessionId == npc.PreviousProfession.Value.Id && trade.SinceTick == npc.ProfessionSinceTick,
        // #534: o nome do ofício no gênero da pessoa é da API (nomes do período, EntityInspectionQuery.Named); a consulta do motor o deixa nulo
        [nameof(NpcInspectionDto.ProfessionName)] = (dto, _, _) => dto.ProfessionName is null,
        [nameof(NpcInspectionDto.Employment)] = (dto, npc, world) =>
            dto.Employment?.Id == npc.Employer
            && dto.Employment?.BuildingId == world.Workplaces.FirstOrDefault(w => w.Id == npc.Employer)?.Building,
        [nameof(NpcInspectionDto.CognitionTrace)] = (dto, npc, world) =>
            dto.CognitionTrace.SequenceEqual(world.CognitionLog.RecentEntries(npc.Id, int.MaxValue)),
    };

    private static NpcScope ExpectedScope(Npc npc, WorldState world)
    {
        var city = world.FindCity(npc.City);
        if (city is null) return new NpcScope(NpcScopeKind.World, null);
        var bounds = CityOccupancy.ResolveGrownBounds(
            world, city, CityPopulationQuery.Population(world, npc.City)).Bounds;
        return NpcScopeResolver.Resolve(npc, bounds);
    }

    private static NpcActionTargetDto? ExpectedTarget(Npc npc) => npc.CurrentAction switch
    {
        ActionType.Work when npc.Employer is { } workplace => new("workplace", workplace.Value.ToString()),
        ActionType.Sleep when npc.Household is { } household => new("household", household.Value.ToString()),
        ActionType.Socialize when npc.Spouse is { } spouse => new("npc", spouse.Value.ToString()),
        _ => null,
    };

    private static WorldState BuildWorldWith100Npcs()
    {
        var world = new WorldState(
            ScenarioRunner.DefaultCalendar, seed: 21, ScenarioRunner.InitialMap(21, PopulationCount),
            ScenarioRunner.DefaultPopulationCatalog, ScenarioRunner.DefaultPopulationRules,
            ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog, ScenarioRunner.DefaultLifeStageRules);
        PopulationSeeder.SeedInitial(world, PopulationCount, ScenarioRunner.DefaultCulture, ScenarioRunner.DefaultVillageLocation);
        return world;
    }

    [Fact]
    public void Every_dto_property_has_a_registered_comparison()
    {
        foreach (var property in typeof(NpcInspectionDto).GetProperties())
            Assert.True(FieldCheckers.ContainsKey(property.Name), $"{property.Name}: campo novo do DTO sem comparação registrada em {nameof(FieldCheckers)}");
    }

    [Fact]
    public void All_100_living_npcs_match_the_engine_state_field_by_field_with_no_sampling()
    {
        var world = BuildWorldWith100Npcs();
        var aliveNpcs = world.Npcs.Where(n => n.IsAlive).ToList();
        Assert.Equal(PopulationCount, aliveNpcs.Count); // ninguem morreu antes da 1a inspecao - todos os 100 entram, sem sorteio

        int compared = 0;
        foreach (var npc in aliveNpcs)
        {
            var result = NpcInspectionQuery.Inspect(world, npc.Id);
            Assert.True(result.IsSuccess);
            var dto = result.Value!;

            foreach (var (field, checker) in FieldCheckers)
                Assert.True(checker(dto, npc, world), $"npc {npc.Id.Value}: campo {field} diverge do estado do motor");

            compared++;
        }

        Assert.Equal(PopulationCount, compared); // os 100 foram de fato comparados, nao so contados
    }

    // Check B (não-raso): prova que os checkers discriminam de verdade — comparar o DTO de um
    // NPC contra o estado de OUTRO deve falhar em pelo menos um campo identity-like.
    [Fact]
    public void Field_checkers_detect_a_mismatch_between_two_different_npcs()
    {
        var world = BuildWorldWith100Npcs();
        var npcs = world.Npcs.Where(n => n.IsAlive).ToList();
        var dtoOfFirst = NpcInspectionQuery.Inspect(world, npcs[0].Id).Value!;
        var secondNpc = npcs[1];

        bool anyMismatch = FieldCheckers.Values.Any(checker => !checker(dtoOfFirst, secondNpc, world));

        Assert.True(anyMismatch, "checkers deveriam discriminar o DTO de um NPC comparado contra o estado de outro NPC");
    }
}
