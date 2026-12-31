namespace LivingWorld.Domain.Geography;

/// <summary>O mesmo <c>Scenery.cell_hash</c> do cliente (inteiros de 64 bits, deslocamento aritmético): 0..1 por célula e sal.</summary>
public static class CellNoise
{
    public static double Of(CellCoord cell, int salt = 0)
    {
        unchecked
        {
            long h = ((long)cell.X * 73856093L) ^ ((long)cell.Y * 19349663L) ^ ((long)salt * 83492791L);
            h = (h ^ (h >> 13)) * 1274126177L;
            long a = h == long.MinValue ? h : Math.Abs(h);
            return (a % 10000) / 10000.0;
        }
    }
}
