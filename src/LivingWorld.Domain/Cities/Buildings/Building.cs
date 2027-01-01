using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cities.Buildings;

/// <summary>Edifício concluído de uma <see cref="City"/>. Mesmo molde de
/// <see cref="Workplace"/>: identidade + tipo do catálogo (<see cref="CityCatalog"/>). <see
/// cref="Position"/>/<see cref="Orientation"/> só existem para prédios
/// autorados no World Creator — <c>null</c> para os que o motor constrói durante a simulação
/// (<see cref="ConstructionSystem"/> ainda não escolhe posição/orientação, G4).</summary>
public sealed class Building(
    BuildingId id, CityId city, int buildingTypeId, long completedAtTick,
    CellCoord? position = null, int? orientation = null, long? clusterFoundingScheduledAtTick = null, int? croftCells = null,
    BuildingShape? shape = null)
{
    private static long s_layoutVersion = 1;

    /// <summary>Contador monotônico, de todo o processo, incrementado quando um prédio é criado ou muda de
    /// cidade — as únicas mudanças que alteram o conjunto de prédios de uma cidade. Serve só para invalidar
    /// caches derivados do layout (caixas de footprint, limites crescidos).</summary>
    public static long LayoutVersion => Volatile.Read(ref s_layoutVersion);

    private static long TouchLayout(long value)
    {
        Interlocked.Increment(ref s_layoutVersion);
        return value;
    }

    public BuildingId Id { get; } = id;
    public CityId City { get; private set; } = city;
    public int BuildingTypeId { get; } = buildingTypeId;
    public long CompletedAtTick { get; private set; } = TouchLayout(completedAtTick);

    /// <summary>AD-184: obra em curso neste lote (o canteiro: estacas, material e paredes subindo); nulo = prédio pronto. Enquanto
    /// não fica pronto, ninguém mora nem trabalha nele, mas o lote é dele. <see cref="CompletedAtTick"/> é o início da obra até
    /// <see cref="Complete"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? UnderWork { get; set; }

    /// <summary>ADR-0073: quanto da estrutura foi destruído, em milésimos (0 = inteiro, 1000 = ruína). Só o reparo pago baixa.</summary>
    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int DamagePm { get; private set; }

    public void TakeDamage(int pm) => DamagePm = Math.Clamp(DamagePm + Math.Max(0, pm), 0, 1000);

    /// <summary>A obra de reparo repôs <paramref name="pm"/> milésimos (o dano de depois de ela abrir fica para outra).</summary>
    public void Mend(int pm) => DamagePm = Math.Clamp(DamagePm - Math.Max(0, pm), 0, 1000);

    /// <summary>O canteiro foi desfeito (obra abandonada): o lote volta a ser livre (os caches de layout se invalidam).</summary>
    public static void TouchLayoutVersion() => Interlocked.Increment(ref s_layoutVersion);

    /// <summary>A obra terminou: o prédio passa a existir de verdade neste tick.</summary>
    public void Complete(long tick)
    {
        UnderWork = null;
        CompletedAtTick = tick;
        Interlocked.Increment(ref s_layoutVersion);
    }
    public CellCoord? Position { get; private set; } = position;
    public int? Orientation { get; private set; } = orientation;

    /// <summary>AD-192 (08d 170): o prédio derivado (sem posição gravada: snapshot antigo, obra sem lote) passa a ter o lote gravado
    /// — a posição em que já estava, a orientação com a porta para a rua e o quintal. Nada muda se já tem posição.</summary>
    public void RecordLot(CellCoord at, int orientationDegrees, int croft)
    {
        if (Position is not null) return;
        Position = at;
        Orientation = orientationDegrees;
        CroftCells = croft;
        Interlocked.Increment(ref s_layoutVersion);
    }

    /// <summary>AD-173: fundo do quintal (croft) que quem construiu escolheu, em células atrás da parede oposta à porta;
    /// 0 = sem quintal. Nulo nos prédios de antes e nos que o motor deriva (aí a escolha é recalculada pelo lugar).</summary>
    public int? CroftCells { get; private set; } = croftCells;

    /// <summary>Tamanho da planta declarado pelo cenário (<c>Rooms.shapes</c>: largura, fundo e andares); nulo = o de sempre pelo tipo
    /// (<see cref="BuildingFootprintGenerator"/>). Gravado ao semear a casa, para a planta não depender de nada fora do prédio.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BuildingShape? Shape => _shape;

    private BuildingShape? _shape = shape; // só muda numa cópia nova (Reshaped): a planta derivada se guarda por objeto

    /// <summary>#264: o que o morador mudou na casa (móveis comprados, paredes, células novas, pintura); nulo = nada mudou (fora do snapshot e do hash).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HomeEdit? Edit { get; set; }

    /// <summary>#1426: o veículo da casa (o modelo do catálogo, a cor, a idade); nulo = ainda não escolhido, ou casa sem veículo no dado (fora do snapshot e do hash).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Domain.Objects.OwnedVehicle? Vehicle
    {
        get => _vehicle;
        set
        {
            if (_vehicle?.Model != value?.Model) Interlocked.Increment(ref s_vehicleVersion);
            _vehicle = value;
        }
    }

    private LivingWorld.Domain.Objects.OwnedVehicle? _vehicle;
    private static long s_vehicleVersion;

    /// <summary>#1426: muda quando alguma casa troca de modelo de veículo; só diz que é hora de conferir o que se guardou das vagas.</summary>
    public static long VehicleVersion => Volatile.Read(ref s_vehicleVersion);

    /// <summary>#186: a casa atende gente de fora (mesa, venda, cama de aluguel); nulo = não atende (fora do snapshot e do hash).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public OpenHouse? Open
    {
        get => _open;
        set
        {
            _open = value;
            Interlocked.Increment(ref s_openVersion);
        }
    }

    private OpenHouse? _open;

    /// <summary>#218: a técnica com que cada parte foi feita; nulo = nenhuma inventada (fora do snapshot e do hash).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BuildingFabric? Fabric { get; set; }

    private static long s_openVersion = 1;

    /// <summary>Muda quando um prédio abre, fecha ou é restaurado aberto (invalida o índice de casas abertas).</summary>
    public static long OpenVersion => Volatile.Read(ref s_openVersion);

    /// <summary>#516: quantas camas da gente da casa (<c>FamilyBeds</c> do catálogo: a enxerga de cada filho) já foram postas aqui; só cresce, e só até o máximo do dado.
    /// 0 = nenhuma (fora do snapshot e do hash).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int FamilyBeds { get; set; }

    /// <summary>Tick em que a fundação de um cluster de overflow contendo este prédio foi agendada
    /// — espelha <see cref="City.FoundingScheduledAtTick"/>.
    /// <c>null</c> enquanto nenhuma fundação estiver pendente; impede que o mesmo cluster seja
    /// agendado duas vezes.</summary>
    public long? ClusterFoundingScheduledAtTick { get; private set; } = clusterFoundingScheduledAtTick;

    /// <summary>#186: o mesmo prédio com outra planta (a obra acrescentou andar): tudo o que é dele segue com ele. É um objeto novo
    /// porque a planta derivada se guarda por objeto.</summary>
    public Building Reshaped(BuildingShape shape)
    {
        var copy = (Building)MemberwiseClone(); // tudo segue, também o campo que um dia se somar: a lista à mão perdia as camas dos filhos e o dano
        copy._shape = shape;
        Interlocked.Increment(ref s_layoutVersion);
        Interlocked.Increment(ref s_openVersion);
        return copy;
    }

    public void MarkClusterFoundingScheduled(long tick) => ClusterFoundingScheduledAtTick = tick;

    /// <summary>A tentativa acabou sem cidade (#173): o aglomerado pode ser agendado de novo.</summary>
    public void ClearClusterFoundingScheduled() => ClusterFoundingScheduledAtTick = null;

    /// <summary>Muda a cidade proprietária do prédio —
    /// espelha <see cref="Npc.JoinCity"/>/<see cref="Household.JoinCity"/>: usado quando um cluster
    /// de overflow funda uma cidade nova e este prédio é reatribuído a ela.</summary>
    public void JoinCity(CityId newCity)
    {
        City = newCity;
        Interlocked.Increment(ref s_layoutVersion);
    }
}
