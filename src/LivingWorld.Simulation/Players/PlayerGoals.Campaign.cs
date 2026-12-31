using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Narrative;

namespace LivingWorld.Simulation.Players;

/// <summary>#1435: um objetivo do capítulo: quanto já aconteceu, quanto falta, e onde está (nulo: em qualquer lugar).</summary>
public sealed record CampaignGoalView(string Id, string Text, double Count, double Times, bool Done, GoalStep? Step);

/// <summary>Um capítulo. <c>State</c>: <c>done</c>, <c>now</c> ou <c>next</c>. O que ainda vem não conta a história: só o nome.</summary>
public sealed record CampaignChapterView(string Id, string Name, string Text, string State, int Needed, IReadOnlyList<CampaignGoalView> Goals);

/// <summary><c>At</c>: a posição do capítulo de agora; igual a quantos há quando a história toda já aconteceu.</summary>
public sealed record CampaignView(int At, IReadOnlyList<CampaignChapterView> Chapters);

/// <summary>A campanha de quem o jogador conduz, lida do que já aconteceu no mundo (<see cref="CampaignRules"/>). Só lê, sob pedido: nada roda por tick
/// (o que o jogador faz é contado na hora da ordem, <see cref="CampaignDeeds"/>) e nenhum acontecimento nasce daqui. Outro corpo vive sem capítulos.</summary>
public static partial class PlayerGoals
{
    private const int AdultYears = 18;

    public static CampaignView? CampaignOf(WorldState world, Npc npc)
    {
        if (world.PlayerRules?.Campaign is not { } rules || !Lives(world, npc, rules)) return null;
        var c = new Scene(world, npc);
        var lived = new Lived(world, npc);
        var chapters = new List<CampaignChapterView>(rules.Chapters.Count);
        int at = -1;
        foreach (var chapter in rules.Chapters)
        {
            bool past = at < 0;
            var goals = past ? chapter.Goals.Select(g => ViewOf(c, g, lived)).OfType<CampaignGoalView>().ToList() : [];
            int needed = Math.Min(chapter.Needed ?? goals.Count, goals.Count);
            bool done = past && goals.Count(g => g.Done) >= needed;
            if (past && !done) at = chapters.Count;
            chapters.Add(new CampaignChapterView(chapter.Id, chapter.Name, past ? chapter.Text : "", done ? "done" : past ? "now" : "next", needed, goals));
        }

        return new CampaignView(at < 0 ? chapters.Count : at, chapters);
    }

    /// <summary>A história é da primeira pessoa do mundo (a primeira da primeira família) e de quem porta o poder dela.</summary>
    internal static bool Lives(WorldState world, Npc npc, CampaignRules rules) =>
        npc.Id.Value == 0 || rules.Bearer is { } power && world.CarrierOf(npc.Id) is { } carrier && Bears(carrier, power);

    /// <summary>O que o corpo já viveu: os fatos da biografia, lidos só se um objetivo pedir.</summary>
    private sealed class Lived(WorldState world, Npc npc)
    {
        private Dictionary<WorldEventKind, int>? _facts;

        public int Facts(IReadOnlyList<WorldEventKind> kinds)
        {
            if (_facts is null)
            {
                _facts = [];
                foreach (var fact in NpcBiographyQuery.Timeline(world, npc.Id).Value ?? []) _facts[fact.Kind] = _facts.GetValueOrDefault(fact.Kind) + 1;
            }

            return kinds.Sum(kind => _facts.GetValueOrDefault(kind));
        }
    }

    /// <summary>Nulo quando este mundo não tem quem ou o que o objetivo pede, e ele ainda não foi feito.</summary>
    private static CampaignGoalView? ViewOf(Scene c, CampaignGoal goal, Lived lived)
    {
        var (world, npc) = (c.World, c.Npc);
        double count = CountOf(world, npc, goal, CampaignCount.Parse(goal.Counts)!, lived);
        bool done = count >= goal.Times;
        if (!done && npc.AgeYears(world.CurrentDate) < AdultYears && CampaignCount.Parse(goal.Counts)!.Events.Any(e => e is WorldEventKind.CourtshipStarted or WorldEventKind.CourtshipSucceeded or WorldEventKind.Marriage)) return null; // de namoro e casamento, só gente adulta
        var step = goal.Where is { } where && !done ? PlaceStep(c, CampaignPlace.Parse(where)!) : null;
        if (goal.Where is not null && step is null && !done) return null;
        string text = goal.Text.Replace("{who}", step?.Label ?? "essa pessoa", StringComparison.Ordinal);
        return new CampaignGoalView(goal.Id, text, Math.Round(Math.Min(count, goal.Times), 1), goal.Times, done, step);
    }

    private static double CountOf(WorldState world, Npc npc, CampaignGoal goal, CampaignCount what, Lived lived)
    {
        var carrier = world.CarrierOf(npc.Id);
        return what.Kind switch
        {
            CampaignCountKind.Age => npc.AgeYears(world.CurrentDate),
            CampaignCountKind.Event => lived.Facts(what.Events),
            CampaignCountKind.Did or CampaignCountKind.Tried => world.CampaignDeedOf(npc.Id.Value, goal.Counts)?.Count ?? 0,
            CampaignCountKind.Knows => world.RelationshipTargetsOf(npc.Id).Count(id => id != npc.Id && world.CarrierOf(id) is { } other && Bears(other, what.Id)),
            _ when carrier is null => 0,
            CampaignCountKind.Mastery => (carrier.Runtime?.MasteryMilli ?? 0) / 1000.0,
            CampaignCountKind.Forms => PowerForms.All(world, carrier).Count(f => PowerForms.Knows(carrier, f.Form)),
            CampaignCountKind.Form => PowerForms.All(world, carrier).Any(f => f.Form.Id == what.Id && PowerForms.Knows(carrier, f.Form)) ? 1 : 0,
            _ => Bears(carrier, what.Id) ? 1 : 0,
        };
    }

    private static bool Bears(ExtraordinaryCarrierState carrier, string powerId) => carrier.PowerIds.Contains(powerId, StringComparer.Ordinal);

    private static GoalStep? PlaceStep(Scene c, CampaignPlace place)
    {
        var (world, npc) = (c.World, c.Npc);
        if (!place.Person)
            return world.Extraordinary.Origins?.Emitters.FirstOrDefault(e => e.Id == place.Id) is { } emitter
                && PowerFormTokens.Emission(emitter.Source) is { IsSuccess: true, Value: { Kind: PowerEmissionKind.Place } spot }
                ? Go(c, "O lugar", new CellCoord(spot.X, spot.Y)) : null;
        var near = world.ExtraordinaryCarriers.Where(o => o.CarrierId != npc.Id && Bears(o, place.Id)).Select(o => world.FindNpc(o.CarrierId)).OfType<Npc>().Where(o => o.IsAlive)
            .OrderBy(o => Distance(c.Pose, PlayerGround.PoseOf(world, o))).ThenBy(o => o.Id.Value).FirstOrDefault();
        return near is null ? null : Go(c, PossessorLore.NameFor(world, npc, near), PlayerGround.PoseOf(world, near));
    }
}
