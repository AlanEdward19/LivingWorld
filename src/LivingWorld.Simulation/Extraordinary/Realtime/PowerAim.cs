using LivingWorld.Domain.Extraordinary;
using LivingWorld.Simulation.Extraordinary.Mechanics;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: em que o poder mira, para quem joga saber antes de usar. <paramref name="Kind"/> é <c>npc</c>, <c>cell</c> ou <c>any</c> (um ou outro);
/// nulo se não mira. <paramref name="RangeM"/> é até onde a mira vale (m), o mesmo número com que o uso é recusado; nulo se o poder não declara alcance.
/// <paramref name="Required"/>: sem mira o uso é recusado, ou o dano cairia em quem usa.
/// <paramref name="RadiusM"/> é o raio da explosão, o mesmo que fere; nulo se não explode.</summary>
public readonly record struct PowerAim(string? Kind, double? RangeM, bool Required, double? RadiusM = null)
{
    public const string Npc = "npc", Cell = "cell", Any = "any";

    private const double GlideAimM = 60; // #1504: o telhado mais alto de onde a mira do planeio já se desenha

    public static PowerAim Of(PowerDescriptor power, double strikeReachM)
    {
        string? kind = null;
        double? range = null;
        double? radius = null;
        bool required = false;
        void Add(string aims, double reach, bool needed)
        {
            kind = kind is null || kind == Any ? aims : aims == Any ? kind : aims; // o mais exigente dos efeitos: todos têm de sair
            range = Math.Min(range ?? double.MaxValue, reach);
            required |= needed;
        }

        foreach (string effect in power.Effects)
            if (PowerShots.TryRead(effect, out var shot))
            {
                Add(Any, shot.RangeM, shot.Kind != PowerShotKind.Burst); // a explosão sem mira sai de quem usa
                if (shot.Kind == PowerShotKind.Burst) radius = Math.Max(radius ?? 0, shot.RadiusM);
            }
            else if (GrabMechanic.Grab.TryParse(effect, out var grab)) Add(Npc, grab.RangeM, true);
            else if (LeapMechanic.Leap.TryParse(effect, out var leap)) Add(Cell, leap.RangeM, true);
            else if (GlideMechanic.Glide.TryParse(effect, out var glide)) Add(Cell, glide.Ratio * GlideAimM, true); // quem decide o alcance é a altura da hora
            else if (TetherMechanic.Tether.TryParse(effect, out var tether)) Add(Cell, 2 * tether.RangeM, true); // o fio alcança dos dois lados do prédio
        if (!AreaTargetResolver.HasSelector(power.Effects) && power.Effects.Any(PowerCombat.Touches)) Add(Npc, strikeReachM, true); // de perto: o alcance do braço
        return new PowerAim(kind, range, required, radius);
    }
}
