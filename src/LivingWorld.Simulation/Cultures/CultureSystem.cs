using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Founding;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Naming;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cultures;

/// <summary>A virada do ano da cultura (#115), por cidade: a experiência do ano empurra quem a viveu; a criança se aproxima de quem a
/// cria e o adulto, da cidade e de quem gosta; o perfil da cidade anda uma fração na direção dos moradores e das vizinhas ao
/// alcance; a referência de cada cultura acompanha as cidades dela; e a cidade que passou anos longe demais da referência forma
/// cultura nova. Cada passo lê os valores do começo do passo: a ordem de ninguém importa. Sem o bloco, nada roda.</summary>
[LivingCapability("CULTURE", Events = [WorldEventKind.CultureEmerged],
    Consumers = ["behavior.decision", "family.mutual-aid", "map.migration", "population.vocation", "family.separation", "family.inheritance"])]
[RunsAfter(typeof(SpatialSettlementFoundingSystem))]
[RunsAfter(typeof(IdeologySystem))]
public sealed class CultureSystem : ISimulationSystem
{
    public const string SystemName = "culture";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Yearly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.CultureModel is not { } model || world.Cultures is not { } ledger) return;
        var cities = world.ActiveCities().OrderBy(c => c.Id.Value).ToList();
        var residents = cities.ToDictionary(c => c.Id, _ => new List<Npc>());
        foreach (var npc in world.Npcs)
            if (npc.IsAlive && residents.TryGetValue(npc.City, out var list)) list.Add(npc);

        foreach (var city in cities) EnsureProfile(model, ledger, city, residents[city.Id]);
        foreach (bool children in new[] { false, true }) // os adultos antes: o recém-nascido recebe os valores deles
            foreach (var city in cities)
                foreach (var npc in residents[city.Id])
                    if (npc.CultureValues is null && IsChild(world, npc) == children) GiveFirstValues(world, ctx, model, ledger, npc, children);
        MovePeople(world, model, ledger, cities, residents);
        PeopleOpinions.Tick(world, ledger, cities, residents); // #1226
        ledger.Year.Clear();
        ledger.Acting = null; // os valores do ano novo
        MoveCities(world, model, cities, residents);
        MoveReferences(model, ledger, cities, residents);
        foreach (var city in cities) Split(world, ctx, model, ledger, city, residents[city.Id]);
    }

    private static void EnsureProfile(CultureModel model, CultureLedger ledger, City city, List<Npc> people)
    {
        foreach (var npc in people) ledger.Ensure(npc.Culture.Id, model.InitialOf);
        if (Majority(people) is not { } dominant) return;
        if (city.Culture.Values is null) city.SetCulture(new CityCulture { Values = [.. ledger.Find(dominant)!.Reference], Dominant = dominant });
    }

    /// <summary>Quem ainda não tem valores (a gente do começo, o recém-nascido, quem veio do agregado) recebe os de quem o cria ou,
    /// adulto, os da própria cultura, mais o do temperamento e um acaso pequeno.</summary>
    private static void GiveFirstValues(WorldState world, TickContext ctx, CultureModel model, CultureLedger ledger, Npc npc, bool child)
    {
        var origin = child ? CaregiverMean(world, npc) : null;
        var reference = world.FindCity(npc.City) is { Culture: { Values: { } profile, Dominant: { } own } } && (child || own == npc.Culture.Id)
            ? profile : ledger.Find(npc.Culture.Id)!.Reference;
        var rng = ctx.StreamFor("culture-values", npc.Id.Value);
        double spread = model.Rules.PersonalSpread * CultureModel.Scale / 100;
        var values = new int[model.AxisCount];
        for (int i = 0; i < values.Length; i++)
            values[i] = CultureModel.Toward(0, (origin is null ? reference[i] : origin[i]) + model.TemperamentOffset(i, npc.Personality)
                + (2 * rng.NextDouble() - 1) * spread, 1);
        npc.SetCultureValues(values);
    }

    private static void MovePeople(
        WorldState world, CultureModel model, CultureLedger ledger, List<City> cities, Dictionary<CityId, List<Npc>> residents)
    {
        var rules = model.Rules;
        var next = new List<(Npc Npc, int[] Values)>();
        foreach (var city in cities)
        {
            var people = residents[city.Id];
            if (city.Culture.Values is not { } profile) continue;
            var push = ExperienceOf(model, ledger, city, people.Count);
            RememberTheMark(ledger, city, people.Count);
            foreach (var npc in people)
            {
                var own = npc.CultureValues!;
                var values = (int[])own.Clone();
                if (IsChild(world, npc))
                {
                    if (CaregiverMean(world, npc) is { } caregivers) Approach(model, npc, values, caregivers, rules.UpbringingPerYear);
                }
                else
                {
                    Approach(model, npc, values, profile, rules.CityPerYear);
                    if (PeerMean(world, rules, npc) is { } peers) Approach(model, npc, values, peers, rules.PeersPerYear);
                }
                for (int i = 0; i < values.Length; i++) values[i] = Math.Clamp(values[i] + push[i], 0, CultureModel.Scale);
                if (!values.AsSpan().SequenceEqual(own)) next.Add((npc, values));
            }
        }
        foreach (var (npc, values) in next) npc.SetCultureValues(values);
    }

    /// <summary>Um passo na direção do que os outros vivem, vindo do temperamento da pessoa: quem é avesso ao costume para antes dele.</summary>
    private static void Approach(CultureModel model, Npc npc, int[] values, IReadOnlyList<double> social, double rate)
    {
        for (int i = 0; i < values.Length; i++)
            values[i] = CultureModel.Toward(values[i], social[i] + model.TemperamentOffset(i, npc.Personality), rate);
    }

    private static void Approach(CultureModel model, Npc npc, int[] values, int[] social, double rate)
    {
        for (int i = 0; i < values.Length; i++)
            values[i] = CultureModel.Toward(values[i], social[i] + model.TemperamentOffset(i, npc.Personality), rate);
    }

    private static int[] ExperienceOf(CultureModel model, CultureLedger ledger, City city, int people)
    {
        var push = new int[model.AxisCount];
        if (people == 0 || ledger.Year.Find(e => e.City == city.Id.Value) is not { } year) return push;
        for (int i = 0; i < push.Length; i++)
            push[i] = (int)Math.Clamp(year.Whole[i] + Math.Round(year.People[i] * 100.0 / people), -model.MaxExperience, model.MaxExperience);
        return push;
    }

    /// <summary>A cidade guarda o evento que mais a marcou: o de pessoa pesa por 100 moradores, como na conta do ano.</summary>
    private static void RememberTheMark(CultureLedger ledger, City city, int people)
    {
        if (people == 0 || ledger.Year.Find(e => e.City == city.Id.Value) is not { } year) return;
        var (evt, push) = MarkOf(year, people);
        if (push > city.Culture.MarkPush) city.SetCulture(city.Culture with { MarkEvent = evt, MarkPush = push });
    }

    /// <summary>O evento que mais marcou o ano da cidade e quanto empurrou.</summary>
    internal static (long Event, int Push) MarkOf(CityExperience year, int people)
    {
        int each = people == 0 ? 0 : (int)Math.Round(year.PeoplePush * 100.0 / people);
        return each > year.WholePush ? (year.PeopleEvent, each) : (year.WholeEvent, year.WholePush);
    }

    private static void MoveCities(WorldState world, CultureModel model, List<City> cities, Dictionary<CityId, List<Npc>> residents)
    {
        var rules = model.Rules;
        var next = new List<(City City, int[] Values)>();
        foreach (var city in cities)
        {
            if (city.Culture.Values is not { } profile) continue;
            var values = (int[])profile.Clone();
            if (Mean(residents[city.Id].Select(n => n.CultureValues!), model.AxisCount) is { } people)
                for (int i = 0; i < values.Length; i++) values[i] = CultureModel.Toward(values[i], people[i], rules.DriftPerYear);
            if (rules.DriftPerYear > 0 && rules.ContactPerYear > 0) Contact(world, rules, city, cities, residents, profile, values);
            next.Add((city, values));
        }
        foreach (var (city, values) in next)
            city.SetCulture(city.Culture with { Values = values, Dominant = Majority(residents[city.Id]) ?? city.Culture.Dominant });
    }

    /// <summary>Quem se visita se parece: a cidade anda na direção das vizinhas ao alcance, a mais perto e a mais povoada pesando mais.</summary>
    private static void Contact(WorldState world, CultureRules rules, City city, List<City> cities,
        Dictionary<CityId, List<Npc>> residents, int[] profile, int[] values)
    {
        double hoursPerCell = world.Map.Cost.Base;
        double nearness = 0, weight = 0;
        var sum = new double[values.Length];
        foreach (var other in cities)
        {
            if (other.Id == city.Id || other.Culture.Values is not { } theirs || residents[other.Id].Count == 0) continue;
            int cells = Math.Max(Math.Abs(other.Location.X - city.Location.X), Math.Abs(other.Location.Y - city.Location.Y));
            double near = 1 - cells * hoursPerCell / Math.Max(1e-9, rules.ContactRangeHours);
            if (near <= 0) continue;
            double w = near * residents[other.Id].Count;
            for (int i = 0; i < sum.Length; i++) sum[i] += w * theirs[i];
            weight += w;
            nearness = Math.Max(nearness, near);
        }
        if (weight <= 0) return;
        for (int i = 0; i < values.Length; i++)
            values[i] = CultureModel.Toward(values[i], values[i] + sum[i] / weight - profile[i], rules.ContactPerYear * nearness);
    }

    private static void MoveReferences(CultureModel model, CultureLedger ledger, List<City> cities, Dictionary<CityId, List<Npc>> residents)
    {
        foreach (var culture in ledger.Cultures)
        {
            var sum = new double[model.AxisCount];
            double people = 0;
            foreach (var city in cities)
            {
                if (city.Culture.Dominant != culture.Id || residents[city.Id].Count == 0) continue;
                for (int i = 0; i < sum.Length; i++) sum[i] += (double)city.Culture.Values![i] * residents[city.Id].Count;
                people += residents[city.Id].Count;
            }
            if (people <= 0) continue; // ninguém mais vive assim: a referência fica como lembrança
            culture.Reference = [.. culture.Reference.Select((v, i) => CultureModel.Toward(v, sum[i] / people, model.Rules.ReferencePerYear))];
        }
    }

    /// <summary>Cisão: só com a maioria dos moradores mais perto do novo povo que do antigo. O idioma fica (quem fala a língua da
    /// cultura-mãe passa a tê-la gravada); muda, se mudar, pela criação das gerações seguintes.</summary>
    private static void Split(WorldState world, TickContext ctx, CultureModel model, CultureLedger ledger, City city, List<Npc> people)
    {
        if (city.Culture is not { Values: { } profile, Dominant: { } old }) return;
        var reference = ledger.Find(old)!.Reference;
        double distance = CultureModel.Distance(profile, reference) * 100;
        int years = distance > model.Rules.SplitDistance ? city.Culture.YearsApart + 1 : 0;
        if (years != city.Culture.YearsApart) city.SetCulture(city.Culture with { YearsApart = years });
        if (years < model.Rules.SplitYears || people.Count < model.Rules.SplitMinResidents) return;

        var converts = people.Where(n => n.Culture.Id == old
            && CultureModel.Distance(n.CultureValues!, profile) < CultureModel.Distance(n.CultureValues!, reference)).ToList();
        if (converts.Count * 2 <= people.Count) return;

        int id = NextCultureId(world, ledger);
        var born = ledger.Ensure(id, _ => [.. profile]);
        (born.Parent, born.City, born.FoundedAtTick) = (old, city.Id.Value, ctx.CurrentTick);
        if (world.PopulationCatalog.CultureIds.Count > 0)
        {
            world.PopulationCatalog.CultureIds.Add(id);
            world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.PopulationCatalog));
        }
        foreach (var npc in converts)
        {
            if (npc.NativeLanguage is null && npc.Development is null) npc.SetNativeLanguage(npc.Culture);
            npc.AdoptCulture(new CultureId(id));
        }
        Denominating.AtBirth(world, ctx, Denominating.OfCulture(id), id, null);
        long? cause = city.Culture.MarkEvent;
        city.SetCulture(city.Culture with { Dominant = id, YearsApart = 0, MarkEvent = null, MarkPush = 0 });
        ctx.LogEvent(WorldEventKind.CultureEmerged,
            $"{id}|{city.Id.Value}|{old}|{distance.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}|{converts.Count}",
            sourceSystem: SystemName, causeEventId: cause);
    }

    private static int NextCultureId(WorldState world, CultureLedger ledger)
    {
        int max = ledger.Cultures.Count == 0 ? 0 : ledger.Cultures[^1].Id;
        foreach (int id in world.PopulationCatalog.CultureIds) max = Math.Max(max, id);
        return max + 1;
    }

    /// <summary>Quem cria a criança: os adultos e idosos vivos da casa dela, parentes ou não (a mesma gente de quem ela aprende a falar).</summary>
    internal static IEnumerable<Npc> CaregiversOf(WorldState world, Npc child) =>
        child.Household is not { } home || world.FindHousehold(home) is not { } household ? []
            : household.Members.Where(id => id != child.Id).Select(world.FindNpc).OfType<Npc>()
                .Where(m => m is { IsAlive: true, CultureValues: not null } && !IsChild(world, m));

    private static double[]? CaregiverMean(WorldState world, Npc child) =>
        Mean(CaregiversOf(world, child).Select(m => m.CultureValues!), world.CultureModel!.AxisCount);

    private static double[]? PeerMean(WorldState world, CultureRules rules, Npc npc)
    {
        if (rules.PeersPerYear <= 0 || world.RelationshipsFrom(npc.Id) is not { } ties) return null;
        var targets = world.RelationshipTargetsOf(npc.Id);
        var peers = new List<int[]>();
        for (int i = 0; i < ties.Count; i++)
            if (ties[i].Affection >= rules.PeerMinAffection && world.FindNpc(targets[i]) is { IsAlive: true, CultureValues: { } values })
                peers.Add(values);
        return Mean(peers, world.CultureModel!.AxisCount);
    }

    internal static bool IsChild(WorldState world, Npc npc) =>
        world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Child;

    /// <summary>Média por eixo; as somas são de inteiros, então a ordem de quem soma não muda o resultado.</summary>
    private static double[]? Mean(IEnumerable<int[]> all, int axes)
    {
        var sum = new long[axes];
        int count = 0;
        foreach (var values in all)
        {
            for (int i = 0; i < axes; i++) sum[i] += values[i];
            count++;
        }
        return count == 0 ? null : [.. sum.Select(s => (double)s / count)];
    }

    private static int? Majority(List<Npc> people)
    {
        var counts = new SortedDictionary<int, int>();
        foreach (var npc in people) counts[npc.Culture.Id] = counts.GetValueOrDefault(npc.Culture.Id) + 1;
        int? best = null;
        foreach (var (id, n) in counts)
            if (best is not { } b || n > counts[b]) best = id;
        return best;
    }
}
