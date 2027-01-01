using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Multiverse;

namespace LivingWorld.Api.Multiverse;

// Parte de MultiverseService: olhar antes de saltar (#695).
public sealed partial class MultiverseService
{
    private const int PreviewPeople = 12;
    private const int PreviewBuildings = 200;

    /// <summary>O que há no instante a que <paramref name="toMs"/> leva (ou no universo <paramref name="universeId"/>) e o que a passagem custa a quem
    /// <paramref name="playerId"/> conduz. Só lê: nada é sorteado, cobrado nem gravado. Montar o instante do disco fica fora do portão.
    /// Sem <paramref name="strangers"/>, quem ele não conhece só entra nas contas (#1064).</summary>
    public Outcome<PreviewView> Preview(long? toMs, Guid? universeId, string? playerId, string? powerId = null, bool strangers = true)
    {
        Guid here;
        long? at = null;
        Func<LineDigest>? then = null;
        LineDigest? now = null;
        HashSet<long> known = [];
        PreviewView view;
        lock (_library.Gate)
        {
            if (Registry() is not { } registry) return Outcome<PreviewView>.Refuse(409, OffError);
            if (toMs is not null && universeId is not null) return Outcome<PreviewView>.Refuse(400, "toMs e universeId: um ou outro");
            var world = _host.Current;
            here = _library.CurrentId;
            if (universeId is { } other && registry.Find(other) is null) return Outcome<PreviewView>.Refuse(404, "universeId: universo desconhecido");
            if (toMs is { } to)
            {
                var instants = _library.Instants(here).Where(i => i.Tick * WorldMillis.PerHour <= to).ToList();
                if (instants.Count == 0) return Outcome<PreviewView>.Refuse(404, "toMs: não há instante gravado tão antigo nesta linha");
                at = instants[^1].Tick * WorldMillis.PerHour;
                if (_library.ReadBlocks(here, at.Value) is not { } blocks) return Outcome<PreviewView>.Refuse(404, "toMs: não há instante gravado tão antigo nesta linha");
                then = () => new LineDigest(RestoredWorld.Of(blocks).World);
                now = new LineDigest(world);
                _library.CloseIdleFiles();
            }
            var voyager = playerId is null || VoyagerOf(playerId) is not { } body ? null : body with { PowerId = powerId };
            var npc = voyager is null ? null : world.FindNpc(voyager.Npc);
            if (npc is not null) known = [.. world.Relationships.Keys.Where(k => k.From == npc.Id).Select(k => k.To.Value)];
            Guid? home = npc is not null && world.Multiverse!.LinkOf(npc.Id) is { } link ? registry.Universes.FirstOrDefault(u => u.Seed == link.HomeSeed)?.Id : null;
            view = new PreviewView(universeId ?? here, at, 0, 0, 0, [], 0, [], home == here ? null : home,
                npc is null || (toMs is null && universeId is null) ? null : PassageOf(world, voyager!, npc, at, universeId is { } goal ? registry.Find(goal)!.Seed : null),
                toMs is null ? null : Full(registry, world.Multiverse!.Rules),
                npc is not null && home is { } house && universeId == house ? DiedIn(registry, house, world.Multiverse!.LinkOf(npc.Id)!) : null, at is { } instant ? Unbuilt(world, npc, instant) : null);
        }
        if (then is null) return view;
        var past = LineComparison.Between(then(), now!, oneLine: true);
        return view with
        {
            Population = past.A.Population,
            PopulationNow = past.B.Population,
            GoneCount = past.OnlyInA.Count(p => p.Elsewhere == "dead"),
            Gone = People(past.OnlyInA.Where(p => p.Elsewhere == "dead"), known, strangers),
            NotBornCount = past.OnlyInB.Count(p => p.Elsewhere == "neverBorn"),
            NotBorn = People(past.OnlyInB.Where(p => p.Elsewhere == "neverBorn"), known, strangers),
        };
    }

    private static List<long>? Unbuilt(WorldState world, Npc? npc, long at)
    {
        long tick = at / WorldMillis.PerHour;
        List<long> later = [.. world.Buildings.Where(b => b.CompletedAtTick > tick && (npc is null || b.City == npc.City)).Select(b => b.Id.Value).Order().Take(PreviewBuildings)];
        return later.Count == 0 ? null : later;
    }

    /// <summary>A linha em que morreu quem saiu de <paramref name="home"/>, quando quem pergunta é o outro ele, de uma linha aberta antes dessa morte (#1463); nulo = ninguém morreu.</summary>
    private static string? DiedIn(MultiverseRegistry registry, Guid home, TravelerLink link) =>
        registry.Lost.LastOrDefault(l => l.Home == home && l.Person == link.Home && l.SplitAt != link.SplitAt) is { } lost ? registry.Find(lost.In)?.Name ?? LineNames.Modern(lost.InName) : null;

    private static List<PreviewPerson> People(IEnumerable<OnlyHere> people, HashSet<long> known, bool strangers) =>
        [.. people.Select(p => new PreviewPerson(p.Id.Value, p.Name, p.AgeYears, known.Contains(p.Id.Value))).Where(p => strangers || p.Known).OrderByDescending(p => p.Known).ThenBy(p => p.NpcId).Take(PreviewPeople)];

    /// <summary>O que o poder cobra agora, já com o cansaço, somadas as etapas se a travessia leva tempo (#1166).</summary>
    private IReadOnlyList<string> CostsOf(WorldState world, Npc npc, PowerDescriptor power, PassageRules? passage)
    {
        var ctx = ContextOf(world, new BufferingWorldEventSink());
        return passage is null ? ExtraordinaryInvocationEngine.CostsNow(world, ctx, npc, power.Id, power.Costs).Costs : ExtraordinaryInvocationEngine.PassageCostsNow(world, ctx, npc, power, passage).Costs;
    }

    /// <summary>#1463: o que falta ao corpo para pagar a passagem e como resolver; nulo se ele paga.</summary>
    private string? Lacking(WorldState world, Npc npc, string id, IReadOnlyList<string> costs)
    {
        string? Refused(IReadOnlyList<string> some) => ExtraordinaryInvocationEngine.CostRefusal(world, ContextOf(world, new BufferingWorldEventSink()), npc, id, some);
        if (Refused(costs) is null) return null;
        string[] cures = [.. costs.GroupBy(c => c[..Math.Max(0, c.LastIndexOf(':'))], StringComparer.Ordinal).Where(g => Refused([.. g]) is not null)
            .Select(g => g.Key switch
            {
                "carrier.sleep" => "durma algumas horas",
                "carrier.hunger" => "coma",
                "carrier.thirst" => "beba água",
                "carrier.health" => "recupere a saúde",
                _ => null,
            }).OfType<string>()];
        return cures.Length == 0 ? "Seu corpo não aguenta a passagem agora. Descanse, coma e tente de novo."
            : $"Seu corpo não aguenta a passagem agora. Antes de partir: {string.Join(", ", cures)}.";
    }

    /// <summary>O meio que <see cref="CrossingMeans"/> escolheria, com a dificuldade e as chances de <see cref="CrossingRoll"/>.</summary>
    private PassageView PassageOf(WorldState world, Voyager voyager, Npc npc, long? toMs, ulong? toSeed)
    {
        var rules = world.Multiverse!.Rules;
        var means = CrossingMeans.Of(world, npc, jump: toMs is not null, voyager.PowerId, CrossingMeans.IsHome(world, npc, toSeed));
        var power = means?.PowerId is { } id ? world.Extraordinary.Descriptors.FirstOrDefault(d => d.Id == id) : null;
        var passage = means?.PassageIn(world, npc);
        int difficulty = CrossingRoll.Difficulty(world, toMs, npc);
        double Chance(ResolutionResult result) => CrossingRoll.Chance(result, difficulty);
        string? refusal = Unfit(world, voyager, out _, out _)
            ?? (means is null ? CrossingMeans.IsHome(world, npc, toSeed) ? "Você não tem mais com que voltar. O lugar onde chegou guarda a sua marca: o diário diz onde é e quando ela se abre."
                    : "Você precisa de um poder ou de um objeto que abra o caminho."
                : toMs is { } to && means.ReachMs is { } reach && world.CurrentDate.TotalMilliseconds - to > reach ? "É longe demais para esse poder."
                : Lacking(world, npc, power?.Id ?? CrossingMeans.ObjectId(means.Artifact!.ResourceId), [.. power?.Costs ?? [], .. passage?.Prepare.Costs ?? []])); // o mesmo que o motor soma ao começar
        return new PassageView(means is null ? "none" : power is null ? "object" : "power", means is null ? null : power?.Name ?? power?.Id ?? _players.Names?.For(world)?.Resource(means.Artifact!.ResourceId),
            means?.Artifact?.Consumed ?? false, power is null ? [] : CostsOf(world, npc, power, passage), power is { Reliability: not "Guaranteed" }, means?.ReachMs, refusal, difficulty,
            Chance(ResolutionResult.Success) + Chance(ResolutionResult.CriticalSuccess), Chance(ResolutionResult.PartialSuccess),
            Chance(ResolutionResult.Failure), Chance(ResolutionResult.CriticalFailure), rules.Travel.Injury, toMs is null ? 0 : rules.Travel.DriftDays,
            passage is null ? [] : StepsOf(passage),
            power is null ? null : PowerPriceView.OfUse(world, ContextOf(world, new BufferingWorldEventSink()), npc, power),
            passage is not null && LivingWorld.Simulation.Multiverse.Portals.RuleFor(npc, passage) is { } portal ? LivingWorld.Simulation.Multiverse.Portals.StaysMs(world, npc.Id, portal) : null);
    }
}
