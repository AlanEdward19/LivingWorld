using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Periods;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Periods;

/// <summary>#183: a época é um arquivo de dado que declara tudo o que muda dela; o motor não conhece nenhuma pelo nome.</summary>
public class EpochTests
{
    private static JsonObject Root(string id) => JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(id)!)!.AsObject();

    public static TheoryData<string> Ids() => [.. DefaultPeriodSeeder.DataPeriodIds.Where(id => Epochs.Declared(Root(id)))];

    [Fact]
    public void Catalog_brings_at_least_two_whole_epochs_and_every_embedded_period_loads()
    {
        Assert.True(Ids().Count >= 2);
        Assert.All(DefaultPeriodSeeder.DataPeriodIds, id => Assert.True(PeriodDefinitionValidator.Validate(DefaultPeriodSeeder.DataPayloadFor(id)!).IsSuccess, id));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void An_epoch_missing_any_mandatory_module_is_refused_by_name(string id)
    {
        foreach (var (module, decides) in Epochs.Modules)
        {
            var root = Root(id);
            Assert.True(root.Remove(module), $"{id} não traz {module}");
            var refused = PeriodDefinitionValidator.Validate(root.ToJsonString());
            Assert.False(refused.IsSuccess, module);
            Assert.Contains($"{module} ({decides})", refused.Error);
            Assert.False(ScenarioLoaderV2.LoadWorld(root.ToJsonString()).IsSuccess, module);
        }
    }

    [Fact]
    public void A_period_that_does_not_call_itself_an_epoch_still_takes_the_defaults()
    {
        var root = Root(DefaultPeriodSeeder.DataPeriodIds.First(id => Epochs.Declared(Root(id))));
        root.Remove(Epochs.Key);
        foreach (var module in new[] { "Family", "Unions", "Crime", "Theft", "Disease", "Climate", "Invention" }) root.Remove(module);
        Assert.True(ScenarioLoaderV2.LoadWorld(root.ToJsonString()).IsSuccess);
    }

    /// <summary>#165: a corte diz o mesmo que a justiça da época: onde ninguém manda não há corte nem guarda, e onde o castigo não fere o corpo a
    /// pena mais grave é a cadeia, tenha a pessoa quantas condenações tiver.</summary>
    [Theory]
    [MemberData(nameof(Ids))]
    public void The_court_of_an_epoch_agrees_with_its_justice(string id)
    {
        var world = ScenarioLoaderV2.LoadWorld(Root(id).ToJsonString()).Value.Item1;
        var justice = world.CrimeRules!.Justice;
        if (justice.Authority == LivingWorld.Domain.Crime.JusticeAuthority.None) { Assert.Null(world.CrimeRules.CourtOn); return; }
        if (justice.CorporalHarm > 0) return;
        var theft = new LivingWorld.Simulation.Crime.CrimeCase { Kind = LivingWorld.Simulation.Crime.CrimeKind.Theft, Value = 1_000_000 };
        Assert.Equal(LivingWorld.Simulation.Crime.SentenceDegree.Jail, LivingWorld.Simulation.Crime.CourtSession.DegreeOf(world, theft, 50, 40));
    }

    /// <summary>#151: o resguardo é da época: no bairro a licença tira a mãe do trabalho por 98 dias, com ou sem outro adulto em casa; aos 50 dias, no
    /// padrão do motor (o acampamento), ela já voltou.</summary>
    [Theory]
    [InlineData("bairro", 1.0)]
    [InlineData("acampamento", 0.0)]
    public void The_rest_after_a_birth_is_the_one_of_the_epoch(string id, double share)
    {
        var world = ScenarioLoaderV2.LoadWorld(Root(id).ToJsonString()).Value.Item1;
        var mother = world.AliveNpcIndex.Alive.First(n => n.Sex == LivingWorld.Domain.Population.Sex.Female && n.AgeYears(world.CurrentDate) is > 20 and < 35);
        long now = world.CurrentDate.TotalHours, day = world.Calendar.HoursPerDay;
        double Rest(int days)
        {
            mother.SetReproduction((mother.Reproduction ?? new LivingWorld.Domain.Population.Body.ReproductiveState()) with { LastBirthTick = now - days * day });
            return LivingWorld.Simulation.Population.Family.HouseholdCare.MotherRestShare(world, world.FamilyRules.Care!, mother, now);
        }
        Assert.Equal(share, Rest(50));
        Assert.Equal(0, Rest(99));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void A_field_nobody_reads_is_refused_in_an_epoch(string id)
    {
        foreach (var module in new[] { "Family", "Unions", "Crime", "Invention", "CropYear", "Reproduction" })
        {
            var root = Root(id);
            root[module]!["CampoErrado"] = 1;
            var refused = PeriodDefinitionValidator.Validate(root.ToJsonString());
            Assert.False(refused.IsSuccess, module);
            Assert.Contains("CampoErrado", refused.Error);
        }
    }

    /// <summary>O que a época já sabe nasce adotado e tem efeito: a mulher jovem adia o primeiro filho, e sem a técnica não.</summary>
    [Fact]
    public void Known_contraception_protects_the_young_from_the_first_day_and_only_where_it_is_known()
    {
        string id = DefaultPeriodSeeder.DataPeriodIds.First(i => Root(i)["Known"] is JsonArray { Count: > 0 });
        double Protected(bool known)
        {
            var root = Root(id);
            if (!known) root["Known"] = new JsonArray();
            var world = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
            var young = world.AliveNpcIndex.Alive.Where(n => n.Sex == Sex.Female && n.AgeYears(world.CurrentDate) is >= 18 and < 25).ToList(); // #992: só adultas
            Assert.NotEmpty(young);
            return young.Average(n => NatalitySystem.ContraceptiveProtection(world, n));
        }
        Assert.True(Protected(known: true) > 0.7);
        Assert.Equal(0, Protected(known: false));
    }

    /// <summary>#992: a técnica conhecida só protege adultas, e a idade é dado do cenário, nunca abaixo de 18.</summary>
    [Fact]
    public void Known_contraception_protects_only_adults_and_the_age_is_validated_at_the_border()
    {
        string id = DefaultPeriodSeeder.DataPeriodIds.First(i => Root(i)["Known"] is JsonArray { Count: > 0 });
        double At(int age, int? from = null)
        {
            var own = Root(id);
            own["Reproduction"]!["Contraception"]!["UseShare"] = 1;
            if (from is { } years) own["Reproduction"]!["Contraception"]!["AdultAgeYears"] = years;
            var world = ScenarioLoaderV2.LoadWorld(own.ToJsonString()).Value.World;
            return world.AliveNpcIndex.Alive.Where(n => n.Sex == Sex.Female && n.AgeYears(world.CurrentDate) == age).Select(n => NatalitySystem.ContraceptiveProtection(world, n)).DefaultIfEmpty(-1).Max();
        }
        int[] ages = [.. Enumerable.Range(15, 11).Where(a => At(a) >= 0)]; // as idades que o bairro tem
        Assert.Contains(ages, a => a < 18);
        Assert.All(ages, a => Assert.Equal(a >= 18, At(a) > 0));
        int adult = ages.First(a => a >= 18);
        Assert.Equal(0, At(adult, from: adult + 1));

        var root = Root(id);
        root["Reproduction"]!["Contraception"]!["AdultAgeYears"] = 17;
        var refused = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(refused.IsSuccess);
        Assert.Contains("Contraception.AdultAgeYears", refused.Error);
    }

    [Theory]
    [InlineData("""[{"Axes":[1,1,1]}]""", "Known[0].Category")]
    [InlineData("""[{"Category":"paving","Axes":[1]}]""", "Known[0].Axes")]
    [InlineData("""[{"Category":"paving","Axes":[1,1,999]}]""", "Known[0].Axes[2]")]
    [InlineData("""[{"Category":"voar","Axes":[1,1,1]}]""", "Known[0].Category")]
    [InlineData("""[{"Category":"paving","Axes":[1,1,1],"Ano":3}]""", "Known[0].Ano")]
    [InlineData("3", "Known")]
    public void A_broken_known_technique_is_refused_with_its_place(string known, string at)
    {
        var root = Root(DefaultPeriodSeeder.DataPeriodIds.First(id => Epochs.Declared(Root(id))));
        root["Known"] = JsonNode.Parse(known);
        var refused = PeriodDefinitionValidator.Validate(root.ToJsonString());
        Assert.False(refused.IsSuccess);
        Assert.StartsWith(at, refused.Error);
    }

    /// <summary>#218: onde já se sabe fazer a casa, a que o mundo traz pronta foi feita assim, umas mais velhas que outras; onde não, é a de sempre.</summary>
    [Fact]
    public void The_houses_of_the_first_day_are_made_the_way_the_epoch_knows()
    {
        foreach (var id in DefaultPeriodSeeder.DataPeriodIds.Where(i => Epochs.Declared(Root(i))))
        {
            var world = ScenarioLoaderV2.LoadWorld(Root(id).ToJsonString()).Value.World;
            var homes = world.Households.Where(h => h.Dwelling is not null).Select(h => world.FindBuilding(h.Dwelling!.Value)!).Distinct().ToList();
            Assert.NotEmpty(homes);
            bool knows = Root(id)["Known"]!.AsArray().Any(k => k!["Category"]!.GetValue<string>().StartsWith("building:", StringComparison.Ordinal));
            Assert.All(homes, h => Assert.Equal(knows, h.Fabric is not null));
            if (knows) Assert.True(homes.Select(h => h.Fabric!.Parts[0].DoneTick).Distinct().Count() > 1);
        }
    }

    /// <summary>Épica #687: o mundo gravado antes do adiamento não tem o campo, reabre com o mesmo hash e ninguém adia.</summary>
    [Fact]
    public void A_world_saved_before_the_postponement_reopens_with_the_same_hash()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 1);
        string saved = WorldSnapshot.Serialize(world);
        Assert.DoesNotContain(nameof(ContraceptionRules.PostponeUntilAgeYears), saved);
        var reopened = WorldSnapshot.Deserialize(saved);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        Assert.Null(reopened.PopulationRules.Fertility.Contraception.PostponeUntilAgeYears);
        var binary = PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _)); // o banco guarda o bloco posicional
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(binary));
        Assert.Null(binary.PopulationRules.Fertility.Contraception.PostponeUntilAgeYears);
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Same_seed_same_epoch_and_the_saved_world_goes_on_the_same(string id)
    {
        string Hash(bool reopen, bool binary = false)
        {
            var (world, clock) = ScenarioLoaderV2.LoadWorld(DefaultPeriodSeeder.DataPayloadFor(id)!).Value;
            clock.Run(world, 24 * 20);
            if (reopen) world = binary ? PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _)) : WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
            clock.Run(world, 24 * 10);
            return WorldSnapshot.CanonicalHash(world);
        }
        Assert.Equal(Hash(reopen: false), Hash(reopen: false));
        Assert.Equal(Hash(reopen: false), Hash(reopen: true));
        Assert.Equal(Hash(reopen: false), Hash(reopen: true, binary: true));
    }
}
