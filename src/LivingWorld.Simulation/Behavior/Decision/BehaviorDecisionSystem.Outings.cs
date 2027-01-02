using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;

namespace LivingWorld.Simulation.Behavior.Decision;

// Parte de BehaviorDecisionSystem — #242: o que a pessoa faz com o tempo livre (depois do turno, sem emprego): vai para casa, ao largo, ao
// mercado, à casa de quem conhece ou dá um passeio curto, com destino real e viagem em metros, em vez de ficar à toa onde estava.
public sealed partial class BehaviorDecisionSystem
{
    /// <summary>O motivo da viagem que o tempo livre guarda: conversar ou ficar à toa (as duas vão aonde a escolha mandou).</summary>
    internal static bool IsOutingPurpose(WorldState world, ActionType? purpose) =>
        purpose == ActionType.Socialize || (purpose == ActionType.Idle && world.StreetRules.AfterWorkOutings);

    /// <summary>#242: aonde vai quem escolheu <paramref name="candidate"/> (à toa ou conversar): a ida atrás de companhia (AD-186) vale primeiro
    /// (só para quem conversa); sem ela, o destino do tempo livre. Nulo: fica onde está. A ida em curso segue o destino guardado no intento.</summary>
    internal static CellCoord? OutingDestinationOf(WorldState world, Npc npc, ActionType candidate, MarketIndex marketIndex)
    {
        if (LivingWorld.Simulation.Cities.Visits.CityVisits.Any(world) && LivingWorld.Simulation.Cities.Visits.CityVisits.There(world, npc)) return null; // #204: de visita, fica nos lugares da visita
        if (npc.Invitation is { Kind: CustomKind.Lesson } && candidate == ActionType.Socialize && !world.StreetRules.AfterWorkOutings && LivingWorld.Simulation.Behavior.Needs.Customs.PlaceNow(world, npc) is { } lesson)
            return lesson == npc.CurrentLocation ? null : lesson; // #1371: a aula não depende de o mundo ter passeio
        if (!world.StreetRules.AfterWorkOutings)
            return candidate == ActionType.Socialize ? CompanyDestinationOf(world, npc) : null; // como antes: só a ida atrás de companhia
        // a ida em curso (ou recém-chegada) de um passeio segue o destino guardado no intento; a viagem por outro motivo que chegou (o posto) decide de novo
        if (npc.CurrentAction == ActionType.Travel && npc.TravelPurpose is ActionType.Socialize or ActionType.Idle)
            return CompanyTargetOf(npc) ?? GaveUpHomeOf(world, npc);
        if (LivingWorld.Simulation.Population.Family.ChildCare.KeepsHome(world, npc)) return null; // #149: ninguém vai à festa nem passear deixando só a pequena que não tem como levar
        if (LivingWorld.Simulation.Population.Family.ChildCare.CallsBack(world, npc) is { } waiting) return waiting; // nem do posto direto ao largo com ela só em casa
        if (LivingWorld.Simulation.Behavior.Needs.Customs.PlaceNow(world, npc) is { } custom) // #149: na hora do costume, lá; quem já chegou fica
        {
            if (custom == npc.CurrentLocation) return null;
            _leisure = (world.CacheKey, npc.Id.Value, world.CurrentDate.TotalMilliseconds, npc.CurrentLocation, custom);
            return custom;
        }
        if (LivingWorld.Simulation.Hearth.HearthNow.Afield(world, npc)) return null; // na mata, atrás de lenha ou de caça
        if (LivingWorld.Simulation.Hearth.HearthNow.TooColdToGoOut(world, npc)) // frio demais para a roupa: em casa, junto do fogo
            return npc.Household is { } warm && world.FindHousehold(warm) is { IsHomeless: false } fireside && fireside.Location != npc.CurrentLocation ? fireside.Location : null;
        if (LivingWorld.Simulation.Objects.SocialOuting.CalledBackSoon(world, npc, world.CurrentDate.TotalMilliseconds)) return null; // #508: a casa o chamaria de volta antes de a saída valer a pena: fica
        if (candidate == ActionType.Socialize && CompanyDestinationOf(world, npc) is { } company) return company;
        // quem quer conversar e já tem gente por perto (os colegas do posto, a família em casa) fica na conversa, na maior parte das vezes: a
        // viagem (de uma hora inteira no passo de hora cheia) comeria a janela da conversa; o resto da gente vai aonde a escolha mandou
        // #378: com a saída para ver gente no dado, "gente por perto" é o que a pessoa vê ao alcance da conversa (o mesmo andar, os dois fora ou no mesmo prédio), não quem está na loja ao lado
        if (candidate == ActionType.Socialize && world.FamilyRules.Bonds is { } bonds && !LivingWorld.Simulation.Behavior.Needs.SocialDays.Now(world, npc).Out // #149: na festa a família sai junto, não fica na sala
            && world.Rng.DrawFor("outing-stay", unchecked(npc.Id.Value * 1_000_003L + world.CurrentDate.TotalHours / Math.Max(1, world.StreetRules.OutingBlockHours)))
               < world.StreetRules.OutingStayWithCompany // #147 (custo): o sorteio antes da varredura: a mesma resposta, sem olhar em volta quando ele já decidiu
            && (LivingWorld.Simulation.Objects.SocialOuting.RulesOf(world) is null ? SomeoneWithin(world, npc, npc.CurrentLocation, bonds.SocializeRadius) : LivingWorld.Simulation.Objects.SocialInteractions.AnyoneInReach(world, npc)))
            return null;
        return LeisureDestinationOf(world, npc, marketIndex);
    }

    /// <summary>#488: a volta de quem desistiu do lugar de ver gente não perde o destino com um plano de comida em curso (o intento de comer não dá lugar ao "x,y" da ida, AD-186):
    /// sem isto a ida se desfazia na hora seguinte e a pessoa ficava as horas da conversa sozinha no mercado. A casa é também onde está a comida.</summary>
    private static CellCoord? GaveUpHomeOf(WorldState world, Npc npc) =>
        LivingWorld.Simulation.Objects.SocialOuting.LeavingWakes(world) && LivingWorld.Simulation.Objects.SocialOuting.GaveUpHere(world, npc) && npc.Household is { } hh
        && world.FindHousehold(hh) is { IsHomeless: false } home ? home.Location : null;

    /// <summary>#406: a utilidade escolheu <c>Travel</c> sem motivo (a base das ações sem necessidade vence a conversa que a solidão desconta). Com a
    /// companhia crítica (<see cref="SocialCriticalNeed"/>) e sem ida de verdade em curso (a fonte, a mudança, o espólio), a vontade de sair vira o que
    /// ela quer dizer: a conversa, que vai atrás de companhia pelo caminho de sempre (a ida com destino de AD-186/#378, quem está em casa, a visita) ou,
    /// para quem ainda não conversa (o marco de <c>Socialize</c>), ficar. Antes a ida sem destino caía na cama, no posto ou na banca e a pessoa ia e
    /// voltava sem procurar ninguém. Mesma regra para todo corpo que a utilidade decide.</summary>
    private static ActionType LonelyInsteadOfAimless(WorldState world, Npc npc, long now)
    {
        if (npc.SocialAt(now) > SocialCriticalNeed) return ActionType.Travel;
        var here = npc.CurrentLocation;
        if (LivingWorld.Simulation.Economy.Supply.WaterFetch.ErrandDestination(world, npc) is { } water && water != here
            || LivingWorld.Simulation.Population.Presence.Encounters.ErrandDestination(world, npc) is { } meeting && meeting != here
            || RelocationDestinationOf(world, npc) is { } relocation && relocation != here
            || LivingWorld.Simulation.Invention.Leavings.ErrandDestination(world, npc) is { } errand && errand != here)
            return ActionType.Travel;
        return ConstrainByDevelopment(world, npc, ActionType.Socialize);
    }

    /// <summary>#242: a rotina da hora é trabalho (o à toa veio de humor, corpo ou cuidado): não sai a passear. Posto por quem decide, só na escolha.</summary>
    [ThreadStatic] internal static bool _onDuty;

    [ThreadStatic] private static (object? WorldKey, long Npc, long AtMs, CellCoord From, CellCoord? Result) _leisure; // #771: a chave é o instante, não a hora

    /// <summary>#149: num dia que chama ao largo, quem mora longe também vai: até tantas vezes a distância de sempre.</summary>
    private const int FeastReach = 3;

    private enum LeisureKind : byte { Home, Square, Market, Friend, Stroll, Venue, Table }

    private static LivingWorld.Domain.Behavior.Needs.NeedPlace PlaceOfKind(LeisureKind kind) => kind switch
    {
        LeisureKind.Home => LivingWorld.Domain.Behavior.Needs.NeedPlace.Home,
        LeisureKind.Square => LivingWorld.Domain.Behavior.Needs.NeedPlace.Square,
        LeisureKind.Market => LivingWorld.Domain.Behavior.Needs.NeedPlace.Market,
        LeisureKind.Friend => LivingWorld.Domain.Behavior.Needs.NeedPlace.Friend,
        LeisureKind.Venue or LeisureKind.Table /* #186: a mesa aberta é o lugar de lazer de quem não tem taverna */ => LivingWorld.Domain.Behavior.Needs.NeedPlace.Venue,
        _ => LivingWorld.Domain.Behavior.Needs.NeedPlace.Stroll,
    };

    internal static CellCoord? LeisureDestinationOf(WorldState world, Npc npc, MarketIndex marketIndex)
    {
        var rules = world.StreetRules;
        long now = world.CurrentDate.TotalHours;
        int hour = world.CurrentDate.Hour;
        // #378: quem esperou no lugar de ver gente sem ninguém ao alcance desistiu: volta para casa (antes ficava até o bloco de 6 h virar, horas sozinho no largo).
        // #398: vale também na hora do turno (quem largou o posto pela falta de gente e não achou ninguém na casa do conhecido não fica lá sozinho)
        if (LivingWorld.Simulation.Objects.SocialOuting.GaveUpHere(world, npc) && npc.Household is { } giveUpHh && world.FindHousehold(giveUpHh) is { IsHomeless: false } giveUpHome)
        {
            _leisure = (world.CacheKey, npc.Id.Value, world.CurrentDate.TotalMilliseconds, npc.CurrentLocation, giveUpHome.Location); // a saída guarda o destino no intento (PinCompanyTarget)
            return giveUpHome.Location;
        }
        if (_onDuty) return null;
        // #691: a fenda entre dois universos: na folga, o medroso sai da região (e não volta) e o curioso vai olhar
        if (world.Multiverse?.Incursions is not null && LivingWorld.Simulation.Multiverse.Incursions.IncursionReaction.Decides(world, npc, out var rift))
        {
            _leisure = (world.CacheKey, npc.Id.Value, world.CurrentDate.TotalMilliseconds, npc.CurrentLocation, rift); // a saída guarda este destino no intento
            return rift;
        }
        if (world.Extraordinary.Enabled && LivingWorld.Simulation.Extraordinary.Realtime.PowerSunSeeking.Spot(world, npc) is { } sunny) // #1156: quem vive do sol
        {
            _leisure = (world.CacheKey, npc.Id.Value, world.CurrentDate.TotalMilliseconds, npc.CurrentLocation, sunny);
            return sunny;
        }
        // #594: a rua perto de casa (no passo fino, com Rhythm.Outdoors no dado): a criança brinca, o idoso dá a volta; a escolha guarda o destino para a ida
        if (OutdoorsRulesFor(world, npc) is { } outdoors && TryOutdoorsDestination(world, npc, outdoors, marketIndex, out var spot))
        {
            _leisure = (world.CacheKey, npc.Id.Value, world.CurrentDate.TotalMilliseconds, npc.CurrentLocation, spot);
            return spot;
        }
        // #297: a saída ao largo por passatempo: na ida e na estada o largo, passada a estada a casa
        if (world.Careers is { Outings.Count: > 0 } && LivingWorld.Simulation.Objects.PastimeOuting.Destination(world, npc, world.CurrentDate.TotalMilliseconds) is { } pastime)
        {
            _leisure = (world.CacheKey, npc.Id.Value, world.CurrentDate.TotalMilliseconds, npc.CurrentLocation, pastime);
            return pastime;
        }
        // #282: com o ritmo pessoal a noite não é uma janela de relógio: o escuro do motor só pesa contra sair (ComputeLeisureDestination)
        if (world.ActionCatalog.Rhythm is null && (hour < rules.OutingFromHour || hour > rules.OutingUntilHour)) return null;
        var last = _leisure;
        if (ReferenceEquals(last.WorldKey, world.CacheKey) && last.Npc == npc.Id.Value && last.AtMs == world.CurrentDate.TotalMilliseconds && last.From == npc.CurrentLocation) return last.Result;
        var result = ComputeLeisureDestination(world, npc, marketIndex, now, hour);
        _leisure = (world.CacheKey, npc.Id.Value, world.CurrentDate.TotalMilliseconds, npc.CurrentLocation, result);
        return result;
    }

    private static CellCoord? ComputeLeisureDestination(WorldState world, Npc npc, MarketIndex marketIndex, long now, int hour)
    {
        var rules = world.StreetRules;
        // criança (e quem ainda não anda) não sai sozinha; quem está de luto e quem cuida de doente no dia de cuidado fica em casa
        if (world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Child) return null;
        if (!world.OntogenyRules.IsEligible(npc.Development, ActionType.Travel)) return null;
        var home = npc.Household is { } hh ? world.FindHousehold(hh) : null;
        // #493: "fica em casa" é a casa, não onde a pessoa está: fora dela (a soleira, a rua, o largo) a folga é a volta. Antes a Helena, recolhida (luto, AD-138), saía pela parede para a rua
        // na passada de hora em hora e ficava lá em pé, a 2 células de casa, até 105 min (nada a mandava de volta: a folga dela era "ficar onde está")
        if (world.IsCaregiver(npc.Id) && LivingWorld.Simulation.Health.SickBehavior.IsCareDay(world, npc.Id, now)) return HomeIfAway(world, npc, home);
        if (LivingWorld.Simulation.Population.Family.HouseholdCare.StaysHome(world, npc, now)) return HomeIfAway(world, npc, home); // #151
        if (LivingWorld.Simulation.Players.Aftershock.KeepsFromWork(world, npc)) return HomeIfAway(world, npc, home); // #1460: abalado, vai para casa
        if (npc.Psyche is { } psyche && now < psyche.CalmFromTick
            && LivingWorld.Simulation.Cognition.PsycheMechanic.SocialWithdrawal(world, npc, now) > 0) return HomeIfAway(world, npc, home);

        CellCoord anchor = home is { IsHomeless: false } ? home.Location : npc.CurrentLocation;
        int maxCells = world.NeedsRules.Psyche.SeekCompanyMaxCells;
        double tired = 100 - npc.SleepAt(now);
        double lonely = 100 - npc.SocialAt(now);
        // #282: o fim do dia é o da pessoa (perto da hora dela de deitar), e o escuro do motor abaixa a vontade de sair (mole, nunca portão)
        var rhythm = world.ActionCatalog.Rhythm;
        bool evening = rhythm is null ? hour >= rules.OutingHomewardHour
            : LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.HoursToBed(world, npc, rhythm, world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)), now) <= rhythm.HomewardBeforeBedHours;
        double outside = rhythm is not null && LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.IsDark(world, rhythm, now) && !LivingWorld.Simulation.Extraordinary.Study.SpellActs.Lit(world, npc) ? rhythm.DarkOutingFactor : 1;

        long key = unchecked(npc.Id.Value * 1_000_003L + now / Math.Max(1, rules.OutingBlockHours));
        // quem já está num dos lugares de folga (em casa, no largo, na casa do conhecido) fica, na maior parte das vezes, até o bloco virar:
        // trocar de lugar a cada despertar é andar o dia todo (e, de hora em hora, uma hora de viagem cada)
        bool stays = !IsRestless(world, npc) /* #1428 */ && world.Rng.DrawFor("outing-stay2", key) < rules.OutingStayWithCompany;
        var here = npc.CurrentLocation;
        var feast = LivingWorld.Simulation.Behavior.Needs.SocialDays.Now(world, npc); // #149: o que o dia do calendário soma a cada destino; a festa tira de casa
        int toSquare = feast.Square > 0 ? maxCells * FeastReach : maxCells;
        // #147 (custo): em casa e no largo a resposta sai antes de procurar os outros lugares, que ela não olha
        if (stays && (home is { IsHomeless: false } && here == home.Location && !feast.Out || LivingWorld.Simulation.Extraordinary.Study.StudySquare.Of(world, npc) is { } mine && here == mine && Near(here, anchor, toSquare))) return null;

        Span<(LeisureKind Kind, CellCoord Cell, double Weight)> options = stackalloc (LeisureKind, CellCoord, double)[7];
        int count = 0;
        if (home is { IsHomeless: false }) options[count++] = (LeisureKind.Home, home.Location, 20 + tired / 2 + (evening ? 30 : 0) + feast.Home + (LivingWorld.Simulation.Cities.Houses.OpenHouses.Keeps(world, npc) ? rules.OpenHouses!.KeeperHomeWeight : 0)); // #186: quem mantém mesa aberta fica para atender

        var square = LivingWorld.Simulation.Extraordinary.Study.StudySquare.Of(world, npc);
        if (square is { } open && Near(open, anchor, toSquare))
            options[count++] = (LeisureKind.Square, open, (10 + lonely / 2 - (evening ? 6 : 0) + feast.Square) * outside * LivingWorld.Simulation.Objects.SocialOuting.Belief(world, npc, open, world.CurrentDate.TotalMilliseconds) * KnowledgeMechanic.PlaceAppeal(world, npc, open, now)); // #378: o largo que ela achou vazio a essa hora pesa menos

        if (marketIndex.NearestFrom(anchor) is { } market && Near(market.Location, anchor, maxCells) // #495: a casa vazia também (fora da visão do tick)
            && market.Location != square)
            options[count++] = (LeisureKind.Market, market.Location, ((evening ? 3 : 6 + lonely / 4) + feast.Market) * outside * LivingWorld.Simulation.Objects.SocialOuting.Belief(world, npc, market.Location, world.CurrentDate.TotalMilliseconds) * KnowledgeMechanic.PlaceAppeal(world, npc, market.Location, now));

        if (FriendHome(world, npc, anchor, maxCells) is { } friendHome && friendHome != anchor)
            options[count++] = (LeisureKind.Friend, friendHome, (10 + lonely / 2 - (evening ? 6 : 0) + feast.Friend) * outside * LivingWorld.Simulation.Objects.SocialOuting.Belief(world, npc, friendHome, world.CurrentDate.TotalMilliseconds) * KnowledgeMechanic.PlaceAppeal(world, npc, friendHome, now)); // #398: a casa que achou vazia a essa hora pesa menos

        // #186: a mesa aberta de alguém: há gente e luz lá, também à noite (o escuro pesa menos que para o largo)
        if (LivingWorld.Simulation.Cities.Houses.OpenHouses.TableNear(world, npc, anchor) is { } table && table != anchor)
            options[count++] = (LeisureKind.Table, table, (rules.OpenHouses!.TableWeight + rules.OpenHouses.TableLonely * lonely) * (outside < 1 ? Math.Max(outside, rules.OpenHouses.DarkFactor) : 1)
                * LivingWorld.Simulation.Objects.SocialOuting.Belief(world, npc, table, world.CurrentDate.TotalMilliseconds));

        if (!evening && StrollTarget(world, npc, anchor, key) is { } stroll)
            options[count++] = (LeisureKind.Stroll, stroll, 6 * PersonalityRules.Lean(world.NeedsRules.Psyche.PersonalityOrDefault.OpenStrolls, npc.Personality.Openness) /* #150 */ * outside * KnowledgeMechanic.PlaceAppeal(world, npc, stroll, now)); // #145: onde passou perigo, vai menos

        // #147: o lugar de lazer que o cenário declara (a taverna, o salão), só com o catálogo de necessidades; e o que a necessidade baixa soma a cada destino
        if (InnerNeeds.TablesOf(world.NeedsRules) is { } needs)
        {
            if (needs.HasVenues && InnerNeeds.VenueNear(world, anchor, maxCells) is { } venue)
                options[count++] = (LeisureKind.Venue, venue, (evening ? 6 : 8 + lonely / 3) * outside);
            for (int i = 0; i < count; i++)
                options[i].Weight = InnerNeeds.Destination(world, npc, PlaceOfKind(options[i].Kind), options[i].Cell, options[i].Weight, outside);
        }

        if (count == 0) return null;
        for (int i = 0; stays && i < count; i++)
            if (options[i].Cell == here && options[i].Kind != LeisureKind.Stroll && !(feast.Out && options[i].Kind == LeisureKind.Home)) return null;
        double total = 0;
        for (int i = 0; i < count; i++) total += options[i].Weight;
        double pick = world.Rng.DrawFor("outing", key) * total;
        for (int i = 0; i < count; i++)
        {
            pick -= options[i].Weight;
            if (pick < 0 || i == count - 1) return options[i].Cell;
        }
        return null;
    }

    /// <summary>#493: a casa, para quem está fora dela (nem na célula nem na planta da casa); nulo para quem já está em casa ou não tem casa.</summary>
    private static CellCoord? HomeIfAway(WorldState world, Npc npc, LivingWorld.Domain.Population.Family.Household? home) =>
        home is { IsHomeless: false } && npc.CurrentLocation != home.Location && !AtHomeIndoors(world, npc) ? home.Location : null;

    /// <summary>#286: o mundo tem visitas de verdade (<c>Social.rules.visits</c>): ir à casa de outra família é andar até a porta e tocar a campainha (<see cref="LivingWorld.Simulation.Objects.Visits"/>), e quem
    /// mora decide se recebe. Sem isto a folga e a ida atrás de companhia levavam a pessoa à casa do conhecido e a deixavam lá, usando a pia e a TV dos outros por horas (Dona Lúcia, 4,5 h no teste de jogo 15).</summary>
    internal static bool DoorbellVisits(WorldState world) => world.ObjectCatalog?.Social?.Rules.Visits is not null;

    /// <summary>#286: a célula é o chão da casa de outra família, no mundo com visitas de verdade: o passeio não termina dentro da casa do vizinho (só a visita, pela campainha, entra).</summary>
    private static bool OthersDwelling(WorldState world, Npc npc, CellCoord cell)
    {
        if (!DoorbellVisits(world) || LivingWorld.Simulation.Players.PlayerGround.BuildingIdAt(world, cell) is not { } building) return false; // #324: só o id (o passo à toa pergunta por célula vizinha)
        foreach (var h in world.Households)
            if (h.Dwelling?.Value == building) return h.Id != npc.Household;
        return false;
    }

    private static bool Near(CellCoord a, CellCoord b, int cells) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) <= cells;

    /// <summary>A casa de quem a pessoa mais gosta (afeto acima de zero; empate pelo menor id) na mesma cidade, perto o bastante de casa.
    /// Não depende de o conhecido estar lá: a escolha vale o bloco todo.</summary>
    private static CellCoord? FriendHome(WorldState world, Npc npc, CellCoord anchor, int maxCells)
    {
        if (DoorbellVisits(world)) return null; // #286: com visitas de verdade, a casa do conhecido é pela campainha (Visits), não um lugar de folga onde se entra e fica
        var targets = world.RelationshipTargetsOf(npc.Id);
        if (world.DearestOf(npc.Id) is not { } dearest) return null;
        // #147: quase sempre o de quem mais gosta serve; só se não (morreu, mudou, mora longe) olha os outros
        if (HomeOfFriend(world, npc, world.OtherOf(dearest), anchor, maxCells) is { } first) return first;
        var owned = world.RelationshipsFrom(npc.Id);
        CellCoord? best = null;
        double bestAffection = 0;
        long bestId = long.MaxValue;
        for (int i = 0; i < targets.Count; i++)
        {
            double affection = owned![i].Affection;
            if (affection <= 0 || affection < bestAffection || (affection == bestAffection && targets[i].Value > bestId)) continue;
            if (HomeOfFriend(world, npc, world.OtherOf(owned[i]), anchor, maxCells) is not { } theirs) continue;
            (best, bestAffection, bestId) = (theirs, affection, targets[i].Value);
        }
        return best;
    }

    /// <summary>A casa de <paramref name="other"/>, se está vivo, na mesma cidade e a até <paramref name="maxCells"/> da casa da pessoa.</summary>
    private static CellCoord? HomeOfFriend(WorldState world, Npc npc, Npc? other, CellCoord anchor, int maxCells) =>
        other is { IsAlive: true, Household: { } fh } friend && friend.City == npc.City
            && world.FindHousehold(fh) is { IsHomeless: false } home && Near(home.Location, anchor, maxCells) ? home.Location : null;

    /// <summary>O passeio curto: uma célula a de <c>OutingStrollMinCells</c> a <c>OutingStrollMaxCells</c> da casa, numa das oito direções
    /// (a primeira que o mapa deixa), alcançável a pé. Sem sorteio guardado: sai da chave da pessoa e do bloco.</summary>
    private static CellCoord? StrollTarget(WorldState world, Npc npc, CellCoord anchor, long key)
    {
        // #147 (custo): o bloco inteiro dá a mesma célula enquanto os prédios não mudam (o mapa não muda): fica guardada na pessoa
        if (world.StreetRules is not { CompanyLeavingWakes: true } || world.FineTime || world.ExtraordinaryConstructs.Count > 0) return FindStroll(world, npc, anchor, key);
        var cover = LivingWorld.Simulation.Cities.BuildingGroundIndex.Current(world);
        var memo = NpcMemo.Of(npc);
        if (memo.StrollKey != key || memo.StrollFrom != anchor || !ReferenceEquals(memo.StrollCover, cover) || memo.StrollRules != world.StreetRules)
            (memo.StrollKey, memo.StrollFrom, memo.StrollCover, memo.StrollRules, memo.Stroll) = (key, anchor, cover, world.StreetRules, FindStroll(world, npc, anchor, key));
        return memo.Stroll;
    }

    private static CellCoord? FindStroll(WorldState world, Npc npc, CellCoord anchor, long key)
    {
        var rules = world.StreetRules;
        int min = Math.Max(1, rules.OutingStrollMinCells), max = Math.Max(min, rules.OutingStrollMaxCells);
        double u = world.Rng.DrawFor("outing-stroll", key);
        // três distâncias (curta, média, longa) e oito direções: poucos destinos por casa, então as rotas guardadas se repetem
        int distance = min + (max - min) * Math.Min(2, (int)(u * 3)) / 2;
        int start = Math.Min(7, (int)(world.Rng.DrawFor("outing-dir", key) * 8));
        // #488: de hora em hora o passeio é na rua. A célula na planta de um prédio (a própria casa comprida, a oficina) deixava a pessoa "dentro" dele na chegada, com a pose de onde saiu,
        // vendo a família como companhia: a espera sozinha não contava e ela ficava as horas da ação ali. No passo fino o interior é de verdade (entra pela porta e fica em casa); lá
        // tirar essas células levava o passeio para a porta de casa, fora do destino guardado, e a Helena ficava 110 min ali sozinha sem desistir (sandbox, semente 5)
        bool street = rules.CompanyLeavingWakes && !world.FineTime;
        for (int i = 0; i < 8; i++)
        {
            int d = (start + i) % 8;
            int dx = d switch { 0 or 1 or 7 => 1, 3 or 4 or 5 => -1, _ => 0 };
            int dy = d switch { 1 or 2 or 3 => 1, 5 or 6 or 7 => -1, _ => 0 };
            var cell = new CellCoord(anchor.X + dx * distance, anchor.Y + dy * distance);
            if (!world.Map.TryGetCell(cell, out _) || world.IsExtraordinaryConstructCell(cell)) continue;
            // #496 (custo): na rua, a célula de prédio sai antes do resto (a casa dos outros, OthersDwelling, é célula de prédio: não precisa da segunda pergunta)
            if (street ? LivingWorld.Simulation.Cities.BuildingGroundIndex.Covered(world, cell) : OthersDwelling(world, npc, cell)) continue;
            if (LivingWorld.Simulation.Cities.HillGround.Takes(world, cell)) continue;
            if (LivingWorld.Simulation.Cities.Streets.StreetRoutes.OthersYard(world, npc, cell)) continue; // #674
            if (LivingWorld.Simulation.Objects.CarBays.Of(world) is { } lot && lot.Cells.Contains(cell)) continue; // #1417: ninguém passeia até uma vaga de carro
            if (!RestPlaceResolver.IsReachable(world, anchor, cell)) continue;
            return cell;
        }
        return null;
    }
}

