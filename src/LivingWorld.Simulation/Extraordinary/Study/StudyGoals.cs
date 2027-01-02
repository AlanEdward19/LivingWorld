using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o que fazer a seguir, para quem joga com alguém do povo: a carta chamou e falta a peça, a aula de hoje, o primeiro feitiço. Nada é missão escrita: sai da
/// escola em que está, do que lhe falta e das turmas, como as outras metas (<see cref="PlayerGoals"/>). Só lê.</summary>
internal static class StudyGoals
{
    private const int NeedKit = 55, WishKit = 12, LessonNow = 65, LessonToday = 50, LessonLater = 15, FirstSpell = 48;
    private const int TodayHours = 4;

    internal static void Add(List<PlayerGoal> goals, WorldState world, Npc npc)
    {
        if (world.PowerStudy is not { Started: true } || StudyPeople.Rules(world) is not { } rules) return;
        if (!StudyPeople.Folk(world, rules, npc)) { Outside(goals, world, rules, npc); return; }
        var page = StudyPeople.Of(world, npc.Id);
        var school = rules.Society?.School(page?.School);
        var at = PlayerGround.PoseOf(world, npc);
        foreach (var kit in StudyKits.All(rules))
        {
            if (kit.SharePm < 1000 || !StudyKits.Lacks(world, npc, kit)) continue; // a que nem todos chegam a ter não é meta
            bool needed = rules.Spells.Any(s => s.Conduit == kit.Artifact);
            string letter = needed && school is not null && page is not { LessonHours: > 0 } ? $"{school.Name} chamou você. " : "";
            goals.Add(new PlayerGoal($"study.kit.{kit.Artifact}", $"{letter}Falta comprar {kit.Artifact} ({StudyMoney.Price(world, kit.Price)})", needed ? NeedKit : WishKit, KitStep(world, npc, kit, at)));
        }
        if (StudyLessons.Next(world, rules, npc) is { } next && StudyLessons.PlaceOf(world, next.Lesson.Place, npc) is { } place) Lesson(goals, world, npc, next.Lesson, next.HoursAhead, place, at);
        Career(goals, world, rules, npc, page);
        if (page is { CastAtMs: 0 } && rules.Spells.FirstOrDefault(s => page.Skill.GetValueOrDefault(s.Power) > 0 && StudyPeople.Has(world, npc.Id, s.Power)) is { } first)
            goals.Add(new PlayerGoal("study.first-spell",
                $"Você aprendeu {Realtime.PowerEffects.Find(world, first.Power)?.Name ?? first.Power}: experimente{(first.Word.Length > 0 ? $", dizendo «{first.Word}»" : "")}. Longe de quem não é do povo", FirstSpell, null));
    }

    /// <summary>Quem é de fora e sabe do segredo: de quem ganhar a confiança, e quando pedir.</summary>
    private static void Outside(List<PlayerGoal> goals, WorldState world, PowerStudyRules rules, Npc npc)
    {
        if (rules.Society?.Journey is not { } journey || !StudyJourneys.Aware(world, rules, npc)) return;
        var friend = StudyPeople.All(world, rules).Where(f => f.AgeYears(world.CurrentDate) >= 18 && f.City == npc.City && f.Id != npc.Id && StudyJourneys.Suspects(world, npc, f)).OrderBy(f => StudyJourneys.Refusal(world, rules, journey, npc, f) is not null)
            .ThenByDescending(f => world.Relationships.TryGetValue(new LivingWorld.Domain.Population.Family.RelationshipKey(f.Id, npc.Id), out var bond) ? bond.Trust : 0).ThenBy(f => f.Id.Value).FirstOrDefault();
        if (friend is null) return;
        var at = PlayerGround.PoseOf(world, friend);
        string? why = StudyJourneys.Refusal(world, rules, journey, npc, friend);
        goals.Add(new PlayerGoal("study.entry", why is null ? $"{friend.Name} confia em você: peça para aprender magia" : $"Você sabe que a magia existe. Para entrar: {why}", why is null ? LessonToday : WishKit,
            rules.Hidden.Any(h => h.Has(at)) ? null : Go($"Ir até {friend.Name}", at, PlayerGround.PoseOf(world, npc)))); // a vila escondida não se aponta a quem é de fora
    }

    /// <summary>Das provas à vaga de professor.</summary>
    private static void Career(List<PlayerGoal> goals, WorldState world, PowerStudyRules rules, Npc npc, StudyPerson? page)
    {
        if (rules.Society is not { Journey: { } journey } society || page is null) return;
        if (page.Master > 0 && StudyJourneys.Master(world, page) is { } master && StudyJourneys.Meeting(world, master) is { } home)
            goals.Add(new PlayerGoal("study.master", $"Aula com {master.Name}, às {journey.MasterHour} h, dia sim, dia não", LessonLater, Go($"Casa de {master.Name}", home, PlayerGround.PoseOf(world, npc))));
        if (society.School(page.School) is not { } school || page.Teaches is not null) return;
        if (StudyJourneys.TeachRefusal(world, rules, journey, npc) is null)
            goals.Add(new PlayerGoal("study.teach", $"Você já pode ser professor em {school.Name}: peça a vaga", WishKit,
                new GoalStep("interact", LifeRequests.Kind, LifeRequests.Self, StudyWheel.Teach, "Pedir a vaga de professor", PlayerGround.PoseOf(world, npc).X, PlayerGround.PoseOf(world, npc).Y, 0, Here: true)));
        else if (page is { LessonHours: > 0 } && page.Passed < journey.TeachPassed)
            goals.Add(new PlayerGoal("study.exams", $"Vença as provas de {school.Name} ({page.Passed} de {journey.TeachPassed}): depois delas você pode ensinar", WishKit - 2, null));
    }

    private static void Lesson(List<PlayerGoal> goals, WorldState world, Npc npc, StudyClass lesson, int ahead, CellCoord place, CellCoord at)
    {
        bool there = StudyLessons.There(world, npc, place);
        string text = ahead <= 0 ? there ? $"A aula é agora: {lesson.Name}, até as {lesson.Hour + lesson.Hours} h. Fique por aqui para aprender" : $"A aula já começou: {lesson.Name}, até as {lesson.Hour + lesson.Hours} h"
            : ahead < world.Calendar.HoursPerDay ? $"Próxima aula: {lesson.Name}, às {lesson.Hour} h" : $"Próxima aula: {lesson.Name}, daqui a {ahead / world.Calendar.HoursPerDay} dia(s), às {lesson.Hour} h";
        goals.Add(new PlayerGoal("study.lesson", text, ahead <= 0 ? LessonNow : ahead <= TodayHours ? LessonToday : LessonLater, there ? null : Go("Lugar da aula", place, at)));
    }

    /// <summary>Quem paga do próprio bolso e não tem moeda do povo troca primeiro; perto da loja, compra; longe, vai até lá.</summary>
    private static GoalStep? KitStep(WorldState world, Npc npc, StudyKit kit, CellCoord at)
    {
        if (StudySocietyLife.Rules(world)?.Coin is { } coin && kit.Price > 0 && StudyKits.Payer(world, npc, kit).Id == npc.Id && (StudyPeople.Of(world, npc.Id)?.Purse ?? 0) < kit.Price * coin.PerCoin)
        {
            long amount = StudyWheel.Changes.LastOrDefault(a => a <= npc.Wallet.Amount);
            if (amount == 0) return null; // falta dinheiro: outras metas dizem como ganhar
            if (StudyMoney.AtBank(world, coin, npc)) return new GoalStep("interact", LifeRequests.Kind, LifeRequests.Self, $"{StudyWheel.Change}:{amount}", $"Trocar {amount} moedas", at.X, at.Y, 0, Here: true);
            if (StudyMoney.Bank(world, coin, npc.City) is { } bank) return Go("Lugar de trocar o dinheiro", bank.Location, at);
        }
        if (StudyWheel.AtShop(world, npc, kit)) return new GoalStep("interact", LifeRequests.Kind, LifeRequests.Self, $"{StudyWheel.Buy}:{kit.Artifact}", $"Comprar {kit.Artifact}", at.X, at.Y, 0, Here: true);
        return StudyKits.ShopOf(world, kit) is { } shop ? Go($"Loja que vende {kit.Artifact}", shop.Location, at) : null;
    }

    private static GoalStep Go(string label, CellCoord to, CellCoord from) =>
        new("go", "", 0, "", label, to.X, to.Y, Math.Max(Math.Abs(from.X - to.X), Math.Abs(from.Y - to.Y)), Here: false);
}
