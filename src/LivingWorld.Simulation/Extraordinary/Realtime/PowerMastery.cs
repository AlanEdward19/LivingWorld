using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#1444: o domínio em níveis (<see cref="PowerMasteryRules"/>), um para cada poder da pessoa. Sobe-se com pontos e com o que se viveu; quem acabou de ganhar o poder ainda o
/// deixa escapar. Vale igual para quem o jogador conduz e para qualquer morador. Sem o bloco (mundo salvo antes), nada daqui age.</summary>
public static class PowerMastery
{
    /// <summary>O motivo que quem usou lê; começa como toda falha que já pagou o custo.</summary>
    internal const string SlipReason = "resolution: o poder escapou de você antes de sair";

    private const int HurtBelow = 50;

    // --- em que nível está ---

    private static int IndexOf(PowerMasteryRules rules, string id)
    {
        for (int i = 0; i < rules.Levels.Count; i++)
            if (string.Equals(rules.Levels[i].Id, id, StringComparison.Ordinal)) return i;
        return 0;
    }

    /// <summary>Quantos marcos diferentes já viveu.</summary>
    internal static int MarksOf(PowerMasteryRules rules, PowerPath? path)
    {
        int lived = 0;
        for (int i = 0; path is not null && i < rules.Marks.Count; i++)
            if (path.Of(rules.Marks[i].Id) >= rules.Marks[i].Times) lived++;
        return lived;
    }

    /// <summary>O nível com que a pessoa chegou, sem contar o que viveu aqui.</summary>
    private static int StartOf(PowerMasteryRules rules, PowerPath? path) => path is { New: true } ? 0 : IndexOf(rules, path?.Known ?? rules.Seasoned);

    /// <summary>O caminho dela com este poder; nulo = já vivia com ele.</summary>
    internal static PowerPath? PathOf(PowerRuntime? runtime, string powerId)
    {
        if (runtime?.Paths is not { } paths) return null;
        for (int i = 0; i < paths.Count; i++)
            if (string.Equals(paths[i].PowerId, powerId, StringComparison.Ordinal)) return paths[i];
        return null;
    }

    /// <summary>Troca ou põe o caminho deste poder, na ordem do id. Roda a cada uso: uma cópia só.</summary>
    private static PowerRuntime With(PowerRuntime runtime, PowerPath path)
    {
        var old = runtime.Paths ?? [];
        int at = 0;
        while (at < old.Count && string.CompareOrdinal(old[at].PowerId, path.PowerId) < 0) at++;
        int kept = at < old.Count && old[at].PowerId == path.PowerId ? at + 1 : at;
        var paths = new PowerPath[old.Count + 1 - (kept - at)];
        for (int i = 0; i < at; i++) paths[i] = old[i];
        paths[at] = path;
        for (int i = kept; i < old.Count; i++) paths[i - kept + at + 1] = old[i];
        return runtime with { Paths = paths };
    }

    /// <summary>Os caminhos das duas listas; do mesmo poder nas duas (o que ficou em casa e o que voltou de viagem) fica o mais longe a que se chegou em cada coisa.</summary>
    internal static IReadOnlyList<PowerPath>? Joined(IReadOnlyList<PowerPath>? kept, IReadOnlyList<PowerPath>? other) =>
        kept is null ? other : other is null ? kept : [.. kept.Concat(other).GroupBy(p => p.PowerId, StringComparer.Ordinal).Select(g => g.Aggregate(Farthest)).OrderBy(p => p.PowerId, StringComparer.Ordinal)];

    private static PowerPath Farthest(PowerPath a, PowerPath b) => a with
    {
        New = a.New && b.New,
        Known = a.Known ?? b.Known,
        Milli = Math.Max(a.Milli, b.Milli),
        Real = Math.Max(a.Real, b.Real),
        Train = Math.Max(a.Train, b.Train),
        Lessons = Math.Max(a.Lessons, b.Lessons),
        Scares = Math.Max(a.Scares, b.Scares),
        Told = Math.Max(a.Told, b.Told),
        LessonTick = a.LessonTick is { } last && b.LessonTick is { } other ? Math.Max(last, other) : a.LessonTick ?? b.LessonTick,
    };

    /// <summary>Vai perder este poder: quem já convivia com ele e nunca o contou aqui leva isso consigo, para não voltar a ele como novato.</summary>
    internal static ExtraordinaryCarrierState Remembered(WorldState world, ExtraordinaryCarrierState carrier, string powerId) =>
        world.Extraordinary.Mastery is not { } rules || PathOf(carrier.Runtime, powerId) is not null || PowerEffects.Find(world, powerId) is not { } power || !Teaches(power) ? carrier
            : carrier with { Runtime = With(carrier.Runtime ?? new PowerRuntime(), Seasoned(rules, powerId)) };

    private static PowerPath Seasoned(PowerMasteryRules rules, string powerId) => new() { PowerId = powerId, Told = StartOf(rules, null) };

    /// <summary>Praticou este poder: os pontos são dele, e não dos outros que a pessoa tem.</summary>
    internal static PowerRuntime Practiced(WorldState world, PowerRuntime runtime, string powerId, double points)
    {
        if (world.Extraordinary.Mastery is not { } rules || points <= 0) return runtime;
        var path = PathOf(runtime, powerId) ?? Seasoned(rules, powerId);
        return With(runtime, path with { Milli = PowerEnergy.Practice(path.Milli, points) });
    }

    /// <summary>A posição do nível de agora em <see cref="PowerMasteryRules.Levels"/>.</summary>
    internal static int LevelOf(PowerMasteryRules rules, PowerPath? path)
    {
        double points = (path?.Milli ?? 0) / 1000.0;
        int marks = MarksOf(rules, path), level = StartOf(rules, path);
        for (int i = level + 1; i < rules.Levels.Count && points >= rules.Levels[i].From && marks >= rules.Levels[i].Marks; i++) level = i;
        return level;
    }

    /// <summary>A posição do nível de agora; 0 sem portador ou num mundo sem níveis.</summary>
    internal static int LevelOf(WorldState world, ExtraordinaryCarrierState? carrier, string powerId) => carrier is not null && world.Extraordinary.Mastery is { } rules ? LevelOf(rules, PathOf(carrier.Runtime, powerId)) : 0;

    // --- o que o nível muda ---

    /// <summary>A energia que um uso cobra neste nível: nunca de graça.</summary>
    internal static int Cost(WorldState world, ExtraordinaryCarrierState? carrier, string powerId, int amount)
    {
        if (amount <= 0 || carrier is null || world.Extraordinary.Mastery is not { } rules) return amount;
        double percent = rules.Levels[LevelOf(rules, PathOf(carrier.Runtime, powerId))].CostPercent;
        return percent == 100 ? amount : Math.Max(1, (int)Math.Ceiling(Math.Round(amount * percent / 100, 6)));
    }

    /// <summary>Os custos declarados como este corpo os paga.</summary>
    internal static IReadOnlyList<string> Costs(WorldState world, ExtraordinaryCarrierState carrier, string powerId, IReadOnlyList<string> costs)
    {
        if (world.Extraordinary.Mastery is null) return costs;
        return [.. costs.Select(c => EnergyCostMechanic.Spend.TryParse(c, out var spent) && Cost(world, carrier, powerId, spent.Amount) is var now && now != spent.Amount
            ? FormattableString.Invariant($"{EnergyCostMechanic.Key}:{now}") : c)];
    }

    internal static long CooldownMs(WorldState world, ExtraordinaryCarrierState carrier, string powerId, long declared) =>
        world.Extraordinary.Mastery is { } rules && rules.Levels[LevelOf(rules, PathOf(carrier.Runtime, powerId))].CooldownPercent is var percent && percent != 100
            ? (long)Math.Ceiling(Math.Round(declared * percent / 100, 6)) : declared;

    /// <summary>A energia por segundo que o poder cobra no ar neste nível.</summary>
    internal static double InAir(WorldState world, NpcId id, string powerId, double perSecond) =>
        world.Extraordinary.Mastery is { } rules && world.CarrierOf(id) is { } carrier ? perSecond * rules.Levels[LevelOf(rules, PathOf(carrier.Runtime, powerId))].CostPercent / 100 : perSecond;

    // --- quando ele escapa ---

    /// <summary>A chance (0 a 1) de o próximo uso escapar.</summary>
    internal static double SlipChance(WorldState world, ExtraordinaryCarrierState carrier, PowerDescriptor power)
    {
        if (world.Extraordinary.Mastery is not { } rules || PathOf(carrier.Runtime, power.Id) is not { New: true } path || !Teaches(power) || !Steady(world, carrier.CarrierId)) return 0;
        int level = LevelOf(rules, path);
        if (rules.Levels[level].SlipPercent <= 0 || level + 1 >= rules.Levels.Count) return 0;
        var (from, to) = (rules.Levels[level].From, rules.Levels[level + 1].From);
        return rules.Levels[level].SlipPercent / 100 * Math.Clamp((to - path.Milli / 1000.0) / (to - from), 0, 1);
    }

    /// <summary>Tem os pés no chão e não vai depressa: no ar, pendurado ou em supervelocidade o susto derrubaria a pessoa, e ali o corpo se agarra ao poder.</summary>
    private static bool Steady(WorldState world, NpcId id) =>
        world.FindNpc(id) is { } npc && !PowerMobility.Aloft(world, npc) && LivingWorld.Simulation.Players.HighSpeed.MpsOf(world, npc) <= world.Players.RunMaxMps;

    /// <summary>Usar este poder ensina: sai por vontade e gasta a reserva, no uso ou enquanto está no ar. O que age sozinho não treina ninguém.</summary>
    internal static bool Teaches(PowerDescriptor power)
    {
        if (power.Mode == "Passive") return false;
        for (int i = 0; i < power.Effects.Count; i++)
            if (AscendMechanic.Ascend.TryParse(power.Effects[i], out var fly) && fly.EnergyPerSecond > 0 || ClimbMechanic.Climb.TryParse(power.Effects[i], out var climb) && climb.EnergyPerSecond > 0) return true;
        for (int i = 0; i < power.Costs.Count; i++)
            if (EnergyCostMechanic.Spend.TryParse(power.Costs[i], out var spent) && spent.Amount > 0) return true;
        return false;
    }

    internal static bool Slips(WorldState world, TickContext ctx, ExtraordinaryCarrierState carrier, PowerDescriptor power, long invocation) =>
        SlipChance(world, carrier, power) is > 0 and var chance && ctx.DrawFor("power-slip", invocation) < chance;

    /// <summary>Escapou: o corpo se cansou, a pessoa se assustou, e quem olhava viu.</summary>
    internal static void Slipped(WorldState world, TickContext ctx, NpcId id, string powerId, long cause)
    {
        if (world.Extraordinary.Mastery is not { } rules || world.FindNpc(id) is not { IsAlive: true } npc || PowerEffects.Find(world, powerId) is not { } power) return;
        PowerCasts.Slipped(world, power, npc, rules.SlipFactor);
        if (rules.SlipFear > 0) PsycheMechanic.Experience(world, npc, LifeEventKind.PowerSlipped, id.Value, ctx.CurrentTick, 1.5 - npc.Personality.EmotionalStability / 100.0, new LifeEventImpact(40, Fear: rules.SlipFear));
        PowerWitness.Shown(world, ctx, npc, power);
        Lived(world, ctx, id, powerId, PowerMarks.Scare, cause);
    }

    // --- o que se vive ---

    /// <summary>A pessoa ganhou agora este poder: ainda não o controla, mesmo que já domine outro. Quem já o teve antes não desaprende, e o que age sozinho não se controla.</summary>
    internal static ExtraordinaryCarrierState Discovered(WorldState world, ExtraordinaryCarrierState carrier, string powerId) =>
        world.Extraordinary.Mastery is null || PathOf(carrier.Runtime, powerId) is not null || PowerEffects.Find(world, powerId) is not { } power || !Teaches(power) ? carrier
            : carrier with { Runtime = With(carrier.Runtime ?? new PowerRuntime(), new PowerPath { PowerId = powerId, New = true }) };

    /// <summary>É uma situação de verdade: há pouco alguém o atacou, ele acode quem foi atacado, ou o uso ajuda uma pessoa ferida.</summary>
    internal static bool IsReal(WorldState world, NpcId id, string powerId, NpcId targetId)
    {
        if (world.Extraordinary.Mastery is null || world.FindNpc(id) is not { } npc) return false;
        long now = world.CurrentDate.TotalMilliseconds;
        if (npc.Combat is { AnswersTo: > 0 } answering && answering.AnswersUntilMs >= now) return true;
        if (npc.Combat?.Aggressors is { } aggressors)
            for (int i = 0; i < aggressors.Count; i++)
                if (aggressors[i].UntilMs >= now) return true;
        return targetId != id && world.FindNpc(targetId) is { IsAlive: true, Health: < HurtBelow } && PowerEffects.Find(world, powerId) is { } power && !PowerCommands.Harms(power);
    }

    /// <summary>Viveu mais uma vez <paramref name="mark"/> com este poder; se isso o leva a outro nível, vira fato na vida dele.</summary>
    internal static void Lived(WorldState world, TickContext ctx, NpcId id, string powerId, string mark, long? cause)
    {
        if (world.Extraordinary.Mastery is not { } rules || world.CarrierOf(id) is not { } carrier) return;
        var runtime = carrier.Runtime ?? new PowerRuntime();
        var path = PathOf(runtime, powerId) ?? Seasoned(rules, powerId);
        path = mark switch
        {
            PowerMarks.Real => path with { Real = path.Real + 1 },
            PowerMarks.Train => path with { Train = path.Train + 1 },
            PowerMarks.Lesson => path with { Lessons = path.Lessons + 1, LessonTick = ctx.CurrentTick },
            _ => path with { Scares = path.Scares + 1 },
        };
        int level = LevelOf(rules, path);
        world.UpsertExtraordinaryCarrier(carrier with { Runtime = With(runtime, path with { Told = Math.Max(level, path.Told) }) });
        if (level > path.Told) ctx.LogEvent(WorldEventKind.PowerMastered, $"{id.Value}|{rules.Levels[level].Id}|{powerId}", PowerRealtimeSystem.SystemName, cause);
    }

    /// <summary>A pessoa começa já neste nível num dos seus poderes (a criação do personagem): tem os pontos dele, e os marcos que faltam continuam por viver. Os
    /// outros poderes que ela tem não mudam.</summary>
    public static Result<PowerMasteryLevel> Begin(WorldState world, NpcId id, string powerId, string levelId)
    {
        if (world.Extraordinary.Mastery is not { } rules) return Result<PowerMasteryLevel>.Fail("mastery: este mundo não tem níveis de domínio");
        if (world.FindNpc(id) is not { IsAlive: true } npc || world.CarrierOf(id) is not { } carrier || !carrier.PowerIds.Contains(powerId, StringComparer.Ordinal)) return Result<PowerMasteryLevel>.Fail("powerId: a pessoa não tem esse poder");
        if (PowerEffects.Find(world, powerId) is not { } power || !Teaches(power)) return Result<PowerMasteryLevel>.Fail("powerId: este poder age sozinho e não tem nível");
        int at = IndexOf(rules, levelId);
        if (rules.Levels[at].Id != levelId) return Result<PowerMasteryLevel>.Fail($"mastery: use {string.Join(", ", rules.Levels.Select(l => l.Id))}");
        var runtime = PowerEnergy.Settled(world, carrier);
        int points = (int)Math.Round(rules.Levels[at].From * 1000);
        var path = PathOf(runtime, powerId) ?? new PowerPath { PowerId = powerId };
        runtime = With(runtime, path with { New = at == 0, Known = at == 0 ? null : levelId, Told = at, Milli = Math.Max(path.Milli, points) }) with
        {
            // quem nunca gastou segue na reserva inicial do dado, agora a do nível novo
            EnergyMilli = carrier.Runtime?.EnergyMilli is null ? null : runtime.EnergyMilli,
            MasteryMilli = Math.Max(runtime.MasteryMilli, points),
        };
        PowerEnergy.Commit(world, npc, carrier with { Runtime = runtime });
        return Result<PowerMasteryLevel>.Ok(rules.Levels[at]);
    }

    /// <summary>#1435: chegar com um poder já neste nível. Enquanto o domínio for um só por corpo, vale o maior dos escolhidos, em qualquer ordem; o menor também
    /// vale para quem só tem este poder (nascer com ele não obriga a já o controlar).</summary>
    internal static void StartAt(WorldState world, NpcId id, string levelId)
    {
        if (world.Extraordinary.Mastery is not { } rules || world.CarrierOf(id) is not { } carrier) return;
        if (carrier.PowerIds.Count(p => PowerEffects.Find(world, p) is not null && !Catalog.PowerCatalogData.Embedded.ComesAlong(p)) > 1 && LevelOf(rules, carrier.Runtime) >= IndexOf(rules, levelId)) return;
        Begin(world, id, levelId);
    }

    /// <summary>Os níveis deste mundo, ou os do catálogo num mundo que ainda não os tem: só para mostrar.</summary>
    public static PowerMasteryRules Shown(WorldState world) => world.Extraordinary.Mastery ?? PowerMasteryLoader.Default;
}
