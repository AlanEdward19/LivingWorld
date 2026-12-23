using LivingWorld.Domain.Geography;

namespace LivingWorld.Api.Visual.Scope;

/// <summary>#956: a vizinhança de quem um jogador conduz. O corpo conduzido e tudo a até <see cref="Cells"/> células dele entram no
/// retrato da cidade e no do mundo, dentro ou fora do limite; e a cidade segue desenhada enquanto o corpo está a até essa distância da
/// borda. O número só mora aqui: vai ao cliente em <c>livingState.bodyReach</c>.</summary>
public static class BodyReach
{
    /// <summary>32 células (48 m). Na 3ª pessoa (lente de 70°) quem está a ~24 células ainda ocupa 3,5% da altura da tela, onde a figura deixa
    /// de ter braços e pernas numa multidão (<c>FAR_FRAC</c> em <c>pose_lod.gd</c>); a câmera mais afastada soma ~5 atrás do corpo, e o
    /// resto é folga para quem corre não ver ninguém surgir do nada.</summary>
    public const int Cells = 32;

    public static bool Near(IReadOnlyList<CellCoord> bodies, CellCoord cell)
    {
        for (int i = 0; i < bodies.Count; i++)
            if (Math.Abs(bodies[i].X - cell.X) <= Cells && Math.Abs(bodies[i].Y - cell.Y) <= Cells) return true;
        return false;
    }
}
