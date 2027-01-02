namespace LivingWorld.Domain.Shared;

/// <summary>#1256: os carimbos de um mundo: contadores que só sobem, para refazer o que se tirou dos prédios e das casas quando algo deles muda.
/// Cada mundo tem os seus, e o prédio, a casa e a pessoa recebem os do mundo em que entram: mexer num mundo não faz outro refazer nada.
/// Volátil: fora do snapshot e do hash. O passo é atômico porque quem lê pode estar em outro fio.</summary>
public sealed class WorldStamps
{
    private long _layout = 1, _open = 1, _homes = 1, _residents = 1, _kin = 1, _names = 1;

    /// <summary>Um prédio entrou ou saiu do mundo, mudou de cidade ou de planta, ou a obra dele terminou. Cada prédio que entra soma exatamente
    /// um: quem guarda a lista da cidade usa isso para só acrescentar os novos.</summary>
    public long Layout => Volatile.Read(ref _layout);

    /// <summary>Um prédio abriu ou fechou para gente de fora (#186).</summary>
    public long Open => Volatile.Read(ref _open);

    /// <summary>Uma casa nasceu, sumiu, mudou de célula, de cidade ou de prédio (#353).</summary>
    public long Homes => Volatile.Read(ref _homes);

    /// <summary>Mudou quem mora com quem, ou o que decide a cama de cada um: alguém entra ou sai de uma casa, casa, morre ou sai do mundo (#182).</summary>
    public long Residents => Volatile.Read(ref _residents);

    /// <summary>A lista de pessoas mudou, ou alguém ganhou pai ou mãe no registro (#1017): quem é filho de quem pode ser outro.</summary>
    public long Kin => Volatile.Read(ref _kin);

    /// <summary>Alguém trocou de nome (#1000).</summary>
    public long Names => Volatile.Read(ref _names);

    public void TouchLayout() => Interlocked.Increment(ref _layout);
    public void TouchOpen() => Interlocked.Increment(ref _open);
    public void TouchHomes() => Interlocked.Increment(ref _homes);
    public void TouchResidents() => Interlocked.Increment(ref _residents);
    public void TouchKin() => Interlocked.Increment(ref _kin);
    public void TouchNames() => Interlocked.Increment(ref _names);
}
