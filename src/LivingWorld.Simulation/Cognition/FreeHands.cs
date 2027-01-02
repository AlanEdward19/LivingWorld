using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hearth;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Skills;

namespace LivingWorld.Simulation.Cognition;

/// <summary>O que quem está à toa em casa faz com as mãos (#1428): treina o ofício, cose a roupa de inverno da casa, brinca com a criança, ou nada. Pesa o
/// temperamento, a estação e quem está ali; vale por <see cref="BlockHours"/> horas. Sai do estado do mundo e do sorteio da pessoa: nada a mais fica gravado. O efeito é de sistemas que já
/// existem: a habilidade (produção, oficina própria), a roupa (<see cref="HouseHearth.SewnCentiHours"/>: menos dias presa pelo frio) e o laço com a criança.</summary>
internal static class FreeHands
{
    internal enum Task : byte { None, Craft, Sew, Child }

    // números do modelo
    private const int CraftEvery = 8, BlockHours = 6, ChildFromYears = 1, ChildToYears = 7, SocialAfterPlay = 50; // dos oito em diante ela brinca é com os amigos
    private const double CraftShare = 0.3; // em casa, sem o posto nem a ferramenta, o treino rende menos que o dia de serviço
    private const double GriefStops = 0.3;

    /// <summary>O que a pessoa faz agora, à toa em casa; <see cref="Task.None"/> para quem descansa mesmo, está fora, doente, de luto ou é conduzido.</summary>
    internal static Task Of(WorldState world, Npc npc, out Npc? child)
    {
        child = null;
        if (npc.CurrentAction != ActionType.Idle || !Resolve.On(world) || Objects.HomePlan.Of(world) is not null /* a casa com plano do dia tem os próprios passatempos (#277) */
            || npc.ControlledAction is not null || npc.BodyTask is not null || npc.Household is not { } h || world.FindHousehold(h) is not { IsHomeless: false } home
            || home.Location != npc.CurrentLocation || !world.PopulationRules.IsTradeAge(npc.AgeYears(world.CurrentDate))) return Task.None;
        long now = world.CurrentDate.TotalHours;
        if (HearthNow.Afield(world, npc) || Players.Aftershock.KeepsFromWork(world, npc) /* apanhou hoje */ || Health.SickBehavior.IsBedridden(world, npc.Id) || PsycheMechanic.AffectOf(world, npc, now).Grief >= GriefStops) return Task.None;

        bool light = PersonalRhythm.IsDaylight(world);
        var who = npc.Personality;
        double rest = 0.5 + who.Impulsivity / 100.0;
        double craft = light && npc.Profession != ProfessionType.None ? Math.Max(0, PersonalityWeighting.WeightOf(who, ActionType.Work)) : 0;
        double sew = light && world.HearthOn && world.Hearth?.House(h.Value) is { SewnCentiHours: > 0 } ? 0.4 + who.Conscientiousness / 100.0 : 0;
        child = ChildAt(world, npc, home);
        double play = child is null ? 0 : (who.Altruism + who.Agreeableness) / 100.0;
        double pick = world.Rng.DrawFor("free-hands", unchecked(npc.Id.Value * 1_000_003L + now / BlockHours)) * (rest + craft + sew + play);
        if ((pick -= rest) < 0) return Task.None;
        if ((pick -= craft) < 0) return Task.Craft;
        return pick - sew < 0 ? Task.Sew : child is null ? Task.None : Task.Child;
    }

    /// <summary>A criança da casa que está ali, acordada: a mais nova que já anda atrás dos outros, até os sete anos.</summary>
    private static Npc? ChildAt(WorldState world, Npc npc, Household home)
    {
        Npc? best = null;
        var members = home.Members;
        for (int i = 0; i < members.Count; i++)
        {
            if (members[i] == npc.Id || world.FindNpc(members[i]) is not { IsAlive: true } other || other.CurrentLocation != npc.CurrentLocation
                || other.CurrentAction == ActionType.Sleep || other.ControllerId is not null || other.AgeYears(world.CurrentDate) is not (>= ChildFromYears and <= ChildToYears)) continue;
            if (best is null || other.BirthDate.TotalHours > best.BirthDate.TotalHours) best = other;
        }
        return best;
    }

    /// <summary>O tempo à toa acabou (ou recomeça): o que a pessoa fez nele vale agora.</summary>
    internal static void Spend(WorldState world, Npc npc, SkillsRules? skills, long nowMs)
    {
        double hours = (nowMs - (world.FineTime ? npc.ActionStartedAtMs : npc.ActionStartedAtTick * Domain.Shared.WorldMillis.PerHour)) / (double)Domain.Shared.WorldMillis.PerHour;
        if (hours <= 0) return;
        var task = Of(world, npc, out var child);
        if (task == Task.None) return;
        long now = world.CurrentDate.TotalHours;
        switch (task)
        {
            case Task.Craft when skills is { Enabled: true }:
                // um em cada CraftEvery treinos conta, e vale por todos: o mesmo ganho em média, sem uma cópia das habilidades a cada par de horas
                if (world.Rng.DrawFor("free-hands-craft", unchecked(npc.Id.Value * 1_000_003L + now)) * CraftEvery >= 1) return;
                var rules = world.SkillsFor(skills); // #96: com os ofícios do mundo
                if (!rules.SkillByProfession.TryGetValue(npc.Profession.Id, out var skill)) return;
                npc.GainSkill(skill, SkillPracticeSystem.PracticeGain(world, rules, npc, skill) * CraftEvery * CraftShare * hours / world.ActionCatalog.DurationOf(ActionType.Work), rules.Cap);
                break;
            case Task.Sew:
                if (world.HearthRules is not { } hearth || world.Hearth!.House(npc.Household!.Value.Value) is not { } house) return;
                house.SewnCentiHours = Math.Max(house.SewnCentiHours, Math.Min(house.SewnCentiHours + (int)Math.Round(hours * 100), (int)(hearth.GarmentWorkHours * 100))); // o serão dá o último ponto: o que passasse da peça se perdia
                break;
            case Task.Child:
                double share = Math.Min(1, hours); // no passo fino, minutos de brincadeira valem a parte deles na hora
                KeepCompany(child!, share, now);
                KeepCompany(npc, share, now);
                if (world.FamilyRules.Bonds is not { } bonds || world.Rng.DrawFor("free-hands-bond", unchecked(npc.Id.Value * 1_000_003L + nowMs)) >= share) break;
                RelationshipSystem.Bond(world, world.FamilyRules, bonds, now, npc, child!, sameHousehold: true, RelationshipEventType.Conversation);
                RelationshipSystem.Bond(world, world.FamilyRules, bonds, now, child!, npc, sameHousehold: true, RelationshipEventType.Conversation);
                break;
        }
    }

    /// <summary>Quem brinca em casa tem companhia até <see cref="SocialAfterPlay"/>, a criança como o adulto: o resto vem dos outros. Com a criança cheia até 100, ela nunca sentia falta
    /// de amigo nem saía atrás de um, e a vila perdia esse motivo (<c>motive_evenness</c>).</summary>
    private static void KeepCompany(Npc npc, double share, long now)
    {
        int had = npc.SocialAt(now);
        if (had < SocialAfterPlay) npc.SetSocial(had + (int)Math.Round((SocialAfterPlay - had) * share), now);
    }

    /// <summary>Em palavras, para a ficha e o balão: o que ocupa quem o motor conta como à toa.</summary>
    internal static string? Say(WorldState world, Npc npc)
    {
        if (npc.CurrentAction != ActionType.Idle || !Resolve.On(world) || Objects.HomePlan.Of(world) is not null || npc.ControlledAction is not null) return null;
        long day = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay;
        if (HearthNow.Afield(world, npc)) return HearthNow.GathersToday(world, npc, day) ? "Na mata, catando lenha" : "Na mata, caçando";
        return Of(world, npc, out var child) switch
        {
            Task.Craft => "Treinando o ofício em casa",
            Task.Sew => "Cosendo a roupa de inverno",
            Task.Child => $"Brincando com {child!.Name}",
            _ => null,
        };
    }
}
