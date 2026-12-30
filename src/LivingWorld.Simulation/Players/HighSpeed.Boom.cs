using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#1361: quem passa da velocidade do som arrasta uma onda de choque. Ela alcança cada pessoa e cada casa quando ele passa por elas, não só no instante em que cruza o limite; quem ficou
/// para trás de onde ele cruzou não a sente. Perto quebra vidro e fere o ouvido, de longe assusta e acorda. Ninguém precisa ter visto nada para ouvir.</summary>
public static partial class HighSpeed
{
    /// <summary>O corpo que empurra o ar: a largura e o comprimento (m) de alguém inclinado na corrida.</summary>
    private const double GirthM = 0.5, LengthM = 1;

    /// <summary>A pressão do ar (kPa).</summary>
    private const double AirKPa = 101.3;

    /// <summary>A partir de quantos kPa a onda assusta quem está acordado, e o ouvido e o vidro sofrem; e a que estoura o tímpano.</summary>
    private const double StartleKPa = 0.2, HarmKPa = 1, DrumKPa = 35;

    /// <summary>Quanto da onda passa pela parede de uma casa.</summary>
    private const double IndoorShare = 0.3;

    /// <summary>Quanto do prédio (milésimos) são os vidros, e em quantos dias o ouvido volta do que não é para sempre.</summary>
    private const int GlassPm = 20, EarDays = 10;

    /// <summary>A velocidade do som (m/s) no ar daquele lugar: no frio ele anda mais devagar.</summary>
    internal static double SoundMps(WorldState world, CellCoord at)
    {
        return 331.3 * Math.Sqrt(Math.Max(0.3, 1 + WeatherNow.TemperatureAt(world, at, world.CurrentDate.TotalHours) / 273.15));
    }

    /// <summary>A sobrepressão (kPa) da onda a <paramref name="meters"/> de quem passa: a fórmula de Whitham para um corpo delgado, a mesma de um projétil.</summary>
    internal static double ShockKPa(double mach, double meters)
    {
        if (mach <= 1) return 0;
        double b = Math.Max(GirthM, meters), root = Math.Sqrt(b);
        return 0.53 * AirKPa * Math.Sqrt(Math.Sqrt(Math.Sqrt(mach * mach - 1))) * GirthM / (root * Math.Sqrt(root) * Math.Sqrt(Math.Sqrt(LengthM)));
    }

    /// <summary>Ele fez o caminho <paramref name="way"/> (em células, com fração) a <paramref name="mps"/>: a onda pega quem ele deixou para trás neste trecho.</summary>
    /// <param name="crossed">Ele passou do som agora: é aí que se ouve falar.</param>
    /// <param name="heightM">A altura a que ele vai.</param>
    internal static void Boom(WorldState world, TickContext ctx, Npc npc, IReadOnlyList<(double X, double Y)> way, double mps, bool crossed, double heightM = 0)
    {
        if (world.Players.Fast is not { RampS: > 0 } || way.Count < 2) return;
        var at = new CellCoord((int)Math.Floor(way[0].X), (int)Math.Floor(way[0].Y));
        double mach = mps / SoundMps(world, at), cellM = world.Players.CellM;
        if (mach <= 1) return;
        long? cause = crossed ? ctx.LogEvent(WorldEventKind.SonicBoom, string.Create(CultureInfo.InvariantCulture, $"{at.X}|{at.Y}|{(int)Math.Round(mps)}"), ImpactSystem.SystemName) : null; // de quem foi, só sabe quem viu

        // O ponto do trecho em que ele passa ao lado de (x, y), em metros; nulo se não passa: ainda não chegou lá, ou já vinha de adiante.
        double? Beside(double x, double y)
        {
            double? least = null;
            for (int i = 1; i < way.Count; i++)
            {
                double dx = way[i].X - way[i - 1].X, dy = way[i].Y - way[i - 1].Y, length = dx * dx + dy * dy;
                if (length <= 0) continue;
                double t = ((x - way[i - 1].X) * dx + (y - way[i - 1].Y) * dy) / length;
                if (t is <= 0 or > 1) continue;
                double ox = way[i - 1].X + t * dx - x, oy = way[i - 1].Y + t * dy - y, far = Math.Sqrt((ox * ox + oy * oy) * cellM * cellM + heightM * heightM);
                if (least is null || far < least) least = far;
            }
            return least;
        }

        foreach (var building in world.Buildings.OrderBy(b => b.Id.Value).ToList())
        {
            if (building.Position is not { } origin) continue;
            var size = BuildingLayoutCache.Of(building).GroundCells;
            double? near = null;
            foreach (var cell in size)
                if (Beside(origin.X + cell.X + 0.5, origin.Y + cell.Y + 0.5) is { } m && (near is null || m < near)) near = m;
            if (near is not { } meters) continue;
            double kpa = ShockKPa(mach, meters);
            if (building.DamagePm < GlassPm && kpa >= HarmKPa) // o vidro quebra uma vez, até o conserto
            {
                int pm = (int)Math.Round(GlassPm * Math.Min(1, kpa / 5));
                if (pm > building.DamagePm) StructureDamage.Shatter(world, ctx, npc, building, pm - building.DamagePm, cause);
            }
            Noise.Blast(world, ctx, building, 94 + 20 * DeterministicMath.Log(Math.Max(0.001, kpa) * 1000) / Ln10, npc.Id.Value, world.CurrentDate.TotalMilliseconds);
        }

        foreach (var other in world.AliveNpcIndex.Alive.ToList())
        {
            if (other.Id == npc.Id || !other.IsAlive) continue;
            var here = PlayerGround.PoseOf(world, other);
            if (Beside(here.X + 0.5, here.Y + 0.5) is not { } meters) continue;
            bool inside = PlayerGround.InsideBuilding(world, other) is not null;
            double kpa = ShockKPa(mach, meters) * (inside ? IndoorShare : 1);
            if (kpa >= HarmKPa) Deafen(other, kpa);
            if (kpa < StartleKPa || other.CurrentAction == ActionType.Sleep) continue; // quem dorme é com o barulho
            Jolt(world, ctx, npc, other, here, at, kpa, inside);
        }
    }

    private const double Ln10 = 2.302585092994046;

    /// <summary>Abaixo disto (m/s) nem no frio mais fundo alguém passa do som: não se olha o tempo.</summary>
    private const double SurelyBelowMps = 260;

    /// <summary>A corrida deste trecho do comando de andar, de um ponto a outro em milésimos de célula.</summary>
    internal static void BoomStep(WorldState world, TickContext ctx, Npc npc, FinePose from, long x, long y, double mps)
    {
        if (mps < SurelyBelowMps || world.Players.Fast is not { RampS: > 0 }) return;
        const double per = FinePose.PerCell;
        double sound = SoundMps(world, new CellCoord(from.CellX, from.CellY));
        Boom(world, ctx, npc, [(from.X / per, from.Y / per), (x / per, y / per)], mps, (from.Cmps ?? 0) / 100.0 <= sound, PowerMobility.HeightM(world, npc));
    }

    /// <summary>O ouvido depois da onda: um zumbido que passa em dias e, perto demais, uma parte que não volta. A onda seguinte só pesa pelo que passar da que já o feriu.</summary>
    private static void Deafen(Npc other, double kpa)
    {
        long passing = Math.Min(60, 5 * (long)Math.Ceiling(kpa)) * 1000, lasting = (long)Math.Round(30_000 * Math.Min(1, Math.Max(0, kpa / DrumKPa - 0.3)));
        long already = 0, scar = 0;
        foreach (var harm in other.Harms ?? [])
            if (harm.Kind == BodyHarm.Hearing)
                if (harm.HealMilli > 0) already += harm.LostMilli; else scar += harm.LostMilli;
        if (passing > already) PowerToll.Harm(other, BodyHarm.Hearing, passing - already, EarDays);
        if (lasting > scar) PowerToll.Harm(other, BodyHarm.Hearing, lasting - scar, 0);
    }

    private static void Jolt(WorldState world, TickContext ctx, Npc npc, Npc other, CellCoord here, CellCoord at, double kpa, bool inside)
    {
        long tick = ctx.CurrentTick;
        double weight = Math.Min(1, 0.4 + kpa / 10) * (1.5 - other.Personality.EmotionalStability / 100.0);
        world.Notice(other, new Noticed(NoticeKind.Startle, at, world.CurrentDate.TotalMilliseconds, !inside && kpa >= HarmKPa, false));
        if (!inside) Flinch(world, ctx, other, at);
        if (!world.NeedsRules.Psyche.Enabled || other.Psyche?.Memories.Any(m => m.Kind == LifeEventKind.SawPower && m.RehearsedTick == tick) == true) return; // o susto desta hora ele já tomou
        bool knows = PowerWitness.InView(world, other, npc) && Recognizes(world, other, npc);
        PsycheMechanic.Experience(world, other, LifeEventKind.SawPower, knows ? npc.Id.Value : 0, tick, weight, FeltOf(NoticeKind.Startle));
        world.AddNpcMemory(other.Id, MemoryCategory.Episodic, $"{other.Name} ouviu um estrondo que fez tremer as janelas", 50, tick, [], here,
            Domain.Llm.LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.None, null);
    }
}
