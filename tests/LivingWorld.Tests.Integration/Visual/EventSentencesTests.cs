using System.Text.RegularExpressions;
using LivingWorld.Api.Players;
using LivingWorld.Api.Visual.Events;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Ecology;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Integration.Visual;

/// <summary>#1465: a lista de acontecimentos conta quem, o quê e onde, e o personagem só recebe o que sabe.</summary>
public class EventSentencesTests
{
    private static readonly string[] Topics = ["familia", "trabalho", "crime", "clima", "poderes", "cidade"];

    private readonly WorldState _world = ScenarioRunner.Create(seed: 1465, initialPopulation: 60).World;

    private List<Npc> Adults => _world.Npcs.Where(n => n.IsAlive && n.AgeYears(_world.CurrentDate) >= 25).OrderBy(n => n.Id.Value).ToList();

    private Npc Child => _world.Npcs.Where(n => n.IsAlive && n.AgeYears(_world.CurrentDate) < 15).OrderBy(n => n.Id.Value).First();

    private long Now => _world.CurrentDate.TotalHours;

    private NotableVisualEvent Show(WorldEventKind kind, string payload, string source = "Test", long id = 1) =>
        Assert.Single(LivingScopeProjector.Build(_world, new VisualScope(VisualScopeKind.World, ""), [new WorldEvent(Now, kind, payload, id, SourceSystem: source)]).Events,
            e => e.EventId == id);

    [Fact]
    public void Every_kind_of_event_has_its_own_sentence_for_one_and_for_many()
    {
        var kinds = EventSentences.Default.Kinds;
        Assert.Equal(Enum.GetValues<WorldEventKind>().Order(), kinds.Keys.Order());
        foreach (var (kind, said) in kinds)
            foreach (var sentence in said.Variants.Select(v => v.Sentence).Append(said.Main).Concat(said.Young is { } y ? [y.Sentence] : []))
            {
                Assert.True(Topics.Contains(sentence.Topic), $"{kind}: assunto {sentence.Topic}");
                Assert.False(string.IsNullOrWhiteSpace(sentence.One), $"{kind} sem frase");
                Assert.True(sentence.Many.Contains("{n}") || kind == WorldEventKind.WorldEnded, $"{kind}: a frase de vários não diz quantos");
            }

        // uma frase por espécie: duas iguais seriam o mesmo texto genérico de antes; o crime reservado é o único que se repete, de propósito
        var same = kinds.GroupBy(k => k.Value.Main.One).Where(g => g.Count() > 1).SelectMany(g => g.Select(k => k.Key)).Order();
        Assert.Equal([WorldEventKind.DomesticViolence, WorldEventKind.SexualAssault], same.OrderBy(k => k.ToString()));
    }

    /// <summary>#164: o que veio da violência é reservado: a lista não cita ninguém nem chama de crime a decisão de uma família.</summary>
    [Theory]
    [InlineData(WorldEventKind.FledHome, "Alguém saiu de casa e foi morar em outro lugar")]
    [InlineData(WorldEventKind.UnwantedPregnancy, "Uma gravidez pesou numa casa")]
    [InlineData(WorldEventKind.UnwantedChild, "Uma família decidiu quem cria uma criança")]
    [InlineData(WorldEventKind.PregnancyEnded, "Uma gestação foi interrompida")] // #1436
    [InlineData(WorldEventKind.NewbornRefused, "Um recém-nascido não foi criado")]
    public void What_followed_the_violence_is_told_without_names_and_not_as_a_crime(WorldEventKind kind, string said)
    {
        var told = Show(kind, string.Join('|', Adults.Take(6).Select(n => n.Id.Value))).Told!;
        Assert.StartsWith(said, told.Text);
        Assert.Equal("familia", told.Topic);
        Assert.Null(told.People);
        Assert.DoesNotContain(Adults.Take(6), n => told.Text.Contains(n.Name));
    }

    /// <summary>Sem nada no payload, com lixo ou com gente de verdade em todos os campos, nenhuma frase sai com cara de defeito.</summary>
    [Fact]
    public void No_sentence_ever_shows_a_hole_a_code_or_a_missing_place()
    {
        string people = string.Join('|', Adults.Take(11).Select(n => n.Id.Value));
        var defect = new Regex(@"[{}\[\]|×#]|  |\s$|\s[,.:]|sem lugar|-1|99999");
        var bad = new List<string>();
        foreach (var kind in Enum.GetValues<WorldEventKind>())
            foreach (string payload in new[] { "", "-1|-1|-1|-1|-1|-1|-1|-1", "x|y|z", people, "999999|999998|999997|999996" })
            {
                string text = Show(kind, payload).Told!.Text;
                if (text.Length <= 5 || !char.IsUpper(text[0]) || defect.IsMatch(text)) bad.Add($"{kind} ({payload}): «{text}»");
            }
        Assert.Empty(bad);
    }

    /// <summary>#754: a interdição e o desabamento têm a frase deles: o que caiu pode ser uma oficina, não uma casa.</summary>
    [Fact]
    public void A_dangerous_building_is_said_closed_and_a_fallen_one_is_not_called_a_house()
    {
        var home = _world.Buildings.First(b => b.Position is not null);
        string at = $"{home.Id.Value}|{home.City.Value}";
        Assert.StartsWith("Um prédio perigoso foi interditado", Show(WorldEventKind.BuildingClosed, $"{at}|{home.Position!.Value.X}|{home.Position.Value.Y}|-1|600").Told!.Text);
        Assert.StartsWith("Um prédio desabou", Show(WorldEventKind.HouseDestroyed, $"collapse|{at}").Told!.Text);
        Assert.StartsWith("Uma casa foi destruída", Show(WorldEventKind.HouseDestroyed, $"blast|{at}").Told!.Text);
    }

    [Fact]
    public void A_birth_says_who_of_whom_and_where_and_leads_to_the_people()
    {
        var (mother, father) = (Adults.First(n => n.Sex == Sex.Female), Adults.First(n => n.Sex == Sex.Male));
        var baby = Child;
        var told = Show(WorldEventKind.Birth, $"{baby.Id.Value}|{mother.Id.Value}|{father.Id.Value}|1").Told!;
        string bond = baby.Sex == Sex.Female ? "filha" : "filho";
        Assert.StartsWith($"Nasceu {baby.Name}, {bond} de {father.Name} e {mother.Name}", told.Text);
        Assert.Equal("familia", told.Topic);
        Assert.Equal([baby.Id.Value, father.Id.Value, mother.Id.Value], told.People!);
        Assert.Equal("Nasceram {n} crianças", told.Many);
        if (_world.FindCity(baby.City)?.Name is { Length: > 0 } city) Assert.EndsWith($" em {city}", told.Text);
    }

    /// <summary>Os «23 nascimentos» do teste do dono eram mudas e filhotes: usam a mesma espécie de acontecimento que a criança.</summary>
    [Fact]
    public void A_sprout_and_a_cub_are_not_told_as_a_new_inhabitant()
    {
        var sprout = Show(WorldEventKind.Birth, "3|4", FloraLifecycleSystem.SystemName);
        var cub = Show(WorldEventKind.Birth, "1|2|5", FaunaLifecycleSystem.SystemName);
        Assert.Equal(("Brotou uma planta nova", "clima", true), (sprout.Told!.Text, sprout.Told.Topic, sprout.Told.Small));
        Assert.Equal(("Nasceu um filhote de animal", "clima", true), (cub.Told!.Text, cub.Told.Topic, cub.Told.Small));
        Assert.DoesNotContain("habitante", sprout.Label + cub.Label);
        Assert.Null(sprout.Told.People);
        Assert.NotEqual(sprout.Told.Group, Show(WorldEventKind.Birth, $"{Child.Id.Value}|1|2|1").Told!.Group);
    }

    [Fact]
    public void Two_births_in_the_same_hour_are_two()
    {
        var events = Adults.Take(2).Select((n, i) => new WorldEvent(Now, WorldEventKind.Birth, $"{n.Id.Value}|-1|-1|1", i + 1)).ToList();
        var shown = LivingScopeProjector.Build(_world, new VisualScope(VisualScopeKind.World, ""), events).Events;
        Assert.Equal(2, shown.Count(e => e.Kind == WorldEventKind.Birth));
    }

    /// <summary>A frase mais curta que existe, sem gente nem conta, tem todo campo que o contrato do canal exige: o cliente recusa a resposta inteira
    /// se faltar um.</summary>
    [Theory]
    [InlineData("shape.world-subscribe.json")]
    [InlineData("shape.city-subscribe.json")]
    [InlineData("shape.visual-delta.json")]
    public void The_barest_sentence_still_carries_every_field_the_contract_requires(string file)
    {
        var bare = System.Text.Json.JsonSerializer.SerializeToNode(new EventTold("Choveu", "clima", 0, "Rain", "Choveu {n} vezes"), LivingWorld.Api.Realtime.VisualWire.Options)!.AsObject();
        var contract = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(ApiContractTests.FindRepoRoot(), "tests", "contracts", file)))!;
        var shape = Find(contract)!;
        Assert.All(shape.Select(p => p.Key).Where(k => !k.EndsWith('?')), key => Assert.True(bare.ContainsKey(key), key));

        static System.Text.Json.Nodes.JsonObject? Find(System.Text.Json.Nodes.JsonNode? node) => node switch
        {
            System.Text.Json.Nodes.JsonObject o => o["told?"] as System.Text.Json.Nodes.JsonObject ?? o.Select(p => Find(p.Value)).FirstOrDefault(f => f is not null),
            System.Text.Json.Nodes.JsonArray a => a.Select(Find).FirstOrDefault(f => f is not null),
            _ => null,
        };
    }

    /// <summary>Centenas de miudezas iguais por hora não enchem o canal, e a conta não se perde.</summary>
    [Fact]
    public void Equal_small_things_of_the_same_hour_travel_as_one_line_with_the_count()
    {
        var events = Enumerable.Range(1, 5).Select(i => new WorldEvent(Now, WorldEventKind.PlantMatured, $"{i}", i, SourceSystem: FloraLifecycleSystem.SystemName)).ToList();
        var line = Assert.Single(LivingScopeProjector.Build(_world, new VisualScope(VisualScopeKind.World, ""), events).Events, e => e.Kind == WorldEventKind.PlantMatured);
        Assert.Equal(5, line.Told!.Count);

        // chega mais uma, que na ordem do conteúdo vem antes: a linha é a mesma, com a conta nova
        events.Add(new WorldEvent(Now, WorldEventKind.PlantMatured, "0", 6, SourceSystem: FloraLifecycleSystem.SystemName));
        var grown = Assert.Single(LivingScopeProjector.Build(_world, new VisualScope(VisualScopeKind.World, ""), events).Events, e => e.Kind == WorldEventKind.PlantMatured);
        Assert.Equal((line.EventId, 6), (grown.EventId, grown.Told!.Count));
    }

    [Fact]
    public void A_rumor_that_swapped_the_parent_for_a_child_does_not_make_a_child_a_parent()
    {
        var a = Adults;
        var baby = _world.Npcs.Where(n => n.IsAlive).OrderByDescending(n => n.BirthDate.TotalHours).First();
        var fact = Record(WorldEventKind.Birth, $"{baby.Id.Value}|{a[1].Id.Value}|{a[2].Id.Value}|1", a[2], baby, a[1]);
        var swapped = Assert.Single(NewsOf(a[0], Version(fact, Child.Id.Value, baby.Id.Value, 1, a[3].Id.Value))).Told!;
        Assert.DoesNotMatch("filh[oa]", swapped.Text);
        var grown = Assert.Single(NewsOf(a[0], Version(fact, a[2].Id.Value, a[4].Id.Value, 1, a[3].Id.Value))).Told!;
        Assert.StartsWith("Nasceu uma criança", grown.Text);
    }

    [Theory]
    [InlineData(WorldEventKind.Marriage, "{c}|{a}")]
    [InlineData(WorldEventKind.CourtshipStarted, "{a}|{c}")]
    [InlineData(WorldEventKind.CourtshipSucceeded, "{a}|{c}")]
    [InlineData(WorldEventKind.CourtshipRejected, "x|{a}|{c}")]
    [InlineData(WorldEventKind.AffairStarted, "{a}|{c}")]
    [InlineData(WorldEventKind.AffairDiscovered, "{a}|{a}|{c}|perdao")]
    [InlineData(WorldEventKind.UnwedPregnancy, "{c}|{a}|abandono")]
    [InlineData(WorldEventKind.StillBirth, "{c}|{a}")]
    [InlineData(WorldEventKind.SexualAssault, "{a}|{c}|crianca|0|1|0")]
    [InlineData(WorldEventKind.DomesticViolence, "{a}|{c}|filho|fome|3|ferido|0|1")]
    [InlineData(WorldEventKind.Kidnapped, "{a}|{c}|posse|crianca|0|0|1")]
    public void Nothing_intimate_and_no_crime_detail_is_told_about_someone_under_age(WorldEventKind kind, string payload)
    {
        var told = Show(kind, payload.Replace("{a}", $"{Adults[0].Id.Value}").Replace("{c}", $"{Child.Id.Value}")).Told!;
        Assert.DoesNotContain(Child.Name, told.Text);
        Assert.DoesNotContain(Adults[0].Name, told.Text);
        Assert.Null(told.People);
        Assert.DoesNotMatch(new Regex("cas(ou|ar|amento)|namor|cortej|caso com|gr[áa]vid|parto|estupr|sequestr|agredi", RegexOptions.IgnoreCase), told.Text);
    }

    [Fact]
    public void A_birth_from_someone_under_age_names_only_the_child()
    {
        var baby = Adults[0];
        var told = Show(WorldEventKind.Birth, $"{baby.Id.Value}|{Child.Id.Value}|{Adults[1].Id.Value}|1").Told!;
        Assert.StartsWith($"Nasceu {baby.Name}", told.Text);
        Assert.DoesNotContain(Child.Name, told.Text);
        Assert.Equal([baby.Id.Value], told.People!);
    }

    // ---------------- o personagem ----------------

    private Fact Record(WorldEventKind kind, string payload, params Npc[] who)
    {
        var fact = new Fact(_world.NextFactIdAndAdvance(), Now, kind, [.. who.Select(n => n.Id)], null, 0.8, payload);
        _world.AddFact(fact);
        return fact;
    }

    private static HeardFact Version(Fact fact, long who, long whom, int hops, long from) =>
        new(fact.Id.Value, fact.Kind, KnowledgeKind.None, who, whom, fact.Tick, 80, hops, from, fact.Tick);

    private IReadOnlyList<NotableVisualEvent> NewsOf(Npc npc, params HeardFact[] heard)
    {
        npc.SetPsyche((npc.Psyche ?? PsycheState.Empty) with { Heard = [.. heard] });
        return PlayerNews.Of(_world, npc, PresentationNames.None);
    }

    [Fact]
    public void The_character_gets_only_what_is_in_his_head()
    {
        var a = Adults;
        var known = Record(WorldEventKind.Trade, $"{a[1].Id.Value}|{a[2].Id.Value}|1|1|5", a[1]);
        Record(WorldEventKind.Homicide, $"{a[3].Id.Value}", a[3]); // ninguém lhe contou
        var line = Assert.Single(NewsOf(a[0], Version(known, a[1].Id.Value, -1, 1, a[4].Id.Value)));
        Assert.Equal(known.Id.Value, line.EventId);
        Assert.EndsWith("contou para você", line.Told!.Source!);
    }

    [Fact]
    public void What_was_told_wrong_is_shown_as_it_was_told_and_never_corrected()
    {
        var a = Adults;
        var fact = Record(WorldEventKind.TheftCommitted, $"{a[1].Id.Value}|{a[2].Id.Value}|casa|fome|pao|1|2|falhou|0|7", a[1]);
        var body = a[0];
        var blamed = _world.Npcs.First(n => n.IsAlive && n.Id != body.Id && LivingWorld.Simulation.Players.PossessorLore.Acquainted(_world, body, n));
        var told = Assert.Single(NewsOf(body, Version(fact, blamed.Id.Value, -1, 2, a[4].Id.Value))).Told!;
        Assert.Contains(blamed.Name, told.Text); // o nome que lhe disseram
        Assert.DoesNotContain(a[1].Name, told.Text); // o culpado de verdade
        Assert.DoesNotContain(a[2].Name, told.Text); // a vítima, que ninguém lhe disse
        Assert.DoesNotContain("casa", told.Text);
        Assert.DoesNotContain("tentou", told.Text);
        Assert.DoesNotContain(" em ", told.Text);
    }

    [Fact]
    public void Someone_he_does_not_know_is_described_and_leads_nowhere()
    {
        var body = Adults[0];
        var stranger = Adults.First(n => n.Id != body.Id && !LivingWorld.Simulation.Players.PossessorLore.Acquainted(_world, body, n));
        var fact = Record(WorldEventKind.OldAge, $"{stranger.Id.Value}", stranger);
        var told = Assert.Single(NewsOf(body, Version(fact, stranger.Id.Value, -1, 0, -1))).Told!;
        Assert.DoesNotContain(stranger.Name, told.Text);
        Assert.Matches("^(Um|Uma) ", told.Text);
        Assert.Null(told.People);
        Assert.Equal("Você viu", told.Source);
    }

    [Fact]
    public void Using_his_own_power_is_no_news_but_someone_elses_is()
    {
        var a = Adults;
        var own = Record(WorldEventKind.PowerInvoked, $"{a[0].Id.Value}|fogo|x", a[0]);
        var other = Record(WorldEventKind.PowerInvoked, $"{a[1].Id.Value}|fogo|x", a[1]);
        var line = Assert.Single(NewsOf(a[0], Version(own, a[0].Id.Value, -1, 0, -1), Version(other, a[1].Id.Value, -1, 0, -1)));
        Assert.Equal(other.Id.Value, line.EventId);
    }

    /// <summary>O que ele fez não é notícia para ele, em espécie nenhuma; a mesma coisa feita por outro é.</summary>
    [Fact]
    public void What_he_did_is_no_news_to_him_whatever_the_kind()
    {
        var a = Adults;
        var bad = new List<string>();
        foreach (var (kind, said) in EventSentences.Default.Kinds)
            foreach (int by in said.Deed)
            {
                string Payload(Npc doer) => string.Join('|', Enumerable.Range(0, 11).Select(i => i == by ? doer.Id.Value.ToString()
                    : said.DeedWhen is [var when, ..] && when.StartsWith($"{i}=") ? when.Split('=')[1] : a[i + 2].Id.Value.ToString()));
                var own = Record(kind, Payload(a[0]), a[0]);
                var other = Record(kind, Payload(a[1]), a[1]);
                if (NewsOf(a[0], Version(own, a[0].Id.Value, -1, 0, -1)).Count > 0) bad.Add($"{kind}: o próprio ato virou notícia");
                bool reserved = kind is WorldEventKind.DomesticViolence or WorldEventKind.SexualAssault;
                if (!reserved && NewsOf(a[0], Version(other, a[1].Id.Value, -1, 0, -1)).Count == 0) bad.Add($"{kind}: o ato de outro sumiu");
            }
        Assert.Empty(bad);
    }

    /// <summary>Crime: quem o motor registra como autor não o recebe, e quem sofreu recebe. Espécie nova com autor cai aqui até dizer quem fez.</summary>
    [Fact]
    public void A_crime_he_committed_is_no_news_to_him_but_reaches_the_victim()
    {
        var a = Adults;
        string held = $"{a[0].Id.Value}|{a[1].Id.Value}|posse|adulto|0|1|-1"; // segurou um adulto no colo e não soltou
        var fact = Record(WorldEventKind.Kidnapped, held, a[0], a[1]);
        Assert.Empty(NewsOf(a[0], Version(fact, a[0].Id.Value, a[1].Id.Value, 0, -1)));
        Assert.Contains("sequestrou", Assert.Single(NewsOf(a[1], Version(fact, a[0].Id.Value, a[1].Id.Value, 0, -1))).Told!.Text);

        // o que outro fez com ele, ou decidiu sobre ele, continua sendo notícia
        WorldEventKind[] done = [WorldEventKind.TheftDiscovered, WorldEventKind.CrimeReported, WorldEventKind.Verdict, WorldEventKind.KidnappingEnded];
        var missing = Enum.GetValues<WorldEventKind>().Except(done).Where(kind =>
        {
            var by = EventInvolvementReader.Read(_world, new WorldEvent(Now, kind, "0|1|2|3|4|5|6|7|8")).AuthorId;
            return by is { } field && !EventSentences.Default.Kinds[kind].Deed.Contains((int)field);
        });
        Assert.Empty(missing);
    }

    [Fact]
    public void Someone_he_killed_is_no_news_to_him_but_a_false_accusation_is()
    {
        var a = Adults;
        Record(WorldEventKind.Assault, $"{a[0].Id.Value}|{a[1].Id.Value}|poder|50|morto|2|7", a[0]);
        var death = Record(WorldEventKind.Homicide, $"{a[1].Id.Value}", a[1]);
        Assert.Empty(NewsOf(a[0], Version(death, a[1].Id.Value, -1, 0, -1)));
        Assert.Single(NewsOf(a[2], Version(death, a[1].Id.Value, -1, 0, -1)));

        var theft = Record(WorldEventKind.TheftCommitted, $"{a[3].Id.Value}|{a[4].Id.Value}|casa|fome|pao|1|2|ok|0|7", a[3]);
        Assert.Contains(a[0].Name, Assert.Single(NewsOf(a[0], Version(theft, a[0].Id.Value, -1, 2, a[5].Id.Value))).Told!.Text);
    }

    /// <summary>A notícia velha diz onde foi, não onde a pessoa mora hoje.</summary>
    [Fact]
    public void Old_news_keeps_its_place_when_the_people_move()
    {
        var a = Adults;
        var here = new City(_world.NextCityId(), a[1].CurrentLocation, 0, null, AggregatePopulationPool.Empty, name: "Vila Velha");
        var there = new City(_world.NextCityId(), new CellCoord(a[1].CurrentLocation.X + 5, a[1].CurrentLocation.Y), 0, null, AggregatePopulationPool.Empty, name: "Vila Nova");
        _world.AddCity(here);
        _world.AddCity(there);
        a[1].JoinCity(here.Id);
        a[2].JoinCity(here.Id);
        var fact = Record(WorldEventKind.Marriage, $"{a[1].Id.Value}|{a[2].Id.Value}", a[1], a[2]) with { Location = here.Id };
        fact = fact with { Id = _world.NextFactIdAndAdvance() };
        _world.AddFact(fact);
        string Told() => Assert.Single(NewsOf(a[0], Version(fact, a[1].Id.Value, a[2].Id.Value, 0, -1))).Told!.Text;

        string before = Told();
        Assert.EndsWith($" em {here.Name}", before);
        a[1].JoinCity(there.Id);
        a[2].JoinCity(there.Id);
        Assert.Equal(before, Told());

        var nowhere = Record(WorldEventKind.Marriage, $"{a[1].Id.Value}|{a[2].Id.Value}", a[1], a[2]); // o fato não guardou o lugar: não se diz
        Assert.DoesNotContain(" em ", Assert.Single(NewsOf(a[0], Version(nowhere, a[1].Id.Value, a[2].Id.Value, 0, -1))).Told!.Text);
    }

    [Fact]
    public void What_touches_him_or_his_weighs_more_than_the_same_thing_of_a_stranger()
    {
        var body = Adults[0];
        var stranger = Adults.First(n => n.Id != body.Id && !LivingWorld.Simulation.Players.PossessorLore.Acquainted(_world, body, n));
        var mine = Record(WorldEventKind.RetiredFromWork, $"{body.Id.Value}|20", body);
        var his = Record(WorldEventKind.RetiredFromWork, $"{stranger.Id.Value}|20", stranger);
        var news = NewsOf(body, Version(mine, body.Id.Value, -1, 0, -1) with { Magnitude = 30 }, Version(his, stranger.Id.Value, -1, 0, -1) with { Magnitude = 30 });
        Assert.True(news.Single(n => n.EventId == mine.Id.Value).Told!.Weight > news.Single(n => n.EventId == his.Id.Value).Told!.Weight);
    }

    [Fact]
    public void The_reserved_crime_never_reaches_the_character()
    {
        var a = Adults;
        var fact = Record(WorldEventKind.SexualAssault, $"{a[1].Id.Value}|{a[2].Id.Value}|adulto|0|1|0", a[1]);
        Assert.Empty(NewsOf(a[0], Version(fact, a[1].Id.Value, a[2].Id.Value, 1, a[3].Id.Value)));
    }
}
