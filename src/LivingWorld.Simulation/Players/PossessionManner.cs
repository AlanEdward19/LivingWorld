using System.Text.Json.Serialization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Players;

/// <summary>#1462: quem estranhou o corpo: quanto (<c>Level</c>: noticed, wary, almost, sure), por quê e o que diz a quem estranhou.</summary>
public sealed record SuspicionObserver(long Id, string Label, string Level, double Value,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Why,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Say);

/// <summary>#1462: a suspeita de possessão como a tela a mostra: o nível do mais desconfiado (none, wary, almost, sure), o que acontece a seguir, o que a pessoa
/// costuma fazer agora e quem estranhou, do mais desconfiado para o menos.</summary>
public sealed record SuspicionView(string Level, string Name, string Explain, IReadOnlyList<SuspicionObserver> Who,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Next,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Usual);

/// <summary>#1462 (decisão do dono de 2026-12-31): o jeito da pessoa possuída, dito antes de escolher e depois de estranhado. Só lê as contas de
/// <see cref="PossessionWitness"/>: marca o que elas vão estranhar e mostra o que já estranharam. Nunca vale para o personagem próprio.</summary>
public static class PossessionManner
{
    internal const string Routine = "routine", Strike = "strike", Order = "order", WrongName = "name", AskedName = "ask", Harsh = "harsh", Told = "told";

    /// <summary>As regras, ou nulas quando ninguém pode estranhar este corpo.</summary>
    private static PossessionKnowledge? RulesFor(WorldState world, Npc body) =>
        world.Players.Possession.Strangeness ? PossessorLore.RulesFor(world, body) : null;

    /// <summary>Tratar mal <paramref name="other"/> foge do jeito da pessoa: ela gosta dele.</summary>
    internal static bool Fond(WorldState world, Npc body, Npc other) => PossessionWill.CareFor(world, body, other) >= world.Players.Possession.HelpCare;

    /// <summary>O aviso antes de escolher: "Não é do jeito de Ana: ela gosta de Rui"; nulo se é do jeito dela.</summary>
    public static string? Odd(WorldState world, Npc body, Npc other, string cause)
    {
        if (RulesFor(world, body) is not { } rules || cause == Harsh && !Fond(world, body, other)) return null;
        string key = cause == Strike && Fond(world, body, other) ? Harsh : cause;
        return $"{Fill(rules, "odd", body, "")}: {Fill(rules, "odd." + key, body, PossessorLore.NameFor(world, body, other))}";
    }

    internal static bool Hurts(SocialInteractionDef def) => def.Effects.Target.Affection < 0;

    /// <summary>As interações sociais com o aviso nas que ferem quem a pessoa ama.</summary>
    internal static IReadOnlyList<SocialOption>? Mark(WorldState world, Npc body, Npc other, IReadOnlyList<SocialOption>? options)
    {
        if (options is null || Odd(world, body, other, Harsh) is not { } odd || SocialInteractions.CatalogOf(world) is not { } catalog) return options;
        return options.Select(o => catalog.Find(o.Id) is { } def && Hurts(def) ? o with { Odd = odd } : o).ToList();
    }

    /// <summary>Tudo o que a tela diz da suspeita; nulo se ninguém pode suspeitar deste corpo.</summary>
    public static SuspicionView? ViewOf(WorldState world, Npc body)
    {
        if (RulesFor(world, body) is not { } rules) return null;
        var who = (world.Possession?.Suspicions ?? []).Where(s => s.Body == body.Id.Value)
            .Select(s => (Suspicion: s, Person: world.FindNpc(new NpcId(s.Observer)))).Where(e => e.Person is { IsAlive: true })
            .Select(e => (Rank: RankOf(world, e.Suspicion, e.Person!), Seen: See(world, rules, body, e.Person!, e.Suspicion)))
            .OrderByDescending(e => e.Rank).ThenByDescending(e => e.Seen.Value).ThenBy(e => e.Seen.Id).ToList();
        int worst = who.Count == 0 ? 0 : who[0].Rank;
        string level = worst == 0 ? "none" : Levels[worst];
        string? usual = UsualKey(world, body) is { } key ? Fill(rules, key, body, "") : null;
        return new SuspicionView(level, Fill(rules, "suspicion." + level, body, ""), Fill(rules, "explain", body, ""), who.Select(e => e.Seen).ToList(),
            Fill(rules, "after." + level, body, who.Count == 0 ? "" : who[0].Seen.Label), usual);
    }

    private static readonly string[] Levels = ["noticed", "wary", "almost", "sure"];

    private static SuspicionObserver See(WorldState world, PossessionKnowledge rules, Npc body, Npc observer, Suspicion s) =>
        new(observer.Id.Value, PossessorLore.LabelFor(world, body, observer), Levels[RankOf(world, s, observer)], Math.Round(s.Value, 1),
            s.Why is { } why ? Fill(rules, "why." + why, body, "") : null, s.Why is { } cause ? Fill(rules, "say." + cause, body, "") : null);

    /// <summary>0 estranhou, 1 desconfia (já comenta), 2 a meio caminho da certeza, 3 acredita. Quem não crê em possessão nunca passa de 1.</summary>
    private static int RankOf(WorldState world, Suspicion s, Npc observer)
    {
        if (s.Concluded) return 3;
        var rules = world.Players.Possession;
        double belief = PossessionWitness.Belief(world, observer);
        if (belief > 0 && s.Value >= (rules.RumorAt + rules.ConcludeAt / belief) / 2) return 2;
        return s.Value >= rules.RumorAt ? 1 : 0;
    }

    private static string? UsualKey(WorldState world, Npc body) => PossessionWitness.RoutineOf(world, body) switch
    {
        ActionType.Work => "usual.work",
        ActionType.Sleep => "usual.sleep",
        ActionType.Eat => "usual.eat",
        ActionType.Socialize => "usual.socialize",
        _ => null,
    };

    private static string Fill(PossessionKnowledge rules, string key, Npc body, string target) =>
        rules.Text(key).Replace("{actor}", body.GivenName).Replace("{target}", target);
}
