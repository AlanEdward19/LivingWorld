using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#227/#226: o corpo que o jogador passa a conduzir não nasce no lugar errado. Antes a origem da planta podia ser célula de parede e o corpo
/// "em casa" ficava preso nela; com a parede em aresta (#226) toda célula da planta é piso, então só resta o posto de trabalho no campo: o corpo
/// guardado num prédio com a célula local fora da planta está na rua, não dentro. Só o corpo conduzido; o mundo de quem não é jogador não muda.</summary>
internal static class PlayerSettle
{
    /// <summary>Põe o corpo na rua se o motor o guardou num posto de trabalho do campo; devolve se mexeu.</summary>
    public static bool OutOfTheWall(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.Interior is null) return false;
        return LeaveTheField(world, ctx, npc);
    }

    /// <summary>#225 (AD-333): a pose fina é do corpo conduzido; solto (sair, sessão morta, troca de corpo), o motor o leva pelo lugar de sempre (o prédio e a célula) e a pose
    /// fina fica onde o jogador o largou. Ao assumir de novo, a pose fina vai para onde o corpo está de verdade (o lugar de uso, se ele está usando uma peça ali), em vez de o
    /// app desenhar o corpo na pia de antes com o HUD dizendo "Sentar e comer" (reteste de 2026-12-13). Devolve se mexeu.</summary>
    public static bool FineToBody(WorldState world, Npc npc)
    {
        if (npc.Fine is not { } fine) return false;
        var cell = PlayerGround.PoseOf(world, npc);
        if (fine.CellX == cell.X && fine.CellY == cell.Y) return false;
        long now = world.CurrentDate.TotalMilliseconds;
        var (x, y) = (cell.X * FinePose.PerCell + FinePose.PerCell / 2, cell.Y * FinePose.PerCell + FinePose.PerCell / 2);
        if (npc.BodyTask is { Action: LivingWorld.Simulation.Objects.ObjectUsage.Action, Doing: true, Use: { } use } task
            && LivingWorld.Simulation.Objects.ObjectUsage.Resolve(world, task.Building, task.Piece, use) is { IsSuccess: true } target && target.Value!.Cell == cell)
            (x, y) = (target.Value.FineX, target.Value.FineY);
        npc.SetFine(fine with { X = x, Y = y, HeadingX = 0, HeadingY = 0, AtMs = now, Run = false });
        return true;
    }

    /// <summary>#237: o posto de trabalho no campo guarda o prédio com a célula local fora da planta (a pose é uma célula do chão aberto).
    /// Para conduzir, o corpo é de quem está na rua: vai para a célula da pose (o campo) e sai do prédio, em vez de o app entrar numa
    /// casa em que ele não está. Dentro da planta (ou nos andares de cima) nada muda.</summary>
    private static bool LeaveTheField(WorldState world, TickContext ctx, Npc npc)
    {
        if (PlayerGround.InsideBuilding(world, npc) is not null) return false;
        var pose = PlayerGround.PoseOf(world, npc);
        npc.ExitBuilding();
        var left = npc.CurrentLocation;
        if (left != pose) npc.MoveTo(pose, ctx.CurrentTick);
        LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, npc, left, ctx.CurrentTick); // #201
        if (npc.Fine is not null) npc.SetFine(null); // a posição contínua partiria do posto de trabalho de novo
        return true;
    }
}
