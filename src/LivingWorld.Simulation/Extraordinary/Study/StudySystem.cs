using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: a hora do povo que estuda poder: aula, caldeirão, segredo, compra da peça e os feitiços de casa. Sem o bloco <c>Study</c>, nada.</summary>
[LivingCapability("EXTRAORDINARY", Events = [WorldEventKind.SpellBackfired, WorldEventKind.PowerLessonHeld, WorldEventKind.PowerSecretBroken, WorldEventKind.PowerSecretErased,
    WorldEventKind.PotionBrewed, WorldEventKind.PotionDrunk, WorldEventKind.PowerSchoolEntered, WorldEventKind.PowerExamHeld, WorldEventKind.PowerCupWon,
    WorldEventKind.PowerMatchPlayed, WorldEventKind.PowerTrialHeld, WorldEventKind.PowerCircleJoined, WorldEventKind.PowerCurseCaught,
    WorldEventKind.PowerSchoolFounded, WorldEventKind.PowerSchoolFell], Consumers = ["extraordinary.resolution", "behavior.customs", "player.powers", "life.requests"])]
public sealed class StudySystem : ISimulationSystem
{
    public const string SystemName = "PowerStudy";
    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Hourly;

    private const int CallHour = 0, OutfitHour = 9, ChoresHour = 20, HurtHealth = 45;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (StudyPeople.Rules(world) is not { } rules) return;
        StudyKits.Start(world, ctx);
        if (world.PowerStudy is not { Started: true } book) return;
        var folk = StudyPeople.All(world, rules);
        long hour = ctx.CurrentTick % world.Calendar.HoursPerDay;
        if (StudyFoundations.Hourly(world, ctx, rules, folk, hour)) rules = StudyPeople.Rules(world)!;
        StudyLessons.Teach(world, ctx, rules);
        if (rules.Society?.Trades is { } posts) StudyTradesLife.Hourly(world, posts, hour);
        if (rules.Society?.Journey is { } journey)
        {
            StudyJourneys.Teach(world, ctx, rules, journey, folk, hour);
            if (hour == CallHour) StudyJourneys.Daily(world, ctx, rules, journey, folk);
        }
        StudySocietyLife.Hourly(world, ctx, rules, folk, hour);
        if (hour == CallHour) StudyHeirs.Prune(world);
        bool opening = !book.Opened && book.Rosters.Count == 0; // o save antigo já tem turma
        if (hour == CallHour || opening) StudyLessons.Call(world, ctx, rules, folk); // depois da última hora de aula de ontem; no dia em que o mundo abre, já na abertura
        if (!book.Opened)
        {
            book.Opened = true;
            world.TouchPowerStudy();
        }
        StudyBrews.Finish(world, ctx, rules);
        foreach (var npc in folk)
            if (PowerMobility.AirOf(world, npc) is { } air) StudySecrets.Seen(world, ctx, npc, air.PowerId); // segue no ar, à vista
        StudySecrets.Hourly(world, ctx, rules, folk);
        if (hour == OutfitHour)
        {
            if (rules.Society?.Trades is { } trades) StudyTradesLife.Daily(world, ctx, rules, trades, folk);
            StudyKits.Daily(world, ctx, rules);
            StudyBrews.Daily(world, ctx, rules, folk);
        }
        Flee(world, ctx, folk);
        if (hour == ChoresHour) Chores(world, ctx, rules, folk);
    }

    /// <summary>Quem está ferido longe de casa, e sabe fazer uma chave de portal, volta por ela com quem está junto.</summary>
    private static void Flee(WorldState world, TickContext ctx, List<Npc> folk)
    {
        foreach (var npc in folk)
            if (npc.ControllerId is null && npc.Health < HurtHealth && npc.CurrentAction is not ActionType.Sleep && StudyPortkeysLife.HomeRefusal(world, npc) is null && SpellCasting.Ready(world, ctx, npc, SpellPortkeyMechanic.Key) is { } power)
                PowerCommands.Use(world, ctx, npc, power, null, null);
    }

    /// <summary>À noite, em casa e sem ninguém de fora olhando: acende a luz e conserta a casa com a varinha, como faria com a mão.</summary>
    private static void Chores(WorldState world, TickContext ctx, PowerStudyRules rules, List<Npc> folk)
    {
        var done = new HashSet<long>();
        foreach (var npc in folk)
        {
            if (npc.ControllerId is not null || npc.CurrentAction is ActionType.Sleep or ActionType.Travel || !SpellActs.Armed(world, npc)
                || npc.Household is not { } h || world.FindHousehold(h)?.Dwelling is not { } dwelling || PlayerGround.InsideBuilding(world, npc) != dwelling.Value || !done.Add(h.Value)) continue;
            string? power = world.FindBuilding(dwelling) is { DamagePm: > 0, UnderWork: null } ? SpellCasting.Ready(world, ctx, npc, SpellMendMechanic.Key) : null;
            power ??= HomeTending.IsDark(world) ? SpellCasting.Ready(world, ctx, npc, SpellLightMechanic.Key) : null;
            if (power is not null && StudySecrets.Outsiders(world, rules, npc).Count == 0) PowerCommands.Use(world, ctx, npc, power, null, null);
        }
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt) => StudyTrains.OnDue(world, ctx, evt.Payload); // a única coisa marcada é a viagem de trem
}
