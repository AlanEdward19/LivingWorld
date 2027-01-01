using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;

using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: a peça em que se treina magia (o púlpito, o boneco de duelo, o caldeirão): usá-la treina o que a pessoa menos sabe daquilo, até onde a peça ensina. Vale para quem joga e para
/// qualquer morador; só treina o que já se aprendeu, e só quem é do povo.</summary>
internal static class StudyDesks
{
    internal static void Train(WorldState world, Npc npc, string use, long spentMs)
    {
        if (world.PowerStudy is null || spentMs <= 0 || StudyPeople.Rules(world) is not { Desks: { } desks } rules) return;
        foreach (var desk in desks)
        {
            if (desk.Use != use || !StudyPeople.Folk(world, rules, npc) || StudyPeople.Of(world, npc.Id) is not { } page) continue;
            string? what = null;
            int least = desk.UpTo;
            foreach (var (id, skill) in page.Skill)
                if (skill < least && (desk.Of == "brew" ? rules.Brew(id) is not null : rules.Spell(id) is not null)) (what, least) = (id, skill);
            if (what is null) return;
            // a fatia de uso é curta: o que não chega a um ponto inteiro sai por sorte, na medida exata, da semente do mundo
            double gain = desk.PerHour * spentMs / (double)WorldMillis.PerHour;
            int whole = (int)gain;
            ulong roll = LivingWorld.Domain.Cities.Spatial.StableHash.Mix(unchecked((long)world.OriginSeed()) ^ (npc.Id.Value << 20) ^ world.CurrentDate.TotalMilliseconds);
            if (roll % 1_000_000 < (gain - whole) * 1_000_000) whole++;
            if (whole == 0) return;
            StudyPeople.Edit(world, npc.Id).Skill[what] = Math.Min(desk.UpTo, least + whole);
            world.TouchPowerStudy();
            return;
        }
    }
}
