using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o que se faz com a vontade e o medo de alguém, a luz que guarda e o manto que esconde.</summary>
internal static class SpellDark
{
    private const int HandsOverPercent = 25;

    /// <summary>A chance (0 a 1) de a vontade do alvo resistir.</summary>
    internal static double Will(Npc target) => Math.Clamp((target.Personality.EmotionalStability + target.Personality.Loyalty) / 400.0, 0, 0.5);

    /// <summary>Dobra a vontade: o alvo larga o que tem na mão, fica onde está e entrega parte do que leva. Quem resiste sabe quem tentou.</summary>
    internal static void Compel(WorldState world, TickContext ctx, Npc npc, Npc target, long lastsMs)
    {
        if (ctx.OneShot($"spell-will-{npc.Id.Value}-{target.Id.Value}-{ctx.CurrentMs}").NextDouble() < Will(target))
        {
            PowerCombat.NoteAttack(world, npc, target, ctx.CurrentMs);
            PsycheMechanic.Experience(world, target, LifeEventKind.Betrayed, npc.Id.Value, ctx.CurrentTick, 1, new LifeEventImpact(50, Fear: 0.3, Anger: 0.4));
            return;
        }
        if (SpellActs.Armed(world, target)) SpellActs.Disarm(world, ctx, npc, target, lastsMs);
        PowerCombat.Grab(world, ctx, npc, target, new PowerGrab(double.MaxValue, lastsMs));
        long hands = target.Wallet.Amount * HandsOverPercent / 100;
        if (hands > 0 && PowerCombat.IsHeld(world, target) && target.TryDebitWallet(new Money(hands)).IsSuccess) npc.CreditWallet(new Money(hands));
    }

    /// <summary>Dor sem ferida grande: o corpo sofre um pouco, a cabeça sofre muito.</summary>
    internal static void Torment(WorldState world, TickContext ctx, Npc npc, Npc target, int damage)
    {
        PowerCombat.Hit(world, ctx, npc, target, "dor", damage, ctx.CurrentMs, impact: null);
        if (target.IsAlive) PsycheMechanic.Experience(world, target, LifeEventKind.Violence, npc.Id.Value, ctx.CurrentTick, 1.5, new LifeEventImpact(80, Grief: 0.3, Fear: 0.7));
    }

    /// <summary>Uma luz com forma de bicho: quem está perto e é amigo se solta de quem o prende, perde o medo e fica guardado do que ronda.</summary>
    internal static void Guard(WorldState world, TickContext ctx, Npc npc, double meters, long lastsMs)
    {
        foreach (var near in PowerWitness.Around(world, PlayerGround.PoseOf(world, npc), (int)Math.Ceiling(meters / world.Players.CellM)).Append(npc).DistinctBy(n => n.Id.Value).OrderBy(n => n.Id.Value).ToList())
        {
            if (!near.IsAlive || near.Id != npc.Id && (PlayerCombat.MetersBetween(world, npc, near) > meters || !PowerShots.InSight(world, npc, near))) continue;
            StudyPeople.Edit(world, near.Id).GuardUntilMs = ctx.CurrentMs + lastsMs;
            if (PowerCombat.IsHeld(world, near)) near.SetCombat(near.Combat! with { HeldUntilMs = 0, HeldBy = 0 });
            PsycheMechanic.Calm(world, near, ctx.CurrentTick);
        }
    }

    internal static void Veil(WorldState world, Npc npc, long lastsMs)
    {
        var person = StudyPeople.Edit(world, npc.Id);
        person.VeilUntilMs = world.CurrentDate.TotalMilliseconds + lastsMs;
        person.Shadow = false;
    }

    /// <summary>Está coberto pelo manto, pela sombra ou dentro de uma nuvem de fumaça: quem olha não o vê.</summary>
    internal static bool Veiled(WorldState world, Npc npc)
    {
        if (world.PowerStudy is not { } study) return false;
        long now = world.CurrentDate.TotalMilliseconds;
        if (StudyPeople.Of(world, npc.Id) is { } person && person.VeilUntilMs > now && (!person.Shadow || InShadow(world, npc))) return true;
        return study.Smokes is { Count: > 0 } smokes && !(StudyPeople.Of(world, npc.Id)?.SeenUntilMs > now) && InSmoke(world, smokes, npc, now);
    }

    // --- #1504: a sombra e a fumaça ---

    /// <summary>Onde esta pessoa está não há luz: na rua, de noite e sem levar luz; dentro de casa, com o sol já fraco e nenhuma luz acesa no prédio.</summary>
    internal static bool InShadow(WorldState world, Npc npc)
    {
        if (SpellActs.Lit(world, npc)) return false;
        if (PlayerGround.InsideBuilding(world, npc) is not { } building) return HomeTending.IsDark(world) && !UnderLamp(world, npc);
        if (!RoomLighting.IsDarkIndoors(world, 0)) return false;
        foreach (var light in world.Lights?.On ?? [])
            if (light.Building == building) return false;
        return true;
    }

    private const int LampCells = 3; // #1504: a luz do poste da porta alcança 4,5 m

    /// <summary>De noite, a porta de um prédio que se usa tem o poste aceso (o mesmo que o cliente desenha): perto dela não há sombra.</summary>
    private static bool UnderLamp(WorldState world, Npc npc)
    {
        if (PowerMobility.OnRoof(world, npc)) return false; // o poste ilumina a calçada, não o telhado
        var at = npc.CurrentLocation;
        long now = world.CurrentDate.TotalMilliseconds; // guarda só para quem olha neste mesmo instante: a obra de um prédio muda a resposta
        var person = StudyPeople.Of(world, npc.Id);
        if (person?.LampSeen is { } seen && seen.At == at && seen.AtMs == now) return seen.Lit;
        bool lit = false;
        foreach (var building in world.Buildings)
        {
            if (building.Position is not { } p || building.UnderWork is not null || Math.Abs(p.X - at.X) > 40 || Math.Abs(p.Y - at.Y) > 40 || PlayerGround.DoorOf(building) is not { } door) continue;
            if (Math.Max(Math.Abs(door.Doorstep.X - at.X), Math.Abs(door.Doorstep.Y - at.Y)) <= LampCells) { lit = true; break; }
        }
        if (person is not null) person.LampSeen = (at, now, lit);
        return lit;
    }

    internal static void Hide(WorldState world, Npc npc, long lastsMs)
    {
        if (StudyPeople.Of(world, npc.Id) is { Shadow: false } person && person.VeilUntilMs > world.CurrentDate.TotalMilliseconds) return; // o manto já o cobre, com luz e tudo
        Veil(world, npc, lastsMs);
        StudyPeople.Edit(world, npc.Id).Shadow = true;
    }

    /// <summary>A fumaça é do lugar e não escolhe lado: cobre quem está nela, solto ou preso, e quem sai aparece. Quem ataca de dentro dela se mostra por um instante.</summary>
    internal static void Smoke(WorldState world, Npc npc, double meters, long lastsMs)
    {
        StudyPeople.Edit(world, npc.Id); // abre o livro, se ainda não há
        long now = world.CurrentDate.TotalMilliseconds;
        var (x, y) = PlayerCombat.Where(world, npc);
        var smokes = world.PowerStudy!.Smokes ??= [];
        smokes.RemoveAll(s => s.UntilMs <= now);
        smokes.Add(new StudySmoke(x, y, meters, PlayerGround.InsideBuilding(world, npc) ?? 0, npc.Interior?.Floor.Value ?? 0, PowerMobility.HeightM(world, npc), now + lastsMs));
    }

    private static bool InSmoke(WorldState world, List<StudySmoke> smokes, Npc npc, long now)
    {
        foreach (var smoke in smokes)
        {
            if (smoke.UntilMs <= now || smoke.Building != (PlayerGround.InsideBuilding(world, npc) ?? 0) || smoke.Floor != (npc.Interior?.Floor.Value ?? 0)
                || Math.Abs(PowerMobility.HeightM(world, npc) - smoke.HeightM) > smoke.RadiusM) continue;
            var (x, y) = PlayerCombat.Where(world, npc);
            double dx = x - smoke.X, dy = y - smoke.Y, reach = smoke.RadiusM / world.Players.CellM;
            if (dx * dx + dy * dy <= reach * reach) return true;
        }
        return false;
    }

    private const long SeenMs = 3000;

    /// <summary>Atacou: a sombra não o esconde mais, e a fumaça deixa vê-lo por <see cref="SeenMs"/>.</summary>
    internal static void Reveal(WorldState world, Npc npc)
    {
        if (world.PowerStudy is not { } study) return;
        if (StudyPeople.Of(world, npc.Id) is { Shadow: true }) Veil(world, npc, 0);
        long now = world.CurrentDate.TotalMilliseconds;
        if (study.Smokes is { Count: > 0 } smokes && InSmoke(world, smokes, npc, now)) StudyPeople.Edit(world, npc.Id).SeenUntilMs = now + SeenMs;
    }
}
