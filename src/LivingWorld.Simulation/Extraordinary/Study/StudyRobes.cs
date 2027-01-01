using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using Who = LivingWorld.Simulation.Extraordinary.Culture.PowerLegendsLoader.Who;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o que o povo veste. A veste é comprada e gasta como as outras peças (<see cref="StudyKits"/>); qual é, e se está no corpo agora, é conta do que a pessoa é e de onde
/// está: quem só vive entre o povo anda sempre com ela; quem também vive entre os de fora a põe no chão do povo; na escola, é a da casa.</summary>
public static class StudyRobes
{
    private const int AdultYears = 18, Likes = 3;
    private const long DeedMs = 600_000;

    /// <summary>A veste como peça de comprar; nula se este povo não tem uma.</summary>
    internal static StudyKit? Kit(PowerStudyRules rules) => rules.Society?.Robes is { } robes ? new StudyKit(robes.Name, robes.FromAgeYears, false, robes.Shop, robes.Price, "", false) : null;

    internal static bool Is(PowerStudyRules rules, StudyKit kit) => rules.Society?.Robes?.Name == kit.Artifact;

    internal static bool Has(WorldState world, Npc npc) => StudyPeople.Of(world, npc.Id)?.RobeUntilTick > world.CurrentDate.TotalHours;

    /// <summary>Uma veste nova; a do começo já tem algum uso.</summary>
    internal static void Hand(WorldState world, TickContext ctx, StudyWardrobe robes, Npc npc, bool opening)
    {
        long lasts = (long)robes.Days * world.Calendar.HoursPerDay;
        if (opening) lasts -= (long)(lasts * 0.8 * ctx.OneShot($"study-robe-{npc.Id.Value}").NextDouble());
        StudyPeople.Edit(world, npc.Id).RobeUntilTick = world.CurrentDate.TotalHours + Math.Max(1, lasts);
    }

    /// <summary>O que esta pessoa veste agora do povo; nulo = a roupa comum.</summary>
    public static StudyGarb? Of(WorldState world, Npc npc)
    {
        if (world.PowerStudy is null || StudyPeople.Rules(world) is not { Society: { Robes: { } robes } society } rules || npc.CurrentAction == ActionType.Sleep || !StudyPeople.Folk(world, rules, npc)) return null;
        int age = npc.AgeYears(world.CurrentDate);
        if (!(age < robes.FromAgeYears ? ParentHas(world, npc) : Has(world, npc))) return null;
        var page = StudyPeople.Of(world, npc.Id);
        bool ground = OnGround(rules, PlayerGround.PoseOf(world, npc));
        if (page is { Circle: true } && Dark(world, npc, page) && Worn(robes, StudyFigures.Is(world, npc, Who.Lord) ? Who.Lord : Who.Circle) is { } dark) return Cut(dark);
        if (!ground && !Apart(world, rules, npc)) return null;
        if (StudyFigures.Is(world, npc, Who.Head) && Worn(robes, Who.Head) is { } great) return Cut(great);
        return Dressed(world, society, robes, npc);
    }

    /// <summary>A da casa para quem estuda, a do ofício para quem tem posto, a do gosto para os outros.</summary>
    private static StudyGarb Dressed(WorldState world, StudySociety society, StudyWardrobe robes, Npc npc)
    {
        int age = npc.AgeYears(world.CurrentDate);
        var page = StudyPeople.Of(world, npc.Id);
        if (age < AdultYears && society.School(page?.School) is { } school && StudySchools.HouseOf(society, page) is { } house)
        {
            var colors = (house.Colors ?? robes.Palette[Turn(society, house) % robes.Palette.Count]).Split('/');
            return new StudyGarb($"{robes.Uniform.Name}, {school.Name}, {house.Name}", robes.Uniform.Cloth, colors[0], robes.Uniform.Hat, robes.Uniform.Cape, colors[1]);
        }
        if (npc.Employer is { } job && world.FindWorkplace(job) is { } post)
            foreach (var style in robes.Styles) if (style.Places.Contains(post.LocationType.Id)) return Cut(style);
        return Cut(Liked(robes, npc));
    }

    /// <summary>Como sairia numa foto: a veste dele, mesmo que agora esteja de roupa comum; quem é do círculo não posa com a do círculo.</summary>
    internal static StudyGarb? Portrait(WorldState world, PowerStudyRules rules, Npc npc)
    {
        if (rules.Society is not { Robes: { } robes } society || !StudyPeople.Folk(world, rules, npc)) return null;
        return StudyFigures.Is(world, npc, Who.Head) && Worn(robes, Who.Head) is { } great ? Cut(great) : Dressed(world, society, robes, npc);
    }

    /// <summary>A roupa de quem tem o rosto coberto: a de quem chefia o círculo.</summary>
    internal static StudyGarb? Masked(StudySociety society) => society.Robes is { } robes && (Worn(robes, Who.Lord) ?? Worn(robes, Who.Circle)) is { } dark ? Cut(dark) : null;

    private static StudyGarb Cut(StudyRobe robe) => new(robe.Name, robe.Cloth, robe.Trim, robe.Hat, robe.Cape);

    private static StudyRobe? Worn(StudyWardrobe robes, string who)
    {
        foreach (var style in robes.Styles) if (style.Who == who) return style;
        return null;
    }

    /// <summary>Dos modelos que pedem um traço, um dos que mais se dão com ela: sempre o mesmo.</summary>
    private static StudyRobe Liked(StudyWardrobe robes, Npc npc)
    {
        var fit = robes.Styles.Where(s => s.Trait is not null).OrderByDescending(s => StudySocietyLife.Trait(npc, s.Trait!)).Take(Likes).ToList();
        return fit[(int)(npc.Id.Value % fit.Count)];
    }

    /// <summary>A posição da casa entre todas as do povo: duas casas não repetem a cor enquanto houver cor.</summary>
    private static int Turn(StudySociety society, StudyHouse house)
    {
        int turn = 0;
        foreach (var school in society.Schools)
            foreach (var other in school.Houses)
            {
                if (other.Id == house.Id) return turn;
                turn++;
            }
        return 0;
    }

    private static bool OnGround(PowerStudyRules rules, CellCoord at)
    {
        for (int i = 0; i < rules.Hidden.Count; i++) if (rules.Hidden[i].Has(at)) return true;
        return false;
    }

    /// <summary>Só vive entre o povo: em casa não há ninguém de fora, e o trabalho, se tem um, é no chão do povo.</summary>
    private static bool Apart(WorldState world, PowerStudyRules rules, Npc npc)
    {
        if (npc.Employer is { } job && world.FindWorkplace(job) is { } post && !OnGround(rules, post.Location)) return false;
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home) return false;
        foreach (var member in home.Members)
            if (!StudyPeople.Has(world, member, rules.Folk.Power) && world.FindNpc(member) is { IsAlive: true }) return false;
        return true;
    }

    private static bool ParentHas(WorldState world, Npc npc)
    {
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home) return false;
        foreach (var member in home.Members)
            if (world.FindNpc(member) is { IsAlive: true } other && other.AgeYears(world.CurrentDate) >= AdultYears && Has(world, other)) return true;
        return false;
    }

    /// <summary>Quem é do círculo cobre o rosto logo depois de lançar, ou de noite na rua.</summary>
    private static bool Dark(WorldState world, Npc npc, StudyPerson page) =>
        page.CastAtMs > 0 && world.CurrentDate.TotalMilliseconds - page.CastAtMs < DeedMs || npc.Interior is null && world.CurrentDate.TotalHours % world.Calendar.HoursPerDay is >= 21 or < 5;
}
