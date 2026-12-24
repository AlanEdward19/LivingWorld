using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using CrossingStages = LivingWorld.Simulation.Multiverse.Passages;

namespace LivingWorld.Api.Multiverse;

// Parte de MultiverseService: a travessia em etapas (#1166) de quem joga: começar, olhar e desistir.
public sealed partial class MultiverseService
{
    /// <summary>O <c>Outcome</c> de quem pediu para ir e começou a abrir a passagem: ainda não foi, e pode ser interrompido.</summary>
    public const string Preparing = "preparing";

    private sealed record Prepared(string Outcome, string? Detail);

    /// <summary>O meio de quem vai leva tempo? Então começa agora e parte quando a passagem se abrir. Nulo = atravessa na hora, como sempre.</summary>
    private Outcome<Prepared>? Prepare(WorldState world, Npc npc, Voyager voyager, long? toMs, ulong? toSeed, string? name)
    {
        if (voyager.ByOrder || voyager.Paid || CrossingMeans.Of(world, npc, jump: toMs is not null) is not { } means || means.PassageIn(world) is null) return null;
        if (toMs is { } to && means.ReachMs is { } reach && world.CurrentDate.TotalMilliseconds - to > reach)
            return Outcome<Prepared>.Refuse(409, "toMs: longe demais para esse poder");
        var begun = means.Begin(world, _library.ContextOf(world), npc, toMs, toSeed, string.IsNullOrWhiteSpace(name) ? null : name.Trim());
        return !begun.IsSuccess ? Outcome<Prepared>.Refuse(409, begun.Error!)
            : begun.Value is { } failed ? new Prepared(Label(failed.Result), Detail(failed))
            : new Prepared(Preparing, "A passagem começou a se abrir. Fique onde está.");
    }

    /// <summary>As passagens que <paramref name="playerId"/> abre ou percebe agora, e as marcas do chão. Nulo = não conduz ninguém ou o cenário não tem passagens.</summary>
    public PassagesView? Passages(string playerId)
    {
        lock (_library.Gate)
        {
            var world = _host.Current;
            if (world.Multiverse is not { Rules.Passages: not null } state || VoyagerOf(playerId) is not { } voyager || world.FindNpc(voyager.Npc) is not { } npc) return null;
            var mine = state.OngoingOf(npc.Id);
            return new PassagesView(world.CurrentDate.TotalMilliseconds, mine is null ? null : ViewOf(world, npc, mine, KnownTo(playerId)),
                [.. (state.Ongoing ?? []).Where(o => Perceives(world, npc, o)).Select(o => NearOf(world, o, o.Witnesses!.First(w => w.Npc == npc.Id)))],
                [.. (state.Marks ?? []).Where(m => PowerWitness.SeesGround(world, npc, m.Cell)).Select(m => new GroundMarkView(m.Cell.X, m.Cell.Y, m.RadiusM, m.Ease, m.UntilMs))]);
        }
    }

    /// <summary>Desiste da passagem que abre, com a consequência que o dado declara para esta etapa.</summary>
    public Outcome<PassagesView> GiveUp(string playerId)
    {
        lock (_library.Gate)
        {
            var world = _host.Current;
            if (VoyagerOf(playerId) is not { } voyager || world.FindNpc(voyager.Npc) is not { } npc) return Outcome<PassagesView>.Refuse(409, "Só desiste quem conduz alguém neste universo.");
            if (CrossingStages.GiveUp(world, _library.ContextOf(world), npc) is { } refused) return Outcome<PassagesView>.Refuse(409, refused);
            return Passages(playerId)!;
        }
    }

    /// <summary>Percebeu a passagem de outro e ainda está ao alcance do que ela mostra nesta etapa.</summary>
    private static bool Perceives(WorldState world, Npc npc, OngoingCrossing crossing) =>
        crossing.PausedMs is null && crossing.Witnesses?.Any(w => w.Npc == npc.Id) == true && world.FindNpc(crossing.Npc) is { } other
        && PlayerCombat.MetersBetween(world, npc, other) <= CrossingStages.RulesOf(world, crossing).Stage(crossing.Step).ReachM;

    private static PassageCrossingView ViewOf(WorldState world, Npc npc, OngoingCrossing crossing, Dictionary<long, (string Name, WorldDate Birth)> known)
    {
        var rules = CrossingStages.RulesOf(world, crossing);
        var stage = rules.Stage(crossing.Step);
        bool open = crossing.Step is PassageStep.Pass or PassageStep.Arrive; // a história já cedeu: o risco que sobra é o da interrupção
        int difficulty = open ? 0 : CrossingRoll.Difficulty(world, crossing.ToMs, npc);
        double Chance(ResolutionResult result) => open ? 0 : CrossingRoll.Chance(result, difficulty);
        return new PassageCrossingView(crossing.Passage, Name(crossing.Step), crossing.SinceMs, crossing.EndsMs, crossing.Cell.X, crossing.Cell.Y, crossing.ToMs,
            [.. Enum.GetValues<PassageStep>().Select(s => (Step: s, Rule: rules.Stage(s))).Select(s => new PassageStepView(Name(s.Step), s.Rule.Ms, s.Rule.Costs, s.Rule.LightM, s.Rule.SoundM, s.Rule.TremorM))],
            open ? null : new PassageRiskView(difficulty, Chance(ResolutionResult.Success) + Chance(ResolutionResult.CriticalSuccess), Chance(ResolutionResult.PartialSuccess),
                Chance(ResolutionResult.Failure), Chance(ResolutionResult.CriticalFailure), world.Multiverse!.Rules.Travel.Injury),
            [.. Enum.GetValues<BreakCause>().Where(c => stage.Breaks.Of(c) is not null).Select(c => (Cause: c, Break: stage.Breaks.Of(c)!))
                .Select(b => new PassageBreakView(Name(b.Cause), b.Break.Injury, b.Break.Refund, b.Break.Swept, b.Break.DazeMs))],
            [.. (crossing.Witnesses ?? []).Where(w => world.FindNpc(w.Npc) is { } other && PowerWitness.InView(world, npc, other))
                .Select(w => new PassageWitnessView(w.Npc.Value, known.TryGetValue(w.Npc.Value, out var person) ? person.Name : null, Doing(w)))]);
    }

    /// <summary>O que se vê a pessoa fazer. Quem corre para ele tanto pode querer impedir como ir junto: isso ele só descobre depois.</summary>
    private static string Doing(PassageWitness witness) => witness.Reaction switch
    {
        PassageReaction.Flee => "flee",
        PassageReaction.Stop or PassageReaction.Follow => "approach",
        _ => "watch",
    };

    private static PassageNearView NearOf(WorldState world, OngoingCrossing crossing, PassageWitness seen)
    {
        var stage = CrossingStages.RulesOf(world, crossing).Stage(crossing.Step);
        bool saw = seen.Sense == PassageSense.Light; // de quem só ouviu ou sentiu o chão tremer, ninguém diz quem é
        return new PassageNearView(saw ? crossing.Npc.Value : null, Name(crossing.Step), crossing.SinceMs, crossing.EndsMs, crossing.Cell.X, crossing.Cell.Y,
            stage.LightM, stage.SoundM, stage.TremorM, Name(seen.Sense));
    }

    private static string Name<T>(T value) where T : struct, Enum => char.ToLowerInvariant(value.ToString()[0]) + value.ToString()[1..];
}
