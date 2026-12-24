using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;

namespace LivingWorld.Simulation.Players;

/// <summary>Quem amamenta o bebê de colo montado no criador: a mãe registrada (o parto passa a constar na história dela) ou outra mulher
/// da casa que já amamenta. <see cref="RecordBirth"/> diz se o parto vai para a mãe.</summary>
public sealed record CharacterNurse(Npc Nurse, bool RecordBirth);

/// <summary>#220 (AD-369): o bebê de colo (menos de <c>Lactation.WeaningEndDays</c> dias) entra pelas regras de qualquer lactente
/// (<see cref="Lactation"/>): conta como nascido no mundo a termo e precisa de quem o amamente na casa. A mãe registrada que vive ali e
/// cuja história cabe (sem outro parto perto dessa data, sem gravidez concebida antes dele) passa a ter o parto, a amamentação e a
/// pausa de fertilidade do pós-parto; senão serve outra mulher da casa que amamenta agora; sem ninguém, o motor recusa com o motivo.
/// Sem a regra de amamentação no mundo, o bebê vive como a criança pequena da população inicial (sem mamada simulada).</summary>
internal static class CharacterNursing
{
    public static bool Applies(WorldState world) => Lactation.Enabled(world);

    private static long Day(WorldState world) => world.Calendar.HoursPerDay;

    /// <summary>A idade inteira pode ser de lactente (o aniversário dentro do ano ainda decide).</summary>
    public static bool IsNurslingAge(WorldState world, int ageYears) =>
        Applies(world) && ageYears * world.Calendar.HoursPerYear < Lactation.Rules(world).WeaningEndDays * Day(world);

    public static bool IsNursling(WorldState world, WorldDate birth) =>
        Applies(world) && world.CurrentDate.TotalHours - birth.TotalHours < Lactation.Rules(world).WeaningEndDays * Day(world);

    /// <summary>Há na casa quem possa amamentar (a mãe registrada que mora ali, ou outra que amamenta agora)? Só lê.</summary>
    public static bool CanBeNursed(WorldState world, Household? home, IReadOnlyList<Npc> parents) =>
        home is not null && (MotherAt(world, home, parents) is not null || Wet(world, home) is not null);

    private static Npc? MotherAt(WorldState world, Household home, IReadOnlyList<Npc> parents) =>
        parents.FirstOrDefault(p => p is { Sex: Sex.Female, IsAlive: true } && p.Household == home.Id && p.City == home.City && !world.IsTakenAway(p.Id)); // #1258

    private static Npc? Wet(WorldState world, Household home)
    {
        long now = world.CurrentDate.TotalHours;
        foreach (var id in home.Members.OrderBy(m => m.Value))
            if (world.FindNpc(id) is { } woman && woman.City == home.City && !world.IsTakenAway(id) && Lactation.CanNurse(world, woman, now)) return woman;
        return null;
    }

    /// <summary>A história da mãe comporta um parto em <paramref name="birth"/>: nenhum outro parto a menos de uma gestação dele e
    /// nenhuma gravidez em curso concebida antes dele.</summary>
    private static bool BirthFits(WorldState world, Npc mother, WorldDate birth)
    {
        var history = mother.Reproduction ?? new ReproductiveState();
        long term = world.PopulationRules.Fertility.TermMeanDays * Day(world);
        if (history.LastBirthTick is { } last && last > birth.TotalHours - term) return false;
        return history.Pregnancy is null || history.LastConceptionTick is { } conceived && conceived > birth.TotalHours;
    }

    /// <summary>Quem amamenta o bebê nascido em <paramref name="birth"/>, ou o motivo de não haver ninguém.</summary>
    public static Result<CharacterNurse> NurseFor(WorldState world, Household? home, IReadOnlyList<Npc> parents, WorldDate birth)
    {
        var mother = home is null ? null : MotherAt(world, home, parents);
        if (mother is not null && BirthFits(world, mother, birth)) return Result<CharacterNurse>.Ok(new CharacterNurse(mother, true));
        if (home is not null && Wet(world, home) is { } other) return Result<CharacterNurse>.Ok(new CharacterNurse(other, false));
        int months = (int)(Lactation.Rules(world).WeaningEndDays / world.Calendar.DaysPerMonth);
        return Result<CharacterNurse>.Fail(mother is not null
            ? $"{PlayerCommands.Conflict} {mother.Name} não pode ter um bebê dessa idade agora (outro parto ou uma gravidez perto dessa data): escolha outra idade"
            : $"{PlayerCommands.Conflict} um bebê de colo (até {months} meses) precisa de quem o amamente na casa: a mãe viva ali ou outra mulher que amamente");
    }

    /// <summary>O bebê entra mamando: nascido a termo, mamou agora; a mãe registrada passa a ter o parto (paridade, data, pausa de
    /// fertilidade sorteada pela regra do pós-parto) e a amamentação; a fome de quem amamenta passa a pesar o leite.</summary>
    public static void Record(WorldState world, string salt, CharacterNurse nurse, Npc baby)
    {
        long now = world.CurrentDate.TotalHours;
        if (nurse.RecordBirth)
        {
            var history = nurse.Nurse.Reproduction ?? new ReproductiveState();
            var fertility = world.PopulationRules.Fertility;
            int postpartum = fertility.RollPostpartumInfecundDays(world.Rng.OneShot($"{salt}-postpartum"));
            long birth = baby.BirthDate.TotalHours;
            nurse.Nurse.SetReproduction(history with
            {
                Parity = history.Parity + 1,
                LastBirthTick = birth,
                InfecundUntilTick = Math.Max(history.InfecundUntilTick, birth + postpartum * Day(world)),
            });
        }
        nurse.Nurse.MarkLactation(now);
        baby.MarkNursed(now);
        Lactation.RefreshHousehold(world, baby, now);
    }
}
