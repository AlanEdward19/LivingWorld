using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Behavior.Decision;

// Parte de BehaviorDecisionSystem — #594 (AD-403): a rua perto de casa (Rhythm.Outdoors, por fase da vida). De dia e longe da cama, quem está à
// toa em casa sai depois de um tempo e anda entre pontos da rua perto da porta, parando um pouco em cada um (a criança corre e brinca; o idoso
// dá a volta e para na soleira), e volta para casa de vez em quando. Parar com alguém ao alcance é conversar (a necessidade social). Só no passo
// fino (o tempo real): de hora em hora a pessoa segue o tempo livre de antes, byte a byte.
public sealed partial class BehaviorDecisionSystem
{
    /// <summary>A regra da rua que vale para esta pessoa agora (passo fino, a entrada da fase dela no dado, a idade, o marco de viajar);
    /// nula: a pessoa não sai à rua sem destino.</summary>
    internal static RhythmOutdoors? OutdoorsRulesFor(WorldState world, Npc npc)
    {
        if (!world.FineTime || world.ActionCatalog.Rhythm?.Outdoors is not { Count: > 0 } all) return null;
        int age = npc.AgeYears(world.CurrentDate);
        var stage = world.LifeStageRules.LifeStageOf(age);
        for (int i = 0; i < all.Count; i++)
            if (all[i].Stage == stage)
                return age >= all[i].MinAgeYears && world.OntogenyRules.IsEligible(npc.Development, ActionType.Travel) ? all[i] : null;
        return null;
    }

    /// <summary>A rua está aberta agora: claro (a luz do motor, com os minutos) e longe da hora de deitar da pessoa.</summary>
    private static bool OutdoorsOpen(WorldState world, Npc npc, RhythmOutdoors rules, long nowMs)
    {
        var rhythm = world.ActionCatalog.Rhythm!;
        if (PersonalRhythm.IsDarkMs(world, rhythm, nowMs)) return false;
        return PersonalRhythm.MsToBed(world, npc, rhythm, rules.Stage, nowMs) > (long)(rules.HomeBeforeBedHours * WorldMillis.PerHour);
    }

    private static Household? OutdoorsHome(WorldState world, Npc npc) =>
        npc.Household is { } h && world.FindHousehold(h) is { IsHomeless: false } home ? home : null;

    private static bool AtOutdoorsHome(WorldState world, Npc npc, Household home) => npc.CurrentLocation == home.Location || AtHomeIndoors(world, npc);

    /// <summary>Perto de casa: a até o raio da regra (Chebyshev) da porta.</summary>
    private static bool NearHome(Npc npc, Household home, RhythmOutdoors rules) =>
        Math.Max(Math.Abs(npc.CurrentLocation.X - home.Location.X), Math.Abs(npc.CurrentLocation.Y - home.Location.Y)) <= rules.RadiusCells;

    /// <summary>O plano de comida em curso (AD-186: o destino da ida à toa não se guarda por cima dele).</summary>
    private static bool FoodPlanActive(Npc npc) => npc.IntentStatus == IntentStatus.Active && npc.CurrentIntent is ActionType.Buy or ActionType.Eat;

    private static long Key(Npc npc, long salt) => unchecked(npc.Id.Value * 1_000_003L + salt);

    /// <summary>Quanto a pessoa para num ponto da rua (ms), sorteado pela chegada (sem stream guardado).</summary>
    private static long OutdoorsPauseMs(WorldState world, Npc npc, RhythmOutdoors rules) =>
        (long)((rules.PauseMinSeconds + world.Rng.DrawFor("outdoors-pause", Key(npc, npc.ActionStartedAtMs))
            * (rules.PauseMaxSeconds - rules.PauseMinSeconds)) * WorldMillis.PerSecond);

    /// <summary>O instante em que quem está à toa em casa sai para a rua: o tempo em casa (sorteado pela chegada) depois de chegar, e nunca
    /// antes de clarear (quem já esperava no escuro sai nos primeiros minutos de luz, até o tempo mínimo em casa: não todos no mesmo minuto).</summary>
    private static long HomeDueMs(WorldState world, Npc npc, RhythmOutdoors rules, long nowMs)
    {
        long stay = (long)((rules.HomeMinMinutes + world.Rng.DrawFor("outdoors-home", Key(npc, npc.ActionStartedAtMs))
            * (rules.HomeMaxMinutes - rules.HomeMinMinutes)) * 60 * WorldMillis.PerSecond);
        long light = PersonalRhythm.LightFromMs(world, world.ActionCatalog.Rhythm!, nowMs);
        long due = npc.ActionStartedAtMs + stay;
        if (world.ActionCatalog.Rhythm!.Light is { } bright && bright.StageOf(rules.Stage) is { EveningHomeFactor: < 1 } evening)
        {
            // #606: a noite clara chama para fora: do que resta em casa, a parte depois de EveningFromHour encurta
            long day = world.Calendar.HoursPerDay * WorldMillis.PerHour;
            long from = Math.Max(npc.ActionStartedAtMs, npc.ActionStartedAtMs / day * day + (long)(bright.EveningFromHour * WorldMillis.PerHour));
            if (due > from) due = from + (long)((due - from) * evening.EveningHomeFactor);
        }
        return due >= light ? due : light + (long)(world.Rng.DrawFor("outdoors-dawn", Key(npc, light)) * rules.HomeMinMinutes * 60 * WorldMillis.PerSecond);
    }

    /// <summary>Aonde vai quem está à toa (a escolha do tempo livre dele), pela regra da rua. Falso: a regra não decide (longe de casa num
    /// passeio de sempre: o tempo livre de antes). Destino nulo fica onde está. Na pausa (na rua ou em casa) fica; passada a pausa anda para
    /// outro ponto da rua ou, às vezes, para casa (ou para o tempo livre de sempre, saindo de casa); com a rua fechada (escuro, cama), a casa.</summary>
    private static bool TryOutdoorsDestination(WorldState world, Npc npc, RhythmOutdoors rules, MarketIndex marketIndex, out CellCoord? destination)
    {
        destination = null;
        if (OutdoorsHome(world, npc) is not { } home) return false;
        bool atHome = AtOutdoorsHome(world, npc, home);
        if (!atHome && !NearHome(npc, home, rules) && rules.LeisureShare > 0) return false; // num passeio de sempre (largo, conhecido): segue a regra dele
        if (FoodPlanActive(npc)) { if (!atHome) return false; return true; } // com a comida em plano (comer, comprar) a ida à toa não teria destino guardado (AD-186): fica
        long nowMs = world.CurrentDate.TotalMilliseconds;
        long now = world.CurrentDate.TotalHours;
        if (npc.Psyche is { } psyche && now < psyche.CalmFromTick
            && LivingWorld.Simulation.Cognition.PsycheMechanic.SocialWithdrawal(world, npc, now) > 0) { destination = HomeIfAway(world, npc, home); return true; } // de luto: em casa
        if (!OutdoorsOpen(world, npc, rules, nowMs)) { destination = HomeIfAway(world, npc, home); return true; }
        if (npc.CurrentAction is not (ActionType.Idle or ActionType.Socialize)) return true; // acabou de comer, de acordar, de chegar: a pausa começa agora
        if (nowMs < (atHome ? HomeDueMs(world, npc, rules, nowMs) : npc.ActionStartedAtMs + OutdoorsPauseMs(world, npc, rules))) return true;
        long key = Key(npc, nowMs / WorldMillis.PerSecond);
        if (atHome && world.Rng.DrawFor("outdoors-leisure", key) < rules.LeisureShare)
        {
            destination = ComputeLeisureDestination(world, npc, marketIndex, now, world.CurrentDate.Hour); // o tempo livre de sempre
            return true;
        }
        if (!atHome && world.Rng.DrawFor("outdoors-home-share", key) < rules.HomeShare) { destination = home.Location; return true; }
        destination = OutdoorsSpot(world, npc, home.Location, rules, key) ?? (atHome ? null : home.Location);
        return true;
    }

    /// <summary>Um ponto da rua perto de casa: a um terço, dois terços ou o raio inteiro, numa das oito direções (a primeira que o mapa deixa:
    /// no mapa, fora de prédio, alcançável a pé de casa), diferente de onde a pessoa está. Poucos pontos por casa: as rotas guardadas se repetem.</summary>
    private static CellCoord? OutdoorsSpot(WorldState world, Npc npc, CellCoord anchor, RhythmOutdoors rules, long key)
    {
        int radius = Math.Max(1, rules.RadiusCells);
        int distance = Math.Max(1, radius * (1 + Math.Min(2, (int)(world.Rng.DrawFor("outdoors-spot", key) * 3))) / 3);
        int start = Math.Min(7, (int)(world.Rng.DrawFor("outdoors-dir", key) * 8));
        for (int i = 0; i < 8; i++)
        {
            int d = (start + i) % 8;
            int dx = d switch { 0 or 1 or 7 => 1, 3 or 4 or 5 => -1, _ => 0 };
            int dy = d switch { 1 or 2 or 3 => 1, 5 or 6 or 7 => -1, _ => 0 };
            var cell = new CellCoord(anchor.X + dx * distance, anchor.Y + dy * distance);
            if (cell == npc.CurrentLocation || !world.Map.TryGetCell(cell, out _) || world.IsExtraordinaryConstructCell(cell)) continue;
            if (LivingWorld.Simulation.Cities.BuildingGroundIndex.Covered(world, cell) || LivingWorld.Simulation.Cities.HillGround.Takes(world, cell)) continue;
            if (LivingWorld.Simulation.Cities.Streets.StreetRoutes.OthersYard(world, npc, cell)) continue; // #674
            if (!RestPlaceResolver.IsReachable(world.Map, anchor, cell)) continue;
            return cell;
        }
        return null;
    }

    /// <summary>O instante em que quem está à toa sai de novo pela regra da rua (o fim da pausa na rua ou do tempo em casa; em casa no
    /// escuro da manhã, um pouco depois de clarear); <c>long.MaxValue</c> para quem a regra não move agora. O agendador acorda nele;
    /// <paramref name="entry"/>: o mundo acaba de entrar no passo fino (<see cref="NpcWakeScheduler.CatchUpOnFineEntry"/>).</summary>
    internal static long OutdoorsWakeMs(WorldState world, Npc npc, long nowMs, bool entry = false)
    {
        if (OutdoorsRulesFor(world, npc) is not { } rules || OutdoorsHome(world, npc) is not { } home) return long.MaxValue;
        // a ida à toa sem caminho (nenhuma perna, ou a perna parada ali mesmo) não tem a chegada no futuro para acordar a pessoa: ela olha em volta já
        if (npc.CurrentAction == ActionType.Travel && npc.TravelPurpose == ActionType.Idle && (npc.TravelLegTo is null || npc.TravelLegTo == npc.CurrentLocation)
            && npc.TravelLegEndMs <= nowMs)
            return nowMs + WorldMillis.PerSecond;
        if (npc.CurrentAction is not (ActionType.Idle or ActionType.Socialize) || FoodPlanActive(npc)) return long.MaxValue;
        bool atHome = AtOutdoorsHome(world, npc, home);
        if (!atHome && !NearHome(npc, home, rules) && rules.LeisureShare > 0) return long.MaxValue; // no passeio de sempre
        long due = atHome ? HomeDueMs(world, npc, rules, nowMs) : npc.ActionStartedAtMs + OutdoorsPauseMs(world, npc, rules);
        // passada a hora e ainda ali (ficou com a família, o turno vem já, a conversa): olha de novo depois do tempo mínimo (em casa) ou da pausa mais longa (na rua)
        if (due <= nowMs)
        {
            // na entrada no passo fino ninguém tentou ainda (a hora de antes era um resumo): quem já devia ter saído sai dentro de uma pausa, cada
            // um num instante, não todos no mesmo tick
            long wait = Math.Max(WorldMillis.PerSecond, (long)((atHome && !entry ? rules.HomeMinMinutes * 60 : rules.PauseMaxSeconds) * WorldMillis.PerSecond));
            due = nowMs + (entry ? WorldMillis.PerSecond + (long)(world.Rng.DrawFor("outdoors-entry", Key(npc, nowMs / WorldMillis.PerSecond)) * wait) : wait);
        }
        if (atHome && !OutdoorsOpen(world, npc, rules, due)) return long.MaxValue; // em casa e a rua estará fechada: nada a fazer lá
        return due;
    }

    /// <summary>Quem sai de um ponto da rua parou ali: com alguém ao alcance, foi a conversa dele (o efeito de <see cref="ApplySocialize"/>:
    /// a necessidade social, o laço com quem estava junto); sozinho, nada.</summary>
    private static void StoppedOutdoors(WorldState world, Npc npc, long now, TickContext ctx)
    {
        if (world.FamilyRules.Bonds is not { } bonds || OutdoorsHome(world, npc) is not { } home || AtOutdoorsHome(world, npc, home)) return;
        if (SomeoneWithin(world, npc, npc.CurrentLocation, bonds.SocializeRadius)) ApplySocialize(world, npc, now, ctx);
    }
}
