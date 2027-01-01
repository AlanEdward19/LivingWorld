using System.Reflection;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Scenarios;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>#146: a emoção é o que a pessoa sente, nunca um juízo sobre ela (Fase 22, "nenhum campo de moralidade"), e só um acontecimento a
/// escreve: num dia em que nada houve, a leitura decai sozinha e nada é gravado.</summary>
public class EmotionArchitectureTests
{
    private static readonly string[] Judgement = ["moral", "virtue", "karma", "goodness", "badness", "evil", "sinful", "alignment", "goodmood", "badmood", "isgood", "isbad"];

    private static IEnumerable<string> Judging(params Type[] types) =>
        from type in types
        from member in type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
        where member is PropertyInfo or FieldInfo or MethodInfo && Judgement.Any(w => member.Name.Contains(w, StringComparison.OrdinalIgnoreCase))
        select $"{type.Name}.{member.Name}";

    [Fact]
    public void Nothing_a_person_is_or_feels_has_a_moral_field()
    {
        Assert.Empty(Judging(typeof(Npc), typeof(Personality), typeof(PsycheState), typeof(PsycheRules), typeof(Affect), typeof(Emotion),
            typeof(PsycheMechanic), typeof(MoodCatalog), typeof(MoodRules), typeof(MoodEmotion), typeof(MomentDef)));
        Assert.NotEmpty(Judging(typeof(Mutant)));
    }

    private sealed record Mutant(double MoralStanding);

    /// <summary>O humor resumido num número só (agradável contra desagradável) só serve a quem o sente (<see cref="MayReadValence"/>): nenhuma regra de crime,
    /// justiça, família, trabalho ou economia o lê. As regras leem emoção por emoção.</summary>
    [Fact]
    public void No_rule_of_the_world_reads_the_mood_as_one_good_or_bad_number()
    {
        string root = Path.Combine(RepoRoot(), "src", "LivingWorld.Simulation");
        var offenders = new List<string>();
        int scanned = 0;
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.StartsWith("obj/", StringComparison.Ordinal) || relative.StartsWith("bin/", StringComparison.Ordinal) || MayReadValence.Contains(relative)) continue;
            offenders.AddRange(ValenceReads(File.ReadAllText(file)).Select(r => $"{relative}: {r}"));
            scanned++;
        }
        Assert.True(scanned > 200, $"varreu só {scanned} arquivos");
        Assert.True(offenders.Count == 0, "leem o humor como um número só:\n" + string.Join("\n", offenders));
        Assert.NotEmpty(ValenceReads("class M { bool Steals(Affect a) => a.Valence < 0; }"));
    }

    /// <summary>Quem resume o que a própria pessoa sente: o humor do catálogo (tela e rendimento dela), o estado de espírito mostrado na conversa e o cérebro, que
    /// aprende com o próprio alívio. Nenhum julga outra pessoa.</summary>
    private static readonly string[] MayReadValence = ["Objects/MoodMechanic.cs", "Objects/SocialInteractions.cs", "Cognition/BrainMechanic.cs"];

    private static IEnumerable<string> ValenceReads(string source) => CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes()
        .OfType<MemberAccessExpressionSyntax>().Where(a => a.Name.Identifier.Text == nameof(Affect.Valence)).Select(a => a.ToString());

    /// <summary>Uma pessoa de luto, num mundo que anda dia a dia: nos dias sem acontecimento nem conversa dela, o estado gravado da emoção é
    /// o mesmo objeto de antes, e ainda assim o que ela sente cai.</summary>
    [Fact]
    public void A_day_without_events_writes_no_emotion_and_the_feeling_still_fades()
    {
        var (world, clock) = ScenarioRunner.Create(4);
        clock.Run(world, 30 * world.Calendar.HoursPerDay);
        long now = world.CurrentDate.TotalHours;
        foreach (var npc in world.Npcs.Where(n => n.IsAlive).Take(40)) PsycheMechanic.Experience(world, npc, LifeEventKind.ParentDied, -1, now);
        int writes = 0, quietDays = 0, faded = 0;
        for (int day = 0; day < 20; day++)
        {
            var before = world.Npcs.Where(n => n.IsAlive && n.Psyche is not null).ToDictionary(n => n.Id, n => (Psyche: n.Psyche!, Grief: Grief(n)));
            var touched = new HashSet<NpcId>();
            for (int hour = 0; hour < world.Calendar.HoursPerDay; hour++)
            {
                clock.Run(world, 1);
                foreach (var npc in world.Npcs) if (npc.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Socialize || npc.LastTalk is { } t && t.Tick >= world.CurrentDate.TotalHours - 1) touched.Add(npc.Id);
                foreach (var favor in world.Favors?.Entries ?? []) // #1444: receber a ajuda que se pediu também é um acontecimento
                    if (favor.EndTick >= world.CurrentDate.TotalHours - 1 && favor.Oaths.Any(o => o.State == LivingWorld.Simulation.Favors.OathState.Kept)) touched.Add(new NpcId(favor.From));
            }
            foreach (var npc in world.Npcs)
            {
                // dia com acontecimento: uma lembrança nova, ou uma que já havia e foi reavivada (o segundo emprego reforça a lembrança do primeiro)
                if (!npc.IsAlive || touched.Contains(npc.Id) || !before.TryGetValue(npc.Id, out var was)
                    || !(was.Psyche.Memories ?? []).SequenceEqual(npc.Psyche!.Memories ?? [])) continue;
                quietDays++;
                if (npc.Psyche.AffectTick != was.Psyche.AffectTick) writes++;
                if (Grief(npc) < was.Grief) faded++;
            }
        }
        Assert.True(quietDays >= 100 && faded >= 20, $"dias quietos {quietDays}, luto que caiu {faded}");
        Assert.Equal(0, writes);

        double Grief(Npc npc) => PsycheMechanic.EmotionOf(world, npc, Emotion.Grief, world.CurrentDate.TotalHours);
    }

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("raiz do repositório não encontrada");
    }

    /// <summary>Desligada, a vila é a de antes da #146.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void With_the_rule_off_the_world_has_the_hash_it_had_before_the_rule() =>
        WorldWithout.MatchesBefore("grief-by-affection");

    [Fact]
    public void Record_world_without_grief_by_affection_when_explicitly_requested() =>
        WorldWithout.RecordIfRequested("grief-by-affection");

    [Fact]
    public void A_world_saved_without_grief_by_affection_opens_with_the_same_hash() =>
        SavedWorld.OpensWithout((world, _) => world.NeedsRules = world.NeedsRules with
        {
            Psyche = world.NeedsRules.Psyche with { GriefByAffection = 0.6, GriefReferenceAffection = 70 },
        }, p => p with { GriefByAffection = null }, "NeedsRules.Psyche.GriefByAffection", "NeedsRules.Psyche.GriefReferenceAffection");
}
