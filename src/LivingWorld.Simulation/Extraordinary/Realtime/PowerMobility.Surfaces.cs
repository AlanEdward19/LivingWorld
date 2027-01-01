using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

// #1361: onde só a velocidade segura o corpo: a água, em que o pé que bate depressa encontra apoio, e a parede, em que o embalo vira subida. Vale para quem corre por
// poder num mundo com arrancada; a conta é a do peso, da área do pé e do atrito, nunca a do poder.
public static partial class PowerMobility
{
    private const double WaterKgM3 = 1000, FootDrag = 0.7, FootM2 = 0.025, FootOf = 70; // o pé de um adulto de 70 kg; a área cresce como a de um corpo maior
    private const double FootFall = 0.3; // o pé desce a esta parte da velocidade de quem corre
    private const double TurnsUp = 0.5; // quanto do embalo a perna consegue virar para cima, em parede firme
    private const double HangM = 1.9; // quem se pendura na beira e solta cai isto a menos

    private static double GravityOf(WorldState world) => StandardGravity * PowerBody.EnvironmentOf(world).GravityG;

    internal static bool Wet(WorldState world, CellCoord cell) => world.Map.TryGetCell(cell, out var ground) && ground.HasWater && !PowerElements.Iced(world, cell); // #1369: por cima do gelo se corre

    /// <summary>#1361: a que velocidade (m/s) este corpo, com o que leva, corre por cima da água: a força do pé que bate nela iguala o peso. Perto de 30 m/s num adulto.</summary>
    public static double WaterMps(WorldState world, Npc npc)
    {
        double mass = Impacts.MassKg(world, npc), size = DeterministicMath.Exp(DeterministicMath.Log(mass / FootOf) * 2 / 3);
        return Math.Sqrt(2 * mass * GravityOf(world) / (WaterKgM3 * FootDrag * FootM2 * size)) / FootFall;
    }

    /// <summary>#1361: entre estas células a corrida por poder não vale porque há água e ele não vem depressa o bastante para ela o segurar.</summary>
    internal static bool Sinks(WorldState world, Npc npc, CellCoord from, CellCoord to, double mps) =>
        world.Players.Fast is { RampS: > 0 } && (Wet(world, to) || Wet(world, from)) && mps < WaterMps(world, npc);

    /// <summary>#1427: corre agora depressa o bastante para a água o segurar: o mar fundo, que barra quem anda, não o barra. Só o mundo com mar pergunta.</summary>
    internal static bool Skims(WorldState world, Npc npc) =>
        world.Map.Geology is { HasSea: true } && world.Players.Fast is { RampS: > 0 } && npc.Fine is { Run: true, Cmps: { } made } pose && (pose.HeadingX != 0 || pose.HeadingY != 0)
        && made > world.Players.RunMaxMps * 100 && made / 100.0 >= WaterMps(world, npc);

    /// <summary>#1361: quanto dura a ida de quem corre a esta velocidade quando o caminho cruza a água: por cima dela, se a velocidade a segura; senão ele a vadeia no passo dele.</summary>
    private static double OverWater(WorldState world, Npc npc, IReadOnlyList<CellCoord>? way, double mps, double ms, double factor, double takes)
    {
        if (way is null || world.Players.Fast is not { RampS: > 0 }) return takes;
        double wet = 0;
        int cells = 0;
        for (int i = 1; i < way.Count; i++)
            if (way[i] != way[i - 1] && (Wet(world, way[i]) || Wet(world, way[i - 1])))
            {
                wet += Mobility.TravelMs(world, npc, way[i - 1], way[i], BodyMechanic.MovementCostMultiplier(world, npc), step: true);
                cells++;
            }
        if (cells == 0) return takes;
        wet = Math.Min(wet, ms);
        double dry = (ms - wet) * world.Players.WalkMps / 1000;
        return mps >= WaterMps(world, npc) ? HighSpeed.RampedMs(world, npc, mps, dry + cells * world.Players.CellM) : HighSpeed.RampedMs(world, npc, mps, dry) + wet / factor;
    }

    // --- a parede ---

    /// <summary>#1361: o poder que dá a corrida a este corpo.</summary>
    private static string? SprintPower(WorldState world, Npc npc)
    {
        if (SprintOf(world, npc) is null || world.CarrierOf(npc.Id) is not { } carrier) return null;
        string? any = null;
        foreach (var power in PowerEffects.Powers(world, carrier))
        {
            any ??= power.Id;
            foreach (string effect in PowerEffects.Effects(world, carrier, power, power.Effects))
                if (SprintMechanic.Sprint.TryParse(effect, out _)) return power.Id;
        }
        return any;
    }

    /// <summary>#1361: chegou à parede no meio de um pulo: em vez de bater, vira o embalo para cima. Se a altura que ele dá passa da beira, acaba de pé no telhado; se não, perde a
    /// força no alto e cai dali.</summary>
    /// <returns>Se subiu (senão, bate).</returns>
    internal static bool RunUp(WorldState world, TickContext ctx, Npc npc, int wayX, int wayY, double mps)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (world.Players.Fast is not { RampS: > 0 } || npc.JumpUntilMs <= now || AirOf(world, npc) is not null || PlayerGround.InsideBuilding(world, npc) is not null
            || SprintPower(world, npc) is not { } power) return false;
        var here = PlayerGround.PoseOf(world, npc);
        var cell = Ahead(here, wayX, wayY);
        if (!OpenGround(world, here) || RoofAt(world, cell) is not { } wall) return false;
        double up = mps * TurnsUp * HighSpeed.Grip(world, npc), g = GravityOf(world), top = HeightM(wall), left = up * up - 2 * g * top;
        if (left >= 0)
        {
            Begin(world, ctx, npc, new(ClimbAir(world, npc, power, new PowerClimb((up + Math.Sqrt(left)) / 2, 0), wall, cell, 0, double.MaxValue), null));
            return true;
        }
        Impacts.Push(world, ctx, npc, wayX, wayY, Impacts.MassKg(world, npc) * Math.Max(up, world.Players.Impact?.StepMps * 2 ?? 0), HighSpeed.Climbed, null, defended: false, riseMps: up);
        return true;
    }

    /// <summary>#1361: quem subiu correndo, e não gruda em parede, passou da beira do telhado: correndo, sai com o embalo; andando, pendura-se antes e solta. Cai e se fere pela altura.</summary>
    /// <returns>Se saiu do telhado.</returns>
    internal static bool StepOff(WorldState world, TickContext ctx, Npc npc, int wayX, int wayY, double mps)
    {
        if (world.Players.Fast is not { RampS: > 0 } || world.Players.Impact is not { } rules || AirOf(world, npc) is not { Kind: PowerAir.Climb } air || !OnRoof(world, npc, air)
            || ClimbOf(world, npc) is not null) return false;
        var street = Ahead(PlayerGround.PoseOf(world, npc), wayX, wayY);
        if (!OpenGround(world, street)) return false;
        double height = HeightM(air, world.CurrentDate.TotalMilliseconds);
        bool hangs = mps <= world.Players.RunMaxMps;
        PassEdge(world, ctx, npc, street);
        if (hangs)
        {
            int low = Cm(Math.Max(0.1, height - HangM));
            var carrier = world.CarrierOf(npc.Id)!;
            PowerEnergy.Commit(world, npc, carrier with { Runtime = PowerEnergy.Settled(world, carrier) with { Air = air with { FromCm = low, ToCm = low } } });
        }
        Impacts.Push(world, ctx, npc, wayX, wayY, Impacts.MassKg(world, npc) * Math.Max(mps, rules.FallMps * 2), HighSpeed.Fell, null, defended: false, lifts: !hangs,
            eases: Math.Max(1, HighSpeed.Braces(world, npc, mps, npc.Fine?.Pace) * Math.Min(1, rules.MaxMps / Math.Max(1, mps)))); // a folga divide a velocidade dele, não o teto do tombo
        return true;
    }

    private static CellCoord Ahead(CellCoord here, int wayX, int wayY) =>
        Math.Abs(wayX) >= Math.Abs(wayY) ? new(here.X + Math.Sign(wayX), here.Y) : new(here.X, here.Y + Math.Sign(wayY));
}
