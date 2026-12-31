using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o que quem joga pede na roda «Sua vida»: ver o que sabe, comprar a peça, pôr uma poção no fogo, beber, apagar o que alguém viu.</summary>
internal static class StudyWheel
{
    private const string Grades = "study-grades", Buy = "study-buy", Brew = "study-brew", Drink = "study-drink", Erase = "study-erase";
    private const int ShopCells = 8;

    internal static bool Owns(string head) => head is Grades or Buy or Brew or Drink or Erase;

    internal static void ForSelf(WorldState world, Npc npc, List<OfferUse> uses)
    {
        if (world.PowerStudy is null || StudyPeople.Rules(world) is not { } rules || !StudyPeople.Folk(world, rules, npc)) return;
        void Add(string verb, string text) => uses.Add(new OfferUse(verb, text, 0, null, false));
        Add(Grades, "Ver o que você já sabe de magia");
        foreach (var kit in rules.Kits)
            if (StudyKits.Lacks(world, npc, kit) && AtShop(world, npc, kit)) Add($"{Buy}:{kit.Artifact}", kit.Price > 0 ? $"Comprar {kit.Artifact} ({kit.Price} moedas)" : $"Pegar {kit.Artifact}");
        if (StudyPeople.Of(world, npc.Id) is not { } page) return;
        foreach (var brew in rules.Brews)
        {
            if (page.Skill.ContainsKey(brew.Id) && page.Brewing is null) Add($"{Brew}:{brew.Id}", $"Preparar {brew.Name}");
            if (page.Flasks?.Count(f => f.Brew == brew.Id) is > 0 and var left) Add($"{Drink}:{brew.Id}", $"Beber {brew.Name} ({left})");
        }
    }

    internal static void WithPerson(WorldState world, Npc npc, Npc other, List<OfferUse> uses)
    {
        if (world.PowerStudy is { Secrets.Count: > 0 } && StudyPeople.Rules(world) is { } rules && StudySecrets.CanErase(world, rules, npc) && StudySecrets.Remembers(world, other.Id))
            uses.Add(new OfferUse(Erase, "Apagar o que viu de magia", 0, null, false));
    }

    /// <summary>Perto da loja que vende a peça; se o mundo não tem nenhuma, a encomenda sai de qualquer lugar.</summary>
    private static bool AtShop(WorldState world, Npc npc, StudyKit kit)
    {
        var at = PlayerGround.PoseOf(world, npc);
        bool any = false;
        foreach (var shop in world.Workplaces)
        {
            if (shop.Closed || shop.LocationType.Id != kit.Shop) continue;
            any = true;
            if (Math.Abs(shop.Location.X - at.X) <= ShopCells && Math.Abs(shop.Location.Y - at.Y) <= ShopCells) return true;
        }
        return !any;
    }

    internal static Result<string> Do(WorldState world, TickContext ctx, Npc npc, Npc? other, string head, string arg)
    {
        if (StudyPeople.Rules(world) is not { } rules) return Result<string>.Fail($"{PlayerCommands.Conflict} isto não cabe agora");
        switch (head)
        {
            case Grades: return Result<string>.Ok($"done|{Report(world, rules, npc)}");
            case Buy: return Said(StudyKits.Buy(world, ctx, npc, rules.Kits.First(k => k.Artifact == arg)), $"Você agora tem {arg}.");
            case Brew:
                var brew = rules.Brew(arg)!;
                return Said(StudyBrews.Start(world, ctx, npc, brew), $"O caldeirão está no fogo: {brew.Name}.");
            case Drink: return Said(StudyBrews.Drink(world, ctx, npc, arg), $"Você bebeu {rules.Brew(arg)!.Name}.");
            default:
                StudySecrets.Erase(world, ctx, npc, other!);
                return Said(null, $"{other!.Name} não se lembra mais do que viu.");
        }
    }

    private static Result<string> Said(string? why, string text) => why is null ? Result<string>.Ok($"done|{text}") : Result<string>.Fail($"{PlayerCommands.Conflict} {why}");

    private static string Report(WorldState world, PowerStudyRules rules, Npc npc)
    {
        if (StudyPeople.Of(world, npc.Id) is not { Skill.Count: > 0 } page) return $"Você ainda não aprendeu nada.{Next(world, rules, npc)}";
        var lines = page.Skill.Select(s => $"{(rules.Spell(s.Key) is { Word.Length: > 0 } spell ? $"{Realtime.PowerEffects.Find(world, s.Key)?.Name ?? s.Key} («{spell.Word}»{(spell.Gesture.Length > 0 ? $", {spell.Gesture}" : "")})" : rules.Brew(s.Key)?.Name ?? s.Key)}: {s.Value / 10}%");
        return $"Aulas: {page.LessonHours} h. {string.Join("; ", lines)}.{Next(world, rules, npc)}";
    }

    /// <summary>A próxima aula em que a pessoa cabe: qual, quando e onde fica.</summary>
    private static string Next(WorldState world, PowerStudyRules rules, Npc npc)
    {
        int hpd = world.Calendar.HoursPerDay, hour = (int)(world.CurrentDate.TotalHours % hpd);
        long today = world.CurrentDate.TotalHours / hpd;
        for (int ahead = 0; ahead <= world.Calendar.DaysPerWeek; ahead++)
            foreach (var lesson in rules.Classes)
                if (lesson.Days.Contains(world.Calendar.WeekdayOf(today + ahead)) && (ahead > 0 || hour < lesson.Hour) && StudyLessons.Fits(world, lesson, npc))
                    return $" Próxima aula: {lesson.Name}, {(ahead == 0 ? "hoje" : ahead == 1 ? "amanhã" : $"em {ahead} dias")} às {lesson.Hour} h.";
        return "";
    }
}
