using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o mal que muda o corpo quando a lua do mundo enche. Sem a poção, ele morde quem está perto, e a mordida pode passar o mal, a quem é do povo ou de fora.</summary>
internal static class StudyCurses
{
    private const int BiteCells = 3;

    internal static void Start(WorldState world, TickContext ctx, StudySociety society, List<Npc> folk)
    {
        foreach (var curse in society.Curses)
            foreach (var npc in folk)
                if (StudyPeople.Has(world, npc.Id, curse.Power) || npc.AgeYears(world.CurrentDate) >= 18 && ctx.OneShot($"study-curse-{curse.Id}-{npc.Id.Value}").NextDouble() * 1000 < curse.StartPm) Take(world, ctx, curse, npc, null);
    }

    internal static void Take(WorldState world, TickContext ctx, StudyCurse curse, Npc npc, Npc? from)
    {
        if (StudyPeople.Of(world, npc.Id)?.Curse is not null) return;
        StudyPeople.Edit(world, npc.Id).Curse = curse.Id;
        if (!StudyPeople.Has(world, npc.Id, curse.Power))
            if (from is null) ExtraordinaryStateSystem.Hold(world, npc, [curse.Power], ctx.CurrentTick);
            else ExtraordinaryStateSystem.Acquire(world, ctx, npc, curse.Power, $"curse:{curse.Id}", null, seen: false);
        if (from is null) return;
        ctx.LogEvent(WorldEventKind.PowerCurseCaught, $"{npc.Id.Value}|{curse.Id}|{from.Id.Value}", StudySystem.SystemName);
        StudySocietyLife.Tell(world, ctx, $"Mais uma vítima de {curse.Name}: {npc.Name} foi mordido na lua cheia.", npc); // o povo não perdoa quem o tem
        StudySocietyLife.Notify(world, npc, $"A mordida passou para você {curse.Name}. Na lua cheia o seu corpo muda.{(StudyPeople.Rules(world)?.Brew(curse.Remedy ?? "") is { } brew ? $" Só {brew.Name}, bebida antes, segura." : "")}");
    }

    /// <summary>A claridade da lua agora (‰); sem lua no mundo, 0.</summary>
    internal static int MoonPm(WorldState world) =>
        (int)(PlanetAstronomy.MoonLight((world.ClimateRules.Weather ?? WeatherRules.Default).PlanetOrDefault(), world.CurrentDate.TotalMilliseconds / (double)(world.Calendar.HoursPerDay * WorldMillis.PerHour)) * 1000);

    private static bool Night(StudyCurse curse, long hour) => curse.FromHour > curse.ToHour ? hour >= curse.FromHour || hour < curse.ToHour : hour >= curse.FromHour && hour < curse.ToHour;

    internal static void Hourly(WorldState world, TickContext ctx, StudySociety society, long hour)
    {
        if (society.Curses.Count == 0) return;
        int moon = MoonPm(world);
        foreach (long id in world.PowerStudy!.People.Where(p => p.Value.Curse is not null).Select(p => p.Key).ToList())
        {
            if (society.Curse(StudyPeople.Of(world, new NpcId(id))?.Curse) is not { } curse || world.FindNpc(new NpcId(id)) is not { IsAlive: true, IsAway: false } npc || world.CarrierOf(npc.Id) is not { } carrier) continue;
            var page = StudyPeople.Of(world, npc.Id)!;
            bool changes = moon >= curse.MoonPm && Night(curse, hour);
            if (changes && page.RemedyUntilMs <= ctx.CurrentMs && curse.Remedy is { } remedy && npc.ControllerId is null) StudyBrews.Drink(world, ctx, npc, remedy); // quem tem o frasco bebe antes de mudar
            changes &= page.RemedyUntilMs <= ctx.CurrentMs;
            bool changed = carrier.Runtime?.FormId == curse.Form;
            if (!changes) { if (changed) PowerForms.Leave(world, ctx, npc, "lua"); continue; }
            if (!changed)
            {
                PowerForms.Force(world, ctx, npc, curse.Form);
                if (npc.CurrentAction == ActionType.Sleep) npc.SetCurrentAction(ActionType.Idle, ctx.CurrentTick);
                StudySocietyLife.Notify(world, npc, "A lua encheu, e o seu corpo mudou. Fique longe de quem você gosta até o dia nascer.");
            }
            if (npc.ControllerId is null) Bite(world, ctx, curse, npc); // quem joga morde se quiser, com o golpe
        }
    }

    /// <summary>Morde o adulto mais perto que está no mesmo lugar, se a luz guardiã não o protege.</summary>
    private static void Bite(WorldState world, TickContext ctx, StudyCurse curse, Npc npc)
    {
        var at = PlayerGround.PoseOf(world, npc);
        var target = PowerWitness.Around(world, at, BiteCells).Where(n => n.IsAlive && n.Id != npc.Id && n.AgeYears(world.CurrentDate) >= 18 && StudyPeople.Of(world, n.Id) is not { Curse: not null }
                && StudySecrets.Near(PlayerGround.PoseOf(world, n), at, BiteCells) && !(StudyPeople.Of(world, n.Id)?.GuardUntilMs > ctx.CurrentMs) && PowerShots.InSight(world, npc, n))
            .DistinctBy(n => n.Id.Value).OrderBy(n => PlayerCombat.MetersBetween(world, npc, n)).ThenBy(n => n.Id.Value).FirstOrDefault();
        if (target is null) return;
        if (PowerCombat.Hit(world, ctx, npc, target, "mordida", curse.Bite, ctx.CurrentMs) > 0 && !world.CrimeOn) Bitten(world, ctx, npc, target);
    }

    /// <summary>Quem está mudado feriu alguém de perto: o mal pode passar. Vale para o golpe de quem joga também.</summary>
    internal static void Bitten(WorldState world, TickContext ctx, Npc npc, Npc target)
    {
        if (world.PowerStudy is null || !target.IsAlive || StudySocietyLife.Rules(world)?.Curse(StudyPeople.Of(world, npc.Id)?.Curse) is not { } curse || world.CarrierOf(npc.Id)?.Runtime?.FormId != curse.Form) return;
        if (target.AgeYears(world.CurrentDate) >= 18 && ctx.OneShot($"study-bite-{npc.Id.Value}-{target.Id.Value}-{ctx.CurrentMs}").NextDouble() * 1000 < curse.BitePm) Take(world, ctx, curse, target, npc);
    }
}
