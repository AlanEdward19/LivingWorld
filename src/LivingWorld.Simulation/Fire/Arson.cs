using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Fire;

/// <summary>#210: fogo posto por alguém. Nasce de uma mágoa forte do livro do crime (AD-150) e do temperamento de quem a guarda; de noite, na
/// casa de quem ele odeia. Vira um caso como qualquer crime: quem viu espalha, denuncia e a justiça julga.</summary>
internal static class Arson
{
    internal static void Draw(WorldState world, TickContext ctx, FireRules rules, FireCause cause, double perDay)
    {
        var rng = ctx.OneShot($"fire:{cause.Id}:{ctx.CurrentTick}");
        double u = rng.NextDouble();
        const double Hottest = 4; // o temperamento mais violento pesa no máximo isto
        if (u >= perDay * world.Crime!.Grudges.Count * Hottest) return;
        double sum = 0;
        foreach (var grudge in world.Crime.Grudges)
        {
            if (grudge.Intensity < rules.ArsonGrudge || world.FindNpc(new NpcId(grudge.Holder)) is not { IsAlive: true } holder || !CanSet(world, rules, holder)
                || TargetHome(world, holder, grudge.Target) is null) continue;
            sum += perDay * Math.Min(Hottest, Violence.Propensity(world, world.CrimeRules!.Violence, holder, ctx.CurrentTick)) * grudge.Intensity / 100.0;
            if (u >= sum) continue;
            FireSystem.Schedule(world, ctx, rng, $"arson|{cause.Id}|{grudge.Holder}|{grudge.Target}", hours: Math.Max(1, world.Calendar.HoursPerDay / 5));
            return;
        }
    }

    /// <summary>#1338: quem pode sair de casa de noite com uma tocha: ninguém o conduz, não está preso, na cadeia, caído, de cama nem dependente de quem o cuide, e já
    /// não é criança (a idade de quem atende a um incêndio).</summary>
    private static bool CanSet(WorldState world, FireRules rules, Npc npc) =>
        npc.ControllerId is null && !world.IsHeld(npc.Id) && npc.AgeYears(world.CurrentDate) >= rules.HelperMinAge && FireCrew.Able(world, npc);

    /// <summary>A casa do odiado, se não for também a de quem odeia.</summary>
    private static Building? TargetHome(WorldState world, Npc holder, long target) =>
        world.FindNpc(new NpcId(target)) is { IsAlive: true, Household: { } home } && world.FindHousehold(home) is { Dwelling: { } dwelling }
        && (holder.Household is not { } own || world.FindHousehold(own)?.Dwelling != dwelling) && holder.City == world.FindBuilding(dwelling)?.City
            ? world.FindBuilding(dwelling) : null;

    /// <summary>Chegou a hora: ele sai de onde está e vai até a casa do odiado. Só acende quem chega lá (<see cref="Commit"/>).</summary>
    internal static void Set(WorldState world, TickContext ctx, FireRules rules, string cause, long by, long whom, int heatPm)
    {
        if (world.FindNpc(new NpcId(by)) is not { IsAlive: true } author || !CanSet(world, rules, author) || FireCrew.Bound(world, author) || TargetHome(world, author, whom) is not { } building
            || PlayerGround.DoorOf(building) is not { } door) return;
        FireCrew.Sneak(world, ctx, rules, author, building.Id.Value, door.Doorstep, $"{FireSystem.TorchPayload}|{cause}|{by}|{whom}|{heatPm}");
    }

    internal static void Commit(WorldState world, TickContext ctx, string cause, long by, long whom, int heatPm)
    {
        if (world.FindNpc(new NpcId(by)) is not { IsAlive: true } author || author.BodyTask is not { } task || !FireCrew.Arrived(world, ctx, author, task.Building)
            || TargetHome(world, author, whom) is not { } building || building.Id.Value != task.Building || world.FindNpc(new NpcId(whom)) is not { } victim) return;
        if (Fires.IgniteBuilding(world, ctx, cause, building, heatPm) is not { } fire) return;
        world.Fire!.Spent.Add(by); // quem pôs não é chamado para apagar
        var rng = ctx.OneShot($"arson:{fire.Id}");
        var where = victim.Household is { } home && world.FindHousehold(home) is { } house ? house.Location : victim.CurrentLocation;
        var crime = Justice.OnCrime(world, ctx, CrimeKind.Arson, author, victim, victim.Id.Value, where, 0, "casa", "vinganca", caught: false, rng);
        fire.Author = by;
        fire.Case = crime.CaseId >= 0 ? crime.CaseId : null;
    }

    /// <summary>Alguém morreu deste fogo: se ele foi posto, é homicídio, e o caso vale para todos os focos da mesma série.</summary>
    internal static void Killed(WorldState world, TickContext ctx, ActiveFire fire, Npc dead)
    {
        var crime = Justice.Killed(world, ctx, fire.Case, fire.Author!.Value, dead, new Domain.Geography.CellCoord(fire.X, fire.Y), ctx.OneShot($"fire-killed:{fire.Id}:{dead.Id.Value}"));
        foreach (var other in world.Fire!.Active)
            if (other.Outbreak == fire.Outbreak) other.Case = crime;
    }
}
