using System.Text.Json.Nodes;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Crime.CourtTests;
using static LivingWorld.Tests.Unit.Crime.CrimeTestWorld;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#1023: cada época tem as penas dela, no arquivo do cenário; a que falta vira a mais próxima que ela tem.</summary>
public class Penalties1023Tests
{
    private static readonly CrimeKind[] Kinds =
        [CrimeKind.Theft, CrimeKind.Homicide, CrimeKind.Assault, CrimeKind.DomesticAssault, CrimeKind.Kidnapping, CrimeKind.SexualAssault, CrimeKind.Damage, CrimeKind.Arson];

    private static string Root()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)?.FullName;
        return dir!;
    }

    private static string Json(string period) => File.ReadAllText(Path.Combine(Root(), "scenarios", "periods", period + ".json"));

    private static CrimeRules RulesOf(string period)
    {
        var (json, ids) = PeriodPacks.Split(Json(period)).Value; // o mundo como ele abre: com os pacotes dele somados
        if (ids.Count > 0) json = WorldPackMerger.Apply(json, [.. ids.Select(id => WorldPack.Parse(File.ReadAllText(Path.Combine(Root(), "scenarios", "packs", id, "pack.json"))).Value!)]).Value!.Json; // todos juntos, como o jogo: um pode precisar do outro
        var loaded = WorldRulesScenarioLoader.LoadCrime(json);
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value!;
    }

    /// <summary>Um crime de cada tipo, do leve ao de quem já foi condenado muitas vezes, julgado com prova de sobra: o veredito de cada um.</summary>
    private static List<string[]> Verdicts(CrimeRules rules, ulong seed)
    {
        var verdicts = new List<string[]>();
        foreach (var kind in Kinds)
            foreach (int priors in new[] { 0, 2, 6 })
            {
                var (world, city) = Town(seed: seed);
                world.UseCrime(rules with { Justice = rules.Justice with { ConvictBase = 1, Authority = JusticeAuthority.Assembly } });
                var (judge, accused, victim) = (Resident(world, city, Honest), Resident(world, city, Criminal), Resident(world, city));
                Assert.NotNull(judge);
                world.Crime!.EnsureRecord(accused.Id.Value).Convictions = priors;
                var crime = new CrimeCase
                {
                    Id = world.Crime.NextCaseId++,
                    Kind = kind,
                    Offender = accused.Id.Value,
                    Accused = accused.Id.Value,
                    Victim = victim.Id.Value,
                    City = city.Id.Value,
                    Tick = world.CurrentDate.TotalHours,
                    Value = 60,
                    Motive = "oportunidade",
                    Witnesses = 5,
                    Caught = true,
                    ReportedBy = victim.Id.Value,
                };
                world.Crime.Cases.Add(crime);
                var sink = new Sink();
                CourtSession.Try(world, Ctx(world, sink), crime, world.Rng.OneShot($"corte-{kind}-{priors}"));
                verdicts.AddRange(sink.Of(WorldEventKind.Verdict).Select(e => e.Payload.Split('|')));
            }

        return verdicts;
    }

    /// <summary>Todo mundo do menu de hoje em diante (o guarda-roupa moderno): um cenário novo entra sozinho na cobrança.</summary>
    public static TheoryData<string> ModernPeriods() => [.. Directory.GetFiles(Path.Combine(Root(), "scenarios", "periods"), "*.json")
        .Select(f => Path.GetFileNameWithoutExtension(f)!).Where(p => (string?)JsonNode.Parse(Json(p))!["Presentation"]?["Wardrobe"] == "modern").Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(ModernPeriods))]
    public void From_the_modern_age_on_no_conviction_ends_in_flogging_banishment_or_the_gallows(string period)
    {
        var rules = RulesOf(period);
        var given = Enumerable.Range(1, 20).SelectMany(seed => Verdicts(rules, (ulong)seed)).Where(v => v[4] == "culpado").ToList();
        Assert.True(given.Count >= 20 * Kinds.Length, $"só {given.Count} condenações");
        Assert.All(given, v => Assert.Contains(v[5], new[] { "reposicao", "trabalho", "cadeia" }));
        Assert.All(given.Where(v => v[3] is "homicidio" or "sequestro" or "violencia_sexual"), v => Assert.Equal("cadeia", v[5]));
    }

    [Fact]
    public void The_other_epochs_keep_the_old_penalties_and_before_the_cities_there_is_no_jail()
    {
        HashSet<string> Names(string period) => [.. Enumerable.Range(1, 20).SelectMany(seed => Verdicts(RulesOf(period), (ulong)seed)).Where(v => v[4] == "culpado").Select(v => v[5])];
        Assert.Superset(new HashSet<string> { "forca", "banimento", "acoite" }, Names("medieval"));
        var first = Names("prehistoric");
        Assert.DoesNotContain("cadeia", first);
        Assert.Superset(new HashSet<string> { "forca", "banimento", "acoite" }, first);
    }

    [Theory]
    [InlineData("acoite", "trabalho,cadeia", 3, 5, 2)] // sem açoite, a cadeia
    [InlineData("forca", "trabalho,cadeia", 5, 5, 2)]
    [InlineData("banimento", "trabalho,cadeia,acoite,forca", 4, 5, 3)] // empate: a mais leve
    [InlineData("cadeia", "acoite,banimento", 2, 5, 3)]
    [InlineData("trabalho", "", 1, 5, 0)] // repor existe sempre
    [InlineData("perdão da forca", "acoite,forca", 4, 4, 3)] // o perdão só alivia
    public void A_missing_penalty_becomes_the_nearest_one_and_never_vanishes(string what, string exists, int degree, int most, int expected)
    {
        var rules = new PenaltyRules { Exists = exists.Split(',', StringSplitOptions.RemoveEmptyEntries) };
        Assert.True(rules.Invalid() is null, what);
        Assert.Equal(expected, rules.Nearest(degree, most));
    }

    /// <summary>Sem açoite a cadeia é mais longa: o mesmo caso, do leve ao grave, fica cada vez mais dias; o homicida, os anos do cenário.</summary>
    [Fact]
    public void The_graver_the_case_the_longer_the_jail()
    {
        var rules = RulesOf("modern");
        long Days(CrimeKind kind, double gravity)
        {
            var (world, city) = Town();
            world.UseCrime(rules);
            var npc = Resident(world, city);
            CourtSession.Jail(world, Ctx(world), npc, new CrimeCase { Kind = kind, City = city.Id.Value, Victim = -1 }, gravity);
            var held = world.Crime!.Court!.CustodyOf(npc.Id.Value)!;
            return (held.UntilTick!.Value - held.StartTick) / Calendar.HoursPerDay;
        }

        Assert.Equal([90, 500, 630], new[] { 1.7, 2.7, 4.0 }.Select(g => Days(CrimeKind.Assault, g)));
        Assert.Equal(6300, Days(CrimeKind.Homicide, 2.0));
        Assert.Equal(1150, Days(CrimeKind.Kidnapping, 2.0));
    }

    /// <summary>Quem fugiu e voltou escondido, reconhecido onde não há banimento, cumpre a cadeia e deixa de ser fora da lei.</summary>
    [Fact]
    public void Who_fled_and_came_back_is_jailed_where_nobody_is_banished()
    {
        var (world, city) = Town();
        var rules = RulesOf("modern");
        world.UseCrime(rules with { Court = rules.Court! with { OutlawPardonChance = 0, PardonBond = 0, PardonRegard = 0, PardonPaid = 0, JailVisits = new VisitRules() } });
        var npc = Resident(world, city);
        var (hurt, told) = (Resident(world, city, Honest), Resident(world, city, Honest));
        var court = world.Crime!.Court ??= new CourtLedger();
        CourtSession.OnBanished(world, npc, new CrimeCase { Id = 7, Kind = CrimeKind.Homicide, Accused = npc.Id.Value, City = city.Id.Value, Victim = hurt.Id.Value, ReportedBy = told.Id.Value }, 0);
        CourtCustody.Put(world, npc, CustodyKind.Awaiting, 7, Here, null, world.CurrentDate.TotalHours);
        court.CustodyOf(npc.Id.Value)!.Attempts = 1; // #1247: tentou fugir enquanto esperava
        CourtSession.Daily(world, Ctx(world), 1, courtDay: true);
        Assert.Null(court.OutlawOf(npc.Id.Value));
        var sentence = court.CustodyOf(npc.Id.Value)!;
        int days = rules.Court!.Penalties!.Gravest!["homicidio"].JailDays + JailBreakRules.Default.CaughtDays;
        Assert.Equal((long)days * world.Calendar.HoursPerDay, sentence.UntilTick - sentence.StartTick);
        Assert.Equal((CustodyKind.Sentence, hurt.Id.Value, told.Id.Value), (sentence.Kind, sentence.Victim, sentence.Accuser)); // #1022: nenhum dos dois o visita
        Assert.True(npc.IsAlive);
        Assert.Equal(city.Id, npc.City);
    }

    [Theory]
    [InlineData("""{"Exists":["trabalho","multidao"]}""", "Crime.Court.Penalties.Exists")]
    [InlineData("""{"Exist":["trabalho"]}""", "Crime.Court.Penalties.Exist")]
    [InlineData("""{"Jail":[]}""", "Crime.Court.Penalties.Jail")]
    [InlineData("""{"Jail":[{"From":2,"Days":30},{"From":1,"Days":60}]}""", "Crime.Court.Penalties.Jail")]
    [InlineData("""{"Jail":[{"From":2,"Days":0}]}""", "Crime.Court.Penalties.Jail")]
    [InlineData("""{"Gravest":{"furto":{"Execution":0,"Banishment":0,"JailDays":3}}}""", "Crime.Court.Penalties.Gravest.furto")]
    [InlineData("""{"Exists":["cadeia"],"Gravest":{"homicidio":{"Execution":0.5,"Banishment":0,"JailDays":3}}}""", "Crime.Court.Penalties.Gravest.homicidio.Execution")]
    [InlineData("""{"Gravest":{"homicidio":{"Execution":0.7,"Banishment":0.7,"JailDays":3}}}""", "Crime.Court.Penalties.Gravest.homicidio.Banishment")]
    [InlineData("""{"Gravest":{"homicidio":{"Execution":0.5,"Banishment":0,"JailDays":0}}}""", "Crime.Court.Penalties.Gravest.homicidio.JailDays")]
    public void A_wrong_field_fails_by_its_name(string penalties, string field)
    {
        var loaded = WorldRulesScenarioLoader.LoadCrime("{\"Crime\":{\"Court\":{\"Penalties\":" + penalties + "}}}");
        Assert.False(loaded.IsSuccess);
        Assert.StartsWith(field + ":", loaded.Error, StringComparison.Ordinal);
    }

    /// <summary>Sem o bloco o mundo é o de antes, sem o campo no save; com ele, reabre igual e com as mesmas penas.</summary>
    [Fact]
    public void Without_the_block_the_world_is_the_same_and_with_it_the_save_reopens_the_same()
    {
        var root = JsonNode.Parse(Json("modern"))!.AsObject();
        var with = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        with.Clock.Run(with.World, 48);
        string saved = WorldSnapshot.Serialize(with.World);
        Assert.Contains("\"Penalties\"", saved, StringComparison.Ordinal);
        var again = WorldSnapshot.Deserialize(saved);
        Assert.Equal(WorldSnapshot.CanonicalHash(with.World), WorldSnapshot.CanonicalHash(again));
        Assert.Equal(6300, again.CrimeRules!.Court!.Penalties!.Gravest!["homicidio"].JailDays);

        root.Remove("Crime");
        var without = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        without.Clock.Run(without.World, 48);
        Assert.DoesNotContain("Penalties", WorldSnapshot.Serialize(without.World), StringComparison.Ordinal);
    }
}
