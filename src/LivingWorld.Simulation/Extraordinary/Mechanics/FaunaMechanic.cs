using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Fauna;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Mechanics;

/// <summary>
/// <c>fauna.dominate:&lt;raio|animal-id&gt;</c> segue o portador enquanto manifestado;
/// <c>fauna.infect-vector:&lt;doença&gt;</c> marca animais no raio de contato.
/// </summary>
public sealed class FaunaMechanic : ExtraordinaryMechanic
{
    public const string DominatePrefix = "fauna.dominate:";
    public const string InfectPrefix = "fauna.infect-vector:";
    public const int ContactRadius = 1;

    public override string Prefix => "fauna.";
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Effect;

    /// <summary>Parser único de <c>fauna.dominate:&lt;raio|animal-N&gt;</c>.</summary>
    public static readonly ExtraordinaryPrimitive<(int? Radius, AnimalId? Animal)> Dominate = new(
        DominatePrefix, "fauna.dominate:<raio|animal-N>", false, "area",
        static token => ParseDominate(token, out int? radius, out AnimalId? animal)
            ? Result<(int?, AnimalId?)>.Ok((radius, animal))
            : Result<(int?, AnimalId?)>.Fail("Effects: fauna.dominate exige raio >= 0 ou id 'animal-N'"));

    /// <summary>Parser único de <c>fauna.infect-vector:&lt;doença&gt;</c>.</summary>
    public static readonly ExtraordinaryPrimitive<string> Infect = new(
        InfectPrefix, "fauna.infect-vector:<doença>", false, "area",
        static token => ParseInfect(token, out string disease)
            ? Result<string>.Ok(disease)
            : Result<string>.Fail("Effects: fauna.infect-vector exige uma doença"));

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Dominate, Infect];

    public override Result<PreparedMutation?> PrepareEffect(
        ExtraordinaryMechanicContext ctx, string declaration)
    {
        if (declaration.StartsWith(DominatePrefix, StringComparison.Ordinal))
        {
            var dominate = Dominate.Parse(declaration);
            return dominate.IsSuccess
                ? Result<PreparedMutation?>.Ok(null)
                : Result<PreparedMutation?>.Fail(dominate.Error!);
        }

        if (!declaration.StartsWith(InfectPrefix, StringComparison.Ordinal))
            return Result<PreparedMutation?>.Fail($"Effects: alvo não suportado '{declaration}'");

        var infect = Infect.Parse(declaration);
        return infect.IsSuccess
            ? Result<PreparedMutation?>.Ok(null)
            : Result<PreparedMutation?>.Fail(infect.Error!);
    }

    internal static bool TryParseInfect(string declaration, out string disease) =>
        Infect.TryParse(declaration, out disease);

    private static bool ParseInfect(string declaration, out string disease)
    {
        disease = "";
        if (!declaration.StartsWith(InfectPrefix, StringComparison.Ordinal)) return false;
        disease = declaration[InfectPrefix.Length..];
        return !string.IsNullOrWhiteSpace(disease);
    }

    internal static bool TryParseDominate(string declaration, out int? radius, out AnimalId? animalId)
    {
        bool ok = Dominate.TryParse(declaration, out var parsed);
        (radius, animalId) = parsed;
        return ok;
    }

    private static bool ParseDominate(string declaration, out int? radius, out AnimalId? animalId)
    {
        radius = null;
        animalId = null;
        if (!declaration.StartsWith(DominatePrefix, StringComparison.Ordinal)) return false;
        string argument = declaration[DominatePrefix.Length..];
        const string idPrefix = "animal-";
        if (argument.StartsWith(idPrefix, StringComparison.Ordinal)
            && long.TryParse(argument[idPrefix.Length..], out long id)
            && argument[idPrefix.Length..].Equals(id.ToString(), StringComparison.Ordinal))
        {
            animalId = new AnimalId(id);
            return true;
        }

        if (int.TryParse(argument, out int parsedRadius) && parsedRadius >= 0
            && argument.Equals(parsedRadius.ToString(), StringComparison.Ordinal))
        {
            radius = parsedRadius;
            return true;
        }

        return false;
    }

    internal static int Chebyshev(CellCoord a, CellCoord b) =>
        Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
}

/// <summary>Move animais dominados um passo em direção ao portador a cada tick horário.</summary>
[LivingCapability("EXTRAORDINARY")]
public sealed class FaunaDominateSystem : ISimulationSystem
{
    public const string SystemName = "ExtraordinaryFauna";
    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Hourly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (!world.Extraordinary.Enabled || world.LivingCarriers().Count == 0 || !AnyFaunaPower(world.Extraordinary.Descriptors)) return;

        foreach (var (carrierState, carrier) in world.LivingCarriers()) // AD-156: só vivos, ordem de id
        {
            if (carrierState is not { IsManifested: true }) continue;
            if (!carrier.IsAlive) continue;

            if (!HoldsFaunaPower(world, carrierState)) continue;
            foreach (var descriptor in PowersOf(world, carrierState))
            {
                if (!ExtraordinaryManifestationCondition.IsMet(descriptor.ManifestationCondition, world, carrier))
                    continue;
                foreach (var effect in descriptor.Effects)
                {
                    ApplyDominate(world, carrier, effect);
                    ApplyInfect(world, carrier, effect);
                }
            }
        }
    }

    /// <summary>Algum poder deste mundo mexe com animais? Sem nenhum, a hora não monta consulta por portador (#765).</summary>
    private static bool AnyFaunaPower(IReadOnlyList<PowerDescriptor> descriptors)
    {
        for (int i = 0; i < descriptors.Count; i++)
            if (TouchesFauna(descriptors[i])) return true;
        return false;
    }

    private static bool HoldsFaunaPower(WorldState world, ExtraordinaryCarrierState carrier)
    {
        for (int i = 0; i < carrier.PowerIds.Count; i++)
            if (PowerEffects.Find(world, carrier.PowerIds[i]) is { } descriptor && TouchesFauna(descriptor)) return true;
        return false;
    }

    private static bool TouchesFauna(PowerDescriptor descriptor)
    {
        for (int i = 0; i < descriptor.Effects.Count; i++)
            if (descriptor.Effects[i].StartsWith("fauna.", StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>À parte de <see cref="Tick"/>: a captura do portador pelo lambda alocaria também para quem não tem poder de fauna.</summary>
    private static IEnumerable<PowerDescriptor> PowersOf(WorldState world, ExtraordinaryCarrierState carrier) =>
        world.Extraordinary.Descriptors
            .Where(item => carrier.PowerIds.Contains(item.Id, StringComparer.Ordinal))
            .OrderBy(item => item.Id, StringComparer.Ordinal);

    private static void ApplyDominate(WorldState world, Npc carrier, string effect)
    {
        if (!FaunaMechanic.TryParseDominate(effect, out int? radius, out AnimalId? animalId)) return;

        foreach (var animal in world.Fauna.Where(item => item.IsAlive).OrderBy(item => item.Id.Value).ToList())
        {
            bool targeted = animalId is { } id
                ? animal.Id == id
                : FaunaMechanic.Chebyshev(animal.Position, carrier.CurrentLocation) <= radius!.Value;
            if (!targeted) continue;

            var next = StepToward(animal.Position, carrier.CurrentLocation);
            if (next == animal.Position || !world.Map.TryGetCell(next, out _)) continue;
            world.ReplaceAnimal(animal with { Position = next });
        }
    }

    private static void ApplyInfect(WorldState world, Npc carrier, string effect)
    {
        if (!FaunaMechanic.TryParseInfect(effect, out string disease)) return;

        foreach (var animal in world.Fauna.Where(item => item.IsAlive).OrderBy(item => item.Id.Value).ToList())
        {
            if (FaunaMechanic.Chebyshev(animal.Position, carrier.CurrentLocation) > FaunaMechanic.ContactRadius)
                continue;
            world.ReplaceAnimal(animal with { VectorDisease = disease });
        }
    }

    private static CellCoord StepToward(CellCoord from, CellCoord to)
    {
        if (from == to) return from;
        return new CellCoord(from.X + Math.Sign(to.X - from.X), from.Y + Math.Sign(to.Y - from.Y));
    }
}
