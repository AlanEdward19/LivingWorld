using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>#660 (AD-418): por onde a pessoa anda a rota: o passo em diagonal, a volta na quina dos prédios e o chão de dentro do lote.</summary>
public static partial class StreetRoutes
{
    /// <summary>#660 (AD-418): o chão de dentro do lote nas duas pontas da rota (da célula até a soleira e da soleira até o lugar), que
    /// <see cref="PathOf"/> desenha e a rota guardada não conta (ela é uma só para o lote inteiro, <see cref="PairKey"/>). Na roça e na
    /// oficina grande são 10–20 células: a ida desenhada nesse tempo saía a 2–3,7 m/s. Andado no custo do terreno, como a ida de dentro
    /// do mesmo prédio (<see cref="Compute"/>, <c>Internal</c>). 0 fora de prédio e dentro do mesmo prédio.
    /// O passo do jogador (<c>PlayerCommands.PaceMs</c>) não o conta: o corpo pisa a vizinha, não vai à soleira e volta.</summary>
    internal static double InsideCost(WorldState world, CellCoord origin, CellCoord destination)
    {
        var state = StateOf(world);
        int o = Index(state, origin), d = Index(state, destination);
        if (o < 0 || d < 0 || (PropertyOf(state, o) is var owner && owner != 0 && owner == PropertyOf(state, d))) return 0;
        // as soleiras da rota (Compute); #674: do quintal até a porta a rota já cobra (Snap)
        return (state.Kind[o] == Fenced ? 0 : Movement(state, o, Snap(state, o, out _))) + (state.Kind[d] == Fenced ? 0 : Movement(state, Snap(state, d, out _), d));
    }

    /// <summary>#660 (AD-418): as células por onde a pessoa ANDA a reta de <paramref name="a"/> a <paramref name="b"/>, com o passo em
    /// diagonal (8 vizinhos, Bresenham). O custo da reta é a distância de verdade (<see cref="Movement"/>, a hipotenusa); a escada de
    /// 4 vizinhos (<see cref="LineCells"/>, o chão que a reta pisa) tem dx + dy passos retos: até √2 mais longa. A pose do viajante e a
    /// rota desenhada iam por ela no tempo da hipotenusa: 1,6–2,5 m/s na tela e uma esquina a cada célula. A ida de horas do
    /// passo de hora cheia segue pela escada (<c>stairs</c>, <see cref="LivingWorld.Simulation.Behavior.Decision.TravelPose.HourlyLeg"/>).</summary>
    private static void WalkCells(StreetRouteState? state, int w, int a, int b, List<int> into)
    {
        int x = a % w, y = a / w, bx = b % w, by = b / w;
        if (into.Count == 0 || into[^1] != a) into.Add(a); // emenda no trecho anterior
        int dx = Math.Abs(bx - x), dy = -Math.Abs(by - y);
        int sx = bx > x ? 1 : -1, sy = by > y ? 1 : -1, error = dx + dy;
        while (x != bx || y != by)
        {
            int twice = 2 * error, from = y * w + x;
            bool across = twice >= dy, along = twice <= dx;
            if (across) { error += dy; x += sx; }
            if (along) { error += dx; y += sy; }
            if (across && along && state is not null && Corner(state, from, y * w + x) is >= 0 and var straight) into.Add(straight);
            into.Add(y * w + x);
        }
    }

    /// <summary>#660: o passo em diagonal só com as quatro células da quina do mesmo dono (tudo rua, ou tudo dentro do mesmo lote): senão o
    /// corpo passa pelo vértice de um prédio que o custo da reta não olhou, com o ombro dentro da parede. Devolve a célula do passo reto por
    /// onde contornar (a livre; ao cruzar a parede, a de dentro, na frente da porta); −1 sem quina, ou com prédio dos dois lados (não há
    /// passo reto livre: o vão entre os dois é o caminho).</summary>
    private static int Corner(StreetRouteState state, int from, int to)
    {
        int w = state.W, fx = from % w, tx = to % w;
        if (fx == tx || from / w == to / w) return -1;
        int byX = from - fx + tx, byY = to - tx + fx;
        int own = state.Owner[from], dest = state.Owner[to], ownX = state.Owner[byX], ownY = state.Owner[byY];
        if (own == dest && ownX == own && ownY == own) return -1;
        int inside = own != 0 ? own : dest;
        if (ownX == inside) return byX;
        if (ownY == inside) return byY;
        return ownX == own || ownX == dest ? byX : ownY == own || ownY == dest ? byY : -1;
    }
}
