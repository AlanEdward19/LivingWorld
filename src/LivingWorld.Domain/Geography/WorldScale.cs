namespace LivingWorld.Domain.Geography;

/// <summary>ADR-0052 (aceito pelo dono em 2026-11-24, "1,5 m por célula"): a escala única da grade e as medidas do que se constrói nela.
/// O motor diz; o cliente desenha (<c>GET /world/info</c>, campo <c>scale</c>).</summary>
public static class WorldScale
{
    /// <summary>Metros de uma célula.</summary>
    public const double CellMeters = 1.5;

    /// <summary>Altura de um andar (pé-direito mais o piso), em metros.</summary>
    public const double FloorMeters = 3.0;

    /// <summary>Altura da porta, em metros.</summary>
    public const double DoorMeters = 2.0;

    /// <summary>Largura da porta, em metros.</summary>
    public const double DoorWidthMeters = 0.9;

    /// <summary>Altura do peitoril e da janela, em metros.</summary>
    public const double WindowSillMeters = 1.0;
    public const double WindowMeters = 1.0;

    /// <summary>Passo de referência de um adulto descansado em chão leve (m/s).</summary>
    public const double ReferenceWalkMps = 1.4;

    /// <summary>AD-197o2: horas para atravessar uma célula de terreno leve no passo de referência (~1,07 s): o <c>CostWeights.Base</c>
    /// padrão do mundo do menu e da vila de código. A viagem dos NPCs custa metros reais, a mesma régua do passo do jogador.</summary>
    public const double CellBaseHours = CellMeters / ReferenceWalkMps / 3600.0;

    /// <summary>#469 (AD-346): lado da região do mapa gerado (tempo, clima do ano, temperatura), em metros. Com a célula de 1,5 m e ~70
    /// células por pessoa, a região de 5 células da grade abstrata (30 células por pessoa) virou 7,5 m e o mesmo lugar passou a ter 2,3×
    /// mais regiões só pela troca da unidade: 12 m guarda a mesma parte da vila por região de antes (5 × √(70/30) ≈ 7,6 células).</summary>
    public const double RegionMeters = 12.0;

    /// <summary>O lado da região do mapa gerado, em células.</summary>
    public const int RegionCells = (int)(RegionMeters / CellMeters);
}
