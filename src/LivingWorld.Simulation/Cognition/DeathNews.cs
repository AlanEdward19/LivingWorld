using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cognition;

/// <summary>A notícia da morte (#144). Quem estava junto sabe na hora. A casa sabe quando alguém chega com a notícia: quem viu e conhece a
/// família vai direto (o tempo do caminho); quem não conhece demora mais; sem ninguém por perto, a casa dá falta, se preocupa, sai à procura
/// e acha. Os de fora sabem numa conversa com quem sabe, ou quando a vila inteira já sabe. O luto, e a sede de vingança, começam ao saber.
/// Tudo por evento agendado: sem morte longe, nada roda.</summary>
[LivingCapability("DEATH_NEWS", Events = [WorldEventKind.DeathNewsHeard], Consumers = ["timeline.knowledge"])]
public sealed class DeathNews : ISimulationSystem
{
    public const string SystemName = "death-news";
    public const string ByWitness = "testemunha", BySearch = "procura", ByTalk = "conversa", ByVillage = "vila";
    private const string Hourly = "ronda", Missed = "falta", Village = "vila";
    private const int MaxKnowers = 40;

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Yearly;

    public void Tick(WorldState world, TickContext ctx)
    {
    }

    private static GossipRules RulesOf(WorldState world) => world.NeedsRules.Psyche.GossipOrDefault;

    /// <summary>Quem enluta por <paramref name="dead"/> e não estava junto fica à espera da notícia; devolve só quem já sabe.</summary>
    internal static bool Open(WorldState world, TickContext ctx, Npc dead, SortedDictionary<long, (LifeEventKind Kind, double Scale)> mourned)
    {
        var rules = RulesOf(world);
        if (!rules.DeathNews || mourned.Count == 0) return false;
        var place = dead.CurrentLocation;
        List<DeathMourner>? waiting = null;
        foreach (var (id, (kind, scale)) in mourned)
            if (world.FindNpc(new NpcId(id)) is { } mourner && !Near(mourner.CurrentLocation, place, rules.SightCells) && !Gossip.KnowsOfDeath(mourner, dead.Id.Value, ctx.CurrentTick))
                (waiting ??= []).Add(new DeathMourner
                {
                    Id = id,
                    Kind = kind,
                    Scale = scale,
                    SameHome = dead.Household is { } shared && mourner.Household == shared,
                });
        if (waiting is null) return false;

        var entry = new UnheardDeath { Dead = dead.Id.Value, Tick = ctx.CurrentTick, Place = place, Home = dead.Household?.Value ?? -1, Waiting = waiting, Fact = Gossip.OwnPowerDeath(world, dead.Id)?.Id.Value };
        foreach (var who in waiting) mourned.Remove(who.Id);
        world.DeathNewsBook().Entries.Add(entry);
        if (!Witnessed(world, ctx, entry, dead, awakeOnly: false))
        {
            ctx.ScheduleEvent(ctx.CurrentTick + 1, SystemName, Payload(entry.Dead, Hourly));
            ctx.ScheduleEvent(ctx.CurrentTick + Math.Max(1, rules.SearchAfterHours / 2), SystemName, Payload(entry.Dead, Missed));
        }
        ctx.ScheduleEvent(ctx.CurrentTick + (long)rules.VillageKnowsDays * world.Calendar.HoursPerDay, SystemName, Payload(entry.Dead, Village));
        return true;
    }

    /// <summary>O parente assassinado: sabe já, ou a mágoa e a raiva esperam a notícia.</summary>
    internal static void KinMurdered(WorldState world, Npc kin, Npc victim, long killer, int grudge, long tick, CellCoord place)
    {
        if (world.DeathNews?.Of(victim.Id.Value)?.Waiting.Find(w => w.Id == kin.Id.Value) is { } waiting)
        {
            world.DeathNewsBook();
            waiting.Killer = killer;
            waiting.Grudge = grudge;
            return;
        }
        if (killer >= 0) Violence.AddGrudge(world, kin.Id.Value, killer, "vinganca", grudge, tick);
        if (world.NeedsRules.Psyche.Enabled) PsycheMechanic.Experience(world, kin, LifeEventKind.KinMurdered, killer, tick, place: place);
    }

    /// <summary>A pessoa ouviu contar uma morte (o assunto da conversa): se era alguém por quem ela esperava, o luto começa agora.</summary>
    internal static void HeardOf(WorldState world, TickContext ctx, long dead, Npc hearer, long teller)
    {
        if (world.DeathNews?.Of(dead) is not { } entry || !entry.Waiting.Exists(w => w.Id == hearer.Id.Value)) return;
        world.DeathNewsBook();
        Hear(world, ctx, entry, hearer.Id.Value, ByTalk, teller);
        CloseIfDone(world, entry);
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        var parts = evt.Payload!.Split('|');
        if (world.DeathNews?.Of(long.Parse(parts[0], CultureInfo.InvariantCulture)) is not { } entry) return;
        var rules = RulesOf(world);
        world.DeathNewsBook();
        switch (parts[1])
        {
            case Hourly when !entry.Found:
                if (world.FindNpc(new NpcId(entry.Dead)) is { } dead && Witnessed(world, ctx, entry, dead, awakeOnly: true)) return;
                if (ctx.CurrentTick - entry.Tick < rules.SearchAfterHours)
                {
                    ctx.ScheduleEvent(ctx.CurrentTick + 1, SystemName, evt.Payload);
                    return;
                }
                Search(world, ctx, entry);
                return;
            case Missed when !entry.Found:
                // não voltou para casa: quem mora com ele se preocupa, sem saber
                foreach (var member in Household(world, entry))
                    PsycheMechanic.Feel(world, member, ctx.CurrentTick, world.NeedsRules.Psyche.ImpactOf(LifeEventKind.HouseholdMemberIll));
                return;
            case ByWitness or BySearch:
                foreach (var member in Household(world, entry)) Hear(world, ctx, entry, member.Id.Value, parts[1], -1);
                break;
            case Village:
                foreach (var who in entry.Waiting.ToList()) Hear(world, ctx, entry, who.Id, ByVillage, -1);
                break;
        }
        CloseIfDone(world, entry);
    }

    /// <summary>Alguém por perto viu a morte ou achou o corpo: vira quem conta, e a notícia sai para a casa.</summary>
    private static bool Witnessed(WorldState world, TickContext ctx, UnheardDeath entry, Npc dead, bool awakeOnly)
    {
        int cells = RulesOf(world).SightCells;
        Npc? bearer = null;
        bool bearerKnowsFamily = false;
        for (int dy = -cells; dy <= cells; dy++)
            for (int dx = -cells; dx <= cells; dx++)
                foreach (var other in world.AliveNpcIndex.At(new CellCoord(entry.Place.X + dx, entry.Place.Y + dy)))
                {
                    if (awakeOnly && other.CurrentAction == ActionType.Sleep) continue;
                    if (world.Stranded is not null && StrandedChildren.Holds(world, other)) continue; // #201: o bebê que ficou ali não leva notícia a ninguém
                    if (entry.Knowers.Count < MaxKnowers) entry.Knowers.Add(other.Id.Value);
                    bool knows = KnowsFamily(world, entry, other, dead);
                    if (bearer is not null && (bearerKnowsFamily && !knows || bearerKnowsFamily == knows && other.Id.Value > bearer.Id.Value)) continue;
                    bearer = other;
                    bearerKnowsFamily = knows;
                }
        if (bearer is null) return false;
        entry.Knowers.Sort();
        entry.Found = true;
        foreach (long id in entry.Knowers.ToList()) Hear(world, ctx, entry, id, ByWitness, -1); // quem espera e topou com o corpo
        SendHome(world, ctx, entry, bearer, ByWitness, bearerKnowsFamily ? 0 : RulesOf(world).StrangerHours);
        return true;
    }

    /// <summary>Ninguém passou por lá: alguém da casa (senão a vila) sai, anda até o lugar e volta com a notícia.</summary>
    private static void Search(WorldState world, TickContext ctx, UnheardDeath entry)
    {
        entry.Found = true;
        var seeker = Household(world, entry).FirstOrDefault(m => world.LifeStageRules.LifeStageOf(m.AgeYears(world.CurrentDate)) is LivingWorld.Domain.Population.Body.LifeStage.Adult or LivingWorld.Domain.Population.Body.LifeStage.Elder);
        SendHome(world, ctx, entry, seeker, BySearch, 0, roundTrip: true);
        if (seeker is not null) StrandedChildren.SearchFor(world, ctx, entry.Dead, seeker); // #201: e a pequena que ia com ele
    }

    private static void SendHome(WorldState world, TickContext ctx, UnheardDeath entry, Npc? bearer, string how, int extraHours, bool roundTrip = false)
    {
        long hours = 1;
        if (bearer is not null && world.FindHousehold(new HouseholdId(entry.Home)) is { } home)
            hours = Math.Max(1, (Mobility.TravelMs(world, bearer, entry.Place, home.Location, 1.0) * (roundTrip ? 2 : 1) + WorldMillis.PerHour - 1) / WorldMillis.PerHour);
        ctx.ScheduleEvent(ctx.CurrentTick + hours + extraHours, SystemName, Payload(entry.Dead, how));
    }

    /// <summary>Uma conversa em que um dos dois sabe: quem esperava fica sabendo; quem não tem nada com isso passa a contar também.</summary>
    internal static bool PassOn(WorldState world, TickContext ctx, Npc a, Npc b)
    {
        if (world.DeathNews is not { } book) return false;
        for (int i = 0; i < book.Entries.Count; i++)
        {
            var entry = book.Entries[i];
            bool aKnows = entry.Knowers.Contains(a.Id.Value), bKnows = entry.Knowers.Contains(b.Id.Value);
            if (aKnows == bKnows) continue;
            var (teller, hearer) = aKnows ? (a, b) : (b, a);
            world.DeathNewsBook();
            if (!Hear(world, ctx, entry, hearer.Id.Value, ByTalk, teller.Id.Value))
            {
                if (entry.Knowers.Count >= MaxKnowers) continue;
                entry.Knowers.Add(hearer.Id.Value);
            }
            CloseIfDone(world, entry);
            return true;
        }
        return false;
    }

    private static bool Hear(WorldState world, TickContext ctx, UnheardDeath entry, long id, string how, long from)
    {
        if (entry.Waiting.Find(w => w.Id == id) is not { } waiter) return false;
        entry.Waiting.Remove(waiter);
        if (!entry.Knowers.Contains(id) && entry.Knowers.Count < MaxKnowers) entry.Knowers.Add(id);
        if (world.FindNpc(new NpcId(id)) is not { IsAlive: true } mourner) return true;
        long now = ctx.CurrentTick;
        if (entry.Fact is { } known && world.FindFact(new FactId(known)) is { } fact) Gossip.LearnDeath(world, mourner, fact, entry.Place, from, now); // #1158
        PsycheMechanic.Experience(world, mourner, waiter.Kind, entry.Dead, now, waiter.Scale);
        if (waiter.Killer is { } killer)
        {
            if (killer >= 0) Violence.AddGrudge(world, id, killer, "vinganca", waiter.Grudge, now);
            PsycheMechanic.Experience(world, mourner, LifeEventKind.KinMurdered, killer, now, place: entry.Place);
        }
        ctx.LogEvent(WorldEventKind.DeathNewsHeard,
            string.Create(CultureInfo.InvariantCulture, $"{id}|{entry.Dead}|{how}|{from}|{now - entry.Tick}"), sourceSystem: SystemName);
        LivingWorld.Simulation.Favors.FavorBook.Told(world, ctx, entry.Dead, from); // #1444: alguém pediu que levassem a notícia
        return true;
    }

    /// <summary>O morto voltou à vida (#217): quem ainda não sabia da morte não começa um luto por quem está vivo.</summary>
    internal static void Forget(WorldState world, NpcId dead)
    {
        if (world.DeathNews?.Of(dead.Value) is not { } entry) return;
        world.DeathNewsBook().Entries.Remove(entry);
        world.TrimDeathNews();
    }

    internal static bool IsNewsOf(ScheduledEvent evt, NpcId dead) =>
        evt.SystemName == SystemName && evt.Payload is { } payload && payload.StartsWith(dead.Value.ToString(CultureInfo.InvariantCulture) + "|", StringComparison.Ordinal);

    private static void CloseIfDone(WorldState world, UnheardDeath entry)
    {
        if (entry.Waiting.Count > 0) return;
        world.DeathNewsBook().Entries.Remove(entry);
        world.TrimDeathNews();
    }

    /// <summary>Quem morava com o morto, ou está na casa dele, e ainda espera, em ordem de id.</summary>
    private static List<Npc> Household(WorldState world, UnheardDeath entry)
    {
        var home = entry.Home >= 0 ? world.FindHousehold(new HouseholdId(entry.Home)) : null;
        var members = new List<Npc>();
        foreach (var waiter in entry.Waiting)
            if (world.FindNpc(new NpcId(waiter.Id)) is { IsAlive: true } npc
                && (waiter.SameHome || home is not null && npc.CurrentLocation == home.Location))
                members.Add(npc);
        members.Sort(static (x, y) => x.Id.Value.CompareTo(y.Id.Value));
        return members;
    }

    private static bool KnowsFamily(WorldState world, UnheardDeath entry, Npc witness, Npc dead)
    {
        if (RelationshipSystem.IsKin(witness, dead) || entry.Home >= 0 && witness.Household?.Value == entry.Home) return true;
        foreach (var known in world.RelationshipTargetsOf(witness.Id))
            if (known == dead.Id || entry.Home >= 0 && world.FindNpc(known)?.Household?.Value == entry.Home) return true;
        return false;
    }

    private static bool Near(CellCoord a, CellCoord b, int cells) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) <= cells;

    private static string Payload(long dead, string what) => string.Create(CultureInfo.InvariantCulture, $"{dead}|{what}");
}
