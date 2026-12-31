using System.Runtime.CompilerServices;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Opportunity;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#1158: o que um uso cobra agora e o que pode fazer ao corpo.</summary>
/// <param name="Costs">Os custos já com o esforço.</param>
/// <param name="Health">A saúde que sai com certeza: a do custo e a que cobre o que falta.</param>
/// <param name="DeathChance">A chance de morrer neste uso (0 a 1).</param>
/// <param name="Danger">O tamanho do risco para quem decide (0 a 1): a morte conta inteira, o dano pelo que tira.</param>
/// <param name="Harms">Os danos que podem sair agora.</param>
/// <param name="Overdrawn">Falta com que pagar: a saúde cobre.</param>
internal sealed record PowerPrice(
    IReadOnlyList<string> Costs, double Strain, int Health, double DeathChance, double Danger, IReadOnlyList<PowerHarmRule> Harms, bool Overdrawn);

/// <summary>#1158: usar tem consequência no corpo, igual para jogador e NPC. O esforço encarece o uso seguinte e passa com o tempo, lido por conta; o que
/// falta para pagar sai da saúde; um uso pode ferir ou deixar dano; portar pode desgastar. Só age no poder com o bloco
/// <see cref="PowerDescriptor.Toll"/>.</summary>
public static class PowerToll
{
    internal const string UseCause = "uso-de-poder", WearCause = "desgaste-de-poder";

    /// <summary>A causa, se a morte foi obra do próprio poder (o payload é <c>npcId|causa</c>).</summary>
    internal static string? CauseIn(string payload) => payload[(payload.IndexOf('|') + 1)..] switch { UseCause => UseCause, WearCause => WearCause, _ => null };

    // --- o esforço ---

    public static double StrainOf(WorldState world, ExtraordinaryCarrierState carrier, PowerDescriptor power)
    {
        if (power.Toll is not { } toll || carrier.Runtime?.Strain is not { } all) return 0;
        for (int i = 0; i < all.Count; i++)
            if (string.Equals(all[i].PowerId, power.Id, StringComparison.Ordinal)) return Now(all[i], toll, world.CurrentDate.TotalMilliseconds) / 1000.0;
        return 0;
    }

    private static long Now(PowerStrain strain, PowerTollDescriptor toll, long now) =>
        Math.Max(0, strain.Milli - (long)Math.Round(toll.RestPerHour * 1000 * Math.Max(0, now - strain.AtMs) / WorldMillis.PerHour));

    /// <summary>O custo com o esforço de agora, arredondado para cima.</summary>
    internal static int Raised(PowerTollDescriptor toll, double strain, int amount) =>
        (int)Math.Min(int.MaxValue, Math.Ceiling(Math.Round(amount * (1 + toll.CostPercentPerStrain * strain / 100), 6)));

    internal static void Tire(WorldState world, NpcId id, PowerDescriptor power)
    {
        if (!power.Toll!.Tires || world.CarrierOf(id) is not { } carrier) return;
        long now = world.CurrentDate.TotalMilliseconds;
        long milli = (long)Math.Round((StrainOf(world, carrier, power) + power.Toll.StrainPerUse) * 1000);
        var runtime = carrier.Runtime ?? new PowerRuntime();
        var strains = new List<PowerStrain>(1);
        for (int i = 0; i < (runtime.Strain?.Count ?? 0); i++) // o cansaço que já passou não se guarda
            if (runtime.Strain![i] is var other && other.PowerId != power.Id && PowerEffects.Find(world, other.PowerId)?.Toll is { } toll && Now(other, toll, now) > 0) strains.Add(other);
        int at = 0;
        while (at < strains.Count && string.CompareOrdinal(strains[at].PowerId, power.Id) < 0) at++;
        strains.Insert(at, new PowerStrain(power.Id, milli, now));
        world.UpsertExtraordinaryCarrier(carrier with { Runtime = runtime with { Strain = strains } });
    }

    // --- o uso ---

    private static bool Applies(PowerHarmRule rule, double strain, bool overdrawn) => strain >= rule.AboveStrain && (overdrawn || !rule.Overdrawn);

    /// <summary>O uso foi pago (tenha pegado ou não): o esforço sobe, a saúde cobre o que faltou e o corpo pode sair ferido. O efeito já aconteceu: quem
    /// morre do uso morre depois dele.</summary>
    /// <param name="missing">A saúde que cobre o que faltou.</param>
    /// <param name="bled">O custo já tirou saúde.</param>
    internal static void Charge(WorldState world, TickContext ctx, Npc npc, PowerDescriptor? power, int missing, bool bled, string prefix, long id)
    {
        if (power?.Toll is not { } toll || !npc.IsAlive || world.CarrierOf(npc.Id) is not { } carrier) return;
        double strain = StrainOf(world, carrier, power);
        Tire(world, npc.Id, power);
        int hurt = missing;
        if (missing > 0) ctx.LogEvent(WorldEventKind.ExtraordinaryCostPaid, $"{prefix}carrier.health:{missing}", PowerRealtimeSystem.SystemName);
        for (int i = 0; i < toll.Harms.Count; i++)
        {
            var rule = toll.Harms[i];
            if (!Applies(rule, strain, missing > 0) || PowerFormTokens.Harm(rule.Harm) is not { IsSuccess: true, Value: var (kind, amount) }) continue;
            if (rule.Chance < 1 && ctx.DrawFor("power-toll", unchecked((id * 1_000_003L + npc.Id.Value) * 1_000_003L + i)) >= rule.Chance) continue;
            if (kind == PowerFormTokens.Wound) hurt += amount;
            else if (kind == PowerFormTokens.Age) npc.ShiftLifespanOffset((long)amount * world.Calendar.HoursPerYear);
            else Harm(npc, kind, amount * 1000L, rule.CareDays);
            ctx.LogEvent(WorldEventKind.ExtraordinaryFailureApplied, prefix + rule.Harm, PowerRealtimeSystem.SystemName);
        }
        if (hurt > 0 || bled || npc.HealthCeiling() <= AliveNpcIndex.EndangeredHealth) PowerWeakness.Hurt(world, ctx, npc, hurt, UseCause);
    }

    /// <summary>Mais uma parte de um uso que já cansou e já arriscou o corpo (a etapa de uma travessia, #1166): só a saúde que cobre o que faltou.</summary>
    internal static void Cover(WorldState world, TickContext ctx, Npc npc, PowerDescriptor? power, int missing, bool bled, string prefix)
    {
        if (power?.Toll is null || !npc.IsAlive || missing <= 0 && !bled) return;
        if (missing > 0) ctx.LogEvent(WorldEventKind.ExtraordinaryCostPaid, $"{prefix}carrier.health:{missing}", PowerRealtimeSystem.SystemName);
        PowerWeakness.Hurt(world, ctx, npc, missing, UseCause);
    }

    /// <summary>A passagem que <paramref name="npc"/> abre ao usar <paramref name="power"/> (#1166), ou nulo.</summary>
    internal static PassageRules? PassageOf(WorldState world, Npc npc, PowerDescriptor power)
    {
        if (world.Multiverse is null) return null;
        for (int i = 0; i < power.Effects.Count; i++)
            if (power.Effects[i].StartsWith(MultiverseMechanic.CrossToken, StringComparison.Ordinal) || power.Effects[i].StartsWith(MultiverseMechanic.JumpPrefix, StringComparison.Ordinal))
                return Passages.For(world, npc, power.Id, null);
        return null;
    }

    /// <summary>O preço de um uso agora: o do poder e, se ele abre uma passagem, o de todas as etapas dela.</summary>
    internal static PowerPrice? PriceOfUse(WorldState world, TickContext ctx, Npc npc, PowerDescriptor power)
    {
        if (PassageOf(world, npc, power) is not { } passage) return PriceOf(world, ctx, npc, power, power.Costs);
        if (power.Toll is not { } toll || world.CarrierOf(npc.Id) is not { } carrier) return null;
        double strain = StrainOf(world, carrier, power);
        var (tokens, missing, declared, own) = ExtraordinaryInvocationEngine.PassageCostsNow(world, ctx, npc, power, passage);
        var harms = new List<PowerHarmRule>();
        var (death, danger) = Assess(npc, toll, strain, declared, missing, own > 0, harms);
        return new PowerPrice(tokens, strain, declared + missing, death, danger, harms, missing > 0);
    }

    /// <summary>Quanto o poder cobra e arrisca agora, sem usar; nulo se ele não tem o bloco.</summary>
    internal static PowerPrice? PriceOf(WorldState world, TickContext ctx, Npc npc, PowerDescriptor power, IReadOnlyList<string> costs)
    {
        if (power.Toll is not { } toll || world.CarrierOf(npc.Id) is not { } carrier) return null;
        double strain = StrainOf(world, carrier, power);
        var (tokens, missing, declared) = ExtraordinaryInvocationEngine.CostsNow(world, ctx, npc, power.Id, costs);
        var harms = new List<PowerHarmRule>();
        var (death, danger) = Assess(npc, toll, strain, declared, missing, missing > 0, harms);
        return new PowerPrice(tokens, strain, declared + missing, death, danger, harms, missing > 0);
    }

    /// <summary>Um dano que pode tirar saúde neste uso: a ferida sai da saúde; <paramref name="Ceiling"/>, da saúde máxima.</summary>
    private readonly record struct Blow(double Chance, int Wound, int Ceiling);

    /// <summary>A chance de morrer, somados todos os danos que podem sair no mesmo uso, e o tamanho do risco. <paramref name="can"/> recebe esses danos.</summary>
    /// <param name="declared">A saúde que o próprio custo tira.</param>
    /// <param name="missing">A saúde que cobre o que falta.</param>
    /// <param name="overdrawn">Faltou para o custo do próprio poder.</param>
    private static (double Death, double Danger) Assess(Npc npc, PowerTollDescriptor toll, double strain, int declared, int missing, bool overdrawn, List<PowerHarmRule>? can)
    {
        int drained = declared + missing, room = Math.Max(1, npc.Health - AliveNpcIndex.EndangeredHealth);
        double loss = drained / (2.0 * room);
        Span<Blow> blows = stackalloc Blow[PowerTollDescriptor.MaxHarms];
        int count = 0;
        for (int i = 0; i < toll.Harms.Count; i++)
        {
            var rule = toll.Harms[i];
            if (rule.Chance <= 0 || !Applies(rule, strain, overdrawn) || PowerFormTokens.Harm(rule.Harm) is not { IsSuccess: true, Value: var (kind, amount) }) continue;
            can?.Add(rule);
            if (kind is PowerFormTokens.Wound or BodyHarm.Health) blows[count++] = kind == PowerFormTokens.Wound ? new Blow(rule.Chance, amount, 0) : new Blow(rule.Chance, 0, amount);
            if (kind == PowerFormTokens.Wound && drained + amount >= room || kind == BodyHarm.Health && npc.HealthCeiling() - amount <= AliveNpcIndex.EndangeredHealth) continue; // só este já mata
            loss += rule.Chance * (kind switch
            {
                PowerFormTokens.Wound => amount / (2.0 * room),
                PowerFormTokens.Age => amount / 40.0,
                _ => amount / 100.0,
            });
        }
        double survives = Survives(blows[..count], room - drained, npc.HealthCeiling() - AliveNpcIndex.EndangeredHealth - missing);
        return (1 - survives, 1 - survives * (1 - Math.Min(1, loss)));
    }

    /// <summary>A chance de sair vivo de todas as combinações de <paramref name="blows"/>, na ordem em que <see cref="Charge"/> cobra: morre quem fica sem folga na
    /// saúde (<paramref name="room"/>) ou na saúde máxima que resta para ela (<paramref name="ceiling"/>).</summary>
    private static double Survives(ReadOnlySpan<Blow> blows, int room, int ceiling)
    {
        if (room <= 0 || ceiling <= 0) return 0;
        int wounds = 0, lost = 0;
        foreach (var blow in blows) (wounds, lost) = (wounds + blow.Wound, lost + blow.Ceiling);
        if (room > wounds && ceiling > wounds + lost) return 1; // nem todos juntos matam
        var first = blows[0];
        var rest = blows[1..];
        double hit = Survives(rest, room - first.Wound, ceiling - first.Wound - first.Ceiling);
        return first.Chance >= 1 ? hit : first.Chance * hit + (1 - first.Chance) * Survives(rest, room, ceiling);
    }

    // --- a conta do dia a dia, sem montar o preço ---

    /// <summary>Uma conta de onde saem custos: o atributo do corpo, ou nulo para a energia.</summary>
    private readonly record struct Account(NpcStat? Stat, int[] Amounts);

    /// <summary>Os custos lidos do dado uma vez; <paramref name="Accounts"/> nulo = algum pede o registro inteiro (recurso, objeto, tipo).</summary>
    private sealed record Bill(Account[]? Accounts);

    private static readonly ConditionalWeakTable<IReadOnlyList<string>, Bill> Bills = [];

    private static Bill Read(IReadOnlyList<string> costs)
    {
        var accounts = new List<(NpcStat? Stat, List<int> Amounts)>();
        foreach (string cost in costs)
        {
            NpcStat? stat = null;
            if (ExtraordinaryMechanicSupport.ParseAmount(cost, "Costs", allowSigned: false) is not { IsSuccess: true, Value: var (key, amount) }
                || key != EnergyCostMechanic.Key && !NpcStatAccessors.TryGet(key, CarrierCostMechanic.KeyPrefix, out stat)) return new Bill(null);
            int same = accounts.FindIndex(a => a.Stat == stat);
            if (same < 0) accounts.Add((stat, [amount]));
            else accounts[same].Amounts.Add(amount);
        }
        return new Bill([.. accounts.Select(a => new Account(a.Stat, [.. a.Amounts]))]);
    }

    /// <summary>A saúde que cobre <paramref name="uncovered"/> pontos que faltam.</summary>
    internal static int Covers(double perMissing, double uncovered) => (int)Math.Min(int.MaxValue, Math.Ceiling(Math.Round(uncovered * perMissing, 6)));

    /// <summary>O mesmo que <see cref="PriceOf"/> diz, só com o que a decisão pesa e sem montar nada (corre a cada decisão de quem porta): dá para pagar, o
    /// tamanho do risco e o esforço.</summary>
    internal static (bool Pays, double Danger, double Strain) Gauge(WorldState world, Npc npc, PowerDescriptor power)
    {
        if (power.Toll is not { } toll || world.CarrierOf(npc.Id) is not { } carrier) return (true, 0, 0);
        double strain = StrainOf(world, carrier, power), uncovered = 0;
        var passage = PassageOf(world, npc, power); // #1166: a travessia cobra também em cada etapa
        if (passage is not null || Bills.GetValue(power.Costs, Read).Accounts is not { } accounts)
        {
            var ctx = new TickContext(world, world.Rng, world.Scheduler);
            return ExtraordinaryInvocationEngine.CostRefusal(world, ctx, npc, power.Id, passage is null ? power.Costs : [.. power.Costs, .. passage.Prepare.Costs]) is null
                ? (true, PriceOfUse(world, ctx, npc, power)!.Danger, strain) : (false, 0, strain);
        }
        long declared = 0;
        foreach (var account in accounts)
        {
            long asked = 0, has;
            foreach (int amount in account.Amounts) asked += account.Stat is null ? PowerMastery.Cost(world, carrier, power.Id, Raised(toll, strain, amount)) : Raised(toll, strain, amount);
            if (account.Stat is { } stat) has = stat.Read(npc, world.CurrentDate.TotalHours);
            else if (PowerEnergy.DescriptorOf(world, carrier) is not null) has = PowerEnergy.NowMilli(world, carrier) / 1000;
            else return (false, 0, strain);
            bool health = account.Stat == NpcStatAccessors.Health;
            if (health) declared = asked;
            if (asked <= has) continue;
            if (health || toll.HealthPerMissing <= 0) return (false, 0, strain);
            uncovered += asked - has;
        }
        int missing = Covers(toll.HealthPerMissing, uncovered);
        return (true, Assess(npc, toll, strain, (int)declared, missing, missing > 0, can: null).Danger, strain);
    }

    // --- o que ele aceita arriscar ---

    /// <summary>O corpo porta algum poder que cobra do corpo?</summary>
    internal static bool Weighs(WorldState world, Npc npc) => world.CarrierOf(npc.Id) is { } carrier && PowerEffects.Tolled(world, carrier);

    /// <summary>Quanto o uso vale pelo que arrisca (0 a 1; 0 = não usa). Por alguém, aceita arriscar o quanto se importa com ele; por si, o quanto já está
    /// ferido; o medroso, metade disso. Poder que não cobra do corpo vale sempre 1.</summary>
    internal static double Accepts(WorldState world, TickContext ctx, Npc npc, PowerDescriptor power, IReadOnlyList<string> costs, Npc? loved)
    {
        if (PriceOf(world, ctx, npc, power, costs) is not { } price) return 1;
        double stake = loved is null ? 1 - npc.Health / 100.0 : PossessionWill.CareFor(world, npc, loved) / 100.0;
        return price.Danger <= Math.Max(LeastRisk, stake) * (1 - npc.Personality.RiskAversion / 200.0) ? 1 - 0.9 * price.Danger : 0;
    }

    /// <summary>O risco que qualquer um aceita numa briga, mesmo ileso.</summary>
    private const double LeastRisk = 0.1;

    /// <summary>A oportunidade do dia a dia com o preço de agora: o risco para o corpo, maior para quem é medroso, e o custo com o cansaço.</summary>
    internal static PowerOpportunity Weighed(Npc npc, PowerDescriptor power, string token, double danger, double strain) => new(power.Id, token, null,
        PowerOpportunity.EstimateCost(power) * (decimal)(1 + power.Toll!.CostPercentPerStrain * strain / 100),
        PowerOpportunity.EstimateRisk(power) + danger * (0.5 + npc.Personality.RiskAversion / 100.0), power.Reliability);

    // --- o que fica no corpo ---

    internal static void Harm(Npc npc, string kind, long milli, double careDays)
    {
        long heal = careDays > 0 ? Math.Max(1, (long)Math.Round(milli / careDays)) : 0;
        var had = npc.Harms ?? [];
        int same = 0;
        while (same < had.Count && (had[same].Kind != kind || had[same].HealMilli != heal)) same++;
        var harms = new BodyHarm[Math.Max(had.Count, same + 1)]; // sem lista nem lambda: o desgaste passa aqui todo dia
        for (int i = 0; i < had.Count; i++) harms[i] = had[i];
        harms[same] = new BodyHarm(kind, Math.Min(100_000, milli + (same < had.Count ? had[same].LostMilli : 0))) { HealMilli = heal };
        npc.SetHarms(harms);
    }

    /// <summary>Uma vez por dia: portar o poder que desgasta tira saúde máxima, até a morte. O dano que sara melhora no <see cref="PhysiologySystem"/>, que roda
    /// também onde não há poderes.</summary>
    internal static void Daily(WorldState world, TickContext ctx)
    {
        if (world.Extraordinary.Descriptors.Any(d => d.Toll is { WearPerDay: > 0 }))
            foreach (var (carrier, npc) in world.LivingCarriers())
                if (npc.IsAlive) Wear(world, ctx, npc, carrier);
    }

    private static void Wear(WorldState world, TickContext ctx, Npc npc, ExtraordinaryCarrierState carrier)
    {
        double wear = 0;
        for (int i = 0; i < carrier.PowerIds.Count; i++) wear += PowerEffects.Find(world, carrier.PowerIds[i])?.Toll?.WearPerDay ?? 0;
        if (wear <= 0) return;
        Harm(npc, BodyHarm.Health, (long)Math.Round(wear * 1000), careDays: 0);
        if (npc.HealthCeiling() <= AliveNpcIndex.EndangeredHealth) NpcDeath.Apply(world, ctx, npc, WorldEventKind.Death, WearCause);
    }
}
