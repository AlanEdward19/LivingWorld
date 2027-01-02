using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Scheduling;
using Who = LivingWorld.Simulation.Extraordinary.Culture.PowerLegendsLoader.Who;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o grande mestre das escolas e quem chefia o círculo. São moradores: o título cabe a quem mais o merece agora, e outro o toma quando a pessoa morre. O que eles fazem
/// sai das escolhas de sempre; aqui só se diz quem são e o que já dominam.</summary>
internal static class StudyFigures
{
    /// <summary>É esta figura agora?</summary>
    internal static bool Is(WorldState world, Npc npc, string who) => world.PowerStudy?.Commons is { } commons && (who == Who.Head ? commons.Head : commons.Lord) == npc.Id.Value && npc.IsAlive;

    internal static bool Any(WorldState world, Npc npc) => Is(world, npc, Who.Head) || Is(world, npc, Who.Lord);

    internal static Npc? Of(WorldState world, string who) =>
        world.PowerStudy?.Commons is { } commons && (who == Who.Head ? commons.Head : commons.Lord) is { } id && world.FindNpc(new NpcId(id)) is { IsAlive: true } npc ? npc : null;

    /// <summary>Como o povo o chama: o nome que assumiu, ou o dele com o título.</summary>
    internal static string NameOf(StudyFigure figure, Npc npc) => figure.Assumed.Length > 0 ? figure.Assumed : $"{npc.Name}, {figure.Title}";

    internal static StudyFigure? Rule(StudySociety society, string who) => who == Who.Head ? society.Figures?.Head : society.Figures?.Lord;

    /// <summary>No começo e uma vez por dia: o lugar vago vai a quem cabe.</summary>
    internal static void Settle(WorldState world, TickContext ctx, PowerStudyRules rules, StudySociety society, List<Npc> folk)
    {
        if (society.Figures is not { } figures) return;
        if (figures.Head is { } head && !Stays(world, Who.Head) && Wisest(world, rules, society, head, folk) is { } master)
        {
            bool first = StudySocietyLife.Commons(world).Head is null;
            StudySocietyLife.Commons(world).Head = master.Id.Value;
            Master(world, master, rules.Spells.Where(s => !StudyCouncils.Forbidden(society, s.Power)).Select(s => s.Power), head.Skill, ctx.CurrentTick);
            StudySocietyLife.Tell(world, ctx, $"{master.Name} {(first ? "é" : "agora é")} {head.Title}.", master);
            StudySocietyLife.Notify(world, master, $"O povo agora chama você de {head.Title}.");
        }
        if (figures.Lord is not { } lord || Stays(world, Who.Lord) || society is not { Circle: not null, Council: { } council } || Darkest(world, lord, folk) is not { } dark) return;
        bool before = StudySocietyLife.Commons(world).Lord is not null;
        StudySocietyLife.Commons(world).Lord = dark.Id.Value;
        if (StudyPeople.Of(world, dark.Id) is not { Circle: true }) StudyCircles.Join(world, ctx, council, dark, null);
        Master(world, dark, rules.Spells.Select(s => s.Power), lord.Skill, ctx.CurrentTick);
        StudySocietyLife.Tell(world, ctx, before ? $"Dizem que outro tomou o nome de {NameOf(lord, dark)}." : $"{NameOf(lord, dark)}: é esse o nome que se diz baixo. Ninguém sabe quem é, e {society.Circle!.Name} lhe obedece.");
    }

    private static bool Stays(WorldState world, string who) => Of(world, who) is { } npc && StudyPeople.Of(world, npc.Id) is { } page && page.Circle == (who == Who.Lord);

    /// <summary>De quem passou da idade (ou, sem ninguém, dos adultos), fora do círculo: o que o dado nomeia, se está neste mundo; senão quem mais sabe, com preferência para quem é de uma escola.</summary>
    private static Npc? Wisest(WorldState world, PowerStudyRules rules, StudySociety society, StudyFigure figure, List<Npc> folk)
    {
        var able = folk.FindAll(n => n.ControllerId is null && n.AgeYears(world.CurrentDate) >= 25 && StudyPeople.Of(world, n.Id)?.Circle != true && n.Household is not null && !world.IsHeld(n.Id));
        return First(world, figure, able) ?? able.OrderByDescending(n => n.AgeYears(world.CurrentDate) >= figure.FromAgeYears).ThenByDescending(n => society.School(StudyPeople.Of(world, n.Id)?.School) is not null)
            .ThenByDescending(n => rules.Spells.Sum(s => StudyPeople.Skill(world, n.Id, s.Power)) + n.Personality.Altruism * 10).ThenBy(n => n.Id.Value).FirstOrDefault();
    }

    /// <summary>Na primeira vez, o adulto mais ambicioso e frio do povo, de preferência já do círculo; depois, só alguém do círculo toma o nome.</summary>
    private static Npc? Darkest(WorldState world, StudyFigure figure, List<Npc> folk)
    {
        bool taken = world.PowerStudy!.Commons?.Lord is not null;
        bool In(Npc n) => StudyPeople.Of(world, n.Id)?.Circle == true;
        var able = folk.FindAll(n => n.ControllerId is null && n.AgeYears(world.CurrentDate) >= figure.FromAgeYears && n.Household is not null && !Is(world, n, Who.Head) && !world.IsHeld(n.Id) && (!taken || In(n)));
        return (taken ? null : First(world, figure, able)) ?? able.OrderByDescending(In).ThenByDescending(n => n.Personality.Ambition - n.Personality.Altruism).ThenBy(n => n.Id.Value).FirstOrDefault();
    }

    private static Npc? First(WorldState world, StudyFigure figure, List<Npc> able) => figure.Person is { } name ? able.Find(n => n.Name == name) : null;

    private static void Master(WorldState world, Npc npc, IEnumerable<string> powers, int skill, long tick)
    {
        var all = powers.ToList();
        ExtraordinaryStateSystem.Hold(world, npc, all, tick);
        var page = StudyPeople.Edit(world, npc.Id);
        foreach (string power in all) page.Skill[power] = Math.Max(page.Skill.GetValueOrDefault(power), skill);
    }
}
