using System.Text.Json.Nodes;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Naming;
using LivingWorld.Domain.Organizations;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cultures;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Naming;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Naming;

/// <summary>#61: cada cultura dá nome ao que nasceu no mundo quando o conhece; o fato é canônico, o texto não; e ter palavra ajuda a ensinar.</summary>
public class EmergentNamingTests
{
    private sealed class Log : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent worldEvent) => Events.Add(worldEvent);
    }

    private static readonly DesignPart[] Raft = [NoveltyRulesTests.Box(2000), NoveltyRulesTests.Box(2000, y: 400)];

    /// <summary>Um mundo de duas culturas em que <c>Maker</c> acabou de fazer uma peça que ninguém tinha.</summary>
    private static (WorldState World, Npc Maker, Npc Kin, Npc Stranger, Design Design) Discovered(EmergentNameRules? names = null, NoveltyRules? novelty = null, bool on = true)
    {
        var world = TwoCultures();
        if (on) world.UseEmergentNames(names ?? new(), novelty);
        var adults = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 18).OrderBy(n => n.Id.Value).ToList();
        var maker = adults[0];
        var design = Add(world, maker, Raft);
        return (world, maker, adults.First(n => n != maker && n.Culture == maker.Culture), adults.First(n => n.Culture != maker.Culture), design);
    }

    /// <summary>A vila de código com metade das pessoas de outra cultura (a dela é uma só).</summary>
    private static WorldState TwoCultures() => HalfOfAnotherCulture(ScenarioRunner.Create(3, initialPopulation: 60).World);

    private static WorldState HalfOfAnotherCulture(WorldState world)
    {
        var node = JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        foreach (var npc in node["Npcs"]!.AsArray())
            if (npc!["Id"]!["Value"]!.GetValue<long>() % 2 == 0) npc["Culture"]!["Id"] = 2;
        return WorldSnapshot.Deserialize(node.ToJsonString());
    }

    private static Design Add(WorldState world, Npc maker, IReadOnlyList<DesignPart> parts, long tick = 0)
    {
        var design = Design.Create(parts, maker.Id.Value, tick, 0, 0, DesignOrigin.Invented);
        world.Invention!.AddDesign(design);
        DesignNovelty.Register(world, design);
        world.Invention.Learn(new KnownDesign(maker.Id.Value, design.Id, 1000, DesignOrigin.Invented, tick));
        return design;
    }

    private static Log Month(WorldState world)
    {
        var log = new Log();
        var clock = new WorldClock([new EmergentNamingSystem()], sink: log);
        clock.Run(world, world.Calendar.HoursPerMonth);
        return log;
    }

    /// <summary>O que o mundo já tinha quando o bloco foi ligado (remédio, povo separado, ideologia, organização) ganha nome na passada do mês, de quem é dele.</summary>
    [Fact]
    public void A_remedy_a_people_an_ideology_and_an_organization_are_named_by_their_own_people()
    {
        var (world, maker, _, stranger, _) = Discovered();
        var remedy = Preparation.Create(ChemistryRules.Fertility, [new Ingredient(1, 2)], maker.Id.Value, 0, 0);
        var chemistry = world.Invention!.Chemistry ??= new ChemistryLedger();
        chemistry.Add(remedy);
        chemistry.Learn(new KnownPreparation(maker.Id.Value, remedy.Id, 1000, DesignOrigin.Invented, 0, 500, 0));
        world.UseCultures(new CultureRules { Ideologies = new() });
        world.Cultures!.Ensure(9, _ => (int[])world.CultureModel!.Norm.Clone()).Parent = maker.Culture.Id;
        var ideology = new Ideology { Id = 1, Founder = stranger.Id.Value, City = stranger.City.Value, Axes = [0], Values = [9_000] };
        ideology.Add(new IdeologyFollower(stranger.Id.Value, 0));
        world.Cultures.Ideologies = [ideology];
        world.UseOrganizations(new OrganizationRules());
        var guild = new Organization(1, "guilda", maker.City, null, 0, [maker.Id.Value], [new OrganizationMember(maker.Id.Value, 0, OrganizationMember.Member)]);
        guild.Lead(maker.Id.Value, 0);
        world.Organizations!.Add(guild);
        Month(world);

        int? NamedBy(string entity) => world.Denominations!.Items.Where(d => d.Entity == entity).Select(d => (int?)d.Culture).SingleOrDefault();
        Assert.Equal(maker.Culture.Id, NamedBy(Denominating.OfRemedy(remedy.Id)));
        Assert.Equal(9, NamedBy(Denominating.OfCulture(9)));
        Assert.Equal(stranger.Culture.Id, NamedBy(Denominating.OfIdeology(1)));
        Assert.Equal(maker.Culture.Id, NamedBy(Denominating.OfOrganization(1)));
        Assert.Null(NamedBy(Denominating.OfCulture(maker.Culture.Id))); // o povo do começo já tem o nome do período
    }

    [Fact]
    public void The_culture_that_discovers_names_it_and_another_gives_its_own_name_when_it_learns()
    {
        var (world, maker, _, stranger, design) = Discovered();
        var log = Month(world);
        var first = Assert.Single(world.Denominations!.Items);
        Assert.Equal(($"design:{design.Id}", maker.Culture.Id, (long?)maker.Id.Value), (first.Entity, first.Culture, first.By));
        Assert.Equal(WorldEventKind.ThingNamed, Assert.Single(log.Events).Kind);

        world.Invention!.Learn(new KnownDesign(stranger.Id.Value, design.Id, 900, DesignOrigin.Taught, 5));
        Month(world);
        Assert.Equal([maker.Culture.Id, stranger.Culture.Id], world.Denominations.Items.Select(d => d.Culture));
        Assert.NotEqual(world.Denominations.Items[0].Token, world.Denominations.Items[1].Token);

        Month(world); // um nome dado não se dá de novo
        Assert.Equal(2, world.Denominations.Items.Count);
    }

    /// <summary>A vila que inventa muito, com duas culturas: quem faz ou aprende a coisa já sai com o nome dela, e não só na virada do mês.</summary>
    [Fact]
    public void A_thing_is_named_in_the_hour_it_is_born_and_in_the_hour_another_people_learns_it()
    {
        var log = new Log();
        var (single, usual) = ScenarioRunner.Create(1, initialPopulation: 60, costWeights: ScenarioRunner.RegionalCostWeights,
            inventionRules: InventionRules.Default with { BaseAttemptChancePm = 1000, FrustrationThresholdMinutes = 30 });
        single.ActiveCities().First().DepositStock(new(4), 5000);
        var world = HalfOfAnotherCulture(single);
        world.UseEmergentNames(new(), new());
        new WorldClock(usual.Systems, usual.MaxIterationsPerTick, log).Run(world, world.Calendar.HoursPerYear * 2);

        var expected = new Dictionary<(string Entity, int Culture), long>();
        foreach (var e in log.Events)
        {
            string[] part = e.Payload.Split('|');
            if (e.Kind == WorldEventKind.DesignPrototyped) Knows(Denominating.OfDesign(world, int.Parse(part[1])), CultureOf(part[0]), e.Tick);
            else if (e.Kind == WorldEventKind.DesignLearned) Knows(Denominating.OfDesign(world, int.Parse(part[2])), CultureOf(part[0]), e.Tick);
        }
        Assert.Contains(expected.Keys, k => k.Entity.StartsWith("design:", StringComparison.Ordinal));
        Assert.Contains(expected.Keys.GroupBy(k => k.Entity), g => g.Count() == 2); // as duas culturas chegaram à mesma coisa
        Assert.All(expected, known => Assert.Equal(known.Value, world.Denominations!.Find(known.Key.Entity, known.Key.Culture)?.Tick));
        Assert.Equal(world.Denominations!.Items.Count(d => !d.Entity.StartsWith("trade:", StringComparison.Ordinal)), log.Events.Count(e => e.Kind == WorldEventKind.ThingNamed));

        void Knows(string entity, int culture, long tick) => expected.TryAdd((entity, culture), tick);
        int CultureOf(string npc) => world.Npcs.First(n => n.Id.Value == long.Parse(npc)).Culture.Id;
    }

    /// <summary>A técnica da cidade (calçar, cavar poço, uma parte do prédio, a ponte) também sai com nome da obra que a descobriu.</summary>
    [Theory]
    [InlineData("paving")]
    [InlineData("well")]
    [InlineData("bridge")]
    [InlineData("building:")]
    public void A_technique_of_the_city_is_named_in_the_hour_the_trial_ends(string category)
    {
        var (world, maker, _, _, _) = Discovered();
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var city = world.ActiveCities().First().Id;
        int culture = maker.Culture.Id;
        if (category == "paving") LivingWorld.Simulation.Cities.Streets.PavingTechnique.Handle(world, ctx, $"paving|{city.Value}|{culture}|5.5.5");
        else if (category == "well") LivingWorld.Simulation.Cities.Wells.WellTechnique.Learned(world, ctx, city, $"{culture}|5.5.5");
        else if (category == "building:")
        {
            category += world.StreetRules.Crafts!.Parts[0].Key;
            LivingWorld.Simulation.Cities.Crafts.BuildingCraftWorks.Learned(world, ctx, city, world.StreetRules.Crafts.Parts[0].Key, 2, $"{culture}|5.5.5", 0);
        }
        else LivingWorld.Simulation.Cities.Streets.BridgeDecision.Finish(world, ctx, new() { City = city.Value, Cells = [] });
        var born = Assert.Single(world.Technologies, t => t.Category == category);
        Assert.Equal(ctx.CurrentTick, world.Denominations!.Find(Denominating.OfTechnology(category, born.Vector.Key), born.Culture.Id)?.Tick);
    }

    [Fact]
    public void Without_the_block_nobody_names_anything_and_the_world_is_the_same()
    {
        var (off, _, _, _, _) = Discovered(on: false);
        Month(off);
        Assert.Null(off.Denominations);
        Assert.DoesNotContain("Denomination", WorldSnapshot.Serialize(off), StringComparison.Ordinal);
        Assert.DoesNotContain("NoveltyRules", WorldSnapshot.Serialize(off), StringComparison.Ordinal);
    }

    [Fact]
    public void A_technology_is_named_by_its_culture_and_its_variation_keeps_the_name()
    {
        var (world, maker, _, _, _) = Discovered();
        var city = world.ActiveCities().First().Id;
        world.AddTechnology(new Technology(maker.Culture, "paving", new([3, 1, 4]), 1, city, null, [city]));
        world.AddTechnology(new Technology(maker.Culture, "paving", new([3, 1, 5]), 2, city, "3.1.4", [city]));
        Month(world);
        Assert.Single(world.Denominations!.Items, d => d.Entity.StartsWith("technology:", StringComparison.Ordinal));
        Assert.NotNull(world.Denominations.Find("technology:paving:3.1.4", maker.Culture.Id));
    }

    [Theory]
    [InlineData(NoveltyMeasure.Distance)]
    [InlineData(NoveltyMeasure.Parts)]
    public void A_variation_has_the_name_of_the_invention_and_a_different_thing_has_its_own(NoveltyMeasure measure)
    {
        var (world, maker, _, _, design) = Discovered(novelty: new() { Measure = measure });
        var longer = Add(world, maker, [NoveltyRulesTests.Box(2200), NoveltyRulesTests.Box(2200, y: 400)], 1);
        var other = Add(world, maker, [NoveltyRulesTests.Box(900, material: 4, wall: 30), NoveltyRulesTests.Box(300, material: 5), NoveltyRulesTests.Box(400, material: 6)], 2);
        Assert.Equal((design.Id, other.Id), (world.Invention!.RootOf(longer.Id), world.Invention.RootOf(other.Id)));
        Month(world);
        Assert.Equal([$"design:{design.Id}", $"design:{other.Id}"], world.Denominations!.Items.Select(d => d.Entity));
    }

    [Fact]
    public void Small_steps_do_not_carry_the_name_far_from_the_invention()
    {
        var (world, maker, _, _, design) = Discovered(novelty: new() { MinDistancePm = 150 });
        short length = 2000;
        Design last = design;
        for (int step = 1; step <= 12; step++)
        {
            length = (short)(length * 11 / 10);
            last = Add(world, maker, [NoveltyRulesTests.Box(length, width: (short)(400 + 40 * step)), NoveltyRulesTests.Box(length, width: (short)(400 + 40 * step), y: 400)], step);
        }
        Assert.NotEqual(design.Id, world.Invention!.RootOf(last.Id));
        Assert.All(world.Invention.Variations!, v => Assert.False(world.Invention.IsVariation(v.RootId)));
    }

    [Fact]
    public void Without_the_novelty_block_every_design_is_its_own_thing()
    {
        var (world, maker, _, _, _) = Discovered();
        var longer = Add(world, maker, [NoveltyRulesTests.Box(2001), NoveltyRulesTests.Box(2000, y: 400)], 1);
        Assert.Equal(longer.Id, world.Invention!.RootOf(longer.Id));
        Assert.Null(world.Invention.Variations);
    }

    [Fact]
    public void Teaching_loses_more_without_a_word_less_with_another_word_and_nothing_among_kin_or_who_knows_a_variation()
    {
        var (world, maker, kin, stranger, design) = Discovered(new() { NoWordLossPm = 300, OtherWordLossPm = 100 }, new());
        Assert.Equal(700, Denominating.UnderstoodPm(world, maker, kin, design.Id)); // ninguém deu nome ainda
        Month(world);
        Assert.Equal(1000, Denominating.UnderstoodPm(world, maker, kin, design.Id));
        Assert.Equal(700, Denominating.UnderstoodPm(world, maker, stranger, design.Id));

        var elsewhere = world.Npcs.First(n => n.IsAlive && n.Culture == stranger.Culture && n != stranger);
        world.Invention!.Learn(new KnownDesign(elsewhere.Id.Value, design.Id, 900, DesignOrigin.Taught, 5));
        Month(world);
        Assert.Equal(900, Denominating.UnderstoodPm(world, maker, stranger, design.Id));

        var longer = Add(world, maker, [NoveltyRulesTests.Box(2200), NoveltyRulesTests.Box(2200, y: 400)], 1);
        Assert.Equal(1000, Denominating.UnderstoodPm(world, maker, elsewhere, longer.Id));
        world.UseEmergentNames(null, null);
        Assert.Equal(1000, Denominating.UnderstoodPm(world, maker, stranger, design.Id));
    }

    [Fact]
    public void Every_field_of_a_denomination_is_in_the_hash_and_no_label_is()
    {
        var (world, _, _, _, _) = Discovered();
        Month(world);
        string hash = WorldSnapshot.CanonicalHash(world);
        var given = world.Denominations!.Items[0];
        foreach (var field in typeof(Denomination).GetProperties().Where(p => p.SetMethod is not null))
        {
            var changed = given with { };
            object? value = field.GetValue(given);
            field.SetValue(changed, value switch { string s => s + "x", int i => i + 1, long l => l + 1, _ => throw new InvalidOperationException(field.Name) });
            world.DenominationsToWrite().Items[0] = changed;
            Assert.NotEqual(hash, WorldSnapshot.CanonicalHash(world));
        }
        world.DenominationsToWrite().Items[0] = given;
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(world));
        world.LabelName(given.LabelKey, new NameLabel("Jangada", "teste", "Jangada"));
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(world));
        Assert.Equal("Jangada", WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).NameLabels![given.LabelKey].Text); // e sobrevive ao salvar
    }

    [Fact]
    public void Without_a_model_each_culture_has_its_own_word_always_the_same()
    {
        var (world, _, _, stranger, design) = Discovered();
        world.Invention!.Learn(new KnownDesign(stranger.Id.Value, design.Id, 900, DesignOrigin.Taught, 5));
        Month(world);
        var words = EmergentNames.All(world, PresentationNames.None);
        Assert.Equal(2, words.Select(w => w.Text).Distinct().Count());
        Assert.All(words, w => Assert.True(w.Text.Length >= 3 && w.Source == EmergentNames.Composed));
        Assert.Equal(words, EmergentNames.All(world, PresentationNames.None));
        Assert.Equal(words[0].Text, EmergentNames.OfDesign(world, PresentationNames.None, design.Id));
        Assert.Equal("uma peça de 2 partes para atravessar a água", EmergentNames.Describe(world, PresentationNames.None, words[0].Given.Entity));
    }

    /// <summary>O que não tem frase própria é dito sem inventar uso: nem toda peça é barco, nem toda técnica é calçamento.</summary>
    [Fact]
    public void What_has_no_phrase_of_its_own_is_not_called_a_boat_or_a_paving()
    {
        var (world, _, _, _, _) = Discovered();
        string? Of(string entity) => EmergentNames.Describe(world, PresentationNames.None, entity);
        Assert.Equal("um jeito novo de calçar a rua", Of("technology:paving:1,2"));
        Assert.Equal("um jeito novo de encurtar a viagem", Of("technology:mobility:1,2"));
        Assert.Equal("um jeito novo de cavar poço", Of("technology:well:1,2"));
        Assert.Equal("um jeito novo de não engravidar", Of("technology:fertility-control:1,2"));
        Assert.Equal("um saber novo", Of("technology:cart:1,2"));
        Assert.Equal(("uma peça inteira para puxar carga por terra", "uma peça de 3 partes", "uma peça inteira"),
            (EmergentNames.Piece("haul", 1), EmergentNames.Piece("weapon", 3), EmergentNames.Piece("flight", 1)));
    }

    /// <summary>A peça de se fazer ouvir (#187) nasce por outro caminho: também ganha nome de quem a fez, e a quase igual é variação dela.</summary>
    [Fact]
    public void A_piece_to_be_heard_is_named_and_its_near_copy_is_a_variation()
    {
        var (world, maker, _, _, _) = Discovered(novelty: new());
        world.UseInvention(world.InventionRules! with { Signals = SignalRules.Default }, world.Invention);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var hollow = LivingWorld.Tests.Unit.Invention.MessageTests.Hollow;
        int first = SignalInvention.CompletePrototype(world, ctx, maker, hollow, DesignOrigin.Derived, 0);
        int second = SignalInvention.CompletePrototype(world, ctx, maker, [hollow[0] with { WallMm = 32 }], DesignOrigin.Derived, first);

        Assert.True(first != 0 && second != 0 && first != second);
        Assert.NotNull(world.Denominations!.Find($"design:{first}", maker.Culture.Id));
        Assert.True(world.Invention!.IsVariation(second));
        Assert.Equal(first, world.Invention.RootOf(second));
        Assert.Contains("para se fazer ouvir de longe", EmergentNames.Describe(world, PresentationNames.None, $"design:{first}"));
    }

    /// <summary>O jogador lê o nome do tipo do grupo, ou o identificador em palavras, nunca o código.</summary>
    [Theory]
    [InlineData(null, "um grupo (irmandade do pao) fundado")]
    [InlineData("Irmandade do Pão", "um grupo (Irmandade do Pão) fundado")]
    public void A_group_is_told_by_the_name_of_its_type(string? name, string expected)
    {
        var (world, _, _, _, _) = Discovered();
        var rules = new LivingWorld.Domain.Organizations.OrganizationRules { Types = [new() { Id = "irmandade-do_pao", Name = name }] };
        var ledger = new LivingWorld.Simulation.Organizations.OrganizationLedger(2, [new(1, "irmandade-do_pao", world.Cities[0].Id, null, 0, [world.Npcs.First().Id.Value])]);
        world.UseOrganizations(rules, ledger);
        Assert.StartsWith(expected, EmergentNames.Describe(world, PresentationNames.None, "organization:1"));
        Assert.Equal(name is not null, WorldSnapshot.Serialize(world).Contains("Irmandade do P", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{"EmergentNames":{"NoWordLossPm":901}}""", "EmergentNames.NoWordLossPm")]
    [InlineData("""{"EmergentNames":{"OtherWordLossPm":500}}""", "EmergentNames.OtherWordLossPm")]
    [InlineData("""{"EmergentNames":{"Nome":1}}""", "EmergentNames")]
    [InlineData("""{"Novelty":{"Measure":"Olho"}}""", "Novelty.Measure")]
    [InlineData("""{"Novelty":{"MinParts":0}}""", "Novelty.MinParts")]
    public void A_wrong_block_is_refused_by_field(string scenario, string path)
    {
        string? error = NamingBlocks.LoadNames(scenario) is { IsSuccess: false } n ? n.Error : NamingBlocks.LoadNovelty(scenario).Error;
        Assert.StartsWith(path, error);
    }
}
