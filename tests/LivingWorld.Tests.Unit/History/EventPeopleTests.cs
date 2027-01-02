using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.History;

/// <summary>#969, #970: casa, oficina, obra, doença, cidade, quantia e evento do céu numeram cada um na sua conta. O número deles nunca entra no registro
/// como o da pessoa que tem o mesmo.</summary>
public class EventPeopleTests
{
    [Fact]
    public void Every_kind_of_event_declares_where_its_people_are()
    {
        Assert.DoesNotContain(Enum.GetValues<WorldEventKind>(), kind => EventPeople.FieldsOf(kind) is null);
    }

    /// <summary>O formato documentado em <see cref="WorldEventKind"/> é a outra ponta: campo com gente tem nome de gente, e o que começa por uma pessoa
    /// a declara. Nome novo de campo reprova até alguém dizer se é de gente ou de coisa.</summary>
    [Fact]
    public void The_people_of_every_kind_match_the_documented_payload()
    {
        var wrong = new List<string>();
        int read = 0;
        foreach (var (kind, fields) in DocumentedPayloads())
        {
            read++;
            if (EventPeople.FieldsOf(kind) is not { } people) continue; // o teste de cima já reprova
            if (!People.Contains(fields[0]) && !Things.Contains(fields[0])) wrong.Add($"{kind}: '{fields[0]}' é de gente ou de coisa?");
            if (People.Contains(fields[0]) && !people.Contains(0)) wrong.Add($"{kind}: começa por '{fields[0]}' e não a declara");
            wrong.AddRange(people.Where(i => i >= fields.Length || !People.Contains(fields[i])).Select(i => $"{kind}: o campo {i} não é de gente"));
        }

        Assert.Empty(wrong);
        Assert.True(read > 80, $"só {read} formatos lidos");
    }

    /// <summary>Todos os tipos, um a um: o número de uma pessoa viva posto em cada campo que não é de gente nunca a leva ao fato.</summary>
    [Fact]
    public void No_kind_gives_a_fact_to_the_person_whose_number_is_in_another_field()
    {
        var world = World(threshold: 0);
        var ids = world.Npcs.Where(n => n.IsAlive).Select(n => n.Id).Order(Comparer<NpcId>.Create((a, b) => a.Value.CompareTo(b.Value))).Take(2).ToList();
        var (stranger, person) = (ids[0], ids[1]);
        var wrong = new List<WorldEventKind>();
        foreach (var kind in Enum.GetValues<WorldEventKind>().Where(k => !EventPeople.OfHouse(k) && EventPeople.FieldsOf(k) is not null))
        {
            var fields = EventPeople.FieldsOf(kind)!;
            string payload = string.Join('|', Enumerable.Range(0, 12).Select(i => fields.Contains(i) ? person.Value : stranger.Value));
            var fact = SignificanceCalculator.TryRecord(new WorldEvent(1, kind, payload), world, world.HistoryRules).Value!;
            if (fact.Participants.Count != fields.Length || fact.Participants.Any(p => p != person)) wrong.Add(kind);
        }

        Assert.Empty(wrong);
    }

    /// <summary>#991: o que um fez ao outro é da vida dos dois, com quem fez primeiro; e o sequestro que acaba, a criança deixada e a pessoa achada também são de dois.</summary>
    [Theory]
    [InlineData(WorldEventKind.Assault, "{0}|{1}|raiva|12|ferido|0|0")]
    [InlineData(WorldEventKind.DomesticViolence, "{0}|{1}|cônjuge|raiva|10|ferido|0|0")]
    [InlineData(WorldEventKind.Kidnapped, "{0}|{1}|resgate|vida|50|0|0")]
    [InlineData(WorldEventKind.SexualAssault, "{0}|{1}|vida|0|0|0")]
    [InlineData(WorldEventKind.KidnappingEnded, "{0}|{1}|solta|3|0|0")]
    [InlineData(WorldEventKind.ChildAbandoned, "{0}|{1}|4")]
    [InlineData(WorldEventKind.DisappearedFound, "{0}|{1}|3")]
    public void What_one_did_to_another_is_in_the_life_of_both(WorldEventKind kind, string payload)
    {
        var world = World(threshold: 0.4); // o dos mundos do menu
        var adults = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 18).Take(2).ToList();
        Ctx(world).LogEvent(kind, string.Format(payload, adults[0].Id.Value, adults[1].Id.Value), sourceSystem: "teste");

        var fact = Assert.Single(world.Facts);
        Assert.Equal([adults[0].Id, adults[1].Id], fact.Participants);
        Assert.All(adults, a => Assert.Contains(fact.Id, world.HistoryIndex.ByEntity(a.Id)));
    }

    [Fact]
    public void A_victim_under_age_is_never_written_in_such_a_fact()
    {
        var world = World(threshold: 0.4);
        var adult = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 18);
        var minor = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) < 18);
        Ctx(world).LogEvent(WorldEventKind.SexualAssault, $"{adult.Id.Value}|{minor.Id.Value}|x|0|0|0", sourceSystem: "teste");
        Assert.Equal([adult.Id], Assert.Single(world.Facts).Participants);
    }

    /// <summary>#991: o que veio do céu vira relato quando morre a última pessoa que já tinha nascido, e o fato não guarda ninguém.</summary>
    [Fact]
    public void What_came_from_the_sky_is_told_only_after_the_last_who_lived_it_dies()
    {
        var world = World();
        world.CurrentDate = WorldDate.FromHours(world.Calendar, 100);
        var ctx = Ctx(world);
        ctx.LogEvent(WorldEventKind.AsteroidImpact, "1|1|1|0", sourceSystem: "cosmos");
        var fact = Assert.Single(world.Facts);
        Assert.Empty(fact.Participants);

        var old = world.Npcs.Where(n => n.IsAlive).ToList();
        Assert.All(old, n => Assert.True(n.BirthDate.TotalHours <= fact.Tick));
        foreach (var npc in old.SkipLast(1)) LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(world, ctx, npc, WorldEventKind.OldAge);
        Assert.DoesNotContain(Reports(world), f => f == fact.Id.Value);
        LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(world, ctx, old[^1], WorldEventKind.OldAge);
        Assert.Contains(Reports(world), f => f == fact.Id.Value);

        static IEnumerable<long> Reports(WorldState world) => world.Scheduler.Snapshot()
            .Where(e => e.SystemName == LivingWorld.Simulation.History.Distortion.FactToReportConversionScheduler.SystemName).Select(e => long.Parse(e.Payload!.Split('|')[0]));
    }

    [Fact]
    public void An_outbreak_begins_in_the_life_of_patient_zero_and_ends_as_a_fact_of_the_city()
    {
        var world = World(threshold: 0);
        var zero = world.Npcs.First(n => n.IsAlive && n.Id.Value != 2);
        var city = world.Cities.First().Id;

        Ctx(world).LogEvent(WorldEventKind.OutbreakStarted, $"2|{zero.Id.Value}|{city.Value}", sourceSystem: "OutbreakSystem");
        Ctx(world).LogEvent(WorldEventKind.OutbreakEnded, $"2|{city.Value}|10", sourceSystem: "OutbreakSystem");

        Assert.Equal([zero.Id], world.Facts[0].Participants);
        Assert.Empty(world.Facts[1].Participants);
        Assert.All(world.Facts, f => Assert.Equal(city, f.Location));
    }

    /// <summary>#115: o povo novo não cita ninguém, e ainda assim entra na história do mundo padrão, na cidade dele.</summary>
    [Fact]
    public void A_new_people_enters_the_history_of_its_city_and_not_of_the_person_with_its_number()
    {
        var world = World();
        var (person, city) = (world.Npcs.First(n => n.IsAlive), world.Cities.First().Id);

        Ctx(world).LogEvent(WorldEventKind.CultureEmerged, $"{person.Id.Value}|{city.Value}|1|4.2|60", sourceSystem: "CultureSystem");

        var fact = Assert.Single(world.Facts);
        Assert.Empty(fact.Participants);
        Assert.Equal(city, fact.Location);
    }

    /// <summary>#96: o ofício novo é da história de quem primeiro viveu dele, e o esquecido, da cidade; nunca da pessoa que tem o número do ofício.</summary>
    [Fact]
    public void A_new_trade_belongs_to_its_founder_and_a_forgotten_one_to_the_city()
    {
        var world = World(); // o limiar do mundo padrão
        var alive = world.Npcs.Where(n => n.IsAlive).Take(2).ToList();
        var (founder, other, city) = (alive[0], alive[1], world.Cities.First().Id);

        Ctx(world).LogEvent(WorldEventKind.TradeEmerged, $"{other.Id.Value}|7|{city.Value}|{founder.Id.Value}|a:SiteWork", sourceSystem: "TradeEmergenceSystem");
        Ctx(world).LogEvent(WorldEventKind.TradeForgotten, $"{other.Id.Value}|7|{city.Value}|-1|a:SiteWork", sourceSystem: "TradeEmergenceSystem");

        Assert.Equal([WorldEventKind.TradeEmerged, WorldEventKind.TradeForgotten], world.Facts.Select(f => f.Kind));
        Assert.Equal([founder.Id], world.Facts[0].Participants);
        Assert.Empty(world.Facts[1].Participants);
        Assert.All(world.Facts, f => Assert.Equal(city, f.Location));
    }

    /// <summary>#61: a ideologia é de quem a funda e de quem adere (e de quem lha contou); o fim dela e a linhagem nova são da cidade; o nome, de quem o deu.</summary>
    [Fact]
    public void An_ideology_a_lineage_and_a_name_belong_to_who_made_them_and_never_to_the_person_with_their_number()
    {
        var world = World(threshold: 0);
        var alive = world.Npcs.Where(n => n.IsAlive).Take(3).ToList();
        var (founder, follower, other, city) = (alive[0].Id, alive[1].Id, alive[2].Id, world.Cities.First().Id);
        void Log(WorldEventKind kind, string payload) => Ctx(world).LogEvent(kind, payload, sourceSystem: "teste");

        Log(WorldEventKind.IdeologyFounded, $"{other.Value}|{founder.Value}|{city.Value}|x+,y-");
        Log(WorldEventKind.IdeologyAdopted, $"{other.Value}|{follower.Value}|{founder.Value}");
        Log(WorldEventKind.IdeologyFaded, $"{other.Value}|{city.Value}|9");
        Log(WorldEventKind.LineageSplit, $"{other.Value}|0|{city.Value}|30|310");
        Log(WorldEventKind.ThingNamed, $"{founder.Value}|1|ideology:{other.Value}|77");
        Log(WorldEventKind.ThingNamed, $"-1|1|culture:{other.Value}|78");

        Assert.Equal([[founder], [follower, founder], [], [], [founder], []], world.Facts.Select(f => f.Participants.ToArray()));
        Assert.All(world.Facts.Take(4), f => Assert.Equal(city, f.Location));
    }

    [Theory]
    [InlineData(WorldEventKind.Evicted, "")]
    [InlineData(WorldEventKind.HouseAbandoned, "")]
    [InlineData(WorldEventKind.BuildingBurned, "1|1|2|1|")] // #210: a casa vem depois do prédio, do lugar e do foco
    public void What_happens_to_a_house_is_recorded_for_its_people_and_not_for_the_person_with_its_number(WorldEventKind kind, string before)
    {
        var world = World();
        var home = world.Households.First(h => h.Members.Count > 0
            && world.FindNpc(new NpcId(h.Id.Value)) is { IsAlive: true } && !h.Members.Contains(new NpcId(h.Id.Value)));

        Ctx(world).LogEvent(kind, $"{before}{home.Id.Value}|1|2", sourceSystem: "teste");

        var fact = Assert.Single(world.Facts); // o limiar é o do carregador de cenários
        Assert.Equal(home.Members, fact.Participants);
        Assert.Equal(world.FindNpc(home.Members[0])!.City, fact.Location);
    }

    [Theory]
    [InlineData(WorldEventKind.ResourceLost, "1|1|5")]
    [InlineData(WorldEventKind.Minted, "1|motivo")]
    [InlineData(WorldEventKind.Destroyed, "1|motivo")]
    [InlineData(WorldEventKind.BookLost, "1|10")]
    [InlineData(WorldEventKind.OutbreakEnded, "1|cidade|3")]
    [InlineData(WorldEventKind.CombatRound, "1|2|3|4")]
    [InlineData(WorldEventKind.BuildWorkDone, "1|cidade|casa|2|3|4|5|6|7|8")]
    [InlineData(WorldEventKind.StreetWorkStarted, "1|cidade|1|0|2|3|tesouro|4|5")]
    [InlineData(WorldEventKind.AuthoredWorkplaceFounded, "1|cidade|2|3|4")]
    [InlineData(WorldEventKind.AsteroidImpact, "1|2|3|4")]
    [InlineData(WorldEventKind.GridFailure, "1|2|3")]
    [InlineData(WorldEventKind.WorldEnded, "1|StellarDeath")]
    [InlineData(WorldEventKind.SkySign, "1|Comet|500")]
    [InlineData(WorldEventKind.SettlementFounded, "1|2|-1|novo")] // -1 = ninguém fundou
    [InlineData(WorldEventKind.ProfitDrawn, "1|city-2|3")]
    [InlineData(WorldEventKind.WindStorm, "1|2")]
    [InlineData(WorldEventKind.GranarySale, "1|2|3|4|5")]
    [InlineData(WorldEventKind.DistantWorldEnded, "1|2|3|4|5|6|7")]
    [InlineData(WorldEventKind.StrangerFell, "1|2|3|4|5|6|7|8|9")]
    [InlineData(WorldEventKind.StrangerLost, "1|died")]
    [InlineData(WorldEventKind.RelicFell, "1|2|3|4")]
    [InlineData(WorldEventKind.StructureDamaged, "1|cidade|100|0|2|3")] // 0 = ninguém, foi o vento
    public void What_is_not_about_people_names_nobody(WorldEventKind kind, string payload)
    {
        var world = World(threshold: 0);

        Ctx(world).LogEvent(kind, payload, sourceSystem: "teste");

        var fact = Assert.Single(world.Facts);
        Assert.Empty(fact.Participants);
        Assert.Null(fact.Location);
    }

    [Theory]
    [InlineData(WorldEventKind.OutbreakStarted, "1|5|cidade")]
    [InlineData(WorldEventKind.VentureFounded, "1|5|poupanca|10|0|0|-")]
    [InlineData(WorldEventKind.WorkplaceBankrupt, "1|5|10|10|0|2|city-1")]
    [InlineData(WorldEventKind.ProfitDrawn, "1|5|10")]
    [InlineData(WorldEventKind.LoanGranted, "1|npc-2|rico|5|abertura|10|10|1|12|0")]
    [InlineData(WorldEventKind.LoanRepaid, "1|5|npc-2|10")]
    [InlineData(WorldEventKind.LoanDefaulted, "1|5|npc-2|10|0|penhora")]
    [InlineData(WorldEventKind.LeavingsLeft, "1|5|-1|2|3|4|5|0")]
    [InlineData(WorldEventKind.LeavingsCollected, "1|5|2|3|0|achado")]
    [InlineData(WorldEventKind.StructureDamaged, "1|cidade|100|5|2|3")]
    [InlineData(WorldEventKind.WorkMaterialArrived, "1|cidade|casa|2|3|1|4|5|natureza")]
    [InlineData(WorldEventKind.SettlementFounded, "cidade|mae|5|novo")]
    public void When_the_first_number_is_a_thing_the_fact_names_the_person_that_comes_after(WorldEventKind kind, string payload)
    {
        var world = World(threshold: 0);

        Ctx(world).LogEvent(kind, payload, sourceSystem: "teste");

        Assert.Equal([new NpcId(5)], Assert.Single(world.Facts).Participants);
    }

    /// <summary>#1166: a reação a uma passagem entra na vida de quem reagiu e de quem atravessava.</summary>
    [Fact]
    public void A_witnessed_passage_names_who_reacted_and_who_was_crossing()
    {
        var world = World(threshold: 0);

        Ctx(world).LogEvent(WorldEventKind.PassageWitnessed, "5|7|Light|Flee|Open", sourceSystem: "teste");

        Assert.Equal([new NpcId(5), new NpcId(7)], Assert.Single(world.Facts).Participants);
    }

    [Theory]
    [InlineData(WorldEventKind.AsteroidImpact, "999999|2|3|4")]
    [InlineData(WorldEventKind.GridFailure, "1|2|3")]
    [InlineData(WorldEventKind.WorldEnded, "1|StellarDeath")]
    [InlineData(WorldEventKind.DistantWorldEnded, "999999|StellarDeath|3|4|5|6|7")]
    public void What_comes_from_the_sky_still_enters_the_record_of_a_scenario(WorldEventKind kind, string payload)
    {
        var world = World();

        Ctx(world).LogEvent(kind, payload, sourceSystem: "teste");

        Assert.Equal(kind, Assert.Single(world.Facts).Kind);
    }

    /// <summary>O corte barato antes de ler o payload nunca descarta o que a conta inteira guardaria.</summary>
    [Fact]
    public void The_early_cut_never_drops_what_the_full_reading_would_keep()
    {
        var world = World(threshold: 0);
        var home = world.Households.MaxBy(h => h.Members.Count)!;
        var alive = world.Npcs.First(n => n.IsAlive).Id.Value;
        string people = string.Join('|', Enumerable.Repeat(alive, 9));
        foreach (var kind in Enum.GetValues<WorldEventKind>())
        {
            string payload = EventPeople.OfHouse(kind) ? $"{home.Id.Value}|1" : people;
            double weight = SignificanceCalculator.Compute(new WorldEvent(1, kind, payload), world, world.HistoryRules);
            Assert.True(SignificanceCalculator.CanMeetThreshold(kind, HistoryRules.Default with { SkeletonSignificanceThreshold = weight }), kind.ToString());
        }
    }

    private static readonly HashSet<string> People =
    [
        "quemAtendeId", "npcId", "npcIds", "quemContouId", "npcAId", "spouseAId", "pretendenteId", "candidatoId", "fundadorId", "attackerId", "defenderId", "childId", "hostId", "ajudanteId",
        "compradorId", "mortoId", "pacienteZeroId", "ladraoId", "criancaId", "quemSaiuId", "infielId", "traidoId", "aprendizId", "maeId", "donoId",
        "autorId", "agressorId", "denuncianteId", "acusadoId", "herdeiroId", "vitimaId", "tomadorId", "pagadorId", "quemId", "quem", "observadorId", "buscadorId",
        "quemVoltouId", "fantasmaId", "criançaId", "vendedorId", "paiId", "quemSoubeId", "quemAtravessaId", "spouseBId", "npcBId", "caçadorId", "deId", "paraId", "quemDecidiuId", "doenteId",
        "jovemId", "chefeId", "quemDáId", "filhoId", "cônjugeId", // #192
        "quemEsperaId", "quemNãoRespondeId", // #1186
        "liderId", "novoLiderId", "antigoLiderId", "juizId", "idosoId", "acolhedorId", "donoDaCasaId", "testemunhaId",
        "quemPede", "quemOuviu", "quemFezId", "paraQuemId",
        "mestreId", // #1444
        "quemProcuraId", "quemTrataId", "quemChamouId", "corpoId", // #208
        "visitanteId", "presoId", // #1022
    ];

    private static readonly HashSet<string> Things =
    [
        "x", "poçoId", "motivo", "reportId", "bookId", "correctsFactId", "cidadeId", "encounterId", "plantId", "doençaId", "domicilioId", "localId", "oficinaId",
        "viagemId", "fall", "casaId", "emprestimoId", "espolioId", "obraId", "eventoId", "causa", "prédioId", "ventoEmDécimosDeMetroPorSegundo", "animalId", "bem", "parcelaId", "focoId",
        "fazendaId", "escolaId", "culturaNovaId", "organizacaoId", "ofícioId", "linhagemId", "ideologiaId", "matériaId",
    ];

    private static IEnumerable<(WorldEventKind Kind, string[] Fields)> DocumentedPayloads()
    {
        string source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "LivingWorld.Domain", "History", "WorldEventKind.cs"));
        var doc = new System.Text.StringBuilder();
        foreach (string line in source[source.IndexOf('{')..].Split('\n').Select(l => l.Trim()))
        {
            if (line.StartsWith("///", StringComparison.Ordinal)) { doc.Append(' ').Append(line[3..].Trim()); continue; }
            if (!Enum.TryParse<WorldEventKind>(line.TrimEnd(','), out var kind)) continue;
            var format = System.Text.RegularExpressions.Regex.Match(doc.ToString(), @"payload:?\s*(?:<c>)?\s*([\p{L}]+[^<]*)");
            doc.Clear();
            if (format.Success)
                yield return (kind, [.. format.Groups[1].Value.Split('|').Select(f => System.Text.RegularExpressions.Regex.Match(f, @"^[\p{L}]+").Value)]);
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md"))) dir = dir.Parent;
        return dir!.FullName;
    }

    private static WorldState World(double threshold = 0.4) =>
        ScenarioRunner.Create(7, initialPopulation: 20, historyRules: HistoryRules.Default with { SkeletonSignificanceThreshold = threshold }).World;

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);
}
