using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o segredo: quem é de fora e vê vira testemunha, o autor paga por isso, a testemunha conta em casa, e alguém do povo apaga o que ela viu. E o pedaço do mapa que
/// quem é de fora não acha.</summary>
internal static class StudySecrets
{
    internal const string TurnedBack = "move: você se lembra de outro compromisso e dá meia-volta";

    /// <summary>Quem não acha este chão: é de fora e não mora, não trabalha nem está ali dentro.</summary>
    internal static bool Hidden(WorldState world, Npc npc, CellCoord cell)
    {
        if (world.PowerStudy is null || StudyPeople.Rules(world) is not { Hidden.Count: > 0 } rules || PlaceOf(rules, cell) is not { } place || StudyPeople.Knows(world, rules, npc)) return false;
        return !place.Has(npc.CurrentLocation) && !(npc.Employer is { } job && world.FindWorkplace(job) is { } post && place.Has(post.Location)) && !(npc.Household is { } h && world.FindHousehold(h) is { IsHomeless: false } home && place.Has(home.Location));
    }

    private static StudyHidden? PlaceOf(PowerStudyRules rules, CellCoord cell)
    {
        for (int i = 0; i < rules.Hidden.Count; i++) if (rules.Hidden[i].Has(cell)) return rules.Hidden[i];
        return null;
    }

    /// <summary>Quem é de fora e o enxerga agora. Do bairro escondido ninguém de fora vê nada.</summary>
    internal static List<Npc> Outsiders(WorldState world, PowerStudyRules rules, Npc npc) =>
        PlaceOf(rules, PlayerGround.PoseOf(world, npc)) is not null ? [] : PowerWitness.Watching(world, npc).FindAll(n => !StudyPeople.Knows(world, rules, n));

    /// <summary>Mostrou um feitiço ou voou: cada um de fora que viu passa a saber.</summary>
    internal static void Seen(WorldState world, TickContext ctx, Npc npc, string powerId)
    {
        if (StudyPeople.Rules(world) is not { Secrecy: { } secrecy } rules || !StudyPeople.Folk(world, rules, npc) || rules.Spell(powerId) is null && !SpellCasting.Lent(world, rules, powerId)) return;
        int fresh = 0;
        foreach (var witness in Outsiders(world, rules, npc))
            if (Learn(world, ctx.CurrentTick, witness.Id.Value, npc.Id.Value, told: false)) fresh++; // o susto e a lembrança são os de quem vê qualquer poder (PowerWitness)
        if (fresh == 0) return;
        long paid = Fine(world, npc, secrecy.FinePerWitness * fresh);
        var page = StudyPeople.Edit(world, npc.Id);
        if (++page.Breaches % secrecy.SuspendAfter == 0) page.SuspendedUntilMs = ctx.CurrentMs + secrecy.SuspendHours * 3_600_000L;
        ctx.LogEvent(WorldEventKind.PowerSecretBroken, $"{npc.Id.Value}|{powerId}|{fresh}|{paid}", StudySystem.SystemName);
    }

    private static bool Learn(WorldState world, long tick, long witness, long about, bool told)
    {
        var secrets = StudyPeople.Book(world).Secrets;
        foreach (var secret in secrets) if (secret.Witness == witness && secret.About == about) return false;
        secrets.Add(new StudySecret { Witness = witness, About = about, SinceTick = tick, Told = told });
        world.TouchPowerStudy();
        return true;
    }

    /// <summary>A multa vai para o cofre da cidade; quem não tem paga o que tem.</summary>
    private static long Fine(WorldState world, Npc npc, long amount)
    {
        long due = Math.Min(amount, npc.Wallet.Amount);
        if (due <= 0 || world.FindActiveCity(npc.City) is not { } city || !npc.TryDebitWallet(new Money(due)).IsSuccess) return 0;
        city.CreditTreasury(new Money(due));
        return due;
    }

    internal static bool Remembers(WorldState world, NpcId witness)
    {
        foreach (var secret in world.PowerStudy?.Secrets ?? []) if (secret.Witness == witness.Value) return true;
        return false;
    }

    /// <summary>Quem pode apagar: adulto do povo, acordado, com a peça na mão e livre.</summary>
    internal static bool CanErase(WorldState world, PowerStudyRules rules, Npc npc) =>
        npc.IsAlive && npc.CurrentAction != ActionType.Sleep && StudyPeople.Folk(world, rules, npc) && npc.AgeYears(world.CurrentDate) >= 18
        && SpellActs.Armed(world, npc) && !(StudyPeople.Of(world, npc.Id)?.SuspendedUntilMs > world.CurrentDate.TotalMilliseconds);

    /// <summary>A testemunha esquece o que viu desse povo.</summary>
    internal static void Erase(WorldState world, TickContext ctx, Npc eraser, Npc witness)
    {
        if (world.PowerStudy is null) return;
        var about = world.PowerStudy.Secrets.Where(s => s.Witness == witness.Id.Value).Select(s => s.About).ToHashSet();
        world.PowerStudy.Secrets.RemoveAll(s => s.Witness == witness.Id.Value);
        world.TouchPowerStudy();
        if (witness.Psyche is { } mind) witness.SetPsyche(mind with { Memories = mind.Memories.Where(m => m.Kind != LifeEventKind.SawPower || !about.Contains(m.Other)).ToList() });
        ctx.LogEvent(WorldEventKind.PowerSecretErased, $"{eraser.Id.Value}|{witness.Id.Value}", StudySystem.SystemName);
    }

    /// <summary>De hora em hora: quem passou do prazo e está perto de alguém do povo esquece. Uma vez por dia, a testemunha que não esqueceu conta a alguém de casa, e o autor paga de novo.</summary>
    internal static void Hourly(WorldState world, TickContext ctx, PowerStudyRules rules, List<Npc> folk)
    {
        if (rules.Secrecy is not { } secrecy || world.PowerStudy!.Secrets.Count == 0) return;
        if (world.PowerStudy.Secrets.RemoveAll(s => world.FindNpc(new NpcId(s.Witness)) is not { IsAlive: true }) > 0) world.TouchPowerStudy();
        List<Npc>? erasers = null;
        foreach (long id in world.PowerStudy.Secrets.Where(s => ctx.CurrentTick - s.SinceTick >= secrecy.EraseAfterHours).Select(s => s.Witness).Distinct().Order().ToList())
        {
            var witness = world.FindNpc(new NpcId(id))!;
            var at = PlayerGround.PoseOf(world, witness);
            erasers ??= folk.FindAll(n => n.ControllerId is null && CanErase(world, rules, n));
            if (erasers.Find(n => n.City == witness.City && Near(PlayerGround.PoseOf(world, n), at, secrecy.EraseCells)) is { } eraser) Erase(world, ctx, eraser, witness);
        }
        if (ctx.CurrentTick % world.Calendar.HoursPerDay != 20) return;
        foreach (var secret in world.PowerStudy.Secrets.Where(s => !s.Told).ToList())
        {
            if (world.FindNpc(new NpcId(secret.Witness)) is not { Household: { } h } witness || world.FindHousehold(h) is not { } home) continue;
            var kin = home.Members.Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive && n.Id != witness.Id && n.AgeYears(world.CurrentDate) >= 6).OrderBy(n => n.Id.Value).FirstOrDefault();
            secret.Told = true;
            world.TouchPowerStudy();
            if (kin is not null && Learn(world, ctx.CurrentTick, kin.Id.Value, secret.About, told: true) && world.FindNpc(new NpcId(secret.About)) is { IsAlive: true } author) Fine(world, author, secrecy.FinePerWitness);
        }
    }

    internal static bool Near(CellCoord a, CellCoord b, int cells) => Math.Abs(a.X - b.X) <= cells && Math.Abs(a.Y - b.Y) <= cells;
}
