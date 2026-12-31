using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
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
    /// <param name="boom">O fato do estrondo desta corrida; nulo = ele passou do som agora, e é aí que se ouve falar.</param>
    /// <param name="heightM">A altura a que ele vai.</param>
    /// <returns>O fato do estrondo; nulo se não houve.</returns>
    internal static long? Boom(WorldState world, TickContext ctx, Npc npc, IReadOnlyList<(double X, double Y)> way, double mps, long? boom, double heightM = 0)
    {
        if (world.Players.Fast is not { RampS: > 0 } || way.Count < 2) return boom;
        var at = new CellCoord((int)Math.Floor(way[0].X), (int)Math.Floor(way[0].Y));
        double mach = mps / SoundMps(world, at), cellM = world.Players.CellM;
        if (mach <= 1) return boom;
        long cause = boom ?? ctx.LogEvent(WorldEventKind.SonicBoom, string.Create(CultureInfo.InvariantCulture, $"{at.X}|{at.Y}|{(int)Math.Round(mps)}"), ImpactSystem.SystemName); // de quem foi, só sabe quem viu

        double reach = GirthM; // até onde a onda ainda assusta alguém
        while (ShockKPa(mach, reach) >= StartleKPa) reach *= 1.2;
        if (heightM >= reach) return cause;
        double cells = reach / cellM + 1;
        double minX = way.Min(p => p.X) - cells, maxX = way.Max(p => p.X) + cells, minY = way.Min(p => p.Y) - cells, maxY = way.Max(p => p.Y) + cells;

        // O trecho em que ele passa ao lado de (x, y) e a que distância, em células; nulo se não passa: ainda não chegou lá, ou já vinha de adiante. Com folga, em volta do trecho.
        (int Leg, double Cells)? Passes(double x, double y, double slack = 0)
        {
            if (x < minX - slack || x > maxX + slack || y < minY - slack || y > maxY + slack) return null;
            (int, double)? least = null;
            for (int i = 1; i < way.Count; i++)
            {
                double dx = way[i].X - way[i - 1].X, dy = way[i].Y - way[i - 1].Y, length = Math.Sqrt(dx * dx + dy * dy);
                if (length <= 0) continue;
                double along = ((x - way[i - 1].X) * dx + (y - way[i - 1].Y) * dy) / length;
                if (along <= -slack || along > length + slack) continue;
                double far = Math.Abs((x - way[i - 1].X) * dy - (y - way[i - 1].Y) * dx) / length;
                if (least is not (_, var has) || far < has) least = (i, far);
            }
            return least;
        }

        double Meters(double far) => Math.Sqrt(far * far * cellM * cellM + heightM * heightM);

        // Um prédio a recebe uma vez: quando ele passa pelo meio dele.
        List<(Building Building, double Meters)>? shaken = null;
        foreach (var building in world.Buildings)
        {
            if (building.Position is not { } origin || Passes(origin.X, origin.Y, 40) is null) continue;
            var ground = BuildingLayoutCache.Of(building).GroundCells;
            int x0 = int.MaxValue, x1 = int.MinValue, y0 = int.MaxValue, y1 = int.MinValue;
            foreach (var cell in ground) (x0, x1, y0, y1) = (Math.Min(x0, cell.X), Math.Max(x1, cell.X), Math.Min(y0, cell.Y), Math.Max(y1, cell.Y));
            if (x1 < x0 || Passes(origin.X + (x0 + x1 + 1) / 2.0, origin.Y + (y0 + y1 + 1) / 2.0) is not (var leg, var least)) continue;
            double dx = way[leg].X - way[leg - 1].X, dy = way[leg].Y - way[leg - 1].Y, length = Math.Sqrt(dx * dx + dy * dy);
            foreach (var cell in ground)
                least = Math.Min(least, Math.Abs((origin.X + cell.X + 0.5 - way[leg - 1].X) * dy - (origin.Y + cell.Y + 0.5 - way[leg - 1].Y) * dx) / length);
            if (Meters(least) <= reach) (shaken ??= []).Add((building, Meters(least)));
        }
        foreach (var (building, meters) in shaken?.OrderBy(s => s.Building.Id.Value).ToList() ?? [])
        {
            double kpa = ShockKPa(mach, meters);
            if (building.DamagePm < GlassPm && kpa >= HarmKPa) // o vidro quebra uma vez, até o conserto
            {
                int pm = (int)Math.Round(GlassPm * Math.Min(1, kpa / 5));
                if (pm > building.DamagePm) StructureDamage.Shatter(world, ctx, npc, building, pm - building.DamagePm, cause);
            }
            Noise.Blast(world, ctx, building, 94 + 20 * DeterministicMath.Log(Math.Max(0.001, kpa) * 1000) / Ln10, npc.Id.Value, world.CurrentDate.TotalMilliseconds);
        }

        List<(Npc Who, CellCoord Here, double Meters)>? struck = null;
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            if (other.Id == npc.Id || other is { Interior: null, Fine: null, CurrentAction: not ActionType.Travel } && Passes(other.CurrentLocation.X + 0.5, other.CurrentLocation.Y + 0.5, PostCells) is null) continue;
            var here = PlayerGround.PoseOf(world, other);
            if (Passes(here.X + 0.5, here.Y + 0.5) is (_, var far) && Meters(far) <= reach) (struck ??= []).Add((other, here, Meters(far)));
        }
        if (struck is null) return cause;
        var riders = Impacts.BorneBy(world, npc); // quem ele leva vai dentro da onda, não na frente dela: sofre o vento e a arrancada, não o estrondo
        foreach (var (other, here, meters) in struck)
        {
            if (!other.IsAlive || riders.Exists(r => r.Id == other.Id)) continue;
            bool inside = PlayerGround.InsideBuilding(world, other) is not null;
            double kpa = ShockKPa(mach, meters) * (inside ? IndoorShare : 1);
            if (kpa >= HarmKPa) Deafen(other, kpa);
            if (kpa < StartleKPa || other.CurrentAction == ActionType.Sleep) continue; // quem dorme é com o barulho
            Jolt(world, ctx, npc, other, here, at, kpa, inside);
        }
        return cause;
    }

    /// <summary>Quem trabalha no campo tem o corpo no posto dele, a poucas células do lugar em que o mundo o guarda.</summary>
    private const int PostCells = 24;

    private const double Ln10 = 2.302585092994046;

    /// <summary>Abaixo disto (m/s) nem no frio mais fundo alguém passa do som: não se olha o tempo.</summary>
    private const double SurelyBelowMps = 260;

    /// <summary>A corrida deste trecho do comando de andar, de um ponto a outro em milésimos de célula.</summary>
    /// <returns>O fato do estrondo desta corrida, se vai acima do som.</returns>
    internal static long? BoomStep(WorldState world, TickContext ctx, Npc npc, FinePose from, long x, long y, double mps)
    {
        if (mps < SurelyBelowMps || world.Players.Fast is not { RampS: > 0 }) return null;
        const double per = FinePose.PerCell;
        double sound = SoundMps(world, new CellCoord(from.CellX, from.CellY));
        if (mps <= sound) return null;
        return Boom(world, ctx, npc, [(from.X / per, from.Y / per), (x / per, y / per)], mps, from.Boom, PowerMobility.HeightM(world, npc)); // um fato por corrida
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
        if (other.Psyche?.Memories.Any(m => m.Kind == LifeEventKind.SawPower && m.RehearsedTick == tick) == true) return; // o susto desta hora ele já tomou
        if (!inside) Flinch(world, ctx, other, at);
        if (!world.NeedsRules.Psyche.Enabled) return;
        bool knows = PowerWitness.InView(world, other, npc) && Recognizes(world, other, npc);
        PsycheMechanic.Experience(world, other, LifeEventKind.SawPower, knows ? npc.Id.Value : Knowledge.Nobody, tick, weight, FeltOf(NoticeKind.Startle));
        world.AddNpcMemory(other.Id, MemoryCategory.Episodic, $"{other.Name} ouviu um estrondo que fez tremer as janelas", 50, tick, [], here,
            Domain.Llm.LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.None, null);
    }
}
