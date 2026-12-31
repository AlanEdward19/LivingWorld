using LivingWorld.Api.Players;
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
        if (voyager.ByOrder || voyager.Paid || CrossingMeans.Of(world, npc, jump: toMs is not null, voyager.PowerId, CrossingMeans.IsHome(world, npc, toSeed)) is not { } means || means.PassageIn(world, npc) is null) return null;
        if (toMs is { } to && means.ReachMs is { } reach && world.CurrentDate.TotalMilliseconds - to > reach)
            return Outcome<Prepared>.Refuse(409, "toMs: longe demais para esse poder");
        if (_players.PauseRefusal() is not null) return Outcome<Prepared>.Refuse(409, "O mundo está parado por quem o administra. A passagem só se abre com o tempo correndo.");
        if (voyager.SeenDeathPercent is { } seen && means.PowerId is { } power && PowerEffects.Find(world, power) is { } used
            && PowerPriceView.RiskRefusal(PowerPriceView.OfUse(world, _library.ContextOf(world), npc, used), seen) is { } risen) return Outcome<Prepared>.Refuse(409, risen);
        var begun = means.Begin(world, _library.ContextOf(world), npc, toMs, toSeed, string.IsNullOrWhiteSpace(name) ? null : name.Trim());
        if (begun.IsSuccess && voyager.PlayerId is { } player && _simulation.PlayerPaused(world))
            _players.Execute(player, new PlayerCommandRequest(PlayerCommandKind.Speed, Speed: 1)); // parado por ele mesmo: abrir a passagem é soltar o tempo
        return !begun.IsSuccess ? Outcome<Prepared>.Refuse(409, begun.Error!)
            : begun.Value is { } failed ? new Prepared(Label(failed.Result), Detail(failed))
            : new Prepared(Preparing, "A passagem começou a se abrir. Fique onde está.");
    }

    /// <summary>A passagem que <paramref name="playerId"/> abre e as que percebe agora, as marcas do chão, se ele já está sendo levado e se sabe que dia é.
    /// Nulo = não conduz ninguém ou o mundo não tem linhas do tempo.</summary>
    public PassagesView? Passages(string playerId)
    {
        lock (_library.Gate)
        {
            var world = _host.Current;
            if (world.Multiverse is not { } state || VoyagerOf(playerId) is not { } voyager || world.FindNpc(voyager.Npc) is not { } npc) return null;
            var mine = state.OngoingOf(npc.Id);
            var end = mine is null ? state.EndOf(npc.Id) : null;
            return new PassagesView(world.CurrentDate.TotalMilliseconds, mine is null ? null : ViewOf(world, npc, mine, KnownTo(playerId)),
                [.. (state.Ongoing ?? []).Where(o => Perceives(world, npc, o)).Select(o => NearOf(world, o, o.Witnesses!.First(w => w.Npc == npc.Id)))],
                [.. (state.Marks ?? []).Where(m => PowerWitness.SeesGround(world, npc, m.Cell)).Select(m => new GroundMarkView(m.Cell.X, m.Cell.Y, m.RadiusM, m.Ease, m.UntilMs))],
                _library.CurrentId, npc.Id.Value, _leaving == playerId || state.Requests.Any(r => r.Npc == npc.Id), !LostInTime.Is(world, npc.Id),
                end is null ? null : new PassageEndView(end.AtMs, Name(end.Step), end.Cause is { } cause ? Name(cause) : null, end.Injury, end.Refund, end.Paid),
                [.. (state.Portals ?? []).Where(p => p.Owner == npc.Id || PowerWitness.SeesGround(world, npc, p.Cell))
                    .Select(p => new PortalView(p.Number, p.Cell.X, p.Cell.Y, p.Floor, p.OpenedMs, p.ClosesMs, p.Owner == npc.Id, p.Used, p.ToMs))],
                FeltBy(world, npc.Id), ReadBy(world, npc), AlteredBy(world, npc.Id), GuardedBy(world, npc), OtherSelfOf(world, npc),
                WayHome.Of(world, npc) is { } way ? new WayHomeView(way.Cell.X, way.Cell.Y, way.FromMs) : null);
        }
    }

    /// <summary>#1453: o outro eu à vista. Num mundo sem a regra do encontro, basta vê-lo.</summary>
    private static OtherSelfView? OtherSelfOf(WorldState world, Npc npc)
    {
        if (world.Multiverse!.LinkOf(npc.Id) is not { Counterpart: { } id } link || world.FindNpc(id) is not { IsAlive: true, IsAway: false } self || !PowerWitness.InView(world, npc, self)) return null;
        var met = world.Multiverse.MeetingOf(npc.Id);
        if (world.Multiverse.Rules.Meeting is not null && met is not { BodyKnows: true }) return null;
        long? behind = link.LeftAtMs is { } left && link.ArrivedAtMs is var came && left != came ? left - came : null;
        return new OtherSelfView(id.Value, behind, met?.SelfKnows == true);
    }

    /// <summary>#1174: nulo até um agente falar com ele.</summary>
    private static GuardianView? GuardedBy(WorldState world, Npc npc)
    {
        if (world.Multiverse!.Guardian is not { Open: { Step: >= GuardianStep.Warn } open } ledger || open.Suspect != npc.Id) return null;
        var agent = open.Agents.Select(world.FindNpc).FirstOrDefault(a => a is not null && PowerWitness.Sees(world, npc, a));
        return new GuardianView(Name(open.Step), ledger.Who.Name, ledger.Who.Says, [.. Guardians.AnswersOf(world, npc).Select(Name)], agent?.Id.Value, agent?.Name, open.Deal is { } deal ? Name(deal) : null);
    }

    /// <summary>#1174: responde ao guardião. As respostas possíveis vêm em <see cref="GuardianView.Answers"/>.</summary>
    public Outcome<PassagesView> AnswerGuardian(string playerId, string? answer)
    {
        lock (_library.Gate)
        {
            var world = _host.Current;
            if (world.Multiverse is null || VoyagerOf(playerId) is not { } voyager || world.FindNpc(voyager.Npc) is not { } npc) return Outcome<PassagesView>.Refuse(409, "Só responde quem conduz alguém neste universo.");
            if (Enum.GetValues<GuardianAnswer>().Where(a => Name(a) == answer).Select(a => (GuardianAnswer?)a).FirstOrDefault() is not { } chosen)
                return Outcome<PassagesView>.Refuse(400, "answer: return, mend, serve, leave ou refuse");
            if (Guardians.Answer(world, _library.ContextOf(world), npc, chosen) is not null) return Outcome<PassagesView>.Refuse(409, "Ninguém espera essa resposta agora.");
            return Passages(playerId)!;
        }
    }

    private static AlteredView? AlteredBy(WorldState world, NpcId id) =>
        Alterations.SenseOf(world, id) is > 0 and var strength && Alterations.ReadingOf(world, strength) is { } reading
            ? new AlteredView(reading.Year, reading.City is { } city ? world.FindCity(city)?.Name : null, reading.Size, reading.Place?.X, reading.Place?.Y, reading.Who is { } who ? world.FindNpc(who)?.Name : null) : null;

    private static int Third(double share) => share < 1.0 / 3 ? 1 : share < 2.0 / 3 ? 2 : 3;

    /// <summary>#1172: o que ele sente de estar longe de casa, e por quê, se já sabe. Nulo = nada que se note.</summary>
    private static SignatureView? FeltBy(WorldState world, NpcId id)
    {
        if (world.Multiverse is not { Rules.Signature.FirstSign: { } first } state || state.SignatureOf(id) is not { Level: > 0 } mine || mine.Level < first) return null;
        int level = Third(mine.Level);
        bool home = Signatures.DistanceOf(world, id) <= 0;
        string feeling = home ? "O corpo vai voltando ao normal." : level switch
        {
            1 => "O sono não descansa, e algo no corpo não se acerta com este lugar.",
            2 => "O corpo falha sem aviso, e o que você trouxe se gasta mais depressa.",
            _ => "O corpo se desfaz aos poucos. Cada dia aqui custa saúde.",
        };
        return new SignatureView(level, feeling, !mine.Known ? null : home ? "Você ficou tempo demais longe do seu universo." : "Você não é deste universo. Voltar para casa cura; esconder-se dele alivia.");
    }

    private static List<ReadSignatureView>? ReadBy(WorldState world, Npc npc)
    {
        List<ReadSignatureView>? read = null;
        foreach (var other in world.Multiverse!.Signatures ?? [])
            if (other.Npc != npc.Id && world.FindNpc(other.Npc) is { IsAlive: true, IsAway: false } person && Signatures.Read(world, npc, other.Npc) is > 0 and var far && PowerWitness.Sees(world, npc, person))
                (read ??= []).Add(new ReadSignatureView(person.Id.Value, person.Name, Third(far)));
        return read;
    }

    /// <summary>#1167: as linhas que o personagem de <paramref name="playerId"/> conhece: a em que está, a de onde é e as de que se lembra, com o que se
    /// lembra de cada uma (o mais marcante primeiro). Nulo = não conduz ninguém ou o mundo não tem linhas do tempo.</summary>
    public IReadOnlyList<KnownLineView>? KnownLines(string playerId)
    {
        lock (_library.Gate)
        {
            var world = _host.Current;
            if (world.Multiverse is not { } state || Registry() is not { } registry || VoyagerOf(playerId) is not { } voyager || world.FindNpc(voyager.Npc) is not { } npc) return null;
            var elsewhere = (state.Recollections ?? []).ToDictionary(r => r.Memory, r => r.FromSeed);
            var lived = world.CanonicalMemories.Concat(world.VolatileMemories).Where(m => m.OwnerId == npc.Id).ToLookup(m => elsewhere.GetValueOrDefault(m.Id, world.Seed));
            ulong home = state.LinkOf(npc.Id)?.HomeSeed ?? world.Seed;
            var known = new HashSet<ulong>([world.Seed, home, .. lived.Select(l => l.Key)]);
            return [.. registry.Universes.Where(u => known.Contains(u.Seed)).OrderBy(u => u.Seed != world.Seed).ThenBy(u => u.Seed != home).ThenBy(u => u.DivergeMs).ThenBy(u => u.Id)
                .Select(u => new KnownLineView(u.Id, u.Name, u.Seed == world.Seed, u.Seed == home,
                    [.. lived[u.Seed].OrderByDescending(m => m.Importance).ThenByDescending(m => m.OriginTick).ThenBy(m => m.Id).Take(KnownMemories)
                        .Select(m => new KnownMemoryView(m.Content, Math.Max(0, world.CurrentDate.TotalMilliseconds - m.OriginTick * WorldMillis.PerHour)))]))];
        }
    }

    private const int KnownMemories = 6;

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
            StepsOf(rules),
            open ? null : new PassageRiskView(difficulty, Chance(ResolutionResult.Success) + Chance(ResolutionResult.CriticalSuccess), Chance(ResolutionResult.PartialSuccess),
                Chance(ResolutionResult.Failure), Chance(ResolutionResult.CriticalFailure), world.Multiverse!.Rules.Travel.Injury),
            [.. Enum.GetValues<BreakCause>().Where(c => stage.Breaks.Of(c) is not null).Select(c => (Cause: c, Break: stage.Breaks.Of(c)!))
                .Select(b => new PassageBreakView(Name(b.Cause), b.Break.Injury, b.Break.Refund, b.Break.Swept, b.Break.DazeMs))],
            [.. (crossing.Witnesses ?? []).Where(w => world.FindNpc(w.Npc) is { } other && PowerWitness.InView(world, npc, other))
                .Select(w => new PassageWitnessView(w.Npc.Value, known.TryGetValue(w.Npc.Value, out var person) ? person.Name : null, Doing(w)))], crossing.Paid);
    }

    private static List<PassageStepView> StepsOf(PassageRules rules) =>
        [.. Enum.GetValues<PassageStep>().Select(s => (Step: s, Rule: rules.Stage(s))).Select(s => new PassageStepView(Name(s.Step), s.Rule.Ms, s.Rule.Costs, s.Rule.LightM, s.Rule.SoundM, s.Rule.TremorM))];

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
