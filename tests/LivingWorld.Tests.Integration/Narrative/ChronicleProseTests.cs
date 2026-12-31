using LivingWorld.Api.Narrative;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Narrative;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Integration.Narrative;

/// <summary>#1458: a crônica escrita pelo motor conta em ordem, com nome e ligação entre os fatos, e nunca muda o mundo.</summary>
public class ChronicleProseTests
{
    /// <summary>No nascimento o motor escreve "filho|mãe|pai|casa" e guarda as pessoas como pai, filho, mãe; na morte por doença, "pessoa|doença".</summary>
    private static Fact Of(long id, long tick, WorldEventKind kind, params NpcId[] who) =>
        new(new FactId(id), tick, kind, kind == WorldEventKind.Birth && who.Length == 3 ? [who[2], who[0], who[1]] : [.. who], null, 0.5, string.Join("|", who.Select(w => w.Value)) + (kind switch { WorldEventKind.Birth => "|0" + (who.Length == 1 ? "|0|0" : ""), WorldEventKind.Disease => "|5", _ => "" }));

    [Fact]
    public void It_tells_in_order_with_names_and_links_the_child_to_the_wedding()
    {
        var (world, _) = ScenarioRunner.Create(1458, initialPopulation: 6);
        var (a, b, child) = (world.Npcs[0], world.Npcs[1], world.Npcs[2]);
        long month = world.Calendar.HoursPerYear / world.Calendar.MonthsPerYear;
        var facts = new[] { Of(2, month * 11, WorldEventKind.Birth, child.Id, b.Id, a.Id), Of(1, month, WorldEventKind.Marriage, a.Id, b.Id) };

        string told = ChronicleProse.Of(world, facts);
        Assert.StartsWith("No dia 1 do mês 2 do ano ", told);
        Assert.Contains($"No mês 12, o casal {a.Name} e {b.Name} teve ", told);
        Assert.EndsWith($", {child.Name}.", told);
        Assert.True(told.IndexOf("casa", StringComparison.Ordinal) < told.IndexOf(child.Name, StringComparison.Ordinal));
        Assert.Equal(told, ChronicleProse.Of(world, facts.Reverse()));
    }

    [Fact]
    public void Births_of_the_same_month_share_a_sentence_and_a_fact_without_people_keeps_its_own_words()
    {
        var (world, _) = ScenarioRunner.Create(1458, initialPopulation: 6);
        string told = ChronicleProse.Of(world, [Of(1, 0, WorldEventKind.Birth, world.Npcs[0].Id), Of(2, 24, WorldEventKind.Birth, world.Npcs[1].Id)]);
        Assert.StartsWith("No mês 1 do ano ", told); // dias diferentes: o dia vem com cada um, e a frase não diz o do primeiro
        Assert.EndsWith($", nasceram {world.Npcs[0].Name} (dia 1) e {world.Npcs[1].Name} (dia 2).", told);
        string after = ChronicleProse.Of(world, [Of(1, 0, WorldEventKind.Birth, world.Npcs[0].Id), Of(2, 24, WorldEventKind.Birth, world.Npcs[1].Id),
            Of(3, 25, WorldEventKind.Marriage, world.Npcs[2].Id, world.Npcs[3].Id)]);
        Assert.Contains(". No dia 2 do mesmo mês, ", after); // "no mesmo dia" não diria qual dos dois
        Assert.DoesNotContain("No mesmo dia", after);
        string same = ChronicleProse.Of(world, [Of(1, 0, WorldEventKind.Birth, world.Npcs[0].Id), Of(2, 3, WorldEventKind.Birth, world.Npcs[1].Id)]);
        Assert.StartsWith("No dia 1 do mês 1 do ano ", same);
        Assert.EndsWith($", nasceram {world.Npcs[0].Name} e {world.Npcs[1].Name}.", same);
        var town = world.Npcs[0].City;
        string famine = ChronicleProse.Of(world, [new Fact(new FactId(1), 0, WorldEventKind.Starvation, [], town, 0.9, $"famine|{town.Value}|37|0|0")]);
        Assert.EndsWith(", a fome matou várias pessoas no mesmo ano.", famine);
    }

    [Fact]
    public void An_outbreak_says_who_fell_ill_first()
    {
        var (world, _) = ScenarioRunner.Create(1458, initialPopulation: 6);
        var (who, town) = (world.Npcs[3], world.Npcs[3].City);
        string told = ChronicleProse.Of(world, [new Fact(new FactId(1), 0, WorldEventKind.OutbreakStarted, [who.Id], town, 0.9, $"0|{who.Id.Value}|{town.Value}")]);
        Assert.EndsWith($", um surto de doença começou na cidade; {who.Name} foi a primeira pessoa a adoecer.", told);
    }

    /// <summary>Quem o texto já citou é ligado ao que veio antes: nasceu nele, ou foi o primeiro doente.</summary>
    [Fact]
    public void A_death_remembers_the_birth_and_the_first_case_the_text_already_told()
    {
        var (world, _) = ScenarioRunner.Create(1458, initialPopulation: 6);
        var (kin, town) = (world.Npcs[3], world.Npcs[3].City);
        var who = new Npc(new NpcId(9001), "Alis", Sex.Female, WorldDate.FromHours(world.Calendar, 0), kin.Culture, kin.BirthLocation, null, null, null, 90,
            kin.Personality, kin.Profession, kin.CurrentLocation, city: town);
        world.AddNpc(who);
        long month = world.Calendar.HoursPerMonth, day = world.Calendar.HoursPerDay;
        Fact born(long at) => Of(1, at, WorldEventKind.Birth, who.Id);
        Fact outbreak(NpcId first) => new(new FactId(2), month * 2, WorldEventKind.OutbreakStarted, [first], town, 0.9, $"5|{first.Value}|{town.Value}");
        Fact death(long at) => Of(3, at, WorldEventKind.Disease, who.Id);

        Assert.EndsWith($", a recém-nascida {who.Name} não resistiu ao surto.",
            ChronicleProse.Of(world, [outbreak(world.Npcs[0].Id), born(month * 2 + day * 10), death(month * 2 + day * 15)]));
        Assert.EndsWith($", {who.Name}, nascida no mês 1, não resistiu ao surto.",
            ChronicleProse.Of(world, [born(0), outbreak(world.Npcs[0].Id), death(month * 2 + day * 20)]));
        Assert.EndsWith($", {who.Name}, a primeira a adoecer, não resistiu ao surto.",
            ChronicleProse.Of(world, [outbreak(who.Id), death(month * 3)]));
        string stranger = ChronicleProse.Of(world, [outbreak(world.Npcs[0].Id), death(month * 3)]);
        Assert.EndsWith($"; {world.Npcs[0].Name} foi a primeira pessoa a adoecer. No mês 4, {who.Name} não resistiu ao surto.", stranger);
    }

    /// <summary>"Do surto" só com a mesma doença, na mesma cidade e enquanto o surto durava: o fim dele não vira fato, então valem o começo e as mortes seguidas.</summary>
    [Fact]
    public void A_death_is_of_the_outbreak_only_when_the_record_ties_them()
    {
        var (world, _) = ScenarioRunner.Create(1458, initialPopulation: 6);
        var (who, town) = (world.Npcs[3], world.Npcs[3].City);
        Fact outbreak(int disease, string city) => new(new FactId(1), 0, WorldEventKind.OutbreakStarted, [who.Id], town, 0.9, $"{disease}|{who.Id.Value}|{city}");
        var death = Of(3, world.Calendar.HoursPerMonth, WorldEventKind.Disease, who.Id);
        string here = town.Value.ToString();

        Assert.EndsWith(", o primeiro a adoecer, não resistiu ao surto.".Replace("o primeiro", who.Sex == Sex.Female ? "a primeira" : "o primeiro"),
            ChronicleProse.Of(world, [outbreak(5, here), death]).Split(" e deixou")[0].TrimEnd('.') + ".");
        foreach (var other in new[] { outbreak(7, here), outbreak(5, Guid.Empty.ToString("D").Replace('0', '9')) })
        {
            string told = ChronicleProse.Of(world, [other, death]);
            Assert.DoesNotContain("ao surto", told);
            Assert.DoesNotContain("a adoecer,", told);
        }
        var late = Of(4, world.Calendar.HoursPerDay * 80, WorldEventKind.Disease, who.Id);
        Assert.DoesNotContain("ao surto", ChronicleProse.Of(world, [outbreak(5, here), late]));
        foreach (int day in new[] { 27, 54 }) // as mortes que o jogo gravou no meio mostram que o surto continuava
            world.AddFact(new Fact(world.NextFactIdAndAdvance(), world.Calendar.HoursPerDay * day, WorldEventKind.Disease, [world.Npcs[0].Id], town, 0.5, $"{world.Npcs[0].Id.Value}|5"));
        Assert.Contains("ao surto", ChronicleProse.Of(world, [outbreak(5, here), late]));
        Assert.DoesNotContain("ao surto", ChronicleProse.Of(world, [outbreak(5, here), late with { Tick = world.Calendar.HoursPerYear * 9 }]));
    }

    /// <summary>O surto e as mortes gravados pelo próprio jogo: cada morte tem dois registros, e o fim do surto, nenhum.</summary>
    [Fact]
    public void A_lived_outbreak_names_each_dead_once_and_ends()
    {
        var plague = new DiseaseRules(true, [new DiseaseProfile(1, 0.3, 0.6, 6, 36000) { IncubationDays = 2 }], OutbreakPopulationThreshold: 20, OutbreakDailyChance: 0.1);
        var (world, clock) = ScenarioRunner.Create(1458, initialPopulation: 40, historyRules: HistoryRules.Default with { SkeletonSignificanceThreshold = 0.4 }, diseaseRules: plague);
        clock.Run(world, world.Calendar.HoursPerYear);
        var outbreak = world.Facts.First(f => f.Kind == WorldEventKind.OutbreakStarted);
        var deaths = world.Facts.Where(f => f.Kind == WorldEventKind.Disease && f.Tick > outbreak.Tick).ToList();
        var dead = deaths.GroupBy(f => f.Participants[0]).ToList();
        Assert.True(dead.Count > 1);
        Assert.Contains(dead, d => d.Count() == 2);
        Assert.DoesNotContain(world.Facts, f => f.Kind == WorldEventKind.OutbreakEnded);

        string all = ChronicleProse.Of(world, deaths);
        foreach (var one in dead)
        {
            string name = world.FindNpc(one.Key)!.Name;
            Assert.Equal(dead.Count(d => world.FindNpc(d.Key)!.Name == name) + 1, all.Split(name).Length);
        }
        var first = dead[0].ToList();
        Assert.Contains("ao surto", ChronicleProse.Of(world, [outbreak, .. first]));
        string later = ChronicleProse.Of(world, [outbreak, .. first.Select(f => f with { Tick = f.Tick + world.Calendar.HoursPerYear * 9 })]);
        Assert.DoesNotContain("ao surto", later);
        Assert.Contains("doença", later);
    }

    [Theory]
    [InlineData(WorldEventKind.Accident, "acidentes mataram ")]
    [InlineData(WorldEventKind.OldAge, "morreram de velhice ")]
    [InlineData(WorldEventKind.Exhaustion, "morreram de exaustão ")]
    [InlineData(WorldEventKind.MaternalDeath, "morreram no parto ")]
    public void Deaths_told_together_keep_their_cause(WorldEventKind kind, string words)
    {
        var (world, _) = ScenarioRunner.Create(1458, initialPopulation: 6);
        Assert.EndsWith($", {words}{world.Npcs[0].Name} e {world.Npcs[1].Name}.",
            ChronicleProse.Of(world, [Of(1, 0, kind, world.Npcs[0].Id), Of(2, 1, kind, world.Npcs[1].Id)]));
    }

    [Theory]
    [InlineData(1, "depois de 1 dia desaparecid")]
    [InlineData(12, "depois de 12 dias desaparecid")]
    [InlineData(100_000, " anos desaparecid")]
    public void A_return_says_how_long_the_record_says(int days, string words)
    {
        var (world, _) = ScenarioRunner.Create(1458, initialPopulation: 6);
        var who = world.Npcs[0];
        string told = ChronicleProse.Of(world, [new Fact(new FactId(1), 0, WorldEventKind.Returned, [who.Id], who.City, 0.7, $"{who.Id.Value}|{days}|2|sozinho")]);
        Assert.Contains(words, told);
        Assert.DoesNotContain("muito tempo", told);
    }

    [Fact]
    public void Father_and_son_of_the_same_name_are_two_people()
    {
        var (world, _) = ScenarioRunner.Create(1458, initialPopulation: 6);
        var father = world.Npcs[0];
        var son = new Npc(new NpcId(9002), father.GivenName, Sex.Male, WorldDate.FromHours(world.Calendar, 0), father.Culture, father.BirthLocation, null, null, null, 90,
            father.Personality, father.Profession, father.CurrentLocation, city: father.City);
        world.AddNpc(son);
        var twin = new Npc(new NpcId(9003), father.GivenName, Sex.Male, WorldDate.FromHours(world.Calendar, 0), father.Culture, father.BirthLocation, null, null, null, 90,
            father.Personality, father.Profession, father.CurrentLocation, city: father.City);
        world.AddNpc(twin);
        Assert.Equal(son.Name, twin.Name);
        string told = ChronicleProse.Of(world, [Of(2, 0, WorldEventKind.Birth, son.Id, world.Npcs[1].Id, twin.Id)]);
        Assert.Equal(3, told.Split(son.Name).Length); // o filho e o pai
        Assert.Contains(world.Npcs[1].Name, told);
    }

    [Fact]
    public void Reading_a_lived_town_never_changes_the_world()
    {
        var (world, clock) = ScenarioRunner.Create(1458, initialPopulation: 40, historyRules: HistoryRules.Default);
        clock.Run(world, world.Calendar.HoursPerYear);
        string before = WorldSnapshot.CanonicalHash(world);
        var town = world.Npcs[0].City;
        var document = new ChronicleGenerationSystem().GenerateChronicle(world, town, 0, world.CurrentDate.TotalHours);
        var facts = document.Claims.SelectMany(c => c.EventIds).Select(id => world.FindFact(new FactId(id))!).ToList();
        string told = ChronicleProse.Of(world, facts);
        Assert.NotEmpty(facts);
        Assert.NotEmpty(told);
        foreach (var birth in world.Facts.Where(f => f.Kind == WorldEventKind.Birth && f.Payload.Count(c => c == '|') == 3))
        {
            string born = world.FindNpc(new NpcId(long.Parse(birth.Payload.Split('|')[0], System.Globalization.CultureInfo.InvariantCulture)))!.Name;
            string line = ChronicleProse.Of(world, [birth]);
            Assert.True(line.Contains($"nasceu {born}", StringComparison.Ordinal) || line.EndsWith($", {born}.", StringComparison.Ordinal), line);
        }
        Assert.Equal(before, WorldSnapshot.CanonicalHash(world));
    }
}
