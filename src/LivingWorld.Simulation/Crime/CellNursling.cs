using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;

namespace LivingWorld.Simulation.Crime;

/// <summary>O lactente de quem é presa (#1258). Pelo costume documentado ele vai com a mãe para a cela, mama nela e volta com ela; com
/// <see cref="LivingWorld.Domain.Crime.CourtRules.NurslingStaysHome"/> fica em casa, com outra lactante ou com a papa. Nada é gravado: sai de
/// quem está preso, da casa e da idade. Quem foi sequestrada foi levada sozinha: o filho fica.</summary>
internal static class CellNursling
{
    /// <summary>A prisão (ou o asilo) em que o lactente está com a mãe agora; nulo = não está com ela.</summary>
    public static Custody? CellOf(WorldState world, Npc baby, long now)
    {
        if (world.Crime?.Court is not { Custody.Count: > 0 } court || baby.MotherId is not { } motherId) return null;
        if (court.CustodyOf(motherId.Value) is not { Kind: not CustodyKind.Hidden } held || world.CrimeRules?.Court is { NurslingStaysHome: true }) return null;
        return Lactation.Enabled(world) && Lactation.IsNursling(world, baby, now) && !world.IsHeld(baby.Id)
            && world.FindNpc(motherId) is { } mother && mother.Household is { } home && baby.Household == home && mother.City == baby.City
            && Lactation.HasMilk(world, mother, now) ? held : null;
    }

    /// <summary>Debaixo de teto por estar preso (a cadeia, o asilo, o esconderijo, o cativeiro) ou no colo de quem está. O prédio da cadeia é da
    /// #124; até lá a célula dela vale como lugar fechado para o frio da noite e o calor do dia.</summary>
    public static bool UnderRoof(WorldState world, Npc npc) =>
        world.Crime is { AnyHeld: true } && (world.IsHeld(npc.Id) || CellOf(world, npc, world.CurrentDate.TotalHours) is not null);

    /// <summary>A hora do lactente na cela: fica com a mãe e mama; se ela não pode dar, papa de quem sustenta a presa.</summary>
    public static bool Hold(WorldState world, Npc baby, long now)
    {
        if (CellOf(world, baby, now) is not { } held) return false;
        // #1338: com a cela aberta por causa do fogo, ela está lá fora, e a criança com ela: ninguém a leva de volta para o prédio que queima
        var cell = LivingWorld.Simulation.Fire.FireRescue.Opened(world, baby.MotherId!.Value) ? world.FindNpc(baby.MotherId.Value)!.CurrentLocation : new CellCoord(held.X, held.Y);
        CourtCustody.StayPut(world, baby, cell, now, indoors: held.Kind == CustodyKind.Asylum);
        int urgent = 100 - world.NeedsRules.UrgencyThreshold;
        if (baby.SleepAt(now) <= urgent) baby.SetSleep(100, now); // no colo
        bool hungry = baby.HungerAt(now) <= urgent, thirsty = baby.ThirstAt(now) <= urgent;
        if (!hungry && !thirsty) return true;
        if (!PostpartumCare.MissesFeed(world, baby, now) && Lactation.TryNurse(world, baby, now))
        {
            baby.SetHunger(100, now);
            baby.SetThirst(100, now);
            return true;
        }
        var economy = world.EconomyRules;
        if (hungry && CourtCustody.Feed(world, baby, held, new ResourceType(economy.FoodResourceId), now) is { } food)
            baby.SetHunger(Math.Max(baby.HungerAt(now), LivingWorld.Simulation.Objects.ObjectUse.ConsumeLevel(world, food, LivingWorld.Domain.Objects.ObjectEffectTargets.Hunger)), now);
        if (thirsty && CourtCustody.Feed(world, baby, held, new ResourceType(economy.WaterResourceId), now) is { } water)
            baby.SetThirst(Math.Max(baby.ThirstAt(now), LivingWorld.Simulation.Objects.ObjectUse.ConsumeLevel(world, water, LivingWorld.Domain.Objects.ObjectEffectTargets.Thirst)), now);
        return true;
    }

    /// <summary>A mãe acabou de ser presa: o lactente vai junto, ou o leite dela deixa de contar em casa.</summary>
    public static void Follow(WorldState world, Npc mother, long now)
    {
        if (mother.Sex != Sex.Female) return;
        if (mother.Household is { } h && world.FindHousehold(h) is { } home)
            foreach (var id in home.Members)
                if (id != mother.Id && world.FindNpc(id) is { IsAlive: true } baby && CellOf(world, baby, now) is { } held)
                {
                    LivingWorld.Simulation.Population.Family.ChildCare.Release(world, baby); // #201: do colo de quem o levava para a cela
                    Kidnapping.Put(baby, new CellCoord(held.X, held.Y), now);
                    baby.SetCurrentAction(ActionType.Sleep, now);
                }
        Lactation.OnTakenOrBack(world, mother, now);
    }

    /// <summary>A mãe sai da cela (solta, banida ou morta), ou o filho desmamou lá (<paramref name="onlyGrown"/>): ele volta para casa.
    /// Solta (<paramref name="freed"/>), ela o leva nos braços onde a criança pequena é cuidada assim (#201).</summary>
    public static void GoHome(WorldState world, Npc mother, long now, bool onlyGrown = false, bool freed = false)
    {
        if (world.Crime?.Court is not { Custody.Count: > 0 } court || mother.Sex != Sex.Female || court.CustodyOf(mother.Id.Value) is not { } held) return;
        if (mother.Household is not { } h || world.FindHousehold(h) is not { } home || !Lactation.Enabled(world)) return;
        double grown = Lactation.Rules(world).WeaningEndDays + 2; // a revista é diária: o dia em que desmamou ainda conta
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true } child && child.MotherId == mother.Id && child.CurrentLocation == new CellCoord(held.X, held.Y)
                && Lactation.AgeDays(world, child, now) < grown && !(onlyGrown && CellOf(world, child, now) is not null) && !world.IsHeld(child.Id))
            {
                if (freed && LivingWorld.Simulation.Population.Family.ChildCare.CarriesOut(world, mother, child, now)) continue;
                Kidnapping.Put(child, home.Location, now);
                child.SetCurrentAction(ActionType.Idle, now);
            }
    }
}
