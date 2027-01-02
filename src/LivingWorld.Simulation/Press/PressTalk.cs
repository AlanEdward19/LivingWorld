using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Press;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Emergencies;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Press;

/// <summary>#1566: o que uma pessoa faz quando o repórter pergunta.</summary>
public enum PressAnswer : byte { Tells, CostumeOnly, Silent, Lies, Slips, Sells, Gives, Exaggerates }

/// <summary>#1566: a conversa com quem viu. Ninguém protege por obrigação: o que cada um conta sai de quem é e do que sente pelo herói agora. Lealdade, afeto, honestidade e disciplina seguram; mágoa,
/// inveja, medo, aperto de dinheiro e vontade de aparecer soltam.</summary>
internal static class PressTalk
{
    /// <summary>O que empurra esta pessoa a entregar o segredo e o que a segura.</summary>
    internal readonly record struct Pull(double Hold, double Grudge, double Envy, double Fear, double Need, double Show)
    {
        internal double Loose => Grudge + Envy + Fear + Need + Show;

        /// <summary>A chance de dizer o nome: perto de zero em quem é leal, perto de um em quem tem muito contra.</summary>
        internal double Chance => 1 / (1 + DeterministicMath.Exp(-4 * (Loose - Hold) + 4));
    }

    internal static Pull Of(WorldState world, PressVoices w, Npc who, Npc hero, bool pays)
    {
        var p = who.Personality;
        long now = world.CurrentDate.TotalHours;
        double affection = 0, trust = 0;
        if (world.Relationships.TryGetValue(new RelationshipKey(who.Id, hero.Id), out var tie)) (affection, trust) = (tie.Affection / 100, tie.Trust / 100);
        if (who.Household is { } home && home == hero.Household) affection = Math.Max(affection, 0.5);
        double hold = w.Bond * (0.6 * Math.Max(0, affection) + 0.25 * Math.Max(0, trust) + 0.3 * p.Loyalty / 100.0) + w.Honest * (0.5 * p.Conscientiousness + 0.3 * p.Altruism) / 100.0 + w.Scandal * PressSecrets.Scandal(world, who.City);
        double grudge = w.Grudge * Math.Max(Hurt(world, who.Id.Value, hero.Id.Value, now), Math.Max(0, -affection));
        double envy = w.Envy * p.Ambition / 100.0 * (1 - p.Agreeableness / 100.0) * (1 - Math.Clamp(affection, 0, 1));
        double fear = w.Fear * PsycheMechanic.AffectOf(world, who, now).Fear;
        double need = pays ? w.Need * Need(world, who) * (1 - 0.5 * p.Loyalty / 100.0) : 0;
        double show = w.Show * p.Extroversion / 100.0 * p.Impulsivity / 100.0 * 0.6;
        return new Pull(hold, grudge, envy, fear, need, show);
    }

    /// <summary>De 0 a 1: a mágoa que guarda dele.</summary>
    internal static double Hurt(WorldState world, long who, long target, long now)
    {
        if (!world.CrimeOn) return 0;
        int most = 0;
        foreach (var grudge in world.Crime!.Grudges)
            if (grudge.Holder == who && grudge.Target == target) most = Math.Max(most, Violence.Intensity(world.CrimeRules!.Violence, grudge, now, world.Calendar.HoursPerDay));
        return most / 100.0;
    }

    /// <summary>De 0 a 1: o aperto de dinheiro (fome em casa, parcela atrasada, bolso vazio).</summary>
    internal static double Need(WorldState world, Npc who) =>
        Math.Max(who.Wallet.Amount < world.TheftRules.PoorBelowCoin ? 0.35 : 0, Math.Min(1, EmergencySystem.Need(world, who, world.CurrentDate.TotalHours).Press / 2.5));

    /// <summary>O que esta pessoa responde sobre um mascarado que ela sabe quem é.</summary>
    internal static PressAnswer AboutSecret(WorldState world, PressVoices w, Npc who, Npc hero, bool pays, WorldRng rng)
    {
        var pull = Of(world, w, who, hero, pays);
        double u = rng.NextDouble(), v = rng.NextDouble();
        var p = who.Personality;
        if (u < pull.Chance) return pull.Need > pull.Grudge && pull.Need > pull.Show + pull.Envy ? PressAnswer.Sells : PressAnswer.Gives;
        double slip = 0.08 * p.Impulsivity / 100.0 * p.Extroversion / 100.0, silent = slip + 0.15 + 0.25 * (1 - p.Extroversion / 100.0), lie = silent + 0.25 * Math.Clamp(pull.Hold / 2, 0, 1) * (1 - 0.6 * p.Conscientiousness / 100.0);
        return v < slip ? PressAnswer.Slips : v < silent ? PressAnswer.Silent : v < lie ? PressAnswer.Lies : PressAnswer.CostumeOnly;
    }

    /// <summary>A testemunha comum, sem segredo para guardar: conta, cala, aumenta ou inventa.</summary>
    internal static PressAnswer AboutScene(WorldState world, Npc who, WorldRng rng)
    {
        var p = who.Personality;
        double v = rng.NextDouble(), silent = 0.05 + 0.2 * (1 - p.Extroversion / 100.0) + 0.3 * PsycheMechanic.AffectOf(world, who, world.CurrentDate.TotalHours).Fear;
        double more = silent + 0.3 * p.Extroversion / 100.0 * (1 - p.Conscientiousness / 100.0), lie = more + 0.06 * (1 - p.Conscientiousness / 100.0);
        return v < silent ? PressAnswer.Silent : v < more ? PressAnswer.Exaggerates : v < lie ? PressAnswer.Lies : PressAnswer.Tells;
    }

    /// <summary>O repórter ouve quem viu, por telefone ou no lugar. O que fica na mesa é o que lhe contaram, não a verdade.</summary>
    internal static void Interview(WorldState world, TickContext ctx, PressRules rules, PressOutlet outlet, PressLead lead, PressKnown known, Npc reporter, bool there)
    {
        known.There |= there;
        known.Stage = Math.Max(known.Stage, there ? PressKnown.Reported : PressKnown.Sent);
        var hero = lead.Actor >= 0 ? world.FindNpc(new NpcId(lead.Actor)) : null;
        if (hero is null)
        {
            if (lead.Seers.Exists(s => s.Npc == lead.Victim) && world.FindNpc(new NpcId(lead.Victim)) is { IsAlive: true, ControllerId: null } robbed)
                known.Spoke |= AboutScene(world, robbed, ctx.OneShot($"press-victim-{lead.Id}-{outlet.Id}")) is not (PressAnswer.Silent or PressAnswer.Lies);
            return;
        }
        var rng = ctx.OneShot($"press-talk-{lead.Id}-{outlet.Id}-{(there ? 1 : 0)}");
        int asked = 0, most = there ? 8 : 3;
        bool hidden = Hidden(world, lead, hero);
        foreach (var seer in lead.Seers.OrderByDescending(s => lead.Victim >= 0 && s.Npc == lead.Victim)) // quem sofreu é ouvido primeiro
        {
            if (seer.Npc == reporter.Id.Value) { known.Level = Max(known.Level, Shown(lead, hidden, seer.Level)); continue; } // viu com os próprios olhos
            if (seer.Npc < 0) { known.Level = PressLevel.Name; continue; } // o registro público
            if (asked >= most) break;
            if (world.FindNpc(new NpcId(seer.Npc)) is not { IsAlive: true, ControllerId: null } who || who.Id == hero.Id) continue; // quem joga conta se quiser (PressTips)
            asked++;
            if (!hidden || seer.Level != PressLevel.Name)
            {
                var said = AboutScene(world, who, rng);
                if (said == PressAnswer.Silent) { known.Hushed = true; continue; }
                known.Wild |= said == PressAnswer.Exaggerates;
                known.Doubt |= said == PressAnswer.Lies;
                if (said == PressAnswer.Lies) continue;
                known.Level = Max(known.Level, seer.Level);
                known.Spoke |= who.Id.Value == lead.Victim;
                continue;
            }
            if (Ask(world, ctx, rules, outlet, known, reporter, who, hero, lead.Masked ? PressLevel.Suit : PressLevel.Face) is not (PressAnswer.Silent or PressAnswer.Lies)) known.Spoke |= who.Id.Value == lead.Victim;
        }
        if (lead.Crowd > 0) known.Level = Max(known.Level, lead.Masked ? PressLevel.Suit : PressLevel.Face); // quem estava a bordo também viu
    }

    /// <summary>Pergunta a quem sabe quem é o mascarado, e anota o que veio.</summary>
    internal static PressAnswer Ask(WorldState world, TickContext ctx, PressRules rules, PressOutlet outlet, PressKnown? known, Npc reporter, Npc who, Npc hero, PressLevel shown = PressLevel.Suit)
    {
        bool pays = outlet.TipPay > 0 && PressSystem.Till(world, outlet, reporter) is { } till && till.Treasury.Amount >= outlet.TipPay * 20L;
        // a mesma pergunta tem a mesma resposta: insistir não solta a língua de ninguém; só uma mágoa ou um aperto novo muda a conta
        var answer = AboutSecret(world, rules.Voices, who, hero, pays, ctx.OneShot($"press-ask-{who.Id.Value}-{hero.Id.Value}"));
        if (known is not null)
        {
            if (answer == PressAnswer.Silent) known.Hushed = true;
            else known.Level = Max(known.Level, shown);
            known.Doubt |= answer == PressAnswer.Lies;
            known.Claimed |= answer is PressAnswer.Gives or PressAnswer.Sells;
        }
        if (answer is not (PressAnswer.Gives or PressAnswer.Sells or PressAnswer.Slips) || PressIntake.Child(world, hero) || !PressSecrets.Asks(world, outlet.Id, hero, who)) return answer;
        if (answer == PressAnswer.Sells && !DoubleLife.Knows(world, hero, reporter) && PressSystem.Till(world, outlet, reporter) is { } cash && cash.TryDebitTreasury(new Money(outlet.TipPay)).IsSuccess) who.CreditWallet(new Money(outlet.TipPay));
        PressSecrets.Clue(world, ctx, rules, outlet, reporter, hero, names: answer != PressAnswer.Slips, who.Id.Value);
        bool fond = world.Relationships.TryGetValue(new RelationshipKey(who.Id, hero.Id), out var tie) && tie.Affection > 10;
        if (fond) PsycheMechanic.Feel(world, who, ctx.CurrentTick, new LifeEventImpact(30, Shame: 0.3)); // falou, e se arrepende
        return answer;
    }

    /// <summary>De um mascarado, o máximo que se vê é o traje.</summary>
    internal static PressLevel Shown(PressLead lead, bool hidden, PressLevel level) => lead.Masked && level > PressLevel.Suit ? PressLevel.Suit : hidden && level > PressLevel.Face ? PressLevel.Face : level;

    /// <summary>O que se viu é o segredo de alguém com vida dupla: o traje, ou o poder de cara limpa. O nome aí não sai de uma conversa de rua.</summary>
    internal static bool Hidden(WorldState world, PressLead lead, Npc hero) =>
        lead.Masked || lead.Power && DoubleLife.NameOf(world, hero) is not null && !world.Press!.Exposed(hero.Id.Value);

    internal static PressLevel Max(PressLevel a, PressLevel b) => a > b ? a : b;
}
