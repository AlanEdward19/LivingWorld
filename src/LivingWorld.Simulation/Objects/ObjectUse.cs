using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>Conforto do lar do NPC: magnitude do efeito do objeto da moradia que serve dormir e comer (#47 fatia 3, ADR-0038).
/// Entra no <see cref="Behavior.Decision.DecisionContext"/> como oportunidade; zero = sem objeto (ou sem catálogo).</summary>
public readonly record struct ObjectComfort(float Sleep, float Eat);

/// <summary>Uso de objetos pelo motor: qual objeto da mobília do prédio atende a ação de um NPC, quem pode usá-lo e o efeito
/// que isso tem. Determinístico e sem estado: lê o catálogo do mundo, o domicílio e a moradia do NPC. Sem catálogo, tudo é neutro.</summary>
public static class ObjectUse
{
    /// <summary>Piso do bônus somado: o loader já recusa soma ≤ -1, e este piso garante que um catálogo vindo de snapshot nunca zere o divisor da duração.</summary>
    private const double MinimumBonus = -0.99;

    /// <summary>Primeiro objeto, na ordem da mobília do tipo de prédio, com ponto de uso que atende à ação e que o NPC pode usar.</summary>
    public static ObjectDescriptor? Serving(WorldState world, ObjectCatalog catalog, int buildingTypeId, ActionType action, Npc? npc) =>
        Serving(world, catalog, catalog.FurnishingFor(buildingTypeId), action, npc);

    /// <summary>O mesmo pela mobília do prédio (a da planta desenhada, se há uma: #46).</summary>
    public static ObjectDescriptor? Serving(WorldState world, ObjectCatalog catalog, Domain.Cities.Buildings.Building building, ActionType action, Npc? npc) =>
        Serving(world, catalog, catalog.FurnishingFor(building), action, npc);

    private static ObjectDescriptor? Serving(WorldState world, ObjectCatalog catalog, IReadOnlyList<string> furnishing, ActionType action, Npc? npc)
    {
        // for e não foreach: enumerar IReadOnlyList pela interface aloca um enumerador por chamada (caminho quente do tick)
        for (int i = 0; i < furnishing.Count; i++)
        {
            var descriptor = catalog.Find(furnishing[i]);
            if (descriptor is null) continue;
            var points = descriptor.UsePoints;
            for (int p = 0; p < points.Count; p++)
                if (points[p].Action == (int)action && Allows(world, descriptor, action, npc))
                    return descriptor;
        }

        return null;
    }

    /// <summary>Sem <c>Interactions</c> o objeto serve a quem tem ponto de uso; com elas, só às ações listadas e a quem cumpre os requisitos.</summary>
    public static bool Allows(WorldState world, ObjectDescriptor descriptor, ActionType action, Npc? npc)
    {
        if (descriptor.Interactions is not { Count: > 0 } interactions) return true;
        for (int i = 0; i < interactions.Count; i++)
        {
            var interaction = interactions[i];
            if (interaction.Action != (int)action) continue;
            if (npc is null) return true;
            if (interaction.Profession is int profession && !LivingWorld.Simulation.Population.Trades.TradeWork.Practises(world, npc, profession)) return false;
            if (interaction.SkillId is int skill && npc.Skills.Get(new SkillType(skill)) < (interaction.SkillMin ?? 0)) return false;
            return true;
        }

        return false;
    }

    /// <summary>Magnitude somada dos efeitos do objeto da moradia do NPC que atende à ação (0 sem objeto). Com
    /// <paramref name="mustBeHome"/> o NPC precisa estar na célula de sono do domicílio (vale para a duração); sem ele é a expectativa de conforto.</summary>
    public static double Bonus(WorldState world, Npc npc, ActionType action, bool mustBeHome)
    {
        if (world.ObjectCatalog is not { } catalog) return 0.0;
        string? target = action switch { ActionType.Sleep => ObjectEffectTargets.Sleep, ActionType.Eat => ObjectEffectTargets.Eat, _ => null };
        if (target is null) return 0.0;
        if (npc.Household is not { } householdId || world.FindHousehold(householdId) is not { Dwelling: { } dwelling } household) return 0.0;
        if (mustBeHome && npc.CurrentLocation != household.Location) return 0.0;
        if (world.FindBuilding(dwelling) is not { } building) return 0.0;
        if (Serving(world, catalog, building, action, npc) is not { Effects: { } effects }) return 0.0;

        double sum = 0.0;
        for (int i = 0; i < effects.Count; i++)
            if (effects[i].Target == target)
                sum += effects[i].Magnitude;
        return Math.Max(sum, MinimumBonus);
    }

    /// <summary>Duração da ação em horas: a do catálogo de ações, dividida por (1 + efeito do objeto) para dormir e comer em casa (mínimo 1 h).
    /// Agendador e conclusão usam esta mesma função, então concordam sobre quando a ação termina.</summary>
    public static int DurationHours(WorldState world, Npc npc, ActionType action, ActionCatalog catalog)
    {
        if (action == ActionType.Work && LivingWorld.Simulation.Invention.FishingOuting.HoursFor(world, npc) is { } fishing) return (int)fishing; // #176: a pescaria dura as horas livres
        int baseHours = catalog.DurationOf(action);
        if (action == ActionType.Work && LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.WorkMs(world, npc) is { } shift) return (int)Math.Max(1, LivingWorld.Domain.Shared.WorldMillis.ToHourCeiling(shift)); // #148, #149
        if (action == ActionType.Idle && LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.IdleMs(world, npc, baseHours * LivingWorld.Domain.Shared.WorldMillis.PerHour) is { } idle) return (int)LivingWorld.Domain.Shared.WorldMillis.ToHourCeiling(idle); // #149
        if (action == ActionType.Eat && LivingWorld.Simulation.Behavior.Decision.SelfCare.MealMs(world, npc) is { } meal) baseHours = (int)LivingWorld.Domain.Shared.WorldMillis.ToHourCeiling(meal); // #1390
        if (world.ObjectCatalog is null) return baseHours;
        if (action == ActionType.Sleep && npc.SleepRecoverPerHour > 0) return baseHours; // playtest 7: o sono recupera dormindo (a cama boa sobe mais, não encurta a noite); termina descansado (Rested) ou na hora da rotina
        double bonus = Bonus(world, npc, action, mustBeHome: true);
        return bonus == 0.0 ? baseHours : Math.Max(1, (int)Math.Ceiling(baseHours / (1.0 + bonus)));
    }

    /// <summary>AD-197h: a mesma duração no passo fino, em milissegundos e sem arredondar para a hora (a cama boa encurta o sono em
    /// minutos, não em horas inteiras). Sem objeto, a hora do catálogo.</summary>
    public static long DurationMs(WorldState world, Npc npc, ActionType action, ActionCatalog catalog)
    {
        if (action == ActionType.Work && LivingWorld.Simulation.Invention.FishingOuting.HoursFor(world, npc) is { } fishing) // #176
            return fishing * LivingWorld.Domain.Shared.WorldMillis.PerHour;
        if (action == ActionType.Idle && LivingWorld.Simulation.Crime.CivicDuty.PauseMs(world, npc) is { } pause) return pause; // #1020: a parada da ronda
        long baseMs = (long)catalog.DurationOf(action) * LivingWorld.Domain.Shared.WorldMillis.PerHour;
        if (action == ActionType.Work && LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.WorkMs(world, npc) is { } shift) return Math.Max(LivingWorld.Domain.Shared.WorldMillis.PerSecond, shift); // #148, #149
        if (action == ActionType.Idle && LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.IdleMs(world, npc, baseMs) is { } idle) return idle; // #149
        if (action == ActionType.Eat && LivingWorld.Simulation.Behavior.Decision.SelfCare.MealMs(world, npc) is { } meal) baseMs = meal; // #1390
        if (world.ObjectCatalog is null) return baseMs;
        if (action == ActionType.Sleep && npc.SleepRecoverPerHour > 0) return baseMs;
        double bonus = Bonus(world, npc, action, mustBeHome: true);
        return bonus == 0.0 ? baseMs : Math.Max(LivingWorld.Domain.Shared.WorldMillis.PerSecond, (long)Math.Ceiling(baseMs / (1.0 + bonus)));
    }

    /// <summary>Playtest 7: o nível em que o sono está "descansado" (o teto do lugar de descanso: cama 100, chão menos); só vale para quem recupera dormindo.</summary>
    public static double RestedLevel(WorldState world, Npc npc) =>
        Math.Min(100.0, 100.0 * LivingWorld.Simulation.Behavior.Resolvers.RestPlaceResolver.Resolve(world, npc).RecoveryEfficiency) - 0.5;

    /// <summary>Playtest 7: quem dorme (sono subindo) e se deitou cansado já descansou: a noite acaba aqui, sem esperar a duração máxima. Quem se deitou já descansado (o jogador que
    /// "só deita") não é acordado na hora: a âncora do sono, escrita ao deitar, guarda o nível de partida.</summary>
    public static bool Rested(WorldState world, Npc npc, long nowMs) =>
        npc.SleepRecoverPerHour > 0 && npc.CurrentAction == ActionType.Sleep && npc.SleepNeed.DecayRatePerHour < 0
        && (npc.SleepNeed.ValueAtLastEvent < Math.Min(RestedLevel(world, npc), LivingWorld.Simulation.Players.SkipWatch.Rested) && npc.SleepNeed.ValueAtMs(nowMs) >= RestedLevel(world, npc)
            && nowMs >= NightFloorMs(world, npc) && nowMs >= RestedWake.DozeFloorMs(world, npc) // #280: dormita até a hora de levantar, se o dado manda
            || RestedWake.LiesUntilMs(world, npc) is > 0 and var lies && nowMs >= lies // #280: quem se deitou já descansada (o "só deitar" do dado) acorda na hora de levantar
            || RestedWake.BackToBedUntilMs(world, npc) is > 0 and var back && nowMs >= back); // #284: quem voltou à cama depois do barulho levanta na hora dela, descansada ou não

    /// <summary>#275: o fim mais cedo da noite: o tempo que a cama de sempre levaria (a taxa-base <c>SleepRecoverPerHour</c>, sem o fator da cama) para ir do que o sono era ao se deitar ao descansado. A cama premium recupera mais
    /// depressa (7,2 h caíam para 5,1 h), mas a noite não encurta: o ganho é o humor (<c>MinBed</c> nos momentos) e a taxa maior que cobre o que o dia gastou.</summary>
    public static long NightFloorMs(WorldState world, Npc npc)
    {
        if (npc.SleepRecoverPerHour <= 0) return 0;
        double missing = RestedLevel(world, npc) - npc.SleepNeed.ValueAtLastEvent;
        return npc.SleepNeed.MsOfLastEvent + (long)Math.Ceiling(SleepHours(world, npc, missing) * LivingWorld.Domain.Shared.WorldMillis.PerHour);
    }

    /// <summary>#288: as horas de sono (a cama de sempre) para recuperar <paramref name="missing"/> pontos: a curva da noite do dado (<c>SleepNightHours</c>), ou a taxa linear da pessoa sem ela.</summary>
    public static double SleepHours(WorldState world, Npc npc, double missing) =>
        missing <= 0 || npc.SleepRecoverPerHour <= 0 ? 0
        : world.NeedsRules.SleepNightHours is { Length: > 1 } ? world.NeedsRules.SleepHoursFor(missing) : missing / npc.SleepRecoverPerHour;

    /// <summary>#288: a taxa (pontos por hora, a cama de sempre) da noite de quem se deita com <paramref name="sleep"/>: o que falta para descansar dividido pelas horas da curva. Sem curva, ou já descansada, a taxa linear.</summary>
    public static double NightRate(WorldState world, Npc npc, double sleep)
    {
        if (world.NeedsRules.SleepNightHours is not { Length: > 1 }) return npc.SleepRecoverPerHour;
        double missing = RestedLevel(world, npc) - sleep;
        return SleepHours(world, npc, missing) is > 0 and var hours ? missing / hours : npc.SleepRecoverPerHour;
    }

    /// <summary>#288: o fator da curva sobre a taxa linear da pessoa para a noite de quem se deita com <paramref name="sleep"/> (1 sem a curva: a conta de antes, bit a bit).</summary>
    public static double NightFactor(WorldState world, Npc npc, double sleep) =>
        (world.NeedsRules.SleepNightHours is { Length: > 1 } && npc.SleepRecoverPerHour > 0 ? NightRate(world, npc, sleep) / npc.SleepRecoverPerHour : 1)
        * (npc.Reproduction?.Pregnancy is null ? 1 : PregnancyBody.Factor(world, npc, "rest", world.CurrentDate.TotalMilliseconds)); // #323: no fim da gravidez a noite descansa menos (a barriga, as costas)

    /// <summary>Playtest 7: o instante (ms) em que o sono de quem dorme chega ao descansado; <c>long.MaxValue</c> se não está dormindo recuperando ou se deitou descansado.</summary>
    public static long RestedAtMs(WorldState world, Npc npc, long nowMs)
    {
        if (npc.SleepRecoverPerHour <= 0 || npc.CurrentAction != ActionType.Sleep || npc.SleepNeed.DecayRatePerHour >= 0) return long.MaxValue;
        double level = RestedLevel(world, npc);
        if (npc.SleepNeed.ValueAtLastEvent >= Math.Min(level, LivingWorld.Simulation.Players.SkipWatch.Rested)) return RestedWake.LiesUntilMs(world, npc) is > 0 and var lies ? lies : long.MaxValue;
        double missing = level - npc.SleepNeed.ValueAtMs(nowMs);
        long reach = missing <= 0 ? nowMs : nowMs + Math.Max(1L, (long)Math.Ceiling(missing / -npc.SleepNeed.DecayRatePerHour * LivingWorld.Domain.Shared.WorldMillis.PerHour));
        long end = Math.Max(Math.Max(reach, NightFloorMs(world, npc)), RestedWake.DozeFloorMs(world, npc));
        return RestedWake.BackToBedUntilMs(world, npc) is > 0 and var back && back < end ? Math.Max(back, nowMs) : end; // #284: a volta à cama acaba na hora de levantar
    }

    /// <summary>Nível a que consumir 1 unidade do recurso restaura a necessidade (0–100): o do descritor do recurso no catálogo,
    /// ou 100 (a regra de sempre) sem catálogo, sem descritor ou sem o efeito (#47 fatia 4, ADR-0039). Nunca reduz a necessidade: o chamador usa max.</summary>
    public static int ConsumeLevel(WorldState world, LivingWorld.Domain.Geography.ResourceType resource, string target)
    {
        if (world.ObjectCatalog is not { } catalog || catalog.ForResource(resource.Id) is not { Effects: { } effects }) return 100;
        for (int i = 0; i < effects.Count; i++)
            if (effects[i].Target == target)
                return (int)Math.Round(effects[i].Magnitude, MidpointRounding.AwayFromZero);
        return 100;
    }

    public static ObjectComfort ComfortOf(WorldState world, Npc npc) =>
        world.ObjectCatalog is null
            ? default
            : new ObjectComfort((float)Bonus(world, npc, ActionType.Sleep, mustBeHome: false), (float)Bonus(world, npc, ActionType.Eat, mustBeHome: false));
}
