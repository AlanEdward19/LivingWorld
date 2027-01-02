using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Opportunity;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: o que o NPC faz com o que porta: usa, esconde ou protege, pelo temperamento, pela cultura em que vive e pela fama
/// que já tem. Tudo sai por <see cref="PowerCommands"/>, a mesma entrada do jogador.</summary>
public static class PowerConduct
{
    private const int GuardCells = 40;
    private const int DesperateHealth = 40;

    /// <summary>As oportunidades de poder deste corpo mudam sem que a decisão perceba (recarga, forma, quem está olhando)?</summary>
    internal static bool Shifts(WorldState world, Npc npc) =>
        world.Extraordinary.Enabled && world.CarrierOf(npc.Id) is { } carrier && (carrier.Runtime is not null || PowerWitness.Reacts(world) || PowerEffects.Tolled(world, carrier));

    /// <summary>Esconde o que porta: o que a cultura dele faz com quem o mostra, a má fama e a cautela pesam mais que a vontade de aparecer.</summary>
    public static bool Hides(WorldState world, Npc npc)
    {
        if (!PowerWitness.Reacts(world) || world.CarrierOf(npc.Id) is not { } carrier) return false;
        double dread = 0;
        foreach (var power in PowerEffects.Powers(world, carrier))
            if (PowerWitness.RuleFor(world, npc.Culture.Id, power) is { Reaction: var expected })
                dread += expected.Kind switch
                {
                    PowerReactionKind.Hostility => expected.Strength,
                    PowerReactionKind.Fear => expected.Strength / 2.0,
                    _ => -expected.Strength,
                };
        var p = npc.Personality;
        double score = Math.Clamp(dread, -100, 100) / 100 + Justice.InfamyOf(world, npc.Id.Value, world.CurrentDate.TotalHours).All / 200
            + (p.RiskAversion - 50) / 200.0 - (p.Extroversion + p.Ambition - 100) / 400.0;
        return score > 0.4;
    }

    /// <summary>Entra na briga por outra pessoa: o quanto se importa com ela, o altruísmo e a coragem.</summary>
    public static bool Protects(WorldState world, Npc npc, Npc victim)
    {
        var p = npc.Personality;
        return 0.6 * PossessionWill.CareFor(world, npc, victim) / 100 + 0.5 * p.Altruism / 100 + 0.3 * (100 - p.RiskAversion) / 100 > 0.6;
    }

    /// <summary>Alguém foi ferido: portador acordado e perto que protege vai contra quem feriu, no tempo de reação do revide. Quem
    /// feriu em defesa não chega aqui.</summary>
    internal static void OnWounded(WorldState world, TickContext ctx, Npc aggressor, Npc victim)
    {
        if (!world.Extraordinary.Enabled || !world.FineTime || !world.Players.CombatOn || !aggressor.IsAlive) return;
        foreach (var (state, npc) in world.LivingCarriers())
        {
            if (npc.Id == aggressor.Id || npc.Id == victim.Id || npc.ControllerId is not null || npc.City != victim.City
                || npc.CurrentAction == ActionType.Sleep || npc.Combat is { RetaliateAtMs: > 0 } || PowerCombat.IsHeld(world, npc)
                || !Armed(world, state) || !Near(world, npc, victim) || !Protects(world, npc, victim)
                || PossessionWill.CareFor(world, npc, aggressor) > PossessionWill.CareFor(world, npc, victim)) continue;
            PlayerCombat.ScheduleRetaliation(world, npc, aggressor, world.CurrentDate.TotalMilliseconds, victim);
        }
        _ = ctx;
    }

    private static bool Near(WorldState world, Npc npc, Npc other)
    {
        var a = PlayerGround.PoseOf(world, npc);
        var b = PlayerGround.PoseOf(world, other);
        return Math.Abs(a.X - b.X) <= GuardCells && Math.Abs(a.Y - b.Y) <= GuardCells;
    }

    /// <summary>Tem com que lutar por vontade (dele ou de uma forma que sabe)?</summary>
    private static bool Armed(WorldState world, ExtraordinaryCarrierState carrier)
    {
        foreach (var power in PowerEffects.Powers(world, carrier))
            if (Fights(power)) return true;
        foreach (var (_, form) in PowerForms.All(world, carrier))
            if (PowerForms.Knows(carrier, form) && (form.Effects.Count > 0 || form.Powers.Count > 0)) return true;
        return false;
    }

    private static bool Fights(PowerDescriptor power) =>
        power.Mode is "Active" or "Conditional" && PowerCommands.Harms(power);

    /// <summary>A hora do revide (ou de acudir): assume a forma que ajuda e usa o melhor poder que alcança. Falso = luta como qualquer um
    /// (não tem, não alcança, está em recarga ou prefere não mostrar).</summary>
    internal static bool Answer(WorldState world, TickContext ctx, Npc npc, Npc target, long defends = 0)
    {
        if (Study.SpellCasting.Duel(world, ctx, npc, target)) return true; // #1371
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { IsManifested: true } carrier || !Armed(world, carrier)) return false;
        if (Shy(world, npc, target)) return false;
        long now = world.CurrentDate.TotalMilliseconds;
        Defends(world, npc, target, now);
        var loved = defends > 0 ? world.FindNpc(new NpcId(defends)) : null; // #1158: por quem ele vai
        Transform(world, ctx, npc, loved);
        return npc.IsAlive && Choose(world, ctx, npc, target, loved, out _, out _) is { } power && PowerCommands.Use(world, ctx, npc, power, target.Id, null) is { IsSuccess: true, Value.Applied: true };
    }

    /// <summary>#1426: com o que porta e pode usar agora contra <paramref name="target"/>, a quantos braços iguais aos dele equivale (1 = nada a mais): a força e a resistência que o
    /// poder já dá e, somado a elas, o melhor ataque que alcança, medido pelo soco comum e descontado do que falha. O que está em recarga, sem energia, sem a peça, enfraquecido, ou que ele não quer
    /// mostrar a quem olha, não conta. Só lê.</summary>
    internal static double Backing(WorldState world, TickContext ctx, Npc npc, Npc target)
    {
        double body = 1 / Math.Max(0.1, PowerCombat.Passes(world, npc, ResistMechanic.Impact));
        if (Study.SpellCasting.Dueling(world, ctx, npc, target) is > 0 and var lands) return body + Held * lands;
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { IsManifested: true } carrier) return body;
        body *= Math.Max(1, AttributeMechanic.StrengthMultiplier(world, npc));
        if (!Armed(world, carrier) || Shy(world, npc, target)) return body;
        if (Form(world, ctx, npc, null) is not null) return body + Held;
        if (Choose(world, ctx, npc, target, null, out double worth, out bool binds) is not { } best) return body;
        double blow = binds ? Held : worth / Math.Max(1, world.CrimeRules!.Violence.HarmMean);
        return body + blow * (1 - Math.Clamp(PowerOpportunity.EstimateRisk(PowerEffects.Find(world, best)!), 0, 1));
    }

    private const double Held = 1.5, Hold = 1000; // prender, empurrar ou trocar de forma leva ao braço mais forte que a conta da briga conhece

    /// <summary>Prefere apanhar a mostrar o que é: esconde, está de cara limpa, alguém veria, e a vida ainda não está em jogo. De máscara, quem olha não sabe quem ele é.</summary>
    internal static bool Shy(WorldState world, Npc npc, Npc target) => npc.Health > DesperateHealth && !DoubleLife.Masked(world, npc) && Hides(world, npc) && PowerWitness.AnyoneSees(world, npc, target.Id);

    /// <summary>O que fizer a <paramref name="target"/> agora é defesa, e não agressão; quem começou não se defende de quem devolveu.</summary>
    internal static void Defends(WorldState world, Npc npc, Npc target, long now)
    {
        bool started = PowerCombat.Started(npc, target, now);
        npc.SetCombat((npc.Combat ?? new CombatState()) with { AnswersTo = started ? 0 : target.Id.Value, AnswersUntilMs = started ? 0 : now + PowerCombat.DefenseMs(world) });
    }

    /// <summary>A melhor forma que sabe e pode assumir agora: a de mais reserva e tamanho; sem ganho, fica como está.</summary>
    private static void Transform(WorldState world, TickContext ctx, Npc npc, Npc? loved)
    {
        if (Form(world, ctx, npc, loved) is { } chosen) PowerForms.Switch(world, ctx, npc, chosen);
    }

    private static string? Form(WorldState world, TickContext ctx, Npc npc, Npc? loved)
    {
        var carrier = world.CarrierOf(npc.Id)!;
        // #1361: correr muito, desacelerar o mundo e deixar rastro não ganham briga: a forma que só faz isso não serve aqui
        // #1370: a fraqueza conta contra a forma, não a favor
        static double Worth(PowerFormDescriptor? form) => form is null ? 1 : form.EnergyFactor * form.Scale + form.Powers.Count + form.Effects.Count(e => !e.StartsWith("movement.sprint:", StringComparison.Ordinal)
            && !e.StartsWith("time.scale:", StringComparison.Ordinal) && !e.StartsWith("movement.trail:", StringComparison.Ordinal) && !IsWeak(e)) - form.Effects.Count(IsWeak);
        static bool IsWeak(string effect) => effect.StartsWith(CombatWeakMechanic.Key, StringComparison.Ordinal);
        double best = Worth(PowerEffects.ActiveForm(world, carrier));
        string? chosen = null;
        foreach (var (power, form) in PowerForms.All(world, carrier))
            if (Worth(form) > best && PowerForms.Refusal(world, ctx, npc, form.Id) is null && PowerToll.Accepts(world, ctx, npc, power, form.Costs, loved) > 0) (best, chosen) = (Worth(form), form.Id);
        return chosen;
    }

    /// <summary>O poder para este alvo: quem tem dó, ou já o poupa (<see cref="Mercy"/>), prende em vez de ferir; senão o de mais dano que alcança, sem explosão com gente perto.</summary>
    private static string? Choose(WorldState world, TickContext ctx, Npc npc, Npc target, Npc? loved, out double most, out bool binds)
    {
        bool spares = Mercy.Spares(world, npc, target), gentle = spares || npc.Personality.Agreeableness >= 60;
        string? best = null;
        most = 0;
        binds = false;
        var carrier = world.CarrierOf(npc.Id)!;
        foreach (var power in PowerEffects.Powers(world, carrier))
        {
            if (!Fights(power) || PowerCommands.UseRefusal(world, ctx, npc, power.Id) is not null || PowerToll.Accepts(world, ctx, npc, power, power.Costs, loved) is not (> 0 and var worthIt)) continue;
            double worth = 0;
            bool grabs = false;
            foreach (string effect in PowerEffects.Effects(world, carrier, power, power.Effects))
            {
                if (GrabMechanic.Grab.TryParse(effect, out var grab))
                    (grabs, worth) = (true, PowerCombat.GrabRefusal(world, npc, target, grab) is null && !PowerCombat.IsHeld(world, target) ? Math.Max(worth, gentle ? Hold : 1) : -1);
                else if (PowerShots.TryRead(effect, out var shot))
                    worth = PowerShots.Refusal(world, npc, target, null, shot) is null && !(shot.Kind == PowerShotKind.Burst && Bystanders(world, npc, target, shot.RadiusM))
                        && PowerShots.WouldStrike(world, npc, target, null, shot) is [var only] && only.Id == target.Id // a parede ou outra pessoa no caminho: não atira
                        ? Math.Max(worth, shot.Damage * Edge(shot.Type)) : -1;
                else if (PowerCombat.ContactDamage(effect) is > 0 and var damage)
                    worth = PowerCombat.ReachRefusal(world, npc, target) is null
                        ? Math.Max(worth, damage * Edge(ExtraordinaryMechanicSupport.TrySplitTypedMagnitude(effect, out _, out string type) ? type : "")) : -1;
                if (worth < 0) break;
            }
            worth *= worthIt; // #1158: entre dois que servem, o que cobra menos do corpo
            if (worth > most && (worth >= Hold * worthIt || !spares)) (most, best, binds) = (worth, power.Id, grabs);

            // #1155: contra a fraqueza que ele acredita que o alvo tem, o mesmo dano vale o dobro (o que uma vulnerabilidade de costume dá)
            int Edge(string type) => PowerWeakness.Exploits(world, npc, target, power, type) ? 2 : 1;
        }
        return best;
    }

    private static bool Bystanders(WorldState world, Npc npc, Npc target, double radiusM)
    {
        if (PlayerCombat.MetersBetween(world, npc, target) <= radiusM) return true; // a explosão pegaria ele mesmo
        foreach (var other in world.AliveNpcIndex.Alive)
            if (other.Id != npc.Id && other.Id != target.Id && other.City == target.City && PlayerCombat.MetersBetween(world, other, target) <= radiusM) return true;
        return false;
    }

    /// <summary>Foge com o que porta: salta ou se balança para longe de quem o ataca, ou sobe (voando ou pela parede ao
    /// lado) para fora do alcance dele. Falso = foge
    /// andando.</summary>
    internal static bool Escape(WorldState world, TickContext ctx, Npc npc, Npc from)
    {
        if (!world.Extraordinary.Enabled || !world.FineTime || world.CarrierOf(npc.Id) is not { IsManifested: true } carrier) return false;
        foreach (var power in PowerEffects.Powers(world, carrier))
            foreach (string effect in power.Effects)
            {
                if (!PowerRealtimeLoader.IsWilled(effect) || PowerCommands.UseRefusal(world, ctx, npc, power.Id) is not null
                    || PowerToll.Accepts(world, ctx, npc, power, power.Costs, null) <= 0) continue;
                if (AscendMechanic.Ascend.TryParse(effect, out var ascend))
                {
                    if (PowerMobility.AirOf(world, npc) is null && PowerMobility.PlanAscent(world, npc, power.Id, ascend, ascend.MaxM).IsSuccess)
                        return Applied(PowerCommands.Use(world, ctx, npc, power.Id, null, null, ascend.MaxM));
                    continue;
                }
                if (ClimbMechanic.Climb.TryParse(effect, out var climb))
                {
                    if (PowerMobility.PlanClimb(world, npc, power.Id, climb, null, null).IsSuccess) return Applied(PowerCommands.Use(world, ctx, npc, power.Id, null, null));
                    continue;
                }
                bool leaps = LeapMechanic.Leap.TryParse(effect, out var leap), swings = TetherMechanic.Tether.TryParse(effect, out var tether);
                if (!leaps && !swings) continue;
                if (Farthest(world, npc, from, (leaps ? leap.RangeM : tether.RangeM) * 0.95, cell => leaps
                    ? PowerMobility.PlanLeap(world, npc, power.Id, leap, cell) : PowerMobility.PlanTether(world, npc, power.Id, tether, cell)) is { } landing)
                    return Applied(PowerCommands.Use(world, ctx, npc, power.Id, null, landing));
            }
        return false;
        static bool Applied(Result<PowerUseResult> done) => done is { IsSuccess: true, Value.Applied: true };
    }

    /// <summary>Entre os oito rumos, a mira que faz pousar mais longe de quem ataca (o arco pode parar antes, num prédio); nula se
    /// nenhuma o afasta. A mira nunca sai do mapa: perto da borda ela para na última célula, porque o uso recusa mirar fora (e a pessoa não fugia).</summary>
    private static CellCoord? Farthest(WorldState world, Npc npc, Npc from, double meters, Func<CellCoord, Result<PowerLaunch>> plan)
    {
        var here = PlayerGround.PoseOf(world, npc);
        var threat = PlayerGround.PoseOf(world, from);
        long Gap(CellCoord c) => (long)(c.X - threat.X) * (c.X - threat.X) + (long)(c.Y - threat.Y) * (c.Y - threat.Y);
        long best = Gap(here);
        CellCoord? aim = null;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                int cells = (int)(meters / world.Players.CellM / (dx != 0 && dy != 0 ? Math.Sqrt(2) : 1));
                while (cells > 0 && !world.Map.TryGetCell(new CellCoord(here.X + dx * cells, here.Y + dy * cells), out _)) cells--;
                if (cells <= 0) continue;
                var cell = new CellCoord(here.X + dx * cells, here.Y + dy * cells);
                if (plan(cell) is { IsSuccess: true, Value.Landing: { } landing } && Gap(landing) > best) (best, aim) = (Gap(landing), cell);
            }
        return aim;
    }

    /// <summary>De hora em hora: parado, com menos da metade da reserva e sem ter o que esconder de quem olha, recarrega.</summary>
    internal static void Rest(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.ControllerId is not null || npc.CurrentAction != ActionType.Idle || world.CarrierOf(npc.Id) is not { IsManifested: true } carrier
            || PowerEnergy.DescriptorOf(world, carrier) is not { ChargePerSecond: > 0 }
            || 2 * PowerEnergy.NowMilli(world, carrier) >= PowerEnergy.MaxMilli(world, carrier)
            || Hides(world, npc) && PowerWitness.AnyoneSees(world, npc)) return;
        PowerCommands.Charge(world, ctx, npc, on: true);
    }
}
