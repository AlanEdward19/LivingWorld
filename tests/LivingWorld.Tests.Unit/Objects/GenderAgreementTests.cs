using LivingWorld.Api.Periods;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Periods;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#534 (AD-385): o que depende do gênero da pessoa vem flexionado por dado (forma feminina no catálogo e no período), não por
/// regra de texto: a Marina está "Tranquila", é "Lavradora", "Professora", foi "Contratada". Quem não tem a forma feminina diz a mesma.</summary>
public class GenderAgreementTests
{
    private static WorldState Sandbox()
    {
        var root = SandboxFixtures.Parse();
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        world.ClearOpeningPass();
        return world;
    }

    /// <summary>#1426: a cara do golpe é validada como a do catálogo de humor.</summary>
    [Theory]
    [InlineData("face", "careta")]
    [InlineData("color", "roxo")]
    [InlineData("color", "b58ae")]
    [InlineData("icon", "um-icone-comprido-demais-para-a-tela")]
    public void The_look_of_a_blow_is_checked_at_the_door(string field, string value)
    {
        var root = SandboxFixtures.Parse();
        root["Social"] = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "social.json")))!["Social"]!.DeepClone();
        root["Social"]!["mood"]!["struck"]![field] = value;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains($"Social.mood.struck.{field}", loaded.Error);
    }

    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    /// <summary>#1426: o painel e a etiqueta sobre a cabeça dizem a mesma palavra, e o golpe recente troca a palavra sem mexer na nota.</summary>
    [Fact]
    public void The_panel_and_the_tag_say_the_same_and_a_fresh_blow_shows_without_moving_the_score()
    {
        var world = Sandbox();
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var before = MoodMechanic.ViewOf(world, marina, Now(world))!;
        Assert.Equal("Tranquila", before.EmotionName);

        PlayerCombat.NoteIncoming(marina, CombatOutcome.Hit, 6, 1, Now(world));
        PlayerCombat.NoteIncoming(marina, CombatOutcome.Dodged, 0, 1, Now(world) + 2000); // a esquiva seguinte não apaga o golpe que doeu
        var struck = MoodMechanic.ViewOf(world, marina, Now(world) + 60_000)!;
        Assert.Equal(("Abalada", "Abalada", before.Score), (struck.EmotionName, SocialInteractions.RelationOf(world, world.Npcs.Single(n => n.Name == "Rafael"), marina)!.Mood, struck.Score));
        Assert.Equal("Abalada", struck.Label); // #1426: a ficha não diz «Chateada» num lugar e «Abalada» no outro
        Assert.Equal(("tense", "fear", "b58ae0"), (struck.Icon, struck.Face, struck.Color)); // quem acabou de apanhar não faz cara de feliz
        if (marina.Interior?.Building is { } home)
        {
            var seen = LivingWorld.Api.Visual.Projection.InteriorProjector.BuildOccupants(world, home)!.Single(o => o.Npc == marina.Id).Mood!;
            Assert.Equal(("Abalada", "tense", "b58ae0"), (seen.Name, seen.Icon, seen.Color)); // dentro de casa, a mesma palavra com a mesma cara
        }
        Assert.Null(struck.Reason); // a causa é o golpe, não a fome
        Assert.Equal("Tranquila", MoodMechanic.ViewOf(world, marina, Now(world) + 31 * 60_000)!.EmotionName);
    }

    [Fact]
    public void A_woman_reads_her_emotion_her_praise_and_her_mood_label_in_the_feminine_and_a_man_in_the_masculine()
    {
        var world = Sandbox();
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        Assert.Equal(Sex.Female, marina.Sex);

        Assert.Equal("Tranquila", MoodMechanic.ViewOf(world, marina, Now(world))!.EmotionName);
        Assert.Equal("Tranquilo", MoodMechanic.ViewOf(world, rafael, Now(world))!.EmotionName);

        var compliment = world.ObjectCatalog!.Social!.Find("compliment")!;
        MoodMechanic.OnSocial(world, compliment, rafael, marina, accepted: true, Now(world));
        MoodMechanic.OnSocial(world, compliment, marina, rafael, accepted: true, Now(world));
        Assert.Contains(MoodMechanic.Moments(world, marina, Now(world)), m => m.Name == "Elogiada por Rafael");
        Assert.Contains(MoodMechanic.Moments(world, rafael, Now(world)), m => m.Name == "Elogiado por Marina");

        var social = world.ObjectCatalog.Social;
        var labels = social.Mood.Labels;
        string hers = SocialInteractions.Mood(world, social, marina, Now(world)).Label;
        Assert.Contains(hers, labels.Select(l => l.LabelFor(Sex.Female)));
        Assert.DoesNotContain(hers, labels.Where(l => l.LabelFemale is not null).Select(l => l.Label));
    }

    [Fact]
    public void A_woman_hired_as_a_teacher_is_contratada_and_professora_in_the_notice_and_the_title()
    {
        var world = Sandbox();
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        world.Careers?.RemoveJob(marina.Id.Value);

        Assert.True(CareerWork.Hire(world, marina, "ensino", 1, world.FindWorkplace(new WorkplaceId(2))!, Now(world), announce: true).IsSuccess);

        var notice = world.Careers!.Notices.Last(n => n.Npc == marina.Id.Value && n.Kind == "hired");
        Assert.True(notice.Text.StartsWith("Contratada: Professora (", StringComparison.Ordinal), notice.Text);
    }

    /// <summary>A varredura do dado: todo nome de emoção, momento, título de carreira e rótulo de humor que termina como adjetivo masculino
    /// ("-o", "-or", "-ado", "-ido") tem a forma feminina escrita. Um nome novo sem ela reprova aqui, não no texto da Marina.</summary>
    [Fact]
    public void Every_shipped_gendered_name_has_its_feminine_form_in_the_data()
    {
        var world = Sandbox();
        var moods = world.ObjectCatalog!.Moods!;
        var careers = world.ObjectCatalog.Careers!;
        var social = world.ObjectCatalog.Social!;
        var missing = new List<string>();
        foreach (var e in moods.Emotions)
            if (Masculine(e.Name) && e.NameFemale is null) missing.Add($"emoção {e.Id}: {e.Name}");
        foreach (var m in moods.Moments)
            if (Masculine(m.Name.Split(' ')[0]) && m.NameFemale is null) missing.Add($"momento {m.Id}: {m.Name}");
        foreach (var c in careers.Careers)
            foreach (var level in c.Levels)
                if (Masculine(level.Title.Split(' ')[0]) && level.TitleFemale is null) missing.Add($"carreira {c.Id}/{level.Id}: {level.Title}");
        foreach (var label in social.Mood.Labels)
            if (Masculine(label.Label) && label.LabelFemale is null) missing.Add($"humor: {label.Label}");
        Assert.True(missing.Count == 0, string.Join(" | ", missing));
    }

    /// <summary>A palavra que, sozinha, já marca o masculino de uma pessoa (adjetivo ou ofício): "-ado", "-ido", "-oso", "-eiro", "-dor", "Tranquilo".</summary>
    private static bool Masculine(string word)
    {
        string w = word.TrimEnd('.', '!', ',');
        if (w.Length < 3 || w.Contains('{')) return false;
        return w.EndsWith("ado") || w.EndsWith("ido") || w.EndsWith("oso") || w.EndsWith("ivo") || w.EndsWith("into") || w.EndsWith("eiro")
            || w.EndsWith("dor") || w.EndsWith("tor") || w is "Tranquilo" or "Tenso" or "Sozinho" or "Professor" or "Monitor" or "Exausto" or "Tonto";
    }

    [Fact]
    public void The_trade_of_a_woman_is_lavradora_from_the_period_data_and_the_rule_only_covers_a_period_without_it()
    {
        string json = DefaultPeriodSeeder.PayloadFor(DefaultPeriodSeeder.PresetIds[0]);
        var names = PresentationNames.From(PeriodCatalog.From(PeriodDefinitionValidator.Validate(json).Value!));
        Assert.Equal("Lavradora", names.Profession(1, Sex.Female));
        Assert.Equal("Artesã", names.Profession(2, Sex.Female));
        Assert.Equal("Lavrador", names.Profession(1, Sex.Male));

        var noData = PresentationNames.None with { Professions = new Dictionary<int, string> { [1] = "Ferreiro" } };
        Assert.Equal("Ferreira", noData.Profession(1, Sex.Female)); // cadastro antigo do operador: a concordância cobre
        Assert.Null(noData.Profession(9, Sex.Female));
    }

    [Fact]
    public void The_sheet_of_a_woman_names_her_trade_in_the_feminine_and_says_her_emotion_in_the_feminine()
    {
        string json = DefaultPeriodSeeder.PayloadFor(DefaultPeriodSeeder.PresetIds[0]);
        var world = ScenarioLoaderV2.LoadWorld(json).Value.World;
        var names = PresentationNames.From(PeriodCatalog.From(PeriodDefinitionValidator.Validate(json).Value!));
        var woman = world.Npcs.First(n => n.IsAlive && n.Sex == Sex.Female && n.Profession.Id == 1);
        var man = world.Npcs.First(n => n.IsAlive && n.Sex == Sex.Male && n.Profession.Id == 1);

        var hers = EntityInspectionQuery.Named(NpcInspectionQuery.Inspect(world, woman.Id).Value!, names);
        var his = EntityInspectionQuery.Named(NpcInspectionQuery.Inspect(world, man.Id).Value!, names);

        Assert.Equal("Lavradora", hers.ProfessionName);
        Assert.Equal("Lavrador", his.ProfessionName);
        Assert.Equal(1, hers.Profession.Id); // o id do contrato segue o mesmo: o nome é aditivo
    }
}
