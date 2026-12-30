using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#298: a ida a pé a uma loja fora do mapa, comum à loja de roupa (#316) e ao mercado (#298): a conta da caminhada, as guardas da saída (acordado, sem a cama pedindo, sem tarefa
/// que não seja por vontade, a loja aberta na chegada, sem o turno antes da volta, sem a refeição da casa para começar), a saída pela porta e a volta para dentro de casa. Quem chama guarda o
/// estado da ida (o que comprar, onde) e recebe os dois eventos marcados (a chegada e a volta).</summary>
internal static class ShopTrip
{
    private const long MinuteMs = 60_000L;

    /// <summary>A caminhada da porta de casa à porta da loja (o fator de rota do "ir até"); sem as portas, os <paramref name="walkMin"/> do dado.</summary>
    /// <param name="strolls">Vai a passeio: quem corre por poder também vai andando.</param>
    public static long WalkMs(WorldState world, Npc npc, Workplace store, int walkMin, bool strolls = false) =>
        DoorToDoorMs(world, npc, store) is not { } walk ? walkMin * MinuteMs : strolls ? walk : HighSpeed.OnFootMs(world, npc, walk);

    /// <summary>A caminhada de qualquer pessoa da porta de casa à da loja; nula sem as portas.</summary>
    private static long? DoorToDoorMs(WorldState world, Npc npc, Workplace store)
    {
        if (HomeLife.HomeOf(world, npc) is not { } home || PlayerGround.DoorOf(home) is not { } from || store.Building is not { } b || world.FindBuilding(b) is not { } place
            || PlayerGround.DoorOf(place) is not { } to) return null;
        long cells = Math.Max(Math.Abs(from.Doorstep.X - to.Doorstep.X), Math.Abs(from.Doorstep.Y - to.Doorstep.Y));
        return Math.Max(MinuteMs, (long)(cells * 1.4 * world.Players.CellM / Math.Max(0.3, world.Players.WalkMps) * 1000));
    }

    /// <summary>#349: a caminhada até um lugar que pode não ter prédio (a feira na rua, a loja fora do recorte do mapa): de casa ao ponto do mapa por onde se vai a ele, mais os <paramref name="walkMin"/> do dado.</summary>
    public static long WalkToMs(WorldState world, Npc npc, Workplace store, int walkMin)
    {
        if (store.Building is not null || HomeLife.HomeOf(world, npc) is not { } home || PlayerGround.DoorOf(home) is not { } from) return WalkMs(world, npc, store, walkMin);
        long cells = Math.Max(Math.Abs(from.Doorstep.X - store.Location.X), Math.Abs(from.Doorstep.Y - store.Location.Y));
        return Math.Max(MinuteMs, walkMin * MinuteMs + (long)(cells * 1.4 * world.Players.CellM / Math.Max(0.3, world.Players.WalkMps) * 1000));
    }

    /// <summary>#296: quanto leva a ida: de carro, se é de carro que a pessoa vai agora; senão a caminhada (<paramref name="onFoot"/>) ou, #304, o veículo que a casa fez.</summary>
    public static long GoMs(WorldState world, Npc npc, long walkMs, long units, int stayMin, long nowMs, bool onFoot = true) =>
        DailyCar.GoMs(world, npc, walkMs, units, stayMin, nowMs) ?? (onFoot ? walkMs : Making.TripMs(world, npc, walkMs, nowMs));

    /// <summary>A ida cabe agora? Devolve a chegada e a volta, ou nulo. <paramref name="ordered"/>: a ordem do jogador (o corpo conduzido vai mesmo com sono, na hora que ele quis; a loja aberta e o
    /// turno continuam valendo). <paramref name="woke"/>: #404, o sono acabou neste despertar (a ação ainda é a cama, mas a pessoa já está de pé).</summary>
    public static (long AtMs, long BackMs)? Plan(WorldState world, Npc npc, Workplace store, int walkMin, int stayMin, int slackMin, long nowMs, bool ordered = false, bool hungry = false, bool noMeal = false, bool woke = false, bool onFoot = false) =>
        Plan(world, npc, GoMs(world, npc, WalkMs(world, npc, store, walkMin, strolls: onFoot), 0, stayMin, nowMs, onFoot), stayMin, slackMin, nowMs, store.LocationType.Id, ordered, hungry, noMeal, woke);

    /// <summary>#297: a mesma conta com a ida já medida (<paramref name="goMs"/>) e o tipo de lugar cujo horário vale na chegada (0: nenhum, a caminhada pelo bairro).</summary>
    public static (long AtMs, long BackMs)? Plan(WorldState world, Npc npc, long goMs, int stayMin, int slackMin, long nowMs, int locationType, bool ordered = false, bool hungry = false, bool noMeal = false, bool woke = false)
    {
        if (Crime.Seizure.Holds(world, npc)) return null; // #1264
        if (!ordered && (npc.CurrentAction == ActionType.Sleep && !woke || !hungry && (Rhythm.WantsBed(world, npc, nowMs) || RestedWake.StaysInBed(world, npc, nowMs)) || npc.BodyTask is { Auto: false } || npc.UseQueue is { Count: > 0 })) return null; // #404: com fome e a despensa vazia (`hungry`) a cama espera a compra
        if (CareerWork.CatalogOf(world) is not { } careers || !ordered && !noMeal && HomePlan.MealAtHand(world, npc, nowMs)) return null; // a refeição da casa vem antes da loja; #404: sem o que comer em casa (`noMeal`) não há refeição a esperar
        long at = nowMs + goMs, back = at + stayMin * MinuteMs + goMs;
        if (locationType > 0 && !CareerWork.PlaceIsOpen(world, careers, locationType, at) || CareerWork.ShiftLeavesBefore(world, npc, nowMs, back + slackMin * MinuteMs)) return null;
        if (HomePlan.NextCommitment(world, npc, nowMs) is { } next && next.Leave <= back + slackMin * MinuteMs) return null; // o turno no próprio bairro (o comerciante, o marceneiro) e o sem carreira também
        return (at, back);
    }

    /// <summary>Sai pela porta da frente para fora do mapa e marca os dois eventos (<c>id|at|<paramref name="arrive"/></c> e <c>id|back|<paramref name="back"/></c>) no sistema do corpo.
    /// #296: a ida mais curta que a caminhada (<paramref name="walkMs"/>) é a do carro da casa (<see cref="DailyCar.GoMs"/>), até <paramref name="place"/>.</summary>
    public static void Leave(WorldState world, TickContext ctx, Npc npc, (long AtMs, long BackMs) plan, string arrive, string back, long nowMs, CellCoord? to = null, Workplace? place = null, long walkMs = 0)
    {
        bool drives = plan.AtMs - nowMs < walkMs && plan.AtMs - nowMs < Making.TripMs(world, npc, walkMs, nowMs); // #296: mais curta que a pé e que no veículo feito em casa
        if (!drives) Making.SetOut(world, npc, plan, toStore: to is not null, nowMs); // #304: a ida cansa a casa que anda demais; quem tem em que ir, vai nele
        Wardrobe.Door(world, npc, nowMs, plan.BackMs, offMap: true, to: to); // #361: no frio, o agasalho por cima; #388: o frio do lugar da loja também conta
        CareerWork.LeaveHome(world, ctx, npc, nowMs);
        if (!drives && place is not null && DoorToDoorMs(world, npc, place) is { } foot) HighSpeed.PayOnFoot(world, ctx, npc, foot, plan.AtMs - nowMs); // #1397
        if (drives) DailyCar.Depart(world, ctx, npc, place, plan.AtMs - nowMs, plan.BackMs, nowMs); // #296
        ctx.ScheduleEventAtMs(plan.AtMs, BodyTaskSystem.SystemName, $"{npc.Id.Value}|{plan.AtMs}|{arrive}");
        ctx.ScheduleEventAtMs(plan.BackMs, BodyTaskSystem.SystemName, $"{npc.Id.Value}|{plan.BackMs}|{back}");
    }

    /// <summary>A volta: entra em casa, à toa, acordado para a autonomia.</summary>
    public static void Return(WorldState world, TickContext ctx, Npc npc)
    {
        if (!npc.IsAlive) return;
        npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        PlayerCommands.WakeNow(world, npc);
        CareerWork.EnterHome(world, ctx, npc);
    }
}
