using LivingWorld.Api.Periods;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Naming;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Periods;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>Nomes legíveis do período do mundo (ofício, tipo de prédio, tipo de local, recurso), os mesmos de
/// <c>/periods/{id}/catalog</c>. O motor decide só por id; id sem nome declarado no período fica sem nome (nulo).</summary>
public sealed record PresentationNames(
    IReadOnlyDictionary<int, string> Professions,
    IReadOnlyDictionary<int, string> BuildingTypes,
    IReadOnlyDictionary<int, string> LocationTypes,
    IReadOnlyDictionary<int, string> Resources,
    IReadOnlyDictionary<int, string>? Skills = null,
    IReadOnlyDictionary<int, string>? ProfessionsFemale = null,
    IReadOnlyDictionary<int, string>? Cultures = null)
{
    public static PresentationNames None { get; } = new(
        new Dictionary<int, string>(), new Dictionary<int, string>(), new Dictionary<int, string>(), new Dictionary<int, string>());

    public static PresentationNames From(PeriodCatalog catalog) => new(
        catalog.ProfessionNames,
        ById(catalog.Descriptors.BuildingType),
        ById(catalog.Descriptors.LocationType),
        ById(catalog.Descriptors.Resource),
        catalog.SkillNames,
        catalog.ProfessionNamesFemale,
        ById(catalog.Descriptors.Culture));

    private static Dictionary<int, string> ById(IEnumerable<CatalogDescriptor> descriptors) =>
        descriptors.DistinctBy(d => d.Id).ToDictionary(d => d.Id, d => d.Name);

    public string? Profession(int id) => Professions.GetValueOrDefault(id);

    /// <summary>#534: o ofício no gênero da pessoa ("Lavradora"): a forma que o período escreve (<c>NameFemale</c>); período sem ela (cadastro
    /// antigo do operador) cai na concordância de <see cref="TradeText.Feminine"/>, com a mesma inicial do nome. Sem nome no período, nulo.</summary>
    public string? Profession(int id, LivingWorld.Domain.Population.Sex sex)
    {
        if (Professions.GetValueOrDefault(id) is not { } name) return null;
        if (sex != LivingWorld.Domain.Population.Sex.Female) return name;
        return ProfessionsFemale?.GetValueOrDefault(id) ?? TradeText.FeminineName(name);
    }
    public string? BuildingType(int id) => BuildingTypes.GetValueOrDefault(id);
    public string? LocationType(int id) => LocationTypes.GetValueOrDefault(id);
    public string? Resource(int id) => Resources.GetValueOrDefault(id);
    /// <summary>Playtest 9: o nome da habilidade como o período a declara (<c>Dynamics.SkillBiases[].Name</c>); antes caía no nome do ofício ("Morador").</summary>
    public string? Skill(int id) => Skills?.GetValueOrDefault(id);
}

/// <summary>Resolve os nomes do período do mundo uma vez por período (lido do repositório de templates) e guarda; mundo sem período
/// ou com template inválido fica com <see cref="PresentationNames.None"/>.</summary>
public sealed class PresentationNameResolver(IServiceScopeFactory scopes)
{
    private readonly object _gate = new();
    private string? _periodId;
    private PresentationNames _names = PresentationNames.None;

    private TradeNames.Merged? _merged;

    /// <summary>#96: os nomes do período e do cenário (<see cref="Declared"/>) mais os dos ofícios próprios e nascidos deste mundo. Sem nenhum, a mesma instância.</summary>
    public PresentationNames For(WorldState world)
    {
        var period = Declared(world);
        if (world.TradeBook is not { Trades.Count: > 0 } && world.NameLabels is null) return period;
        lock (_gate)
        {
            if (_merged is not { } merged || !merged.IsFor(period, world)) _merged = merged = TradeNames.Merge(period, world);
            return merged.Names;
        }
    }

    private (PresentationNames Period, WorldNames Own, PresentationNames Names)? _own;

    /// <summary>#732: os nomes do período com os que o cenário deste mundo declara por cima. Sem nenhum, os do período, a mesma instância.</summary>
    private PresentationNames Declared(WorldState world)
    {
        var period = For(world.PeriodId);
        if (OwnNames(world) is not { } own) return period;
        lock (_gate)
        {
            if (_own is { } kept && ReferenceEquals(kept.Period, period) && ReferenceEquals(kept.Own, own)) return kept.Names;
            var names = DeclaredNames.Over(period, own);
            _own = (period, own, names);
            return names;
        }
    }

    private (PresentationNames Period, WorldNames? Declared, StreetRules Rules, WorldNames? Shown)? _shown;

    /// <summary>O que este mundo soma aos nomes do período: os do cenário dele (#732) e, #205, o da habilidade de obra, que é da regra e não do
    /// período. Quem já dá nome ao mesmo id (período ou cenário) fica com o seu.</summary>
    public WorldNames? OwnNames(WorldState world)
    {
        var (declared, rules) = (world.DeclaredNames, world.StreetRules);
        if (rules is not { WorkSkillId: { } id, WorkSkillName: { } name }) return declared;
        var period = For(world.PeriodId);
        lock (_gate)
        {
            if (_shown is { } kept && ReferenceEquals(kept.Period, period) && ReferenceEquals(kept.Declared, declared) && ReferenceEquals(kept.Rules, rules)) return kept.Shown;
            var shown = declared;
            if (period.Skill(id) is null && declared?.Skills?.ContainsKey(id) != true)
                shown = (declared ?? new WorldNames()) with { Skills = new Dictionary<int, string>(declared?.Skills ?? new Dictionary<int, string>()) { [id] = name } };
            _shown = (period, declared, rules, shown);
            return shown;
        }
    }

    /// <summary>#732: o que o mundo novo guarda: os nomes que o cenário dele declara e este período não. Toda carga que cria um mundo do jogo passa isto.</summary>
    public Func<PeriodCatalog, WorldNames?> OwnOf(string periodId) => own => DeclaredNames.Of(PresentationNames.From(own), For(periodId));

    public PresentationNames For(string periodId)
    {
        lock (_gate)
        {
            if (_periodId == periodId) return _names;
            var loaded = Load(periodId);
            // #225: sem template (ainda não gravado) ou inválido não fica guardado: o próximo pedido relê. Antes o primeiro None valia
            // até reiniciar a API e o criador e as fichas diziam "ofício nº 1" num período que declara "Lavrador".
            if (ReferenceEquals(loaded, PresentationNames.None)) return loaded;
            _names = loaded;
            _periodId = periodId;
            return _names;
        }
    }

    private PresentationNames Load(string periodId)
    {
        if (string.IsNullOrEmpty(periodId)) return PresentationNames.None;
        using var scope = scopes.CreateScope();
        var repository = scope.ServiceProvider.GetService<IPeriodTemplateRepository>();
        var template = repository?.FindLatestVersion(periodId);
        if (template is null) return PresentationNames.None;
        var catalog = scope.ServiceProvider.GetService<LivingWorld.Api.Packs.PackLibrary>() is { } packs && CheckedPeriods.Open(packs, template.PayloadJson) is { IsSuccess: true } opened
            ? opened.Value!.Catalog // #812: com os nomes dos pacotes do período
            : CheckedPeriods.Of(template.PayloadJson).Catalog;
        return catalog is null ? PresentationNames.None : PresentationNames.From(catalog);
    }
}
