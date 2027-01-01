using System.Text.Json.Serialization;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Crime;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — violência, justiça e herança (AD-150). O furto continua em TheftRules (construtor).
public sealed partial class WorldState
{
    /// <summary>Violência, justiça e herança do cenário. Nulo = mundo antigo (snapshot anterior ao AD-150): omitido do
    /// snapshot e do hash, sem briga nem corte, herança toda ao cônjuge.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CrimeRules? CrimeRules { get; internal set; }

    /// <summary>Mágoas, casos, fichas e medo por cidade. Nulo com o crime desligado.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CrimeLedger? Crime { get; private set; }

    /// <summary>#165: alguém o prende agora (a cadeia, o asilo, o esconderijo ou o cativeiro de um sequestro): não sai para trabalhar, levar carga nem
    /// ajudar numa obra. A consulta de quem escolhe gente para um serviço fora de casa.</summary>
    internal bool IsHeld(NpcId npc) => Crime is { AnyHeld: true } crime && crime.Holds(npc.Value);

    /// <summary>#1258: levada de casa (a cadeia, o asilo, o cativeiro): não dá o peito a quem ficou. O banido escondido está em casa.</summary>
    internal bool IsTakenAway(NpcId npc) => Crime is { AnyHeld: true } crime
        && (crime.CaptivityOf(npc.Value) is not null || crime.Court?.AwayFromHome(npc.Value) == true);

    internal bool CrimeOn => CrimeRules is { Enabled: true } && Crime is not null;

    private readonly Dictionary<CityId, WatchRound> _watchRounds = [];

    /// <summary>#1020: os lugares da ronda de <paramref name="city"/>, em ordem. Refeito quando uma casa nasce ou muda, quando muda quem mora nela, quando abre uma
    /// banca ou duas cidades se juntam. Volátil, como <see cref="MayBeHomeAt"/>: sai do estado canônico.</summary>
    internal WatchRound WatchRoundOf(CityId city, int stride)
    {
        if (!_watchRounds.TryGetValue(city, out var round) || round.Stride != stride) _watchRounds[city] = round = new WatchRound(stride);
        return round.UpTo((LivingWorld.Domain.Population.Family.Household.LocationVersion, LivingWorld.Domain.Population.Family.Household.ResidentsVersion, _workplaces.Count),
            _households, _workplaces, city, Neighborhoods);
    }

    /// <summary>As bancas mudaram de cidade (fundação, fusão): a ronda se refaz na próxima pergunta.</summary>
    internal void ForgetWatchRounds() => _watchRounds.Clear();

    /// <summary>Liga violência, justiça e herança (criação do mundo) ou restaura o estado guardado (snapshot).</summary>
    public void UseCrime(CrimeRules? rules, CrimeLedger? ledger = null)
    {
        CrimeRules = rules is { Enabled: true } ? rules : null;
        Crime = CrimeRules is null ? null : ledger ?? new CrimeLedger();
        CanonicalHashCache.MarkPropertyDirty(nameof(CrimeRules));
        CanonicalHashCache.MarkPropertyDirty(nameof(Crime));
    }
}
