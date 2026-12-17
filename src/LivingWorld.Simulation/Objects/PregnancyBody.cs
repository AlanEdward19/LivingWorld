using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#323: a gravidez do motor (<c>ReproductiveState.Pregnancy</c>, AD-130) vivida no corpo do sandbox, tudo em dado (<c>Pregnancy</c> do catálogo da casa) e pela semana da gestação; a
/// mesma regra para o jogador e para o NPC. Sem estado novo além da semana da última consulta: o enjoo e a dor nas costas são sintomas (#320) somados a cada leitura (semana × hora do corpo ×
/// força do dia sorteada pela semente), e o que eles fazem (recusar a comida, vomitar, render menos) é a regra de sempre dos sintomas; a bexiga (#301), o sono e a fome de vigília, o passo e o
/// descanso da noite mudam por fator. Perto do parto, a licença do trabalho; nas semanas do dado, a consulta de pré-natal no posto de saúde (#321); a casa reage: o parceiro cozinha para ela e
/// fica com os afazeres. Sem o bloco no catálogo, nada disto roda (o mundo segue byte a byte).</summary>
public static class PregnancyBody
{
    private const long HourMs = WorldMillis.PerHour;

    public static PregnancyRules? RulesOf(WorldState world) => HomeLife.Catalog(world)?.Pregnancy;

    /// <summary>A semana da gestação em <paramref name="ms"/> (contada da última menstruação: a idade da concepção mais o <c>weekOffset</c> do dado); nulo fora da gravidez ou sem o bloco.</summary>
    public static double? Week(WorldState world, Npc npc, long ms) =>
        npc.Reproduction?.Pregnancy is { } p && RulesOf(world) is { } rules ? Week(world, rules, p.ConceivedTick, ms) : null;

    private static double Week(WorldState world, PregnancyRules rules, long conceivedTick, long ms) =>
        rules.WeekOffset + (ms / (double)HourMs - conceivedTick) / (world.Calendar.HoursPerDay * 7.0);

    /// <summary>A pose da gestante parada em pé (à toa, sem tarefa do corpo) com o sintoma do dado acima da linha: as mãos nas costas doídas. Nulo fora disso (o cliente desenha a pose da ação).</summary>
    public static BodyView? ViewOf(WorldState world, Npc npc, long ms)
    {
        if (npc.Reproduction?.Pregnancy is null || RulesOf(world) is not { Pose: { } pose } || npc.BodyTask is not null || npc.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Idle) return null;
        return BodySymptoms.Intensity(world, npc, pose.Symptom, ms) >= pose.Above ? new BodyView(pose.Id, pose.Label, pose.Id, null) : null;
    }

    /// <summary>Quanto a gravidez soma ao sintoma <paramref name="symptom"/> agora (chamado pela leitura dos sintomas, <see cref="BodySymptoms.Intensity(WorldState, Npc, string, long)"/>): o pico de cada
    /// mal do dado vezes a curva pela semana, pela hora do corpo (desde o acordar dela) e pela força do dia; o cheiro do dado (alguém no mesmo prédio no fogão) piora o enjoo.</summary>
    internal static double Peak(WorldState world, Npc npc, string symptom, long ms)
    {
        if (npc.Reproduction?.Pregnancy is not { } p || RulesOf(world) is not { Effects.Count: > 0 } rules) return 0;
        double week = Week(world, rules, p.ConceivedTick, ms), sum = 0;
        long day = ms / (world.Calendar.HoursPerDay * HourMs);
        double hour = -1;
        foreach (var effect in rules.Effects)
        {
            double weekShare = effect.Weeks.ShareAt(week);
            if (weekShare <= 0) continue;
            double peak = 0;
            for (int i = 0; i < effect.Peaks.Count; i++)
                if (effect.Peaks[i].Symptom == symptom) peak = effect.Peaks[i].Peak;
            bool smells = effect.Smell is { } smell && effect.Peaks[0].Symptom == symptom && Smells(world, npc, smell.Uses);
            if (peak <= 0 && !smells) continue;
            double force = effect.DayMin + (effect.DayMax - effect.DayMin) * world.Rng.DrawFor(effect.Id, unchecked(npc.Id.Value * 1_000_003L + day));
            if (effect.Hours is { } hours)
            {
                if (hour < 0) hour = HomeLife.CurveHour(world, npc, ms) * 24.0 / world.Calendar.HoursPerDay;
                sum += peak * weekShare * force * HomeLife.StartLevel(hours, hour);
            }
            else sum += peak * weekShare * force;
            if (smells) sum += effect.Smell!.Add * weekShare * force;
        }

        return sum;
    }

    /// <summary>Alguém da casa dela (ela mesma inclusive) está no mesmo prédio num dos usos do cheiro (o fogão).</summary>
    private static bool Smells(WorldState world, Npc npc, IReadOnlyList<string> uses)
    {
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } home || PlayerGround.InsideBuilding(world, npc) is not { } building) return false;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true, BodyTask: { Action: ObjectUsage.Action, Use: { } use } } m && uses.Contains(use) && (m.Id == npc.Id || PlayerGround.InsideBuilding(world, m) == building)) return true;
        return false;
    }

    /// <summary>O fator do ritmo <paramref name="target"/> agora (<c>bladder</c>, <c>hunger</c>, <c>sleep</c>, <c>walk</c>, <c>rest</c>): o produto dos fatores do dado pela semana; 1 fora da gravidez.</summary>
    public static double Factor(WorldState world, Npc npc, string target, long ms)
    {
        if (npc.Reproduction?.Pregnancy is not { } p || RulesOf(world) is not { Factors.Count: > 0 } rules) return 1;
        double week = Week(world, rules, p.ConceivedTick, ms), factor = 1;
        foreach (var f in rules.Factors)
            if (f.Target == target && f.Weeks.ShareAt(week) is > 0 and var share) factor *= 1 + (f.Factor - 1) * share;
        return factor;
    }

    /// <summary>De hora em hora (pelo <see cref="BodySymptoms.Hourly"/>), para quem já concebeu: a fome e o sono de vigília no ritmo da semana (de volta ao de sempre depois do parto) e a consulta de
    /// pré-natal que venceu.</summary>
    public static void Hourly(WorldState world, TickContext ctx, Npc npc, long ms)
    {
        if (npc.Reproduction is null || !npc.IsAlive || RulesOf(world) is null) return;
        Rate(npc, "hunger", world.NeedsRules.HungerDecayPerHour * Factor(world, npc, "hunger", ms), npc.HungerNeed.DecayRatePerHour, ms);
        Rate(npc, "sleep", world.NeedsRules.SleepDecayPerHour * Factor(world, npc, "sleep", ms), npc.SleepNeed.DecayRatePerHour, ms);
        if (npc.ControllerId is null && PrenatalDue(world, npc, ms) is { } prenatal) Illness.Prenatal(world, ctx, npc, ms, prenatal); // o jogador vai pela ordem "ir ao posto de saúde"
        Cravings.Hourly(world, npc, ms); // #420: o desejo do dia sai no livro da casa
    }

    /// <summary>A consulta de pré-natal do dado que já venceu (a primeira semana do dado depois da última feita), ou nulo.</summary>
    public static PregnancyPrenatal? PrenatalDue(WorldState world, Npc npc, long ms) =>
        RulesOf(world) is { Prenatal: { } prenatal } rules && npc.Reproduction?.Pregnancy is { } p && Due(prenatal, p, Week(world, rules, p.ConceivedTick, ms)) ? prenatal : null;

    private static void Rate(Npc npc, string need, double awake, double current, long ms)
    {
        if (awake > 0 && Math.Abs(npc.AwakeDecayRate(need, current) - awake) > 1e-9) npc.SetAwakeDecayRate(need, awake, ms);
    }

    /// <summary>A próxima consulta do dado (a primeira semana depois da última feita) já chegou.</summary>
    private static bool Due(PregnancyPrenatal prenatal, LivingWorld.Domain.Population.Body.PregnancyState p, double week)
    {
        foreach (var w in prenatal.Weeks)
            if (w > p.PrenatalWeek) return week >= w;
        return false;
    }

    /// <summary>A consulta de pré-natal aconteceu (no posto, pelo <see cref="Illness.ErrandStep"/>): paga o dado e marca a semana; a próxima vem depois dela.</summary>
    internal static void Checked(WorldState world, TickContext ctx, Npc npc, long ms)
    {
        if (RulesOf(world) is not { Prenatal: { } prenatal } rules || npc.Reproduction is not { Pregnancy: { } p } history) return;
        if (prenatal.Fee > 0 && !npc.TryDebitWallet(new Money(prenatal.Fee)).IsSuccess) return;
        if (prenatal.Fee > 0 && npc.Household is { } hid && world.FindHousehold(hid) is { } home && world.FindCity(home.City) is { } city)
        {
            city.CreditTreasury(new Money(prenatal.Fee));
            world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: prenatal.Fee, spending: 0);
        }

        int week = (int)Math.Floor(Week(world, rules, p.ConceivedTick, ms));
        npc.SetReproduction(history with { Pregnancy = p with { PrenatalWeek = Math.Max(week, p.PrenatalWeek + 1) } });
        Tell(world, rules, npc, ms, "prenatal", week, prenatal.Fee);
    }

    /// <summary>A gestante empregada está de licença hoje (a semana do dado chegou): a fração do turno que o empregador paga e se é o primeiro dia de turno dela (o aviso sai uma vez; a gravidez guarda
    /// que já avisou).</summary>
    internal static bool OnLeave(WorldState world, Npc npc, long ms, out double pay, out bool first)
    {
        pay = 0;
        first = false;
        if (RulesOf(world) is not { Leave: { } leave } rules || npc.Reproduction is not { Pregnancy: { } p } history) return false;
        if (Week(world, rules, p.ConceivedTick, ms) < leave.FromWeek) return false;
        pay = leave.Pay;
        first = !p.OnLeave;
        if (first) npc.SetReproduction(history with { Pregnancy = p with { OnLeave = true } });
        return true;
    }

    /// <summary>O texto do aviso da licença (com <c>{who}</c> trocado), ou nulo sem ele no dado.</summary>
    internal static string? LeaveText(WorldState world, Npc npc) => RulesOf(world)?.Texts?.GetValueOrDefault("leave")?.Replace("{who}", npc.GivenName);

    /// <summary>A gestante está poupada dos afazeres (a louça, a roupa): da semana do dado em diante, ou com o enjoo que recusa a comida agora. Fora da gravidez, não.</summary>
    public static bool Spared(WorldState world, Npc npc, long ms) =>
        RulesOf(world) is { Partner: { } partner } && Week(world, npc, ms) is { } week && (week >= partner.ChoresFromWeek || BodySymptoms.Refusing(world, npc, "hunger", ms) is not null);

    /// <summary>A gestante poupada com o marido em casa: a roupa que vai faltar fica para ele (ela só a lava com ele fora). Fora da gravidez, ou sem o marido em casa, não.</summary>
    public static bool LeavesToPartner(WorldState world, Npc npc, long ms) =>
        npc.Spouse is { } sid && world.FindNpc(sid) is { IsAlive: true } mate && mate.Household == npc.Household && Spared(world, npc, ms) && CriticalNeeds.AtHomeNow(world, mate);

    /// <summary>A gestante desta casa por quem <paramref name="npc"/> cozinha agora: a esposa grávida no mesmo prédio, com fome abaixo do dado e sem o enjoo que recusa a comida. #420: ou com o
    /// desejo de hoje (um tipo que vai ao fogão) cru em casa e ainda sem a refeição dele pronta (<paramref name="craving"/>: ele cozinha o desejado mesmo com outra refeição pronta). Nulo se não há.</summary>
    public static Npc? CooksFor(WorldState world, Npc npc, long ms) => CooksFor(world, npc, ms, out _);

    public static Npc? CooksFor(WorldState world, Npc npc, long ms, out bool craving)
    {
        craving = false;
        if (RulesOf(world) is not { Partner: { } partner } || npc.Spouse is not { } sid || world.FindNpc(sid) is not { IsAlive: true, Reproduction.Pregnancy: not null } wife || wife.Household != npc.Household) return null;
        if (PlayerGround.InsideBuilding(world, wife) is not { } building || PlayerGround.InsideBuilding(world, npc) != building) return null;
        if (BodySymptoms.Refusing(world, wife, "hunger", ms) is not null) return null;
        if (Cravings.Wanted(world, wife, ms) is { Cook: true } kind && world.FindHousehold(npc.Household!.Value) is { } home && RawOnly(world, home, kind.Id, ms))
        {
            craving = true;
            return wife;
        }

        return (HomeLife.Value(world, wife, "hunger", ms) ?? 100) >= partner.CookBelow ? null : wife;
    }

    /// <summary>#420: o tipo está em casa só cru (o alimento com os tipos), sem a refeição dele pronta.</summary>
    private static bool RawOnly(WorldState world, LivingWorld.Domain.Population.Family.Household home, string kind, long ms)
    {
        long all = FoodSpoilage.KindStock(world, home, kind, ms);
        return all > 0 && Cravings.KindsItem(world) is { } raw && FoodSpoilage.KindStock(world, home, kind, ms, raw.Resource) == all;
    }

    /// <summary>O parceiro começou a cozinhar para ela: o aviso no livro da casa.</summary>
    internal static void Cooked(WorldState world, Npc cook, Npc wife, long ms, bool craving = false)
    {
        if (RulesOf(world) is not { } rules) return;
        if (Cravings.Wanted(world, wife, ms) is { Cook: true } kind && (craving || world.FindHousehold(cook.Household!.Value) is { } home && RawOnly(world, home, kind.Id, ms))) Tell(world, rules, cook, ms, "cookedCraving", 0, 0, wife.GivenName, kind.Name);
        else Tell(world, rules, cook, ms, "cooked", 0, 0, wife.GivenName);
    }

    internal static void Tell(WorldState world, PregnancyRules rules, Npc npc, long ms, string key, int week, long coins, string other = "", string food = "")
    {
        if (rules.Texts?.GetValueOrDefault(key) is not { } text || CareerWork.CatalogOf(world) is not { } careers) return;
        text = text.Replace("{who}", npc.GivenName).Replace("{her}", other).Replace("{food}", food).Replace("{week}", week.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("{coins}", coins.ToString(System.Globalization.CultureInfo.InvariantCulture));
        world.CareersLedger().Notify(ms, npc.Id.Value, npc.Household?.Value ?? 0, "pregnancy-" + key, text, coins, null, careers.Rules.NoticeKeep);
        world.CareersChanged();
    }
}
