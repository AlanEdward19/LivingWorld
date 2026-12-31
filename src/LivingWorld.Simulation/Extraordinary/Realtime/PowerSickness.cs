using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Skills;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#1323: a dose que adoece (<c>Origins.Exposures[].Sickness</c>). Enquanto a dose passa do ponto do dado, o corpo perde saúde por dia, até morrer se ninguém fizer nada.
/// Quem adoece, e quem mora com ele, desconfia de alguma coisa, às vezes da errada; quem acerta tira o objeto de perto da casa ou para de ir aonde ele está, e a dose some com os
/// dias. Quem sabe tratar tira parte dela. Sem o bloco no dado, nada disto roda.</summary>
internal static class PowerSickness
{
    internal const string Token = "dose.sickness", DeathCause = "exposição", Mistaken = "?";
    private const int AskHour = 9; // uma vez por dia: a pessoa e a casa pensam no assunto e procuram quem trate
    private const int AdultYears = 16;
    private const double KindEnough = 50;

    internal static (PowerExposure Exposure, PowerSicknessRule Rule)? RuleOf(PowerOriginRules rules, string type)
    {
        foreach (var exposure in rules.Exposures)
            if (exposure.Type == type) return exposure.Sickness is { } sickness ? (exposure, sickness) : null;
        return null;
    }

    /// <summary>Uma hora de quem tem dose: o que ela faz no corpo e o que as pessoas fazem com isso.</summary>
    internal static void Hourly(WorldState world, TickContext ctx, PowerOriginRules rules)
    {
        if (!Any(rules) || world.PowerOrigins is not { Doses.Count: > 0 } origins) return;
        foreach (var dose in origins.Doses.ToArray())
        {
            if (RuleOf(rules, dose.Type) is not var (exposure, rule) || world.FindNpc(new NpcId(dose.NpcId)) is not { IsAlive: true, IsAway: false } npc) continue;
            bool ill = PowerEmissions.Left(world, dose, exposure, ctx.CurrentTick) >= rule.From;
            if (ill != dose.Ill)
            {
                dose.Ill = ill;
                Tell(ctx, npc, dose, ill ? "adoeceu" : "melhorou");
            }
            if (!ill) continue;
            long hour = ctx.CurrentTick, day = world.Calendar.HoursPerDay;
            if (hour % day == AskHour)
            {
                if (dose.Blames is null or Mistaken || dose.Blames != dose.From) Suspect(world, ctx, npc, dose, rule);
                if (dose.Blames is { } culprit && culprit != Mistaken) CastOut(world, ctx, npc, culprit);
                if (rule.Care is { } care) Treat(world, ctx, npc, dose, care);
            }
            long points = (long)Math.Floor(rule.HealthPerDay * (hour + 1) / day) - (long)Math.Floor(rule.HealthPerDay * hour / day);
            if (points > 0) PowerWeakness.Hurt(world, ctx, npc, points, DeathCause);
        }
    }

    private static bool Any(PowerOriginRules rules)
    {
        for (int i = 0; i < rules.Exposures.Count; i++)
            if (rules.Exposures[i].Sickness is not null) return true;
        return false;
    }

    /// <summary>A dose que já passou fica no livro enquanto a pessoa ainda se lembra do que lhe fez mal.</summary>
    internal static bool Remembers(WorldState world, PowerDose dose, PowerExposure exposure, long tick) =>
        exposure.Sickness is { } rule && dose.Blames is not null && tick - dose.BlamedTick < rule.AvoidDays * world.Calendar.HoursPerDay;

    // --- desconfiar ---

    /// <summary>O doente e os adultos acordados da casa dele pensam no que mudou. Quem desconfiou da coisa errada, ou foi alcançado por outra, pensa de novo no dia seguinte, porque a doença segue.</summary>
    private static void Suspect(WorldState world, TickContext ctx, Npc npc, PowerDose dose, PowerSicknessRule rule)
    {
        var rng = ctx.OneShot($"dose-blame-{npc.Id.Value}-{dose.Type}-{ctx.CurrentTick}");
        Npc? who = rng.NextDouble() * 100 < rule.NoticePercent ? npc : null;
        if (who is null && npc.Household is { } id && world.FindHousehold(id) is { } home)
            foreach (var member in home.Members)
                if (member != npc.Id && world.FindNpc(member) is { IsAlive: true, IsAway: false } other && other.AgeYears(world.CurrentDate) >= AdultYears
                    && rng.NextDouble() * 100 < rule.NoticePercent / 2) // vê a pessoa só parte do dia
                {
                    who = other;
                    break;
                }
        if (who is null) return;
        string blamed = rng.NextDouble() * 100 < rule.MistakePercent ? Mistaken : dose.From ?? Mistaken;
        if (blamed == Mistaken && dose.Blames is not null) return; // o palpite errado não apaga o que já sabia
        (dose.Blames, dose.BlamedTick) = (blamed, ctx.CurrentTick);
        Tell(ctx, npc, dose, blamed == Mistaken ? "culpou outra coisa" : "desconfiou", $"{who.Id.Value}");
    }

    // --- tirar de perto ---

    /// <summary>A coisa que faz mal está na casa: alguém a leva para longe de todas as casas. Quem recebe poder dela só a larga se for o próprio doente ou se importar com ele, e quem um
    /// jogador conduz decide por si.</summary>
    private static void CastOut(WorldState world, TickContext ctx, Npc npc, string emitterId)
    {
        if (npc.Household is not { } home || PowerEmissions.EmitterOf(world, emitterId) is not { } emitter
            || PowerFormTokens.Emission(emitter.Source) is not { IsSuccess: true, Value: { Kind: PowerEmissionKind.Artifact, Key: var artifact } }) return;
        foreach (var state in world.PowerOrigins!.Artifacts.Where(a => a.ArtifactId == artifact).ToList())
        {
            if (PowerArtifacts.HomeOf(world, state)?.Home.Id != home) continue;
            if (world.FindNpc(new NpcId(state.BearerId)) is { } bearer && (bearer.ControllerId is not null
                || state.Bonded && bearer.Id != npc.Id && bearer.Personality.Altruism < KindEnough)) continue;
            if (Far(world, emitter) is { } at && PowerArtifacts.CastOut(world, ctx, state, at)) Tell(ctx, npc, emitter.Type, "levou para longe", artifact);
        }
    }

    /// <summary>O chão mais perto da cidade de onde a coisa não alcança casa nenhuma.</summary>
    private static CellCoord? Far(WorldState world, PowerEmitter emitter)
    {
        double reach = emitter.RadiusM / world.Players.CellM + 1;
        for (int cells = (int)Math.Ceiling(reach); cells <= PowerFormTokens.MaxNearCells; cells += 4)
            if (PowerPlaces.Near(world, cells, emitter.Id, ground: true) is { } at
                && !world.Households.Any(h => !h.IsEmpty && Within(h.Location, at, reach))) return at;
        return null;
    }

    private static bool Within(CellCoord a, CellCoord b, double cells) => (double)(a.X - b.X) * (a.X - b.X) + (double)(a.Y - b.Y) * (a.Y - b.Y) <= cells * cells;

    // --- ficar longe ---

    /// <summary>Aonde vai, no tempo livre, quem sabe o que lhe faz mal e está ao alcance dele: para casa ou, se a casa também está, ao chão mais perto que não está. Nulo = não é por isso
    /// que ele sai.</summary>
    internal static CellCoord? Away(WorldState world, Npc npc)
    {
        if (npc.ControllerId is not null || world.Extraordinary.Origins is not { Exposures.Count: > 0 } rules || !Any(rules) || world.PowerOrigins is not { Doses: { Count: > 0 } doses }) return null;
        foreach (var dose in doses)
        {
            if (dose.NpcId != npc.Id.Value || dose.Blames is not { } culprit || culprit == Mistaken || !PowerEmissions.Reaches(world, culprit, npc.CurrentLocation)) continue;
            if (npc.Household is { } id && world.FindHousehold(id) is { IsHomeless: false } home && !PowerEmissions.Reaches(world, culprit, home.Location)) return home.Location;
            var from = npc.CurrentLocation;
            int most = (int)Math.Ceiling(PowerEmissions.EmitterOf(world, culprit)!.RadiusM / world.Players.CellM) * 2 + 1;
            for (int far = 1; far <= most; far++)
                for (int y = from.Y - far; y <= from.Y + far; y++)
                    for (int x = from.X - far; x <= from.X + far; x += Math.Abs(y - from.Y) == far ? 1 : 2 * far)
                        if (new CellCoord(x, y) is var cell && world.Map.TryGetCell(cell, out _) && !PowerEmissions.Reaches(world, culprit, cell) && !BuildingGroundIndex.Covered(world, cell)
                            && PlayerGround.Walkable(world, cell) && RestPlaceResolver.IsReachable(world.Map, from, cell)) return cell;
        }
        return null;
    }

    // --- tratar ---

    /// <summary>Quem mais sabe na cidade, e está livre, tira parte da dose, pela paga. Quem um jogador conduz gasta o dele quando pedir.</summary>
    private static void Treat(WorldState world, TickContext ctx, Npc npc, PowerDose dose, PowerCareRule care)
    {
        if (npc.ControllerId is null && HealerFor(world, npc, care) is var (healer, fee) && npc.Wallet.Amount >= fee) Cure(world, ctx, npc, dose, care, healer, fee);
    }

    private static (Npc Healer, long Fee)? HealerFor(WorldState world, Npc npc, PowerCareRule care)
    {
        var skill = new SkillType(care.Skill);
        Npc? healer = null;
        foreach (var other in world.AliveNpcIndex.Alive) // em ordem de id: empate fica com o menor
            if (other.Id != npc.Id && other.City == npc.City && other.ControllerId is null && !other.IsAway && !world.IsHeld(other.Id) && other.Skills.Get(skill) >= care.Level
                && (healer is null || other.Skills.Get(skill) > healer.Skills.Get(skill))) healer = other;
        if (healer is null || world.IsHeld(npc.Id)) return null;
        return (healer, healer.Household is { } home && home == npc.Household ? 0 : care.Fee);
    }

    private static void Cure(WorldState world, TickContext ctx, Npc npc, PowerDose dose, PowerCareRule care, Npc healer, long fee)
    {
        var skill = new SkillType(care.Skill);
        if (fee > 0)
        {
            npc.TryDebitWallet(new Money(fee));
            healer.CreditWallet(new Money(fee));
        }
        dose.Milli = (long)Math.Round(dose.Milli * (1 - care.CutsPercent / 100 * healer.Skills.Get(skill) / 100));
        healer.GainSkill(skill, SkillPracticeSystem.PracticeGain(world, world.TradesOf(ScenarioRunner.DefaultSkillsRules), healer, skill), 100);
        Tell(ctx, npc, dose, "tratou", $"{healer.Id.Value}");
    }

    // --- quem um jogador conduz ---

    internal const string CareVerb = "care-sick";
    private const int SkipStopsAt = 5; // a saúde perdida que tira do tempo acelerado quem adoeceu nele

    /// <summary>A pior dose que o tem doente agora, e a regra dela; nulo se nada disso o adoece.</summary>
    private static (PowerDose Dose, PowerSicknessRule Rule)? WorstOf(WorldState world, Npc npc)
    {
        if (world.Extraordinary is not { Enabled: true, Origins: { } rules } || world.PowerOrigins is not { Doses: { Count: > 0 } doses }) return null;
        (PowerDose Dose, PowerSicknessRule Rule)? worst = null;
        foreach (var dose in doses)
            if (dose.Ill && dose.NpcId == npc.Id.Value && RuleOf(rules, dose.Type) is var (_, rule) && (worst is not { } had || rule.HealthPerDay > had.Rule.HealthPerDay)) worst = (dose, rule);
        return worst;
    }

    /// <summary>O que o corpo doente sente, sem dizer de quê: descobrir a causa é com ele.</summary>
    internal static string? Feels(WorldState world, Npc npc) => WorstOf(world, npc) is not { } sick ? null
        : "Perigo: você está doente, com enjoo e sem forças, e piora a cada dia. " + (sick.Rule.Care is { } care && HealerFor(world, npc, care) is not null ? "Peça a quem saiba tratar." : "Alguma coisa por onde você anda faz mal.");

    /// <summary>Adoeceu, ou piorou bastante, com o tempo acelerado: o jogador precisa saber antes de seguir.</summary>
    internal static bool Worsens(WorldState world, Npc npc, int healthBefore) => healthBefore - npc.Health >= SkipStopsAt && WorstOf(world, npc) is not null;

    /// <summary>O pedido que cabe agora: quem trata e quanto cobra; nulo se não está doente, se ninguém sabe ou se já foi tratado hoje.</summary>
    internal static string? CareOffer(WorldState world, Npc npc) => Care(world, npc) is not var (_, _, healer, fee) ? null
        : $"Pedir a {healer.Name} que trate você" + (fee > 0 ? $" ({fee} moedas)" : "");

    private static (PowerDose Dose, PowerCareRule Care, Npc Healer, long Fee)? Care(WorldState world, Npc npc) =>
        WorstOf(world, npc) is { Rule.Care: { } care, Dose: var dose } && !(world.CurrentDate.TotalHours - dose.TreatedTick < world.Calendar.HoursPerDay)
            && HealerFor(world, npc, care) is var (healer, fee) ? (dose, care, healer, fee) : null;

    /// <summary>O jogador pediu: a mesma regra dos outros, uma vez por dia. O erro diz por que não.</summary>
    internal static (string? No, string Done) AskCare(WorldState world, TickContext ctx, Npc npc)
    {
        if (Care(world, npc) is not var (dose, care, healer, fee)) return ("ninguém pode tratar você agora", "");
        if (npc.Wallet.Amount < fee) return ($"{healer.Name} cobra {fee} moedas, e você tem {npc.Wallet.Amount}", "");
        Cure(world, ctx, npc, dose, care, healer, fee);
        dose.TreatedTick = ctx.CurrentTick;
        return (null, $"{healer.Name} tratou você: o enjoo cede um pouco. Longe do que lhe faz mal, passa.");
    }

    private static void Tell(TickContext ctx, Npc npc, PowerDose dose, string what, string who = "") => Tell(ctx, npc, dose.Type, what, who);

    private static void Tell(TickContext ctx, Npc npc, string type, string what, string who) =>
        ctx.LogEvent(WorldEventKind.ExtraordinaryEffectApplied, $"{npc.Id.Value}|{Token}|{type}|{what}|{who}", PowerRealtimeSystem.SystemName);
}
