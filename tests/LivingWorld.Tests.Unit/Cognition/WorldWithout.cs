using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Baselines;
using LivingWorld.Tests.Shared.Snapshot;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>Uma regra da mente desligada tem de dar a vila de antes dela. Os hashes de <c>tests/baselines/world-without-*.json</c> saíram do código que
/// ainda não tinha a regra, e não deste: por isso ficam fora de <c>scripts/refresh-world-hashes.sh</c>, onde o teste se compararia com ele mesmo.</summary>
internal static class WorldWithout
{
    private const int DaysLived = 90;

    /// <summary>As regras na ordem em que chegaram: como se desliga, e como se tira o bloco (na vila de antes ele não existia). A vila de antes de uma
    /// regra também não tinha as que vieram depois dela.</summary>
    private static readonly (string Rule, Func<PsycheRules, PsycheRules> Off, Func<PsycheRules, PsycheRules> Strip)[] InOrder =
    [
        ("gossip", p => p with { Gossip = GossipRules.Disabled }, p => p with { Gossip = null }), // #144
        ("biases", p => p with { Biases = BiasRules.Disabled }, p => p with { Biases = null }), // #163
        ("grief-by-affection", p => p with { GriefByAffection = 0 }, p => p with { GriefByAffection = null }), // #146
        ("personality", p => p with { Personality = PersonalityRules.Disabled }, p => p with { Personality = null }), // #150
        ("day-plan", p => p with { KeepsDayPlan = false }, p => p with { KeepsDayPlan = null }), // #1428
    ];

    private static string BaselinesDir => Path.Combine(LivingWorld.Tests.Unit.Cities.SandboxFixtures.RepoRoot(), "tests", "baselines");

    private static List<(string Rule, Func<PsycheRules, PsycheRules> Off, Func<PsycheRules, PsycheRules> Strip)> Gone(string rule)
    {
        var gone = InOrder.SkipWhile(r => r.Rule != rule).ToList();
        Assert.NotEmpty(gone);
        return gone;
    }

    /// <summary>A mente padrão sem <paramref name="rule"/> e sem as que vieram depois: para quem compara com uma vila gravada antes delas.</summary>
    public static PsycheRules Off(string rule) => Gone(rule).Aggregate(ScenarioRunner.DefaultNeedsRules.Psyche, (p, r) => r.Off(p));

    /// <summary>Tira do mundo os blocos que não existiam, e os das regras de antes, que o arquivo daquele tempo não escrevia (o bloco ausente era o padrão): o hash passa a ser
    /// comparável com o daquele tempo. Vale só para a conta final: o mundo já viveu com cada regra como ela estava.</summary>
    public static void Strip(WorldState world) =>
        world.NeedsRules = world.NeedsRules with { Psyche = InOrder.Aggregate(world.NeedsRules.Psyche, (p, r) => r.Strip(p)) };

    /// <summary>90 dias da vila padrão com história, sem <paramref name="rule"/> e sem as que vieram depois.</summary>
    private static Dictionary<int, string> Hashes(string rule)
    {
        return new[] { 1, 2, 3 }.ToDictionary(seed => seed, seed =>
        {
            var (world, clock) = Village(rule, (ulong)seed, Off(rule));
            clock.Run(world, DaysLived * world.Calendar.HoursPerDay);
            if (rule == "gossip")
                world.NeedsRules = world.NeedsRules with
                {
                    DyingInSight = null,
                    Provisioning = world.NeedsRules.Provisioning with { DependentHungerSendsShopper = null },
                };
            Strip(world);
            return OldSaves.HashWithOldTechnology(ScenarioRunner.WithoutOpenYards(world)); // #175: a vila de antes levava no estado as regras da tecnologia por cidade, desligadas
        });
    }

    /// <summary>O crime de antes da #164: nem o caminho do ladrão, nem o que a violência deixa, nem o resgate negociado, nem de quem se foge; e as idades que
    /// o bloco gravava antes de virarem 18 (só entram na conta do hash: o motor já não as aceita).</summary>
    public static CrimeRules CrimeBeforeConduct => CrimeRules.Default with
    {
        Journey = null,
        Aftermath = null,
        RansomTalks = null,
        Danger = null,
        SexualViolence = new SexualViolenceRules { MinAgeYears = 15, MinVictimAgeYears = 4 },
    };

    /// <summary>#764: as doenças de antes de a família fugir da epidemia.</summary>
    internal static readonly DiseaseRules BeforeTheFlight = DiseasePresets.PreIndustrial with { Evolution = DiseasePresets.PreIndustrial.Evolution! with { HouseholdFlightFear = null } };

    /// <summary>A vila daquele tempo. A de antes da conversa também não tinha o lugar da oficina (#195), o poço (#194), a cozinha da carestia (#191), a
    /// corte (#165) nem a história das cidades (#827); a de antes dos vieses já tinha tudo isso.</summary>
    private static (WorldState World, WorldClock Clock) Village(string rule, ulong seed, PsycheRules psyche)
    {
        var needs = ScenarioRunner.DefaultNeedsRules with { Psyche = psyche, SelfCare = null };
        // nenhuma delas tinha a casa que abre a porta, a técnica do prédio e a visita a outra cidade (#186, #218 e #204), a cerca que fecha o quintal (#674), a lenha (#189), a caça, a venda do celeiro, o inverno que adoece (#167) nem o trabalho de obra (#205)
        var layout = ScenarioRunner.DefaultCityLayout with { Streets = ScenarioRunner.DefaultCityLayout.Streets.With205Mode("off") with { OpenYards = true, OpenHouses = null, Crafts = null, CityVisits = null } };
        var crime = CrimeBeforeConduct;
        var (cold, tame, barn, sky) = (LivingWorld.Domain.Hearth.HearthRules.Disabled, LivingWorld.Domain.Ecology.WildlifeRules.Disabled, AgricultureRules.Default, LivingWorld.Domain.Climate.ClimateRules.Default);
        if (rule != "gossip")
            return BeforeFavors(ScenarioRunner.Create(seed, historyRules: HistoryRules.Default with { Towns = HistoryRules.Default.Towns! with { Memory = null } }, // #987: nem a história da cidade pesava na mudança
                crimeRules: crime, diseaseRules: BeforeTheFlight,
                needsRules: needs, cityLayout: layout, hearthRules: cold, wildlifeRules: tame, agricultureRules: barn, climateRules: sky));
        return BeforeFavors(ScenarioRunner.Create(seed, historyRules: HistoryRules.Default with { Towns = null } /* #827 */, crimeRules: crime with { Court = null },
            // #170, #168 e #172: nem o salário e o preço que reagem, nem o destino da moeda, nem o trabalho por dia; #903: a oficina contratava sem olhar o caixa
            economyRules: ScenarioRunner.DefaultEconomyRules with { Circulation = null, InitialCoin = null, DayLabour = null, Reactive = null, Tenure = null, Credit = CreditRules.Default },
            needsRules: needs with
            {
                DyingInSight = DyingInSightRules.Legacy, // #1214: na vila de antes todos fugiam do doente
                Provisioning = needs.Provisioning with { DependentHungerSendsShopper = false }, // #1215: e só a fome da criança mandava comprar
            },
            diseaseRules: DiseasePresets.PreIndustrial with { Evolution = null }, // #166: nem a doença que muda
            populationRules: ScenarioRunner.DefaultPopulationRules with { Transitions = null }, // #161: nem a tristeza no cuidado, nem o ciclo que falha, nem os gêmeos do mesmo óvulo
            familyRules: ScenarioRunner.DefaultFamilyRules with { Care = null, Marriage = null, Kin = null, SmallChild = null }, // #151, #192, #173 e #201: nem o cuidado de gestante e idoso, nem o casamento tardio, nem a criação fora de casa, nem a criança no colo
            cityLayout: layout with { Streets = layout.Streets with { Places = null, Wells = null } },
            dearthRules: new DearthRules(), hearthRules: cold, wildlifeRules: tame, agricultureRules: barn, climateRules: sky));
    }

    /// <summary>#1444: em nenhuma delas os moradores se pediam ajuda (o pedido não tem chave no mundo: aqui sai o sistema).</summary>
    private static (WorldState World, WorldClock Clock) BeforeFavors((WorldState World, WorldClock Clock) village) =>
        (village.World, new WorldClock([.. ScenarioRunner.DefaultSystems().Where(s => s is not LivingWorld.Simulation.Favors.FavorSystem)]));

    public static void MatchesBefore(string rule) => BaselineFixture.AssertMatches(BaselinesDir, $"world-without-{rule}", Hashes(rule));

    /// <summary>Só a regra nomeada (<c>LW_RECORD_WORLD_WITHOUT=biases</c>), à mão, e com o código de antes dela. A da conversa nunca: o código de antes dela não existe mais, e gravada
    /// daqui ela se compararia com ela mesma. O "1" de antes gravava todas de uma vez; agora é recusado.</summary>
    public static void RecordIfRequested(string rule)
    {
        if (ShouldRecord(rule, Environment.GetEnvironmentVariable("LW_RECORD_WORLD_WITHOUT"))) BaselineFixture.Record(BaselinesDir, $"world-without-{rule}", Hashes(rule));
    }

    internal static bool ShouldRecord(string rule, string? asked)
    {
        if (string.IsNullOrEmpty(asked)) return false;
        string[] allowed = [.. InOrder.Select(r => r.Rule).Where(r => r != "gossip")];
        return allowed.Contains(asked) ? asked == rule : throw new InvalidOperationException($"LW_RECORD_WORLD_WITHOUT={asked}: diga uma regra: {string.Join(", ", allowed)}");
    }
}
