using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

// ADR-0073: a velocidade e a rota de quem anda por poder: o passo solto do jogador e a viagem do NPC no passo fino leem a mesma regra.
public static partial class PowerMobility
{
    /// <summary>A corrida longa do corpo: a mais rápida para a qual ele tem energia. <paramref name="under"/>: só as que gastam menos que isto por segundo;
    /// <paramref name="reach"/>: a mais barata que chega a esta velocidade;
    /// <paramref name="leaves"/>: a de uma ida que sai daqui, sem perguntar onde o corpo está (isso sai da duração da ida).</summary>
    internal static PowerSprint? SprintOf(WorldState world, Npc npc, double under = double.MaxValue, double reach = 0, CellCoord? leaves = null, bool pushes = false)
    {
        if (Pick(world, npc, under, reach) is not { } found) return null;
        double mps = found.Mps * HighSpeed.Reach(world, npc);
        if (!pushes && found.EnergyPerSecond <= 0 && PowerBreath.Share(world, npc, leaves) is < PowerBreath.Winded and var breath && mps > world.Players.RunMaxMps) // #1361: sem fôlego, perde velocidade
            mps = world.Players.RunMaxMps + (mps - world.Players.RunMaxMps) * breath / PowerBreath.Winded;
        return found with { Mps = HighSpeed.Fed(world, npc, mps, leaves) }; // #1361: cada um tem o seu teto; com fome ou frio, corre menos
    }

    private static PowerSprint TopOf(string effect) => AscendMechanic.Ascend.TryParse(effect, out var wings) ? new PowerSprint(wings.FastMps, wings.EnergyPerSecond) : default;

    /// <summary>A corrida como o dado a declara.</summary>
    private static PowerSprint? Pick(WorldState world, Npc npc, double under, double reach)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { IsManifested: true } carrier) return null;
        PowerSprint? best = null;
        double each = reach > 0 ? HighSpeed.Reach(world, npc) : 1;
        bool aloft = carrier.Runtime?.Air is { Kind: PowerAir.Flight };
        foreach (string effect in PowerEffects.Of(world, carrier))
        {
            bool dives = aloft && AscendMechanic.Ascend.TryParse(effect, out var wings) && wings.FastMps > 0; // #1369: no ar, a ponta do voo
            var sprint = dives ? TopOf(effect) : default;
            if (!dives && !SprintMechanic.Sprint.TryParse(effect, out sprint) || sprint.EnergyPerSecond >= under
                || !Charged(world, npc, carrier, sprint)) continue;
            if (best is not { } had) best = sprint;
            else if (reach > 0 && had.Mps * each >= reach && sprint.Mps * each >= reach ? sprint.EnergyPerSecond < had.EnergyPerSecond
                : sprint.Mps > had.Mps || sprint.Mps == had.Mps && sprint.EnergyPerSecond < had.EnergyPerSecond) best = sprint;
        }
        return best;
    }

    /// <summary>#1361: que parte do gasto no teto (<paramref name="top"/>) esta velocidade pede: o quadrado do quanto ela passa da corrida de uma pessoa. Por segundo e por metro,
    /// mais rápido custa sempre mais.</summary>
    internal static double Steep(WorldState world, double mps, double top)
    {
        double run = world.Players.RunMaxMps, near = Math.Clamp((mps - run) / Math.Max(0.1, top - run), 0, 1.5);
        return near * near;
    }

    /// <summary>A energia por segundo desta corrida a esta velocidade; num mundo sem arrancada, a que o dado diz, qualquer que ela seja.</summary>
    private static double EnergyFor(WorldState world, Npc npc, PowerSprint sprint, double mps) =>
        world.Players.Fast is { RampS: > 0 } && mps > 0 ? sprint.EnergyPerSecond * Steep(world, mps, (WholeAt(world, npc, sprint.EnergyPerSecond) ?? sprint.Mps) * HighSpeed.Reach(world, npc)) : sprint.EnergyPerSecond;

    /// <summary>A corrida mais rápida que os poderes de agora declaram por este gasto, sem o que o corpo tira dela.</summary>
    private static double? WholeAt(WorldState world, Npc npc, double energyPerSecond)
    {
        double? best = null;
        foreach (string effect in PowerEffects.Of(world, world.CarrierOf(npc.Id)!))
            if (SprintMechanic.Sprint.TryParse(effect, out var sprint) && sprint.EnergyPerSecond == energyPerSecond && !(best >= sprint.Mps)) best = sprint.Mps;
        return best;
    }

    /// <summary>#1361: o que a corrida no próprio teto ainda pede da energia de saída: a gota que volta a cada passo não a sustenta.</summary>
    private const double Spark = 0.02;

    /// <summary>A energia de agora paga esta corrida? #1361: com arrancada, sair pede fôlego (até um segundo dela, ou metade da reserva) e quem já vai perto do teto só precisa
    /// de alguma: quem esvaziou desce até a corrida que ainda paga e fica nela, sem tentar de novo a cada gota que volta.</summary>
    private static bool Charged(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, PowerSprint sprint)
    {
        if (sprint.EnergyPerSecond <= 0) return true;
        double has = PowerEnergy.NowMilli(world, carrier) / 1000.0;
        if (has <= 0 || world.Players.Fast is not { RampS: > 0 } || npc.Fine is not { Run: true } pose) return has > 0;
        double near = Math.Min(1, (pose.Cmps ?? 0) / 100.0 / (sprint.Mps * HighSpeed.Reach(world, npc)));
        return has >= Math.Min(sprint.EnergyPerSecond, (PowerEnergy.DescriptorOf(world, carrier)?.Max ?? 0) / 2) * Math.Max(Spark, 1 - near);
    }

    /// <summary>#1361: a corrida (m/s) que os poderes dão a esta pessoa sem fraqueza, fome, frio nem falta de energia; nulo = nenhuma.</summary>
    /// <param name="forms">Conta também as formas que ele sabe vestir, e não só a que veste.</param>
    internal static double? WholeSprint(WorldState world, Npc npc, bool forms = false)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { IsManifested: true } carrier) return null;
        double best = 0;
        bool aloft = carrier.Runtime?.Air is { Kind: PowerAir.Flight }; // #1361: no ar, o teto é o da ponta do voo
        foreach (var power in PowerEffects.Powers(world, carrier))
        {
            Read(power.Effects);
            for (int i = 0; i < (power.Forms?.Count ?? 0); i++)
                if (power.Forms![i] is var form && (forms ? PowerForms.Knows(carrier, form) : form.Id == carrier.Runtime?.FormId)) Read(form.Effects);
        }
        return best > 0 ? best * HighSpeed.Reach(world, npc) : null;

        void Read(IReadOnlyList<string> effects)
        {
            for (int i = 0; i < effects.Count; i++)
                if (SprintMechanic.Sprint.TryParse(effects[i], out var sprint)) best = Math.Max(best, sprint.Mps);
                else if (aloft && AscendMechanic.Ascend.TryParse(effects[i], out var wings)) best = Math.Max(best, wings.FastMps);
        }
    }

    /// <summary>#1361: a forma que ele veste agora dá corrida por poder?</summary>
    internal static bool FormRuns(WorldState world, Npc npc)
    {
        if (world.CarrierOf(npc.Id) is not { } carrier || PowerEffects.ActiveForm(world, carrier) is not { } form) return false;
        for (int i = 0; i < form.Effects.Count; i++)
            if (SprintMechanic.Sprint.TryParse(form.Effects[i], out _)) return true;
        return false;
    }

    /// <summary>#1361: uma fraqueza age nos poderes dele agora?</summary>
    internal static bool Weakened(WorldState world, Npc npc) => world.CarrierOf(npc.Id)?.Runtime is { WeakenedBy: not null } or { Weakened.Count: > 0 };

    /// <summary>A velocidade (m/s) do passo solto com o que os poderes mudam: <paramref name="mps"/> é a do corpo sem eles.</summary>
    /// <param name="pace">#1361: quanto da corrida por poder ele quer (<see cref="FinePose.Pace"/>).</param>
    internal static double PacedMps(WorldState world, Npc npc, double mps, bool running, int? pace = null)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is null) return mps;
        double paced = mps * ExtraordinaryLocomotion.Resolve(world, npc).SpeedMultiplier;
        return running && pace != 0 && SprintOf(world, npc, pushes: HighSpeed.Beyond(world, pace)) is { } sprint ? Math.Max(paced, Wanted(world, sprint.Mps, pace)) : paced;
    }

    /// <summary>#1361: o ritmo que ele segura, entre a corrida de uma pessoa e a que o poder dá.</summary>
    internal static double Wanted(WorldState world, double mps, int? pace) =>
        pace is not { } share || mps <= world.Players.RunMaxMps ? mps : world.Players.RunMaxMps + (mps - world.Players.RunMaxMps) * Math.Min(share, world.Players.Fast is { RampS: > 0 } ? HighSpeed.MostPace : 100) / 100.0;

    /// <summary>A velocidade de quem voa: a de referência do corpo (sem chão, sem lama) vezes a do poder; correndo, a da corrida. Grudado na
    /// parede, a de escalar.</summary>
    internal static double FlyingMps(WorldState world, Npc npc, bool running, int? pace = null) => AirOf(world, npc) is { } air && Clings(world, npc, air) ? air.ClimbMps :
        PacedMps(world, npc, world.Players.WalkMps * (running ? world.Players.RunFactor : 1), running, pace);

    /// <summary>#1361: a velocidade do voo sem a corrida por poder.</summary>
    internal static double GlideMps(WorldState world, Npc npc, bool hurries) => PacedMps(world, npc, world.Players.WalkMps * (hurries ? world.Players.RunFactor : 1), running: false);

    /// <summary>Grudado na parede (e não de pé no telhado).</summary>
    internal static bool Clings(WorldState world, Npc npc, PowerAir air) => air.Kind == PowerAir.Climb && !OnRoof(world, npc, air);

    /// <summary>#1361: sobe a parede só pelo embalo: até a beira não se desvia nem para o lado.</summary>
    internal static bool RisesByMomentum(WorldState world, Npc npc, PowerAir air) => GoingOver(air) && ClimbOf(world, npc) is null && Clings(world, npc, air);

    /// <summary>Cobra a corrida longa pelo tempo corrido; zerou, a forma que gasta também acerta o fim.</summary>
    /// <param name="share">Que parte do caminho ele venceu: raspando ou preso numa parede, paga o que andou.</param>
    internal static void PaySprint(WorldState world, TickContext ctx, Npc npc, long elapsedMs, double mps = 0, double share = 1)
    {
        if (SprintOf(world, npc, reach: mps) is not { } sprint) return;
        if (sprint.EnergyPerSecond <= 0)
        {
            PowerBreath.Moved(world, npc, elapsedMs, mps, share);
            return;
        } // #1361: na velocidade em que vai: a da corrida mais barata que chega a ela
        PowerBreath.Held(world, npc, elapsedMs);
        PowerEnergy.Add(world, null, npc, -PowerEnergy.Whole(EnergyFor(world, npc, sprint, mps) * share, world.CurrentDate.TotalMilliseconds, elapsedMs) / 1000.0);
        if (PowerEnergy.NowMilli(world, world.CarrierOf(npc.Id)!) <= 0) PowerForms.Reschedule(world, ctx, npc);
    }

    /// <summary>Quem voa entra na célula: dentro do mapa e acima do que está de pé ali.</summary>
    internal static bool Clears(WorldState world, CellCoord cell, double heightM) =>
        world.Map.TryGetCell(cell, out _) && TopM(world, cell) is var obstacle && (obstacle <= 0 || heightM > obstacle);

    /// <summary>O teto do voo do portador (m): o maior <c>movement.ascend</c> dos poderes; 0 = rente ao chão.</summary>
    internal static double CeilingM(WorldState world, ExtraordinaryCarrierState carrier) => CeilingM(PowerEffects.Of(world, carrier));

    internal static double CeilingM(IReadOnlyList<string> effects)
    {
        double ceiling = 0;
        for (int i = 0; i < effects.Count; i++)
            if (AscendMechanic.Ascend.TryParse(effects[i], out var ascend)) ceiling = Math.Max(ceiling, ascend.MaxM);
        return ceiling;
    }

    // --- a viagem do NPC no passo fino ---

    /// <summary>#184: esta pessoa chega lá: a pé (sem água funda no meio, ou com ponte) ou voando por poder.</summary>
    internal static bool Reaches(WorldState world, Npc npc, CellCoord from, CellCoord to) =>
        StreetRoutes.Reachable(world, from, to) || (world.Extraordinary.Enabled && ExtraordinaryLocomotion.Resolve(world, npc).CanFly
            && (!world.FineTime || FlightPlan(world, npc, from, to) is not null));

    private static IReadOnlyList<CellCoord> Ground(WorldState world, CellCoord from, CellCoord to) =>
        StreetRoutes.Reachable(world, from, to) ? TravelPose.PathOf(world, from, to, stairs: true) : StreetRoutes.Above(world, from, to).Cells;

    /// <summary>A viagem de quem voa: sai a pé até o céu aberto, sobe parado, passa em linha reta por cima de tudo e desce para entrar a pé. As células
    /// do caminho e a altura (m) em cada uma; a subida e a descida repetem a célula, uma a cada <see cref="PlayerRules.CellM"/> de altura. Nula se vai
    /// melhor pelo chão (não voa, o teto não vence os telhados, ou a ida duraria mais). #660: a duração das duas (<see cref="TripMs"/>) é medida na
    /// rota em passos retos, que não muda com a forma em que a caminhada é desenhada (em diagonal, uma célula é 1,41 vez mais longa).</summary>
    internal static (IReadOnlyList<CellCoord> Cells, IReadOnlyList<double> HeightsM)? FlightPlan(WorldState world, Npc npc, CellCoord from, CellCoord to)
    {
        if (!world.Extraordinary.Enabled || from == to || world.CarrierOf(npc.Id) is not { } carrier || !ExtraordinaryLocomotion.Resolve(world, npc).CanFly) return null;
        var ground = Ground(world, from, to);
        int first = 0, last = ground.Count - 1;
        while (first < last && !OpenGround(world, ground[first])) first++;
        while (last > first && !OpenGround(world, ground[last])) last--;
        if (first >= last) return null;
        var line = ExtraordinaryLocomotion.StraightLine(ground[first], ground[last]);
        double ceiling = CeilingM(world, carrier), cruise = 0;
        if (ceiling <= 0)
        {
            for (int i = 1; i < line.Count; i++) // rente ao chão: só por chão aberto, sem raspar quina
                if (!OpenGround(world, line[i]) || !OpenGround(world, new CellCoord(line[i].X, line[i - 1].Y)) || !OpenGround(world, new CellCoord(line[i - 1].X, line[i].Y)))
                    return null;
        }
        else
        {
            double tallest = 0;
            foreach (var cell in line)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++) tallest = Math.Max(tallest, TopM(world, new CellCoord(cell.X + dx, cell.Y + dy)));
            if (ceiling <= tallest) return null;
            cruise = Math.Min(ceiling, Math.Max(WorldScale.FloorMeters, tallest + FlyingBodyM));
        }
        int climb = (int)Math.Ceiling(cruise / world.Players.CellM), count = first + line.Count + 2 * climb + ground.Count - 1 - last;
        if (count >= ground.Count && StreetRoutes.Reachable(world, from, to)) return null; // #184: onde a pé não se chega, não há com que comparar
        var cells = new List<CellCoord>(count);
        var heights = new List<double>(count);
        void Add(CellCoord cell, double height) { cells.Add(cell); heights.Add(height); }
        for (int i = 0; i < first; i++) Add(ground[i], 0);
        for (int i = 0; i < climb; i++) Add(line[0], cruise * i / climb);
        foreach (var cell in line) Add(cell, cruise);
        for (int i = climb - 1; i >= 0; i--) Add(line[^1], cruise * i / climb);
        for (int i = last + 1; i < ground.Count; i++) Add(ground[i], 0);
        return (cells, heights);
    }

    /// <summary>As células do caminho de quem viaja: as do voo, se vai voando, ou as do chão.</summary>
    internal static IReadOnlyList<CellCoord> TripCells(WorldState world, Npc npc, CellCoord from, CellCoord to) =>
        FlightPlan(world, npc, from, to)?.Cells
        ?? Objects.CarWalk.Round(world, npc.TravelStand == to ? Cities.StandReservation.WayTo(world, TravelPose.PathOf(world, from, to)) : TravelPose.PathOf(world, from, to)); // #772, #1417

    /// <summary>O voo da viagem em curso, para quem desenha o corpo; nulo para quem não viaja voando.</summary>
    public static (IReadOnlyList<CellCoord> Cells, IReadOnlyList<double> HeightsM)? FlightOf(WorldState world, Npc npc) =>
        world.Extraordinary.Enabled && npc.IsAlive && npc.CurrentAction == ActionType.Travel && npc.TravelLegTo is { } to && !TravelPose.HourlyLeg(npc) && AirOf(world, npc) is null
            ? FlightPlan(world, npc, npc.TravelOrigin, to) : null;

    /// <summary>Quanto a viagem dura em ms: a de qualquer pessoa, na proporção da linha reta (quem voa) e da velocidade do poder.</summary>
    /// <remarks>#1361: onde o corpo está sai desta duração. Tudo o que entra nela (<see cref="HighSpeed.Fed"/>, <see cref="HighSpeed.Careful"/>, o frio, a aderência) tem de receber
    /// <c>leaves</c>, de onde a ida sai, e nunca perguntar onde o corpo está: senão a conta se chama em círculo e o processo cai.</remarks>
    internal static long TripMs(WorldState world, Npc npc, CellCoord from, CellCoord to)
    {
        bool toStand = npc.TravelStand == to && from == npc.TravelOrigin && FlightPlan(world, npc, from, to) is null; // #772: a pé, com a volta nos prédios
        long walk = toStand ? Cities.StandReservation.WalkMs(world, npc, from, to) : Mobility.TravelMs(world, npc, from, to, BodyMechanic.MovementCostMultiplier(world, npc));
        if (!toStand && Cities.Streets.Escape.FromTheGale(world, npc, from, to) is { } run && (long)Math.Ceiling(walk * run.Share) is var ms0 && ms0 <= WorldMillis.PerHour) walk = ms0; // #317 e #674: por cima da cerca
        else if (from != to && FlightPlan(world, npc, from, to) is null) // #1417: a volta comprida nos carros parados leva o tempo dela
            walk = (long)Math.Ceiling(walk * Objects.CarWalk.Longer(world, toStand ? Cities.StandReservation.WayTo(world, TravelPose.PathOf(world, from, to)) : TravelPose.PathOf(world, from, to)));
        if (!world.Extraordinary.Enabled || from == to || world.CarrierOf(npc.Id) is not { } carrier) return walk;
        // #1361: quem corre por poder escolheu o passo na saída: a fome, o frio, a fraqueza e a energia do caminho não mudam a hora da chegada (senão ele mudaria de lugar);
        // quem perde a corrida no meio para e sai de novo de onde está
        if (world.Players.Fast is { WeakHunger: > 0 } or { StiffBelowC: not null } or { TurnM: > 0 } or { RampS: > 0 } && world.FineTime && npc.CurrentAction == ActionType.Travel && npc.TravelLegTo == to && npc.TravelOrigin == from
            && npc.TravelLegEndMs > npc.ActionStartedAtMs && !TravelPose.HourlyLeg(npc) && WholeSprint(world, npc, forms: true) is not null) return npc.TravelLegEndMs - npc.ActionStartedAtMs;
        double ms = walk;
        if (!StreetRoutes.Reachable(world, from, to) && FlightPlan(world, npc, from, to) is not null) // #184: a pé não se chega: conta a linha por cima da água
            ms = StreetRoutes.Above(world, from, to).Hours * WorldMillis.PerHour * Math.Max(0.1, BodyMechanic.MovementCostMultiplier(world, npc) * Mobility.LoadFactor(world, npc));
        if (FlightPlan(world, npc, from, to) is { } flight) ms *= (flight.Cells.Count - 1) / (double)(Ground(world, from, to).Count - 1);
        double factor = Math.Max(0.1, ExtraordinaryLocomotion.Resolve(world, npc).SpeedMultiplier);
        return Math.Max(WorldMillis.PerSecond, (long)Math.Ceiling(RunFor(world, npc, ms, from, factor, null, to: to)?.Ms ?? ms / factor));
    }

    /// <summary>A corrida por poder com que ele faz, saindo de <paramref name="from"/>, uma ida que a pé leva <paramref name="ms"/>, e quanto ela dura; nula se vai melhor no passo dele
    /// (<paramref name="factor"/> vezes o de referência). <paramref name="way"/>: as células do caminho, se quem chama já as tem; senão as do chão até <paramref name="to"/>.</summary>
    internal static (double Mps, double Ms)? RunFor(WorldState world, Npc npc, double ms, CellCoord from, double factor, IReadOnlyList<CellCoord>? way, CellCoord? to = null, bool errand = false)
    {
        double meters = ms * world.Players.WalkMps / 1000;
        for (var next = SprintOf(world, npc, leaves: from); next is { } sprint; next = SprintOf(world, npc, under: sprint.EnergyPerSecond, leaves: from)) // #1361: sem energia para a melhor, a seguinte
        {
            if (way is null && to is { } end && world.Players.Fast is { RampS: > 0 } && FlightPlan(world, npc, from, end) is null) way = Ground(world, from, end);
            double fast = HighSpeed.PlanMps(world, npc, sprint.Mps, meters, from, way, errand) / world.Players.WalkMps;
            if (sprint.EnergyPerSecond <= 0) fast = HighSpeed.BreathMps(world, npc, fast * world.Players.WalkMps, meters, from) / world.Players.WalkMps;
            if (fast <= factor) break;
            double takes = world.Players.Fast is { RampS: > 0 } ? HighSpeed.RampedMs(world, npc, fast * world.Players.WalkMps, meters) : ms / fast; // #1361: a arrancada também dura e também gasta
            takes = OverWater(world, npc, way, fast * world.Players.WalkMps, ms, factor, takes);
            if (sprint.EnergyPerSecond > 0 && PowerEnergy.NowMilli(world, world.CarrierOf(npc.Id)!) < EnergyFor(world, npc, sprint, fast * world.Players.WalkMps) * takes) continue; // ms de corrida × energia/s = milésimos
            return (fast * world.Players.WalkMps, takes);
        }
        return null;
    }

    /// <summary>A chegada paga o que o poder cobra por viajar: os custos do poder de movimento e a corrida longa pelo tempo da ida.</summary>
    internal static void PayTrip(WorldState world, TickContext ctx, Npc npc, long tripMs, (CellCoord From, CellCoord To)? part = null)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is null) return;
        if (ExtraordinaryLocomotion.Resolve(world, npc).HasModifier) ExtraordinaryLocomotion.TryPayMovementCosts(world, npc, ctx.CurrentTick, ctx);
        if (world.Players.Fast is null || (part ?? (npc.TravelLegTo is { } end ? (npc.TravelOrigin, end) : null)) is not { } leg || tripMs <= 0) // #1163
        {
            PaySprint(world, ctx, npc, tripMs);
            return;
        }
        // #1361: a conta é a do caminho que ele fez, na velocidade em que o fez
        var cells = TripCells(world, npc, leg.From, leg.To);
        double meters = (cells.Count - 1) * world.Players.CellM, mps = meters * 1000 / tripMs;
        if (mps <= world.Players.RunMaxMps) // foi como qualquer pessoa
        {
            PowerBreath.Moved(world, npc, tripMs, mps);
            return;
        }
        PaySprint(world, ctx, npc, tripMs, mps);
        HighSpeed.Exert(world, ctx, npc, mps, meters);
        if (FlightPlan(world, npc, leg.From, leg.To) is null) HighSpeed.Passed(world, ctx, npc, cells, mps);
    }

    /// <summary>A altura agora (m) de quem viaja voando: a do ponto do caminho em que está.</summary>
    private static double CruiseM(WorldState world, Npc npc)
    {
        if (FlightOf(world, npc) is not { } flight) return 0;
        long span = npc.TravelLegEndMs - npc.ActionStartedAtMs;
        if (span <= 0) return 0;
        double at = Math.Clamp((world.CurrentDate.TotalMilliseconds - npc.ActionStartedAtMs) / (double)span, 0, 1) * (flight.Cells.Count - 1);
        int i = Math.Min((int)at, flight.Cells.Count - 2);
        return flight.HeightsM[i] + (flight.HeightsM[i + 1] - flight.HeightsM[i]) * (at - i);
    }
}
