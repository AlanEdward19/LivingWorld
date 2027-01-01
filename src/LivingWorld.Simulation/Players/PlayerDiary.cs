using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Narrative;

namespace LivingWorld.Simulation.Players;

/// <summary>Uma linha do diário: o instante (ms do mundo), de onde veio (<c>fact</c>: o que o mundo registrou sobre a pessoa;
/// <c>own</c>: o que o jogador fez com o corpo; <c>career</c> (#272): o livro de emprego e contas, com o texto do motor em <c>Text</c>), o tipo, o peso, se é marco de vida e se aconteceu sob o controle do jogador. #271: <c>Count</c> é quantos fatos iguais do mesmo dia esta linha reúne (a despensa estragando 24 vezes é uma linha "×24", não 24).</summary>
public sealed record DiaryEntry(long AtMs, string Source, string Kind, double Significance, bool Milestone, bool WhileControlled,
    string? Verb = null, long? TargetId = null, int Count = 1, string? Text = null, string? Interaction = null);

/// <summary>Diário do corpo (#235): reaproveita a linha do tempo da biografia (<see cref="NpcBiographyQuery"/>, os fatos do mundo em
/// que a pessoa participa) e acrescenta o que o jogador fez, tirado do registro de sessão. Nada novo é gravado no mundo; só lê.</summary>
public static class PlayerDiary
{
    public const int Max = 60;

    /// <summary>Os avisos do livro de carreira que entram no diário (o resto é recado do momento: vaga lida, entrevista marcada, turno chegando).</summary>
    private static readonly IReadOnlySet<string> DiaryCareerKinds = new HashSet<string> { "hired", "fired", "laid-off", "rejected", "paid", "returned", "absent", "promoted", "demoted", "bill-cut", "bill-restored", "bill-paid", "wage-short" };

    /// <summary>Marcos de vida: o que muda a vida da pessoa (nascer, casar, mudar de teto, de ofício ou de cidade, perder o laço).</summary>
    public static readonly IReadOnlySet<WorldEventKind> Milestones = new HashSet<WorldEventKind>
    {
        WorldEventKind.Birth, WorldEventKind.Marriage, WorldEventKind.Hired, WorldEventKind.Fired, WorldEventKind.VocationChosen,
        WorldEventKind.CharacterArrived, WorldEventKind.CharacterJoinedFamily, WorldEventKind.HouseSold, WorldEventKind.UnionEnded,
        WorldEventKind.PlayerIncarnated, WorldEventKind.Returned, WorldEventKind.Banished,
        WorldEventKind.ServiceBegan, WorldEventKind.ServiceEnded, WorldEventKind.ChildFound,
        WorldEventKind.Arrested, WorldEventKind.Released, WorldEventKind.Pardoned, WorldEventKind.OutlawReturned, WorldEventKind.PrisonVisited,
        WorldEventKind.PowerMastered, // #1444
        WorldEventKind.FledHome,
    };

    /// <summary>Verbos do registro de sessão que valem como "fiz isto" (andar e pular ficam de fora: seria ruído).</summary>
    private static readonly IReadOnlySet<PlayerCommandKind> Deeds = new HashSet<PlayerCommandKind>
    {
        PlayerCommandKind.Act, PlayerCommandKind.Interact, PlayerCommandKind.Strike, PlayerCommandKind.Persuade, PlayerCommandKind.Sleep,
        PlayerCommandKind.UsePower, PlayerCommandKind.Form,
    };

    /// <summary>As últimas <see cref="Max"/> linhas, da mais nova para a mais velha. <paramref name="controlledSinceMs"/>: quando o
    /// jogador assumiu o corpo (nulo: o corpo todo conta como controlado).</summary>
    public static IReadOnlyList<DiaryEntry> Of(WorldState world, Npc npc, string playerId, PlayerSessionLog? log, long? controlledSinceMs)
    {
        long since = controlledSinceMs ?? 0;
        var entries = new List<DiaryEntry>();
        var stays = world.Multiverse?.Stays?.Where(s => s.Npc == npc.Id).ToArray() ?? [];
        foreach (var stay in stays) // #691: quem não foi, ou voltou, sabe por quê
            entries.Add(new DiaryEntry(stay.AtMs, "fact", nameof(WorldEventKind.CrossingWentWrong), 0, false, stay.AtMs >= since,
                Text: $"A passagem não levou a lugar nenhum: {Multiverse.CrossingRoll.Tell(stay.Why)}"));
        var timeline = NpcBiographyQuery.Timeline(world, npc.Id);
        if (timeline.IsSuccess)
            foreach (var f in timeline.Value!)
            {
                long at = f.Tick * WorldMillis.PerHour;
                var other = f.Participants.Where(p => p != npc.Id).Select(p => (long?)p.Value).FirstOrDefault();
                if (f.Kind == WorldEventKind.CrossingWentWrong && stays.Any(s => WorldMillis.ToHourFloor(s.AtMs) == f.Tick)) continue; // já dito, com o motivo
                entries.Add(new DiaryEntry(at, "fact", f.Kind.ToString(), Math.Round(f.Significance, 3), Milestones.Contains(f.Kind),
                    at >= since, TargetId: other));
            }
        foreach (var r in log?.Records ?? [])
            if (r.PlayerId == playerId && r.NpcId == npc.Id.Value && !r.Refused && r.AtMs >= since && Deeds.Contains(r.Kind)
                && !(r.Kind == PlayerCommandKind.UsePower && r.Verb is PlayerService.HeldOn or PlayerService.HeldCancel)) // #1452: continuar segurando não é outro uso
                entries.Add(new DiaryEntry(r.AtMs, "own", r.Kind.ToString(), 0, false, true,
                    Verb: r.Action?.ToString() ?? r.Verb ?? r.Interaction, TargetId: r.TargetId, Interaction: r.Interaction));
        // #272: o emprego e as contas são a vida da casa e não eram WorldEvents da pessoa: o diário lia só a biografia e ficava com "Agiu"; o livro de carreira diz contratada, paga, voltou, faltou
        foreach (var n in world.Careers?.Notices ?? [])
            if (n.Npc == npc.Id.Value && DiaryCareerKinds.Contains(n.Kind))
                entries.Add(new DiaryEntry(n.Ms, "career", n.Kind, 0, n.Kind is "hired" or "fired" or "laid-off", n.Ms >= since, Text: n.Text));
        entries = Grouped(world, entries);
        return entries.OrderByDescending(e => e.AtMs).ThenBy(e => e.Source, StringComparer.Ordinal).ThenBy(e => e.Kind, StringComparer.Ordinal)
            .Take(Max).ToList();
    }

    /// <summary>#271: os fatos do mundo do mesmo tipo no mesmo dia viram uma linha só (com a contagem e o instante do mais novo); marcos de vida e o que o jogador fez nunca se juntam.
    /// É um mecanismo, não um conceito: vale para todo tipo de fato (um evento que se repete dezenas de vezes por dia, como a despensa estragando, não enche o diário).</summary>
    public static List<DiaryEntry> Grouped(WorldState world, List<DiaryEntry> entries)
    {
        long dayMs = (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;
        var result = new List<DiaryEntry>(entries.Count);
        var seen = new Dictionary<(string Kind, long Day), int>();
        foreach (var e in entries)
        {
            if (e.Source != "fact" || e.Milestone || e.Text is not null) { result.Add(e); continue; }
            var key = (e.Kind, e.AtMs / dayMs);
            if (!seen.TryGetValue(key, out int at)) { seen[key] = result.Count; result.Add(e); continue; }
            var first = result[at];
            result[at] = first with { AtMs = Math.Max(first.AtMs, e.AtMs), Significance = Math.Max(first.Significance, e.Significance), Count = first.Count + 1, WhileControlled = first.WhileControlled || e.WhileControlled };
        }

        return result;
    }

    /// <summary>Quando o jogador assumiu <paramref name="npc"/>, pelo registro de sessão: o começo da posse SEGUIDA. #272: reconectar sem ter saído (a queda do cliente, o "Continuar") não zera o diário de quem já estava no corpo;
    /// só sair, ser solto, trocar de corpo ou assumir outro corpo começa um novo trecho.</summary>
    public static long? ControlledSince(PlayerSessionLog? log, string playerId, long npcId)
    {
        long? since = null;
        foreach (var r in log?.Records ?? [])
        {
            if (r.PlayerId != playerId || r.Refused) continue;
            switch (r.Kind)
            {
                case PlayerCommandKind.Incarnate or PlayerCommandKind.Create or PlayerCommandKind.Character or PlayerCommandKind.Switch:
                    since = r.NpcId == npcId ? since ?? r.AtMs : null;
                    break;
                case PlayerCommandKind.Logout or PlayerCommandKind.Release:
                    since = null;
                    break;
            }
        }

        return since;
    }
}
