using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#63 (AD-366, decisão do dono 1): quem voltou só existe para os outros quando eles sabem. Sabe quem o vê (perto na rua
/// ou no mesmo prédio, acordado) ou ouve de quem sabe (cada um que sabe conta a um conhecido por dia, com chance, como o boato da
/// justiça, AD-150). Ver é o reencontro inteiro (lembrança, alegria na medida do vínculo e do tempo sumido, o laço se reforça);
/// ouvir pesa <see cref="PlayerRules.HeardScale"/> e não toca o laço (ainda não o viu). A mesma regra para a volta do personagem
/// próprio e para a do NPC sumido (achado pela procura, de volta pelo pool ou retomado por outro jogador). Uma checagem por hora
/// só enquanto alguém ainda não sabe e a notícia corre (<see cref="PlayerRules.NewsDays"/>): o mundo sem volta não paga nada.</summary>
public static class ReturnNews
{
    internal const string Prefix = "news";
    public const string Saw = "viu";
    public const string Heard = "ouviu";
    private const int MaxKnowers = 40;

    /// <summary>Abre a notícia da volta de <paramref name="npc"/>: quem tem vínculo com ele (reage ao saber) e os conhecidos (só
    /// passam a saber e contam). <paramref name="finder"/>, se houver, o achou e sabe já. Devolve quantos vínculos ainda não sabem.</summary>
    internal static int Begin(WorldState world, TickContext ctx, Npc npc, int days, Npc? finder = null, bool dead = false)
    {
        var rules = world.Players;
        var entry = new ReturnNewsEntry { Npc = npc.Id.Value, BackTick = ctx.CurrentTick, Days = days, Dead = dead };
        var seen = new HashSet<long>();
        foreach (var (id, strength) in Disappearance.CloseBonds(world, npc, rules))
            if (seen.Add(id.Value)) entry.Unaware.Add(new NewsWaiter { Id = id.Value, Strength = strength });
        foreach (var id in world.RelationshipTargetsOf(npc.Id))
            if (id != npc.Id && seen.Add(id.Value) && world.FindNpc(id) is { IsAlive: true })
                entry.Unaware.Add(new NewsWaiter { Id = id.Value, Strength = 0 });
        entry.Unaware.Sort((a, b) => a.Id.CompareTo(b.Id));
        int bonded = entry.Unaware.Count(w => w.Strength > 0);
        if (entry.Unaware.Count == 0) return 0;

        if (finder is not null && entry.Unaware.Find(w => w.Id == finder.Id.Value) is { } found)
            Learn(world, ctx, entry, npc, found, Saw, -1);
        Look(world, ctx, entry, npc);
        if (entry.Unaware.Count == 0) return bonded;
        world.ReturnNewsBook().Put(entry);
        ctx.ScheduleEvent(ctx.CurrentTick + 1, PlayerSearchSystem.SystemName, Payload(npc.Id.Value));
        return bonded;
    }

    internal static string Payload(long npc) => string.Create(CultureInfo.InvariantCulture, $"{Prefix}|{npc}");

    /// <summary>A checagem da hora: quem o vê sabe; uma vez por dia, quem sabe conta.</summary>
    internal static void Hour(WorldState world, TickContext ctx, long id)
    {
        if (world.ReturnNews?.Of(id) is not { } entry) return;
        var npc = world.FindNpc(new NpcId(id));
        long elapsed = ctx.CurrentTick - entry.BackTick;
        int perDay = world.Calendar.HoursPerDay;
        // quem morreu encerra a notícia; quem saiu do mundo de novo segue na boca de quem o viu (só não é mais visto)
        if (npc is not ({ IsAlive: true } or { IsAway: true }) || elapsed > (long)world.Players.NewsDays * perDay)
        {
            Close(world, entry);
            return;
        }

        if (npc.IsAlive) Look(world, ctx, entry, npc);
        if (elapsed > 0 && elapsed % perDay == 0 && entry.Unaware.Count > 0) Tell(world, ctx, entry, npc, (int)(elapsed / perDay));
        world.ReturnNewsBook();
        if (entry.Unaware.Count == 0)
        {
            Close(world, entry);
            return;
        }
        ctx.ScheduleEvent(ctx.CurrentTick + 1, PlayerSearchSystem.SystemName, Payload(id));
    }

    private static void Close(WorldState world, ReturnNewsEntry entry)
    {
        world.ReturnNewsBook().Entries.Remove(entry);
        world.TrimReturnNews();
    }

    /// <summary>Quem ainda não sabe e o vê agora.</summary>
    private static void Look(WorldState world, TickContext ctx, ReturnNewsEntry entry, Npc npc)
    {
        for (int i = 0; i < entry.Unaware.Count;)
        {
            var waiter = entry.Unaware[i];
            if (world.FindNpc(new NpcId(waiter.Id)) is not { IsAlive: true } other) { entry.Unaware.RemoveAt(i); continue; }
            if (!Sees(world, other, npc)) { i++; continue; }
            Learn(world, ctx, entry, npc, waiter, Saw, -1);
        }
    }

    /// <summary>Vê: os dois acordados e no mesmo prédio, ou os dois na rua a até <see cref="PlayerRules.SightCells"/> células.</summary>
    internal static bool Sees(WorldState world, Npc observer, Npc npc)
    {
        if (observer.CurrentAction == ActionType.Sleep || npc.CurrentAction == ActionType.Sleep) return false;
        return Near(world, observer, npc);
    }

    /// <summary>Juntos: no mesmo prédio, ou os dois na rua a até <see cref="PlayerRules.SightCells"/> células.</summary>
    internal static bool Near(WorldState world, Npc observer, Npc npc)
    {
        if (observer.Interior is not null || npc.Interior is not null) return observer.Interior?.Building == npc.Interior?.Building;
        var p = observer.CurrentLocation;
        var q = npc.CurrentLocation;
        return Math.Max(Math.Abs(p.X - q.X), Math.Abs(p.Y - q.Y)) <= world.Players.SightCells;
    }

    /// <summary>Cada um que sabe conta, com chance, a um conhecido dele; quem ouve passa a saber (e a contar).</summary>
    private static void Tell(WorldState world, TickContext ctx, ReturnNewsEntry entry, Npc npc, int day)
    {
        double chance = world.Players.NewsTellsPerDay;
        foreach (long knower in entry.Knowers.ToList())
        {
            if (entry.Unaware.Count == 0) return;
            if (world.FindNpc(new NpcId(knower)) is not { IsAlive: true } teller) continue;
            var rng = ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"return-news-{npc.Id.Value}-{knower}-{day}"));
            if (rng.NextDouble() >= chance) continue;
            var contacts = world.RelationshipTargetsOf(teller.Id);
            if (contacts.Count == 0) continue;
            var heard = contacts[(int)(rng.NextDouble() * contacts.Count) % contacts.Count];
            if (entry.Unaware.Find(w => w.Id == heard.Value) is { } waiter)
                Learn(world, ctx, entry, npc, waiter, Heard, knower);
            else if (heard != npc.Id && !entry.Knowers.Contains(heard.Value) && entry.Knowers.Count < MaxKnowers
                && world.FindNpc(heard) is { IsAlive: true })
                entry.Knowers.Add(heard.Value);
        }
    }

    private static void Learn(WorldState world, TickContext ctx, ReturnNewsEntry entry, Npc npc, NewsWaiter waiter, string how, long from)
    {
        entry.Unaware.Remove(waiter);
        if (entry.Knowers.Count < MaxKnowers && !entry.Knowers.Contains(waiter.Id)) entry.Knowers.Add(waiter.Id);
        if (entry.Dead)
        {
            if (world.FindNpc(new NpcId(waiter.Id)) is { } witness)
                LivingWorld.Simulation.Extraordinary.Afterlife.Resurrection.Learned(world, ctx, npc, witness, waiter.Strength, how, entry.Days, from);
            return;
        }
        if (waiter.Strength <= 0 || world.FindNpc(new NpcId(waiter.Id)) is not { } other) return;

        var rules = world.Players;
        long now = ctx.CurrentTick;
        double time = 0.6 + 0.4 * Math.Min(1.0, entry.Days / (double)Math.Max(1, rules.ReunionFullSalienceDays));
        double weight = how == Saw ? 1.0 : rules.HeardScale;
        world.AddNpcMemory(
            other.Id, MemoryCategory.Episodic, MemoryText(other, npc, how, entry.Days), (int)Math.Round(Math.Min(100, waiter.Strength * time * weight)), now, [npc.Id],
            other.CurrentLocation, LlmRules.Default.CanonicalMemoryImportanceThreshold);
        PsycheMechanic.Experience(world, other, LifeEventKind.Reunited, npc.Id.Value, now, waiter.Strength / 100.0 * time * weight, rules.Reunited);
        if (how == Saw)
        {
            var tie = world.GetOrCreateRelationship(new RelationshipKey(other.Id, npc.Id), now);
            tie.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
            tie.MarkContact(now);
        }
        ctx.LogEvent(WorldEventKind.LearnedAlive,
            string.Create(CultureInfo.InvariantCulture, $"{other.Id.Value}|{npc.Id.Value}|{how}|{from}|{entry.Days}"),
            sourceSystem: PlayerSearchSystem.SystemName);
    }

    /// <summary>#570 (AD-393): a lembrança de quem soube, no gênero de quem sumiu ("sumida", "está viva"), pela forma escrita
    /// (<see cref="Gendered"/>), não por troca de sufixo.</summary>
    internal static string MemoryText(Npc other, Npc npc, string how, int days)
    {
        string missing = Gendered.Pick("sumido", "sumida", npc.Sex);
        return how == Saw
            ? $"{other.Name} reencontrou {npc.Name}, {missing} havia {days} dias"
            : $"{other.Name} soube que {npc.Name} está {Gendered.Pick("vivo", "viva", npc.Sex)}, {missing} havia {days} dias";
    }

    /// <summary>Para o cliente: quem ainda o crê sumido (ou morto), dos vínculos. Vazio se a notícia já correu ou nunca correu.</summary>
    public static IReadOnlyList<NewsWaiter> StillUnaware(WorldState world, NpcId npc) =>
        world.ReturnNews?.Of(npc.Value)?.Unaware.Where(w => w.Strength > 0).ToList() ?? [];
}
