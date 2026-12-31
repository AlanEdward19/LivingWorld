using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: os poderes e os efeitos que valem agora para o portador: os dele, os que a forma ativa dá e os da própria
/// forma. Todo leitor de efeito passivo (atributo, gravidade, resistência) lê daqui, então trocar de forma muda todos juntos.
/// O que sai do dado é montado uma vez por lista de poderes e forma: ler não aloca.</summary>
public static class PowerEffects
{
    /// <summary>O que vale para uma lista de poderes com uma forma, neste catálogo. Derivado do dado, fora do estado.</summary>
    private sealed record Sheet(IReadOnlyList<PowerDescriptor> Catalog, PowerFormDescriptor? Form, PowerDescriptor[] Powers, string[] Effects, string[] Weaknesses)
    {
        /// <summary>#1155: o que resta dos efeitos, pelo corte de cada poder: montado uma vez por combinação.</summary>
        public ConcurrentDictionary<string, string[]> Left { get; } = new(StringComparer.Ordinal);

        /// <summary>#1224: o último resultado de quem tem um poder só, que não varia: quase sempre o corte é o mesmo da leitura anterior.</summary>
        public LeftAt? Last { get; set; }

        /// <summary>#1158: algum cobra do corpo.</summary>
        public bool Tolled { get; } = Powers.Any(power => power.Toll is not null);

        /// <summary>Os poderes com que se voa.</summary>
        public PowerDescriptor[] Flying { get; } = [.. Powers.Where(power => power.Effects.Any(e => MovementEffectMechanic.Flight.TryParse(e, out _)
            || GravityMechanic.TryParseSelf(e, out double weight) && weight == GravityMechanic.FlightThreshold))];

        /// <summary>A reserva do corpo: a do poder de maior <see cref="PowerEnergyDescriptor.Max"/>; no empate, o primeiro.</summary>
        public PowerEnergyDescriptor? Energy { get; } = Powers.Select(power => power.Energy).Where(energy => energy is not null).MaxBy(energy => energy!.Max);

        /// <summary>#1361: o fôlego da corrida: o maior dos poderes.</summary>
        public PowerBreathDescriptor? Breath { get; } = Powers.Select(power => power.Breath).Where(breath => breath is not null).MaxBy(breath => breath!.Max);

        /// <summary>#1156: algum destes poderes muda com a estrela daqui ou com a reserva abaixo de <see cref="WeakBelow"/>; e a luz de alguma estrela adoece.</summary>
        public bool Varies { get; } = Powers.Any(PowerSun.Varies);
        public bool Starred { get; } = Powers.Any(PowerSun.VariesByStar);
        public double WeakBelow { get; } = Powers.Max(power => power.Energy?.WeakBelow) ?? 0;
        public bool Sickens { get; } = Powers.Any(power => power.Energy?.Sun?.Stars.Any(star => star.Sickens is not null) == true);
    }

    private static readonly ConditionalWeakTable<IReadOnlyList<string>, Sheet> Sheets = [];

    public static PowerDescriptor? Find(WorldState world, string powerId)
    {
        var all = world.Extraordinary.Descriptors;
        for (int i = 0; i < all.Count; i++)
            if (string.Equals(all[i].Id, powerId, StringComparison.Ordinal)) return all[i];
        return null;
    }

    private static bool Lists(IReadOnlyList<string>? ids, string id)
    {
        for (int i = 0; ids is not null && i < ids.Count; i++)
            if (string.Equals(ids[i], id, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>A forma ativa, ou nulo.</summary>
    public static PowerFormDescriptor? ActiveForm(WorldState world, ExtraordinaryCarrierState carrier)
    {
        if (carrier.Runtime?.FormId is not { } id) return null;
        for (int i = 0; i < carrier.PowerIds.Count; i++)
            if (Find(world, carrier.PowerIds[i]) is { Forms: { } forms })
                for (int f = 0; f < forms.Count; f++)
                    if (string.Equals(forms[f].Id, id, StringComparison.Ordinal)) return forms[f];
        return null;
    }

    /// <summary>O portador tem o poder agora: é dele ou a forma ativa o dá.</summary>
    public static bool Has(WorldState world, ExtraordinaryCarrierState carrier, string powerId) =>
        Lists(carrier.PowerIds, powerId) || Lists(ActiveForm(world, carrier)?.Powers, powerId);

    private static Sheet SheetOf(WorldState world, ExtraordinaryCarrierState carrier)
    {
        var form = ActiveForm(world, carrier);
        var catalog = world.Extraordinary.Descriptors;
        if (Sheets.TryGetValue(carrier.PowerIds, out var had) && ReferenceEquals(had.Catalog, catalog) && ReferenceEquals(had.Form, form)) return had;
        return Build(catalog, carrier.PowerIds, form); // à parte: a captura dos lambdas alocaria também na leitura
    }

    /// <summary>#1361: num corpo, a corrida mais rápida nunca custa menos que uma mais lenta ou igual: vale o maior gasto. É assim também no mundo salvo cujo dado ainda traz a forma
    /// que corria o mesmo por menos.</summary>
    private static string[] Rising(string[] effects)
    {
        for (int i = 0; i < effects.Length; i++)
        {
            if (!Mechanics.SprintMechanic.Sprint.TryParse(effects[i], out var sprint)) continue;
            double most = sprint.EnergyPerSecond;
            foreach (string other in effects)
                if (Mechanics.SprintMechanic.Sprint.TryParse(other, out var slower) && slower.Mps <= sprint.Mps) most = Math.Max(most, slower.EnergyPerSecond);
            if (most > sprint.EnergyPerSecond) effects[i] = FormattableString.Invariant($"{Mechanics.SprintMechanic.Key}:{sprint.Mps}:{most}");
        }
        return effects;
    }

    private static Sheet Build(IReadOnlyList<PowerDescriptor> catalog, IReadOnlyList<string> ids, PowerFormDescriptor? form)
    {
        var powers = catalog.Where(d => Lists(ids, d.Id) || Lists(form?.Powers, d.Id)).OrderBy(d => d.Id, StringComparer.Ordinal).ToArray();
        var sheet = new Sheet(catalog, form, powers, Rising([.. powers.SelectMany(p => p.Effects), .. form?.Effects ?? []]),
            powers.SelectMany(p => p.IntrinsicVulnerabilities)
                .Select(v => ExtraordinaryMechanicSupport.TryParseVulnerability(v, out string type, out _) ? type : v)
                .Distinct(StringComparer.Ordinal).ToArray());
        Sheets.AddOrUpdate(ids, sheet);
        return sheet;
    }

    /// <summary>Os descritores que valem agora, em ordem de id.</summary>
    public static PowerDescriptor[] Powers(WorldState world, ExtraordinaryCarrierState carrier) => SheetOf(world, carrier).Powers;

    /// <summary>A reserva do corpo e a forma ativa, que a estica.</summary>
    internal static (PowerEnergyDescriptor? Energy, PowerFormDescriptor? Form) Held(WorldState world, ExtraordinaryCarrierState carrier) =>
        SheetOf(world, carrier) is var sheet ? (sheet.Energy, sheet.Form) : default;

    internal static PowerBreathDescriptor? BreathOf(WorldState world, ExtraordinaryCarrierState carrier) => SheetOf(world, carrier).Breath;

    /// <summary>Os tokens de efeito que valem agora: os dos poderes, em ordem de id, e por último os da forma ativa. O que enfraquece o portador
    /// cala tudo que age sozinho.</summary>
    public static string[] Of(WorldState world, ExtraordinaryCarrierState carrier) =>
        carrier.Runtime?.WeakenedBy is not null ? [] : SheetOf(world, carrier) is var sheet && !sheet.Varies && carrier.Runtime?.Weakened is null ? sheet.Effects
            : Dampened(world, carrier, sheet);

    /// <summary>Os mesmos tokens de <see cref="Of"/> como o dado os declara, sem o que uma fraqueza corta.</summary>
    internal static string[] Declared(WorldState world, ExtraordinaryCarrierState carrier) => SheetOf(world, carrier).Effects;

    /// <summary>A luz de alguma estrela adoece este corpo?</summary>
    internal static bool FeelsStars(WorldState world, ExtraordinaryCarrierState carrier) => SheetOf(world, carrier).Sickens;

    /// <summary>#1224: nenhum poder deste mundo adoece sob estrela nenhuma. Guardado para o último catálogo que esta linha de execução leu.</summary>
    internal static bool NoStars(WorldState world)
    {
        var catalog = world.Extraordinary.Descriptors;
        if (!ReferenceEquals(_starsOf, catalog))
            (_starsOf, _noStars) = (catalog, !catalog.Any(power => power.Energy?.Sun?.Stars.Any(star => star.Sickens is not null) == true));
        return _noStars;
    }

    [ThreadStatic] private static IReadOnlyList<PowerDescriptor>? _starsOf;
    private sealed record LeftAt(int Cut, string[] Effects);

    [ThreadStatic] private static bool _noStars;

    /// <summary>O que fica dos efeitos com uma fraqueza com regra (#1155), sob a estrela daqui e com a reserva de agora (#1156).</summary>
    private static string[] Dampened(WorldState world, ExtraordinaryCarrierState carrier, Sheet sheet)
    {
        double full = !sheet.Varies || sheet.Energy is null ? 100 : PowerEnergy.Percent(PowerEnergy.Reserve(world, carrier, sheet.Energy, sheet.Form));
        if (carrier.Runtime?.Weakened is null && !sheet.Starred && full >= sheet.WeakBelow) return sheet.Effects;
        if (sheet is { Varies: false, Powers.Length: 1 })
        {
            int cut = Both(world, carrier, sheet.Powers[0], 0);
            if (cut == 0) return sheet.Effects;
            if (sheet.Last is { } last && last.Cut == cut) return last.Effects;
        }

        int each = sheet.Varies ? 3 : 1, size = sheet.Powers.Length * each;
        Span<char> cuts = size <= 64 ? stackalloc char[size] : new char[size];
        for (int i = 0; i < sheet.Powers.Length; i++)
        {
            var power = sheet.Powers[i];
            var (own, gift) = PowerSun.Cuts(world, power, full);
            cuts[i * each] = (char)Both(world, carrier, power, own); // 0 a 1000
            if (!sheet.Varies) continue;
            cuts[i * each + 1] = (char)Both(world, carrier, power, gift);
            cuts[i * each + 2] = (char)(power.Energy?.Sun is { } sun ? PowerSun.BandAt(world, sun) + 1 : 0);
        }
        if (!cuts.ContainsAnyExcept('\0')) return sheet.Effects;
        if (!sheet.Left.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(cuts, out string[]? effects)) effects = sheet.Left[new string(cuts)] = Damp(world, carrier, sheet);
        if (size == 1) sheet.Last = new LeftAt(cuts[0], effects);
        return effects;
    }

    private static string[] Damp(WorldState world, ExtraordinaryCarrierState carrier, Sheet sheet)
    {
        var left = new List<string>(sheet.Effects.Length);
        foreach (var power in sheet.Powers)
        {
            left.AddRange(Effects(world, carrier, power, power.Effects));
            if (power.Energy?.Sun is { } sun && PowerSun.BandAt(world, sun) is >= 0 and var band) // #1156: o que o corpo só tem sob esta estrela
                left.AddRange(Left(world, carrier, sun.Stars[band].Effects, GiftCutPm(world, carrier, power)));
        }
        if (sheet.Form is { } form) left.AddRange(Effects(world, carrier, sheet.Powers.First(p => p.Forms?.Contains(form) == true), form.Effects));
        return [.. left];
    }

    /// <summary>Quanto dos efeitos do poder falta agora, pela fraqueza com regra, pela estrela e pela reserva (milésimos).</summary>
    private static int CutPm(WorldState world, ExtraordinaryCarrierState carrier, PowerDescriptor power) =>
        Both(world, carrier, power, power.Energy is null ? 0 : PowerSun.CutPm(world, carrier, power));

    private static int GiftCutPm(WorldState world, ExtraordinaryCarrierState carrier, PowerDescriptor power) =>
        Both(world, carrier, power, PowerSun.Cuts(world, power, PowerEnergy.Percent(PowerEnergy.Reserve(world, carrier))).Gift);

    private static int Both(WorldState world, ExtraordinaryCarrierState carrier, PowerDescriptor power, int sky)
    {
        int weak = carrier.Runtime is { Weakened: not null } ? PowerWeakness.CutPm(world, carrier, power.Id) : 0;
        return sky == 0 ? weak : 1000 - (1000 - weak) * (1000 - sky) / 1000;
    }

    /// <summary>O que uma fraqueza com regra, a estrela e a reserva deixam agora destes efeitos do poder: todos, menores ou nenhum.</summary>
    internal static IReadOnlyList<string> Effects(WorldState world, ExtraordinaryCarrierState carrier, PowerDescriptor power, IReadOnlyList<string> effects) =>
        Left(world, carrier, effects, CutPm(world, carrier, power));

    private static IReadOnlyList<string> Left(WorldState world, ExtraordinaryCarrierState carrier, IReadOnlyList<string> effects, int cutPm) => cutPm switch
    {
        0 => effects,
        >= 1000 => [],
        var cut => PowerDamping.Of(world, carrier, effects, 1 - cut / 1000.0),
    };

    /// <summary>#1158: algum poder de agora cobra do corpo?</summary>
    internal static bool Tolled(WorldState world, ExtraordinaryCarrierState carrier) => SheetOf(world, carrier).Tolled;

    /// <summary>Os poderes de agora com que ele voa.</summary>
    internal static PowerDescriptor[] Flying(WorldState world, ExtraordinaryCarrierState carrier) => SheetOf(world, carrier).Flying;

    /// <summary>Os tipos a que o portador é vulnerável agora.</summary>
    internal static string[] Weaknesses(WorldState world, ExtraordinaryCarrierState carrier) => SheetOf(world, carrier).Weaknesses;
}
