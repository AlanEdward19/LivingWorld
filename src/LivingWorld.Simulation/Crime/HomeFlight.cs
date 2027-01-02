using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>#164: a fuga de casa de quem apanha nela (o filho, o velho, outro morador; o cônjuge tem a separação do AD-136). Sai do medo de agora e
/// da agressão grave ou repetida; vai para a casa de um parente, de alguém de quem gosta ou, na idade, para outro povoado. Quem tem filhos
/// pequenos os leva. Sem para onde ir, fica.</summary>
internal static class HomeFlight
{
    public static void Consider(WorldState world, TickContext ctx, Npc aggressor, Npc victim, string bond, int harm, bool repeated, WorldRng rng)
    {
        if (world.CrimeRules?.AftermathOn is not { FleeChance: > 0 } rules || bond == "conjuge" || !victim.IsAlive) return;
        if (victim.ControllerId is not null || victim.PlayerCharacterOf is not null) return; // o jogador decide por si
        if (victim.Household is not { } id || world.FindHousehold(id) is not { } home || victim.Spouse is { } s && home.Members.Contains(s)) return;
        int age = victim.AgeYears(world.CurrentDate);
        if (age < rules.FleeMinAgeYears) return;
        long now = ctx.CurrentTick;
        double fear = world.NeedsRules.Psyche.Enabled ? PsycheMechanic.EmotionOf(world, victim, Emotion.Fear, now) : 0.5;
        double chance = rules.FleeChance * (0.5 + fear)
            * (harm >= world.CrimeRules.Domestic!.SevereHarm ? rules.FleeWorseFactor : 1.0) * (repeated ? rules.FleeWorseFactor : 1.0);
        if (rng.NextDouble() >= Math.Min(rules.FleeMaxChance, chance)) return;

        if (victim.Service is not null) // #192: quem serve na casa de outro larga o serviço e volta para a dele
        {
            ServiceSystem.End(world, ctx, victim, "saiu");
            if (victim.Household is { } back && world.FindHousehold(back) is { } own && own.Members.Select(world.FindNpc).FirstOrDefault(n => n is { IsAlive: true } && n.Id != victim.Id
                    && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) != LifeStage.Child) is { } waiting)
                Log(ctx, victim, aggressor, bond, own.Id.Value, "parente", waiting.Id.Value);
            return;
        }

        var kids = new List<Npc>();
        foreach (var m in home.Members.OrderBy(m => m.Value))
            if (world.FindNpc(m) is { IsAlive: true } kid && (kid.MotherId == victim.Id || kid.FatherId == victim.Id)
                && world.LifeStageRules.LifeStageOf(kid.AgeYears(world.CurrentDate)) == LifeStage.Child) kids.Add(kid);

        if (Shelter(world, rules, victim, home) is var (host, where, kinship))
        {
            foreach (var who in kids.Prepend(victim)) UnionDissolution.Move(world, ctx, who, home, where);
            Log(ctx, victim, aggressor, bond, where.Id.Value, kinship, host.Id.Value);
            return;
        }
        if (LivingWorld.Simulation.Health.SickBehavior.IsBedridden(world, victim.Id) || HouseholdCare.StaysHome(world, victim, now)) return; // de cama ou dependente não pega a estrada só
        if (age < rules.FleeAwayMinAgeYears || kids.Count > 0 || !world.CityRules.Enabled) return;
        if (!world.ActiveCities().Any(c => c.Id != victim.City)) return;
        Log(ctx, victim, aggressor, bond, UnionDissolution.Desert(world, ctx, victim).Id.Value, "outra-vila", -1);
    }

    private static void Log(TickContext ctx, Npc victim, Npc aggressor, string bond, long house, string where, long host) =>
        ctx.LogEvent(WorldEventKind.FledHome, $"{victim.Id.Value}|{aggressor.Id.Value}|{bond}|{house}|{where}|{host}", Theft.SourceName);

    /// <summary>Quem dá abrigo na mesma vila: o parente adulto de quem a pessoa mais gosta (avós contam), senão o adulto de fora de quem mais gosta.</summary>
    private static (Npc Host, Household Home, string Kinship)? Shelter(WorldState world, AftermathRules rules, Npc victim, Household home)
    {
        double Affection(Npc other) => world.Relationships.TryGetValue(new RelationshipKey(victim.Id, other.Id), out var tie) ? tie.Affection : 0;
        Household? Open(Npc? host) =>
            host is { IsAlive: true, Service: null, Household: { } h } && h != home.Id && host.City == victim.City && !world.IsHeld(host.Id) // quem está preso ou levado não abre a porta
            && world.LifeStageRules.LifeStageOf(host.AgeYears(world.CurrentDate)) != LifeStage.Child
            && world.FindHousehold(h) is { IsHomeless: false, IsEmpty: false } open && !HouseholdCare.IsPlayersHome(world, open)
            && !(open.Dwelling is { } roof && LivingWorld.Simulation.Fire.Fires.Uninhabitable(world, roof.Value)) ? open : null; // #1338: em chamas ninguém é recebido; na casa de quem joga, receber alguém é decisão dele

        (Npc, Household)? best = null;
        double most = -1;
        foreach (var kin in Violence.KinOf(world, victim).Concat(HouseholdRedistribution.GrandparentIds(victim, world).Select(world.FindNpc).OfType<Npc>()))
            if (Open(kin) is { } open && Affection(kin) is var a && a > most) (best, most) = ((kin, open), a);
        if (best is var (host, at)) return (host, at, "parente");

        most = rules.ShelterAffectionMin;
        foreach (var contact in world.RelationshipTargetsOf(victim.Id))
            if (world.FindNpc(contact) is { } friend && Open(friend) is { } open && Affection(friend) is var a && a >= most && (best is null || a > most))
                (best, most) = ((friend, open), a);
        return best is var (friendHost, friendHome) ? (friendHost, friendHome, "vizinho") : null;
    }
}
