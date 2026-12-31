using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Lineages;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>O corpo do viajante, do jeito que o snapshot o grava, reescrito para o universo em que ele chega. Todo instante guardado
/// anda o que o calendário pulou: a idade, a fome e a gestação são as da partida, em qualquer data. O que era do lugar (casa, emprego,
/// laço, ação em curso) fica para trás.</summary>
internal static class TravelerBody
{
    /// <summary>O que pertence ao lugar, não ao corpo: um estranho chega sem isto.</summary>
    private static readonly string[] OfThePlace =
    [
        nameof(Npc.Household), nameof(Npc.HomelessSince), nameof(Npc.Spouse), nameof(Npc.CourtingWith), nameof(Npc.Union), nameof(Npc.Employer),
        nameof(Npc.Mentor), nameof(Npc.LastJobChangeTick), nameof(Npc.PlayerCharacterOf), nameof(Npc.PresumedDeadAtTick), nameof(Npc.Inheritance),
        nameof(Npc.MaterializedAtTick), nameof(Npc.Service), nameof(Npc.Engagement),
    ];

    /// <summary>O instante que ele vivia: ação, trajeto, combate e quem o conduzia.</summary>
    private static readonly string[] OfTheMoment =
    [
        nameof(Npc.CurrentAction), nameof(Npc.ActionPhaseMs), nameof(Npc.CurrentIntent), nameof(Npc.IntentStartedTick), nameof(Npc.IntentTarget),
        nameof(Npc.IntentStatus), nameof(Npc.TravelPurpose), nameof(Npc.TravelLegEndMs), nameof(Npc.TravelLegTo), nameof(Npc.TravelStand), nameof(Npc.TravelFrom), nameof(Npc.TravelCarryMs),
        nameof(Npc.StepReadyAtMs), nameof(Npc.Fine), nameof(Npc.JumpUntilMs), nameof(Npc.Combat), nameof(Npc.BodyTask), nameof(Npc.UseQueue),
        nameof(Npc.Interior), nameof(Npc.ControllerId), nameof(Npc.ControlledAction), nameof(Npc.ControlledPowerId), nameof(Npc.ControlMode),
        nameof(Npc.Captive), nameof(Npc.Will), nameof(Npc.DisappearedAtTick), nameof(Npc.AwaySinceMs), nameof(Npc.ArrivedAtTick), nameof(Npc.Wallet),
        nameof(Npc.Arms), nameof(Npc.CarriedBy), nameof(Npc.PaidNight),
    ];

    internal static JsonObject Of(Npc npc) => JsonSerializer.SerializeToNode(npc, WorldSnapshot.SnapshotJsonOptions)!.AsObject();

    /// <summary>O corpo na partida. Os genes do povo vão escritos: o do fundador é lido da semente do mundo (#61), e noutro universo seria outro.</summary>
    internal static JsonObject Leaving(WorldState world, Npc npc)
    {
        var body = Of(npc);
        if (world.LineageRules is not null) body[nameof(Npc.LineageGenome)] = LineageGenes.Of(world, npc);
        return body;
    }

    /// <summary>O corpo pronto para nascer em <paramref name="world"/> com <paramref name="id"/>. Com <paramref name="own"/> (o corpo que
    /// ele deixou aqui), a casa, a família e o ofício são os de lá; sem ele, chega estranho.</summary>
    internal static Npc Rebuild(WorldState world, TravelerCapsule capsule, NpcId id, Npc? own, Func<long, long?> samePerson, List<LeftBehind> lost, out ForeignKnowledge? waiting)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var body = Shift((JsonObject)capsule.Body.DeepClone(), now - capsule.LeftAtMs, world.Calendar);
        foreach (string name in OfTheMoment) body.Remove(name);
        var left = own is null ? null : Of(own);
        foreach (string name in OfThePlace)
        {
            body.Remove(name);
            if (left?[name] is { } kept) body[name] = kept.DeepClone();
        }
        body[nameof(Npc.Id)] = Json(id);
        body[nameof(Npc.ActionStartedAtTick)] = world.CurrentDate.TotalHours;
        body[nameof(Npc.City)] = Json(own?.City ?? world.Cities.OrderBy(c => c.Id.Value).First().Id);
        body[nameof(Npc.CurrentLocation)] = Json(own?.CurrentLocation ?? world.Cities.OrderBy(c => c.Id.Value).First().Location);
        Relate(body, left, samePerson, SameMap(world, capsule));
        HeardAbroad.Relate(world, capsule, body, id, own, samePerson, SameMap(world, capsule), WorldMillis.ToHourFloor(now - capsule.LeftAtMs));
        // #61: a linhagem é um registro do livro de cada universo; a que aqui não existe conta como a de todos (0). Os genes ficam: os filhos dizem
        if (left?[nameof(Npc.Lineage)] is { } lineage) body[nameof(Npc.Lineage)] = lineage.DeepClone();
        else if (!SameMap(world, capsule) || world.LineageBook?.Find(body[nameof(Npc.Lineage)]?.GetValue<int>() ?? 0) is null) body.Remove(nameof(Npc.Lineage));
        waiting = Translate(world, capsule, body, left, lost);
        return body.Deserialize<Npc>(WorldSnapshot.SnapshotJsonOptions)!;
    }

    private static JsonNode Json<T>(T value) => JsonSerializer.SerializeToNode(value, WorldSnapshot.SnapshotJsonOptions)!;

    /// <summary>Quem o corpo cita por id só continua citado se for a mesma pessoa aqui (ids de outra história são de outra gente).</summary>
    private static void Relate(JsonObject body, JsonObject? left, Func<long, long?> samePerson, bool sameMap)
    {
        foreach (string parent in new[] { nameof(Npc.MotherId), nameof(Npc.FatherId) })
        {
            var known = left?[parent] ?? (body[parent]?["Value"] is { } id && samePerson(id.GetValue<long>()) is { } same ? Json(new NpcId(same)) : null);
            body[parent] = known?.DeepClone();
        }
        var rearedBy = left?[nameof(Npc.SocialFather)] ?? body[nameof(Npc.SocialFather)]; // #173: quem o cria, pela mesma conta
        body.Remove(nameof(Npc.SocialFather));
        if (rearedBy?.DeepClone() is JsonObject reared && (left?[nameof(Npc.SocialFather)] is not null ? reared["Father"]!.GetValue<long>() : samePerson(reared["Father"]!.GetValue<long>())) is { } raises)
        {
            reared["Father"] = raises;
            body[nameof(Npc.SocialFather)] = reared;
        }
        if (body["Reproduction"]?["Pregnancy"] is JsonObject pregnancy && pregnancy["FatherId"] is { } father)
            pregnancy["FatherId"] = samePerson(father.GetValue<long>()) ?? Nobody;
        if (body["Psyche"]?["Memories"] is JsonArray lived)
        {
            var mine = (left?["Psyche"]?["Memories"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
            foreach (var memory in lived.OfType<JsonObject>())
            {
                var known = mine.Find(m => SameEpisode(m, memory));
                memory["Other"] = known?["Other"]!.GetValue<long>() ?? samePerson(memory["Other"]!.GetValue<long>()) ?? 0;
                if (known is null && sameMap) continue;
                memory.Remove("Place"); // o lugar é do mapa de lá; o que já era daqui volta a ter o seu
                if (known?["Place"] is { } place) memory["Place"] = place.DeepClone();
            }
        }
        if (body["Psyche"] is JsonObject psyche)
        {
            var beliefs = new JsonArray();
            foreach (var belief in (psyche["Beliefs"] as JsonArray ?? []).OfType<JsonObject>().Where(Fits))
            {
                var here = (JsonObject)belief.DeepClone();
                if (Person(belief) is not Knowledge.Nobody and var id) here["Person"] = samePerson(id)!.Value;
                beliefs.Add(here);
            }
            foreach (var waited in (left?["Psyche"]?["Beliefs"] as JsonArray ?? []).OfType<JsonObject>().Where(b => !Fits(b))) beliefs.Add(waited.DeepClone()); // lá não queria dizer nada: não a esqueceu
            psyche.Remove("Beliefs");
            if (beliefs.Count > 0) psyche["Beliefs"] = beliefs;
        }

        static long Person(JsonObject belief) => belief["Person"]!.GetValue<long>();
        bool Fits(JsonObject belief) => (sameMap || belief["Place"] is null) && (Person(belief) == Knowledge.Nobody || samePerson(Person(belief)) is not null);
        foreach (string list in new[] { "Moments", "Wishes" }) // aqui o alvo é id + 1 (0 = ninguém)
            if (body["Moods"]?[list] is JsonArray moods)
                foreach (var mood in moods.OfType<JsonObject>())
                    mood["Other"] = mood["Other"]!.GetValue<long>() is > 0 and var other && samePerson(other - 1) is { } same ? same + 1 : 0;
        if (body["Wardrobe"] is JsonObject wardrobe)
        {
            wardrobe.Remove("Trip"); // a loja e a encomenda ficaram lá
            wardrobe.Remove("Orders");
            wardrobe.Remove("LastBuyDay");
        }
    }

    /// <summary>Pai que não existe neste universo.</summary>
    internal const long Nobody = -1;

    /// <summary>A lembrança que ele já tinha ao sair daqui (o mesmo tipo, no mesmo dia): quem estava nela é quem estava.</summary>
    private static bool SameEpisode(JsonObject a, JsonObject b) =>
        a["Kind"]!.ToJsonString() == b["Kind"]!.ToJsonString() && Math.Abs(a["Tick"]!.GetValue<long>() - b["Tick"]!.GetValue<long>()) <= 24;

    /// <summary>Cultura, ofício e recurso são números de catálogo: em outro período querem dizer outra coisa. Entre universos de mesma
    /// raiz ou mesmo período valem os mesmos; senão passa o que as chaves dos dois mundos dizem (#756), e sem elas a prática do ofício
    /// não se traduz. O que não passou vai para <paramref name="lost"/>; devolve o que ela sabe e aqui não existe.</summary>
    private static ForeignKnowledge? Translate(WorldState world, TravelerCapsule capsule, JsonObject body, JsonObject? left, List<LeftBehind> lost)
    {
        var catalog = world.PopulationCatalog;
        bool sameWords = SameWords(world, capsule);
        int culture = body[nameof(Npc.Culture)]!["Id"]!.GetValue<int>();
        if (!sameWords || !catalog.IsValidCulture(new CultureId(culture)))
            body[nameof(Npc.Culture)] = left?[nameof(Npc.Culture)]?.DeepClone() ?? Json(world.Npcs.FirstOrDefault(n => n.IsAlive)?.Culture ?? new CultureId(culture));
        var profession = body[nameof(Npc.Profession)].Deserialize<ProfessionType>(WorldSnapshot.SnapshotJsonOptions);
        var words = sameWords ? null : WordTranslation.Between(capsule, world.Multiverse?.Rules.Words);
        if (left is not null) body[nameof(Npc.Profession)] = left[nameof(Npc.Profession)]!.DeepClone();
        else if (words?.Profession(profession.Id) is { } trade && catalog.IsValidProfession(new ProfessionType(trade))) body[nameof(Npc.Profession)] = Json(new ProfessionType(trade));
        else if (!sameWords || !catalog.IsValidProfession(profession))
        {
            body[nameof(Npc.Profession)] = Json(ProfessionType.None);
            if (profession != ProfessionType.None) lost.Add(new LeftBehind(LeftBehind.Profession, profession.Id, words?.NameOfProfession(profession.Id)));
        }
        if (sameWords) return capsule.Waiting;
        int carried = body[nameof(Npc.CarriedResourceId)]!.GetValue<int>();
        long quantity = body[nameof(Npc.CarriedQuantity)]!.GetValue<long>();
        if (words is not null) return TranslateBy(words, world, capsule, body, left, carried, quantity, lost);
        if (quantity > 0) lost.Add(new LeftBehind(LeftBehind.Resource, carried, null, quantity));
        foreach (var (id, value) in SkillsOf(body).OrderBy(s => s.Key))
            if (value > 0 && left is null) lost.Add(new LeftBehind(LeftBehind.Skill, id));
        body[nameof(Npc.Skills)] = left?[nameof(Npc.Skills)]?.DeepClone();
        body[nameof(Npc.Vocation)] = left?[nameof(Npc.Vocation)]?.DeepClone();
        body[nameof(Npc.PreviousProfession)] = left?[nameof(Npc.PreviousProfession)]?.DeepClone();
        body[nameof(Npc.CarriedResourceId)] = 0;
        body[nameof(Npc.CarriedQuantity)] = 0;
        return null;
    }

    private static ForeignKnowledge? TranslateBy(
        WordTranslation words, WorldState world, TravelerCapsule capsule, JsonObject body, JsonObject? left, int carried, long quantity, List<LeftBehind> lost)
    {
        var (skills, waiting) = words.Skills(SkillsOf(body), capsule.Waiting, SkillsOf(left), lost);
        body[nameof(Npc.Skills)] = Json(new SkillSet(skills));
        body[nameof(Npc.Vocation)] = left is not null ? left[nameof(Npc.Vocation)]?.DeepClone() : Taste(words, body);
        body[nameof(Npc.PreviousProfession)] = left is not null ? left[nameof(Npc.PreviousProfession)]?.DeepClone()
            : body[nameof(Npc.PreviousProfession)]?["Id"]?.GetValue<int>() is { } before && words.Profession(before) is { } then ? Json(new ProfessionType(then)) : null;
        int? here = quantity > 0 ? ResourceHere(words, world, carried, quantity, lost) : null;
        body[nameof(Npc.CarriedResourceId)] = here ?? 0;
        body[nameof(Npc.CarriedQuantity)] = here is null ? 0 : quantity;
        return waiting;
    }

    /// <summary>Um recurso de lá, no número daqui; nulo = não passa, e fica dito em <paramref name="lost"/>.</summary>
    internal static int? ResourceHere(WordTranslation words, WorldState world, int resource, long quantity, List<LeftBehind> lost)
    {
        if (words.Resource(resource) is { } here && world.Map.Catalog.IsValidResource(new ResourceType(here))) return here;
        lost.Add(new LeftBehind(LeftBehind.Resource, resource, words.NameOfResource(resource), quantity));
        return null;
    }

    private static IEnumerable<KeyValuePair<int, double>> SkillsOf(JsonObject? body) =>
        body?[nameof(Npc.Skills)]?.Deserialize<SkillSet>(WorldSnapshot.SnapshotJsonOptions)?.Values ?? Enumerable.Empty<KeyValuePair<int, double>>();

    /// <summary>O gosto por um ofício vai com quem o tem; por um que aqui não existe, não diz nada.</summary>
    private static JsonNode? Taste(WordTranslation words, JsonObject body)
    {
        if (body[nameof(Npc.Vocation)]?.Deserialize<VocationState>(WorldSnapshot.SnapshotJsonOptions) is not { } vocation) return null;
        var taste = new SortedDictionary<int, double>();
        foreach (var (trade, liking) in vocation.Taste.OrderBy(t => t.Key))
            if (words.Profession(trade) is { } here) taste[here] = Math.Max(liking, taste.GetValueOrDefault(here, double.MinValue));
        return Json(vocation with { Taste = taste, HouseProfession = words.Profession(vocation.HouseProfession) ?? 0 });
    }

    /// <summary>As duas histórias têm raiz comum: uma célula de lá é o mesmo lugar aqui.</summary>
    internal static bool SameMap(WorldState world, TravelerCapsule capsule) =>
        capsule.FromSeed == world.Seed || UniverseLineage.SharedUntilMs(world.Seed, world.Multiverse?.Lineage, capsule.FromSeed, capsule.FromLineage) is not null;

    /// <summary>#145: o tipo de uma lembrança, que é o que a decisão lê, só vale onde o lugar (ou a pessoa) de que ela fala existe.</summary>
    internal static bool MeansTheSame(KnowledgeKind kind, bool sameMap, bool samePerson) => kind switch
    {
        KnowledgeKind.Danger or KnowledgeKind.FoodMarket or KnowledgeKind.JobOpening => sameMap,
        KnowledgeKind.Betrayal or KnowledgeKind.Aid => samePerson,
        _ => true,
    };

    internal static bool SameWords(WorldState world, TravelerCapsule capsule) =>
        world.PeriodId == capsule.FromPeriod || UniverseLineage.SharedUntilMs(world.Seed, world.Multiverse?.Lineage, capsule.FromSeed, capsule.FromLineage) is not null;

    /// <summary>Anda todo instante guardado em <paramref name="node"/> o que o calendário pulou. Zero é "nunca" (só a referência das
    /// necessidades é sempre data).</summary>
    internal static JsonObject Shift(JsonObject node, long byMs, WorldCalendar calendar)
    {
        foreach (var (name, value) in node.ToArray())
        {
            if (value is JsonObject date && date.ContainsKey("Calendar") && date.ContainsKey("TotalHours"))
                node[name] = Json(WorldDate.FromMilliseconds(calendar, date.Deserialize<WorldDate>(WorldSnapshot.SnapshotJsonOptions).TotalMilliseconds + byMs));
            else if (value is JsonObject inner) Shift(inner, byMs, calendar);
            else if (value is JsonArray array)
            {
                bool instants = name == "Faints"; // lista de ms
                for (int i = 0; i < array.Count; i++)
                    if (array[i] is JsonObject item) Shift(item, byMs, calendar);
                    else if (instants) array[i] = array[i]!.GetValue<long>() + byMs;
            }
            else if (value is JsonValue scalar) Move(node, name, scalar, byMs);
        }
        return node;
    }

    private static readonly HashSet<string> Durations = ["WornMs", "PerUnitMs", "PlannedMs", "ActionPhaseMs", "TravelCarryMs"];

    private static void Move(JsonObject node, string name, JsonValue scalar, long byMs)
    {
        bool need = name == "TickOfLastEvent";
        if (need && scalar.TryGetValue(out string? text)) // a referência no meio da hora é gravada em texto ("123ms")
        {
            long ms = long.Parse(text.AsSpan(0, text.Length - 2), CultureInfo.InvariantCulture);
            node[name] = string.Create(CultureInfo.InvariantCulture, $"{ms + byMs}ms");
            return;
        }
        bool hours = need || (name.EndsWith("Tick", StringComparison.Ordinal) && !name.EndsWith("PerTick", StringComparison.Ordinal));
        bool millis = name.EndsWith("Ms", StringComparison.Ordinal) && !Durations.Contains(name);
        if ((!hours && !millis) || !scalar.TryGetValue(out long at) || (at == 0 && !need) || (at == -1 && millis)) return;
        node[name] = at + (hours ? WorldMillis.ToHourFloor(byMs) : byMs);
    }
}
