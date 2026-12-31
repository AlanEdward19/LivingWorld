using System.Globalization;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Multiverse.Incursions;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>De que universo é uma parte da pessoa, quanto dela é (0 a 1) e a data de lá quando ela saiu.</summary>
public sealed record SignaturePart(
    ulong Seed, double Share, long LeftAtMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] UniverseLineage? Lineage = null);

/// <summary>#1172: o que a permanência longe de casa já fez com o corpo <paramref name="Npc"/>. <paramref name="Level"/>: de 0 a 1; <paramref name="SinceMs"/>: desde quando está aqui;
/// <paramref name="DueMs"/>: a próxima conta (0 = nenhuma marcada); <paramref name="Known"/>: já sabe por que se sente assim; <paramref name="Hidden"/>: quanto do rastro está escondido hoje.</summary>
public sealed record PersonSignature(
    NpcId Npc, IReadOnlyList<SignaturePart> Parts, double Level, long SinceMs, long DueMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Known = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Hidden = 0);

/// <summary>O que vai com o viajante: de onde é, o quanto já sofreu e se sabe por quê.</summary>
public sealed record CapsuleSignature(
    IReadOnlyList<SignaturePart> Parts, double Level,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Known = false);

/// <summary>#1172: cada pessoa carrega a assinatura do próprio universo. Longe demais dele ela sofre, com o tempo e o quanto o lugar difere; em casa se cura. Uma conta por dia e só de quem tem algo a
/// contar: num mundo sem viajante nada roda. O objeto de poder tem a assinatura de quem o trouxe.</summary>
public static class Signatures
{
    internal const string DayEvent = "signature";
    private const long TraitSalt = 1172, DaySalt = 11720;
    private const int MaxParts = 4;

    internal static SignatureRules? RulesOf(WorldState world) => world.Multiverse?.Rules.Signature;

    private static long DayMs(WorldState world) => world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;

    private static SignaturePart Local(WorldState world, double share = 1) => new(world.Seed, share, world.CurrentDate.TotalMilliseconds, world.Multiverse!.Lineage);

    // --- o quanto difere ---

    /// <summary>O quanto <paramref name="npc"/> difere daqui, de 0 (é de casa) a 1.</summary>
    public static double DistanceOf(WorldState world, NpcId npc) =>
        RulesOf(world) is { } rules && world.Multiverse!.SignatureOf(npc) is { } mine ? DistanceOf(world, rules, mine.Parts) : 0;

    private static double DistanceOf(WorldState world, SignatureRules rules, IReadOnlyList<SignaturePart> parts)
    {
        double total = 0;
        foreach (var part in parts) total += part.Share * Between(world, rules, part);
        return Math.Clamp(total, 0, 1);
    }

    private static double Between(WorldState world, SignatureRules rules, SignaturePart part)
    {
        if (part.Seed == world.Seed) return 0;
        if (UniverseLineage.SharedUntilMs(part.Seed, part.Lineage, world.Seed, world.Multiverse!.Lineage) is not { } until) return rules.Foreign;
        double years = (Math.Max(world.CurrentDate.TotalMilliseconds, part.LeftAtMs) - (double)until) / (world.Calendar.HoursPerYear * (double)WorldMillis.PerHour);
        return Math.Min(rules.SisterMax, rules.SisterPerYear * Math.Max(0, years));
    }

    /// <summary>O ritmo de cada um, igual em qualquer mundo: zero = nunca sente nada.</summary>
    private static double TraitOf(SignatureRules rules, IReadOnlyList<SignaturePart> parts, NpcId person)
    {
        ulong state = new WorldRng(parts[0].Lineage?.OriginSeed ?? parts[0].Seed).Derive(TraitSalt).DeriveState(person.Value);
        if (WorldRng.NextDouble(ref state) < rules.ImmuneShare) return 0;
        return 1 - rules.Spread + 2 * rules.Spread * WorldRng.NextDouble(ref state);
    }

    // --- ir e vir ---

    /// <summary>O que vai com quem parte; aqui não fica nada.</summary>
    internal static CapsuleSignature? Pack(WorldState world, NpcId npc)
    {
        if (world.Multiverse?.SignatureOf(npc) is { } mine)
        {
            world.TouchMultiverse().Unsigned(npc);
            return new CapsuleSignature([.. mine.Parts.Select(p => p.Seed == world.Seed ? p with { LeftAtMs = world.CurrentDate.TotalMilliseconds } : p)], mine.Level, mine.Known);
        }
        return RulesOf(world) is null ? null : new CapsuleSignature([Local(world)], 0);
    }

    internal static void Arrive(WorldState world, TickContext ctx, Npc body, TravelerCapsule capsule)
    {
        if (RulesOf(world) is null) return;
        var brought = capsule.Signature ?? new CapsuleSignature([new SignaturePart(capsule.HomeSeed, 1, capsule.LeftAtMs, capsule.HomeLineage)], 0); // de um mundo salvo antes, ou de um que não a mede
        bool foreign = brought.Parts.Any(p => p.Seed != world.Seed);
        if (!foreign && brought.Level <= 0) return;
        Put(world, ctx, new PersonSignature(body.Id, brought.Parts, brought.Level, world.CurrentDate.TotalMilliseconds, 0, brought.Known));
    }

    /// <summary>Quem nasce de gente de fora tem um pouco de cada lugar; de dois daqui, nada se guarda.</summary>
    internal static void Born(WorldState world, TickContext ctx, Npc baby, Npc mother, Npc? father)
    {
        if (world.Multiverse is not { Signatures: not null, Rules.Signature: not null } state) return;
        var from = state.SignatureOf(mother.Id);
        var other = father is null ? null : state.SignatureOf(father.Id);
        if (from is null && other is null) return;
        var parts = new List<SignaturePart>();
        foreach (var part in (from?.Parts ?? [Local(world)]).Concat(father is null ? from?.Parts ?? [Local(world)] : other?.Parts ?? [Local(world)]))
        {
            int at = parts.FindIndex(p => p.Seed == part.Seed);
            if (at < 0) parts.Add(part with { Share = part.Share / 2 });
            else parts[at] = parts[at] with { Share = parts[at].Share + part.Share / 2 };
        }
        parts = [.. parts.OrderByDescending(p => p.Share).ThenBy(p => p.Seed)];
        if (parts.Count > MaxParts) // o resto, já muito diluído, conta com a maior
        {
            parts[0] = parts[0] with { Share = parts[0].Share + parts.Skip(MaxParts).Sum(p => p.Share) };
            parts.RemoveRange(MaxParts, parts.Count - MaxParts);
        }
        if (parts.All(p => p.Seed == world.Seed)) return;
        Put(world, ctx, new PersonSignature(baby.Id, parts, 0, world.CurrentDate.TotalMilliseconds, 0));
    }

    /// <summary>Na linha que se abre, quem era da mãe é de casa também na filha.</summary>
    internal static IReadOnlyList<PersonSignature>? Forked(IReadOnlyList<PersonSignature>? all, ulong mother, ulong child, UniverseLineage lineage) =>
        all?.Select(s => s with { Parts = [.. s.Parts.Select(p => p.Seed == mother ? p with { Seed = child, Lineage = lineage } : p)] }).ToList();

    private static void Put(WorldState world, TickContext ctx, PersonSignature signature)
    {
        long due = world.CurrentDate.TotalMilliseconds + DayMs(world);
        world.TouchMultiverse().Signed(signature with { DueMs = due });
        ctx.ScheduleEventAtMs(due, PassageSystem.SystemName, string.Create(CultureInfo.InvariantCulture, $"{DayEvent}|{signature.Npc.Value}|{due}"));
    }

    // --- o dia ---

    internal static void Day(WorldState world, TickContext ctx, NpcId id, long due)
    {
        if (world.Multiverse?.SignatureOf(id) is not { } mine || mine.DueMs != due) return; // partiu, ou há outra conta marcada
        if (RulesOf(world) is not { } rules || world.FindNpc(id) is not { } npc || !npc.IsAlive && !npc.IsAway)
        {
            world.TouchMultiverse().Unsigned(id);
            return;
        }
        if (npc.IsAway) // fora do mundo o corpo está parado
        {
            Put(world, ctx, mine with { SinceMs = mine.SinceMs + DayMs(world) });
            return;
        }
        long day = world.CurrentDate.TotalMilliseconds / DayMs(world);
        var shield = ShieldOf(world, ctx, rules, npc, day);
        double quiet = shield?.Effect ?? 0, distance = DistanceOf(world, rules, mine.Parts), before = mine.Level, level = before;
        if (distance <= 0) level = Math.Max(0, level - 1.0 / rules.HealDays);
        else if (before > 0 || world.CurrentDate.TotalMilliseconds - mine.SinceMs >= rules.StartDays * DayMs(world))
            level = Math.Min(1, level + distance * TraitOf(rules, mine.Parts, world.Multiverse!.LinkOf(id)?.Home ?? id) * (1 - quiet) / rules.FullDays);
        level = Math.Round(level, 9);
        bool known = mine.Known || Reads(world, rules, npc);
        if (distance <= 0 && level <= 0 && mine.Parts.All(p => p.Seed == world.Seed)) world.TouchMultiverse().Unsigned(id); // curado e em casa: não há o que guardar
        else Put(world, ctx, mine with { Level = level, Known = known, Hidden = shield?.Trace ?? 0 });

        Alterations.Lived(world, ctx, distance * (1 - (shield?.Trace ?? 0))); // #1173
        if (rules.FirstSign is { } first && before < first && level >= first)
            world.AddNpcMemory(id, MemoryCategory.Episodic, $"{npc.Name} começou a sentir que o corpo não se acerta com este lugar", 55, world.CurrentDate.TotalHours, [],
                PlayerGround.PoseOf(world, npc), LlmRules.Default.CanonicalMemoryImportanceThreshold);
        if (level > 0 && distance > 0 && quiet < 1) Suffer(world, ctx, rules, npc, mine, level * (1 - quiet), level, day);
    }

    private static void Suffer(WorldState world, TickContext ctx, SignatureRules rules, Npc npc, PersonSignature mine, double strength, double level, long day)
    {
        ulong dice = new WorldRng(world.Seed).Derive(DaySalt).Derive(npc.Id.Value).DeriveState(day);
        foreach (var effect in rules.Effects)
        {
            double chance = WorldRng.NextDouble(ref dice), amount = effect.Amount * strength;
            if (level < effect.From || amount <= 0) continue;
            int whole = (int)amount + (chance < amount - (int)amount ? 1 : 0); // a fração vira chance, e a média é a do dado
            switch (effect.Kind)
            {
                case SignatureEffectKind.Health when npc.Health > rules.HealthFloor && whole > 0:
                    NpcStatAccessors.Health.SubtractRaw(npc, Math.Min(whole, npc.Health - rules.HealthFloor), ctx.CurrentTick);
                    PowerForms.CheckLoss(world, ctx, npc);
                    break;
                case SignatureEffectKind.Sleep when whole > 0:
                    npc.SetSleep(Math.Max(0, npc.SleepAt(ctx.CurrentTick) - whole), ctx.CurrentTick);
                    break;
                case SignatureEffectKind.Lapse when chance < amount:
                    Fainting.Overcome(world, ctx, npc);
                    break;
                case SignatureEffectKind.Objects when whole > 0:
                    WearObjects(world, ctx, npc, mine.SinceMs / WorldMillis.PerHour, whole);
                    break;
                case SignatureEffectKind.Strain when IncursionActs.RulesOf(world)?.Causes.FirstOrDefault(c => c.Kind == IncursionCauseKind.Wear) is { } cause:
                    IncursionActs.Record(world, IncursionDeedKind.Wear, amount, cause.Id, npc: npc.Id);
                    break;
            }
        }
    }

    /// <summary>O que ele trouxe de fora falha; o que achou aqui é daqui.</summary>
    private static void WearObjects(WorldState world, TickContext ctx, Npc npc, long arrivedTick, int hours)
    {
        if (world.Invention is not { } ledger) return;
        foreach (var held in world.PowerOrigins?.Artifacts ?? [])
        {
            if (held.BearerId != npc.Id.Value || held.SinceTick > arrivedTick) continue;
            int i = ledger.Items.FindIndex(x => x.Id == held.ItemId);
            if (i < 0) continue;
            ledger.Items[i] = ledger.Items[i] with { ExpiresTick = Math.Max(ctx.CurrentTick, ledger.Items[i].ExpiresTick - hours) };
            ledger.Touch();
        }
    }

    // --- o que esconde e quem lê ---

    private static bool Holds(WorldState world, Npc npc, string? power, int? resource) =>
        power is not null ? world.Extraordinary.Enabled && world.CarrierOf(npc.Id) is { IsManifested: true } carrier && PowerEffects.Has(world, carrier, power)
            : Hands.Of(world, npc) is { Quantity: > 0 } held && held.ResourceId == resource
              || world.Invention is { Carried.Count: > 0 } ledger && ledger.CarriedQuantity(npc.Id.Value, resource!.Value) > 0;

    /// <summary>O que o protege hoje, já pago por quem o tem: o que mais acalma. Primeiro o dele, depois o de quem está perto.</summary>
    private static SignatureSuppressor? ShieldOf(WorldState world, TickContext ctx, SignatureRules rules, Npc npc, long day)
    {
        foreach (var one in rules.Suppressors.OrderByDescending(s => s.Effect).ThenByDescending(s => s.Trace))
        {
            var bearer = Holds(world, npc, one.Power, one.Resource) ? npc : one.RadiusM <= 0 ? null
                : PowerWitness.Around(world, PlayerGround.PoseOf(world, npc), (int)Math.Ceiling(one.RadiusM / world.Players.CellM)).Where(n => n.Id != npc.Id && n.IsAlive).DistinctBy(n => n.Id)
                    .OrderBy(n => n.Id.Value).FirstOrDefault(n => Holds(world, n, one.Power, one.Resource) && PlayerCombat.MetersBetween(world, npc, n) <= one.RadiusM);
            if (bearer is null) continue;
            if (one.Costs.Count > 0 && !ExtraordinaryInvocationEngine.PayCosts(world, ctx, bearer, one.Power!, one.Costs, use: false).IsSuccess) continue;
            if (one.UnitDays > 0 && day % one.UnitDays == 0) SpendUnit(world, bearer, one.Resource!.Value);
            return one;
        }
        return null;
    }

    private static void SpendUnit(WorldState world, Npc bearer, int resource)
    {
        if (Hands.Of(world, bearer) is { Quantity: > 0 } held && held.ResourceId == resource)
        {
            byte owner = Hands.OwnerOf(world, bearer);
            Hands.Take(world, bearer);
            if (held.Quantity > 1) Hands.PickUp(world, bearer, new ResourceType(resource), held.Quantity - 1, held.Quantity, owner);
            if (owner == Hands.Work) return; // já saiu da conta ao ser pego
        }
        else world.Invention!.Carry(bearer.Id.Value, resource, -1);
        world.RecordResourceConsumed(new ResourceType(resource), 1);
    }

    private static bool Reads(WorldState world, SignatureRules rules, Npc npc)
    {
        foreach (string power in rules.Readers.Powers) if (Holds(world, npc, power, null)) return true;
        foreach (int resource in rules.Readers.Resources) if (Holds(world, npc, null, resource)) return true;
        if (!rules.Readers.Crossers || !world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { IsManifested: true } carrier) return false;
        foreach (string id in carrier.PowerIds)
            if (PowerEffects.Find(world, id) is { } power && power.Effects.Any(e => MultiverseMechanic.Jump.Accepts(e) || MultiverseMechanic.Cross.Accepts(e))) return true;
        return false;
    }

    /// <summary>Quanto <paramref name="reader"/> lê de estranho em <paramref name="other"/>, de 0 a 1; zero = nada, ou não sabe ler.</summary>
    public static double Read(WorldState world, Npc reader, NpcId other) =>
        RulesOf(world) is { } rules && world.Multiverse!.SignatureOf(other) is { } theirs && Reads(world, rules, reader) ? DistanceOf(world, rules, theirs.Parts) * (1 - theirs.Hidden) : 0;

    /// <summary>Dois conversaram: quem sabe ler vê de onde o outro não é, e lhe diz.</summary>
    internal static void Talked(WorldState world, Npc one, Npc other)
    {
        if (world.Multiverse?.Signatures is null) return;
        Tell(world, one, other);
        Tell(world, other, one);
    }

    private static void Tell(WorldState world, Npc reader, Npc other)
    {
        if (world.Multiverse!.SignatureOf(other.Id) is not { Known: false } theirs || Read(world, reader, other.Id) <= 0) return;
        world.TouchMultiverse().Signed(theirs with { Known = true });
        world.AddNpcMemory(reader.Id, MemoryCategory.Episodic, $"{reader.Name} percebeu que {other.Name} não é deste universo", 70, world.CurrentDate.TotalHours, [other.Id],
            PlayerGround.PoseOf(world, reader), LlmRules.Default.CanonicalMemoryImportanceThreshold);
        world.AddNpcMemory(other.Id, MemoryCategory.Episodic, $"{reader.Name} disse a {other.Name} que o mal-estar vem de estar longe do próprio universo", 70, world.CurrentDate.TotalHours, [reader.Id],
            PlayerGround.PoseOf(world, other), LlmRules.Default.CanonicalMemoryImportanceThreshold);
    }
}
