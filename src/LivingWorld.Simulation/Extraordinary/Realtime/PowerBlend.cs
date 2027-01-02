using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#1440: que efeitos saem juntos num uso só. O uso mira uma pessoa <b>ou</b> um lugar, o corpo faz um movimento por vez e o seletor de área vale para tudo o que
/// é de cada alvo. Quem monta um poder pergunta aqui antes de oferecer a soma.</summary>
public static class PowerBlend
{
    /// <summary>Por que <paramref name="more"/> não se soma a <paramref name="has"/>, em palavras de quem joga; nulo = os dois saem no mesmo uso.</summary>
    public static string? Refusal(IReadOnlyList<string> has, IReadOnlyList<string> more)
    {
        if (has.Any(Launches) && more.Any(Launches)) return "O corpo só faz um movimento por vez, e este poder já tem o dele.";
        if (has.Any(ToPlace) && more.Any(ToPerson)) return "Este precisa de uma pessoa como alvo, e o poder já mira um lugar.";
        if (has.Any(ToPerson) && more.Any(ToPlace)) return "Este precisa de um lugar como alvo, e o poder já mira uma pessoa.";
        if (has.Any(Lifts) && more.Any(Acts) || has.Any(Acts) && more.Any(Lifts))
            return "No ar, usar o poder de novo só muda a altura, e o outro efeito não sairia. Faça dois poderes.";
        if (has.Any(Grabs) && more.Any(Grabs)) return "Este poder já prende.";
        if (has.Any(Senses) && more.Any(Senses)) return "Este poder já sente o perigo: mexa na distância dele.";
        bool around = AreaTargetResolver.HasSelector(has), widens = AreaTargetResolver.HasSelector(more);
        if (around && widens) return "Este poder já vale para todos em volta.";
        if (around && more.Any(OnEach)) return "Este é para uma pessoa só, e o poder já vale para todos em volta.";
        if (widens && has.Any(OnEach)) return "Este vale para todos em volta, e o poder já é para uma pessoa só.";
        return null;
    }

    private static bool Launches(string token) => ExtraordinaryMechanicRegistry.Default.Resolve(token) is AscendMechanic or LeapMechanic or GlideMechanic or TetherMechanic or ClimbMechanic;

    private static bool ToPlace(string token) => ExtraordinaryMechanicRegistry.Default.Resolve(token) is LeapMechanic or GlideMechanic or TetherMechanic;

    /// <summary>Voar e escalar: enquanto duram, o uso do mesmo poder só muda a altura (<see cref="PowerCommands.Holds"/>).</summary>
    private static bool Lifts(string token) => ExtraordinaryMechanicRegistry.Default.Resolve(token) is AscendMechanic or ClimbMechanic;

    /// <summary>Acontece a cada uso, e não enquanto o poder dura.</summary>
    private static bool Acts(string token) => !Launches(token) && (ExtraordinaryMechanicRegistry.Default.Resolve(token) is { OncePerUse: true } || OnEach(token));

    private static bool ToPerson(string token) => Grabs(token) || PowerCombat.Touches(token) || ExtraordinaryMechanicRegistry.Default.Resolve(token) is SpellMechanic { OnPerson: true };

    private static bool Grabs(string token) => ExtraordinaryMechanicRegistry.Default.Resolve(token) is GrabMechanic;

    private static bool Senses(string token) => ExtraordinaryMechanicRegistry.Default.Resolve(token) is DangerSenseMechanic;

    /// <summary>Repete em cada pessoa que o uso alcança.</summary>
    private static bool OnEach(string token) =>
        !AreaTargetResolver.IsSelector(token) && ExtraordinaryMechanicRegistry.Default.Resolve(token) is { OncePerUse: false } mechanic
        && mechanic.Primitives.Any(p => p.Matches(token) && p.Listing.Any(l => l.Target == "target"));
}
