using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>Quem é pai de quem (#173): o de sangue (<see cref="Npc.FatherId"/>, nunca apagado), o do casamento da mãe e o que criou, conforme
/// <see cref="KinRules"/>. Herança, dote, vocação, luto e a volta para casa perguntam aqui. Sem a regra, só o sangue.</summary>
public static class Fatherhood
{
    /// <summary>O pai pela lei da época: o marido da mãe no nascimento, senão o de sangue.</summary>
    public static NpcId? Lawful(WorldState world, Npc child) =>
        world.FamilyRules.Kin is not null && child.SocialFather is { ByMarriage: true } bond ? new NpcId(bond.Father) : child.FatherId;

    /// <summary>Quem fez o papel de pai: o que criou por tempo bastante, senão o da lei.</summary>
    public static NpcId? Role(WorldState world, Npc child) =>
        IsReared(world, child) ? new NpcId(child.SocialFather!.Father) : Lawful(world, child);

    private static bool IsReared(WorldState world, Npc child) =>
        world.FamilyRules.Kin is { } rules && child.SocialFather is { } bond
        && (bond.ByMarriage || world.CurrentDate.TotalHours - bond.SinceTick >= (long)rules.RearingYearsToBeFather * world.Calendar.HoursPerYear);

    /// <summary><paramref name="child"/> herda de <paramref name="parent"/> como filho.</summary>
    public static bool Inherits(WorldState world, Npc child, NpcId parent) =>
        child.MotherId == parent || Lawful(world, child) == parent
        || (world.FamilyRules.Kin is { StepchildrenInherit: true } && Role(world, child) == parent);

    /// <summary>O filho nasceu de mulher casada com outro homem: o marido é o pai pelo casamento.</summary>
    internal static void OnBirth(WorldState world, Npc baby, Npc mother, NpcId bloodFather)
    {
        if (world.FamilyRules.Kin is not { HusbandIsFather: true } || mother.Spouse is not { } husband || husband == bloodFather) return;
        if (world.FindNpc(husband) is not { IsAlive: true, Sex: Sex.Male }) return;
        baby.SetSocialFather(new SocialFather(husband.Value, world.CurrentDate.TotalHours, ByMarriage: true));
    }

    /// <summary><paramref name="man"/> passa a criar as crianças da casa que são de <paramref name="mother"/> e não dele. Quem já tem pai
    /// social vivo na mesma casa fica com ele.</summary>
    internal static void OnMarriage(WorldState world, Npc mother, Npc man, Household home)
    {
        if (world.FamilyRules.Kin is null) return;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true } child && child.MotherId == mother.Id) Rear(world, child, man);
    }

    /// <summary><paramref name="man"/> passa a criar <paramref name="child"/> (padrasto ou quem acolheu).</summary>
    internal static void Rear(WorldState world, Npc child, Npc man)
    {
        if (world.FamilyRules.Kin is null || man.Sex != Sex.Male || child.FatherId == man.Id || child.SocialFather?.Father == man.Id.Value) return;
        if (world.LifeStageRules.LifeStageOf(child.AgeYears(world.CurrentDate)) != LifeStage.Child) return;
        if (child.SocialFather is { ByMarriage: true }) return; // o pai pelo casamento segue sendo o da lei
        if (Awaited(child.MotherId) || Awaited(Role(world, child))) return; // #165: acolhida só até o pai ou a mãe sair da prisão
        child.SetSocialFather(new SocialFather(man.Id.Value, world.CurrentDate.TotalHours, ByMarriage: false));

        bool Awaited(NpcId? parent) => parent is { } id && world.IsHeld(id) && world.FindNpc(id) is { IsAlive: true };
    }
}
