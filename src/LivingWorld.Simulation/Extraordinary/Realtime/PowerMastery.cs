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

/// <summary>#1444: o domínio do poder em níveis (<see cref="PowerMasteryRules"/>). Sobe-se com pontos e com o que se viveu; quem acabou de ganhar o poder ainda o
/// deixa escapar. Vale igual para quem o jogador conduz e para qualquer morador. Sem o bloco (mundo salvo antes), nada daqui age.</summary>
public static class PowerMastery
{
    /// <summary>O motivo que quem usou lê; começa como toda falha que já pagou o custo.</summary>
    internal const string SlipReason = "resolution: o poder escapou de você antes de sair";

    private const int HurtBelow = 50;

    /// <summary>A carga mais curta que isto não é treino.</summary>
    internal const long LeastChargeMs = 10_000;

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

    /// <summary>A posição do nível de agora em <see cref="PowerMasteryRules.Levels"/>.</summary>
    internal static int LevelOf(PowerMasteryRules rules, PowerRuntime? runtime)
    {
        double points = (runtime?.MasteryMilli ?? 0) / 1000.0;
        int marks = MarksOf(rules, runtime?.Path), level = StartOf(rules, runtime?.Path);
        for (int i = level + 1; i < rules.Levels.Count && points >= rules.Levels[i].From && marks >= rules.Levels[i].Marks; i++) level = i;
        return level;
    }

    /// <summary>A posição do nível de agora; 0 sem portador ou num mundo sem níveis.</summary>
    internal static int LevelOf(WorldState world, ExtraordinaryCarrierState? carrier) => carrier is not null && world.Extraordinary.Mastery is { } rules ? LevelOf(rules, carrier.Runtime) : 0;

    // --- o que o nível muda ---

    /// <summary>A energia que um uso cobra neste nível: nunca de graça.</summary>
    internal static int Cost(WorldState world, ExtraordinaryCarrierState? carrier, int amount)
    {
        if (amount <= 0 || carrier is null || world.Extraordinary.Mastery is not { } rules) return amount;
        double percent = rules.Levels[LevelOf(rules, carrier.Runtime)].CostPercent;
        return percent == 100 ? amount : Math.Max(1, (int)Math.Ceiling(Math.Round(amount * percent / 100, 6)));
    }

    /// <summary>Os custos declarados como este corpo os paga.</summary>
    internal static IReadOnlyList<string> Costs(WorldState world, ExtraordinaryCarrierState carrier, IReadOnlyList<string> costs)
    {
        if (world.Extraordinary.Mastery is null) return costs;
        return [.. costs.Select(c => EnergyCostMechanic.Spend.TryParse(c, out var spent) && Cost(world, carrier, spent.Amount) is var now && now != spent.Amount
            ? FormattableString.Invariant($"{EnergyCostMechanic.Key}:{now}") : c)];
    }

    internal static long CooldownMs(WorldState world, ExtraordinaryCarrierState carrier, long declared) =>
        world.Extraordinary.Mastery is { } rules && rules.Levels[LevelOf(rules, carrier.Runtime)].CooldownPercent is var percent && percent != 100
            ? (long)Math.Ceiling(Math.Round(declared * percent / 100, 6)) : declared;

    // --- quando ele escapa ---

    /// <summary>A chance (0 a 1) de o próximo uso escapar.</summary>
    internal static double SlipChance(WorldState world, ExtraordinaryCarrierState carrier, PowerDescriptor power)
    {
        if (world.Extraordinary.Mastery is not { } rules || carrier.Runtime?.Path is not { New: true } || !Teaches(power)) return 0;
        int level = LevelOf(rules, carrier.Runtime);
        if (rules.Levels[level].SlipPercent <= 0 || level + 1 >= rules.Levels.Count) return 0;
        var (from, to) = (rules.Levels[level].From, rules.Levels[level + 1].From);
        return rules.Levels[level].SlipPercent / 100 * Math.Clamp((to - carrier.Runtime.MasteryMilli / 1000.0) / (to - from), 0, 1);
    }

    /// <summary>Usar este poder ensina: sai por vontade e gasta a reserva. O que age sozinho não treina ninguém.</summary>
    internal static bool Teaches(PowerDescriptor power)
    {
        if (power.Mode == "Passive") return false;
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
        Lived(world, ctx, id, PowerMarks.Scare, cause);
    }

    // --- o que se vive ---

    /// <summary>A pessoa ganhou agora o seu primeiro poder: ainda não o controla. Quem já praticou antes não desaprende.</summary>
    internal static ExtraordinaryCarrierState Discovered(WorldState world, ExtraordinaryCarrierState carrier) =>
        world.Extraordinary.Mastery is null || carrier.Runtime is { Path: not null } or { MasteryMilli: > 0 } ? carrier
            : carrier with { Runtime = (carrier.Runtime ?? new PowerRuntime()) with { Path = new PowerPath { New = true } } };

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

    /// <summary>Viveu mais uma vez <paramref name="mark"/>; se isso o leva a outro nível, vira fato na vida dele.</summary>
    internal static void Lived(WorldState world, TickContext ctx, NpcId id, string mark, long? cause)
    {
        if (world.Extraordinary.Mastery is not { } rules || world.CarrierOf(id) is not { } carrier) return;
        var runtime = carrier.Runtime ?? new PowerRuntime();
        var path = runtime.Path ?? new PowerPath { Told = StartOf(rules, null) };
        path = mark switch
        {
            PowerMarks.Real => path with { Real = path.Real + 1 },
            PowerMarks.Train => path with { Train = path.Train + 1 },
            PowerMarks.Lesson => path with { Lessons = path.Lessons + 1, LessonTick = ctx.CurrentTick },
            _ => path with { Scares = path.Scares + 1 },
        };
        runtime = runtime with { Path = path };
        int level = LevelOf(rules, runtime);
        if (level > path.Told) runtime = runtime with { Path = path with { Told = level } };
        world.UpsertExtraordinaryCarrier(carrier with { Runtime = runtime });
        if (level > path.Told) ctx.LogEvent(WorldEventKind.PowerMastered, $"{id.Value}|{rules.Levels[level].Id}", PowerRealtimeSystem.SystemName, cause);
    }

    /// <summary>A pessoa começa já neste nível (a criação do personagem): tem os pontos dele, e os marcos que faltam continuam por viver. Vale para o corpo
    /// inteiro: o domínio é um só, qualquer que seja o número de poderes.</summary>
    public static Result<PowerMasteryLevel> Begin(WorldState world, NpcId id, string levelId)
    {
        if (world.Extraordinary.Mastery is not { } rules) return Result<PowerMasteryLevel>.Fail("mastery: este mundo não tem níveis de domínio");
        if (world.FindNpc(id) is not { IsAlive: true } npc || world.CarrierOf(id) is not { PowerIds.Count: > 0 } carrier) return Result<PowerMasteryLevel>.Fail("npcId: a pessoa não tem poder");
        int at = IndexOf(rules, levelId);
        if (rules.Levels[at].Id != levelId) return Result<PowerMasteryLevel>.Fail($"mastery: use {string.Join(", ", rules.Levels.Select(l => l.Id))}");
        var runtime = PowerEnergy.Settled(world, carrier);
        runtime = runtime with
        {
            // quem nunca gastou segue na reserva inicial do dado, agora a do nível novo
            EnergyMilli = carrier.Runtime?.EnergyMilli is null ? null : runtime.EnergyMilli,
            MasteryMilli = Math.Max(runtime.MasteryMilli, (int)Math.Round(rules.Levels[at].From * 1000)),
            Path = (runtime.Path ?? new PowerPath()) with { New = at == 0, Known = at == 0 ? null : levelId, Told = at },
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
