using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Migration;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Venture;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>#163 com o que veio de outras frentes: a ordem do jogador não sofre viés, e quem está preso ou depende de cuidado não abre negócio
/// nem parte, por mais que o temperamento o empurre.</summary>
public class BiasMeetsOthersTests
{
    /// <summary>Um solteiro sem nada que o prenda, impaciente e com medo de perder: tudo nele dá viés.</summary>
    private static (WorldState World, Npc Npc) Loose(BiasRules? biases = null, PersonalityRules? traits = null)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        var (world, clock) = ScenarioRunner.Create(5, needsRules: needs with { Psyche = needs.Psyche with { Biases = biases ?? BiasRules.Default, Personality = traits ?? PersonalityRules.Default } });
        clock.Run(world, 24 * 10);
        var home = world.Npcs.First(n => n.IsAlive && n.Household is not null);
        var temper = Personality.Create(50, 50, 10, 20, 80, 90, 50, 50, 90, 90).Value!;
        var npc = new Npc(world.NextNpcIdAndAdvance(), "solto", Sex.Male, world.CurrentDate.AddYears(-22), ScenarioRunner.DefaultCulture, home.CurrentLocation,
            null, null, household: null, health: 100, personality: temper, profession: new ProfessionType(2), currentLocation: home.CurrentLocation, city: home.City);
        world.AddNpc(npc);
        return (world, npc);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Biases_weigh_on_who_decides_alone_and_never_on_an_order_of_the_player(bool conducted)
    {
        var (world, npc) = Loose();
        npc.CreditWallet(new Money(1000));
        long tick = world.CurrentDate.TotalHours;
        BiasMechanic.Began(world, npc, ActionType.Work, tick);
        if (conducted)
        {
            Assert.True(npc.Incarnate("alan").IsSuccess);
            npc.SetControlledAction(ActionType.Buy);
        }

        Assert.Equal(conducted, BiasMechanic.PatienceOf(world, npc) == 1);
        Assert.Equal(conducted, BiasMechanic.DareOf(world, npc) == 1);
        Assert.Equal(conducted, BiasMechanic.SnapshotOf(world, npc, tick, marketDanger: 1) == default);
        long before = npc.Wallet.Amount;
        BiasMechanic.OnPayday(world, npc, 400, tick);
        Assert.Equal(conducted, npc.Wallet.Amount == before); // o dinheiro de quem é conduzido não some no dia do pagamento

        npc.SetControlledAction(null);
        Assert.NotEqual(1, BiasMechanic.PatienceOf(world, npc)); // devolvido ao motor, volta a ser quem é
    }

    /// <summary>Com o mesmo salário, o impaciente gasta também do que guardou, e nunca abaixo da reserva de alguns salários; o paciente não gasta nada.
    /// O que sai da carteira entra, inteiro, no caixa de quem vende.</summary>
    [Fact]
    public void The_impatient_also_eats_into_what_was_saved_and_the_patient_does_not()
    {
        long Spent(int impulsivity, long saved, double fromSavings)
        {
            var (world, npc) = Loose(BiasRules.Default with { SavingsSplurge = fromSavings }, PersonalityRules.Default with { RecklessWagesPerPayday = 0 });
            npc.RewritePersonality(npc.Personality with { Impulsivity = impulsivity, Conscientiousness = 100 - impulsivity });
            if (npc.Wallet.Amount > 0) Assert.True(npc.TryDebitWallet(npc.Wallet).IsSuccess);
            npc.CreditWallet(new Money(saved));
            long tills = world.Workplaces.Sum(w => w.Treasury.Amount);
            BiasMechanic.OnPayday(world, npc, 100, world.CurrentDate.TotalHours);
            Assert.Equal(saved - npc.Wallet.Amount, world.Workplaces.Sum(w => w.Treasury.Amount) - tills);
            Assert.True(npc.Wallet.Amount >= Math.Min(saved, 100 * BiasRules.Default.SavingsKeepWages));
            return saved - npc.Wallet.Amount;
        }

        double rate = BiasRules.Default.SavingsSplurge;
        long kept = 100 * (1 + BiasRules.Default.SavingsKeepWages);
        Assert.True(Spent(100, 10_000, rate) > 3 * Spent(100, 10_000, 0));
        Assert.Equal(Spent(100, kept, 0), Spent(100, kept, rate)); // só a reserva: gasta do salário, como antes
        Assert.Equal(0, Spent(0, 10_000, rate));
    }

    /// <summary>O traço decide quanto cada um guarda: a maioria não desce da reserva, quem é mais impulsivo desce, e quem não segura o dinheiro gasta até o fim. O que sai
    /// entra, inteiro, no caixa de quem vende.</summary>
    [Fact]
    public void How_much_is_kept_is_decided_by_the_trait_and_who_cannot_hold_money_spends_it_all()
    {
        long Left(int impulsivity)
        {
            var (world, npc) = Loose();
            npc.RewritePersonality(npc.Personality with { Impulsivity = impulsivity });
            if (npc.Wallet.Amount > 0) Assert.True(npc.TryDebitWallet(npc.Wallet).IsSuccess);
            npc.CreditWallet(new Money(2000));
            long all = world.Workplaces.Sum(w => w.Treasury.Amount) + npc.Wallet.Amount;
            for (int month = 0; month < 60; month++) BiasMechanic.OnPayday(world, npc, 100, world.CurrentDate.TotalHours); // cinco anos, só com o que tinha
            Assert.Equal(all, world.Workplaces.Sum(w => w.Treasury.Amount) + npc.Wallet.Amount);
            return npc.Wallet.Amount;
        }

        long[] left = [Left(50), Left(60), Left(75), Left(85)];
        Assert.Equal(2000, left[0]);
        Assert.True(left[1] >= 100 * BiasRules.Default.SavingsKeepWages, $"{left[1]}");
        Assert.True(left[2] < left[1] && left[2] > 0, $"{left[2]}");
        Assert.Equal(0, left[3]);
    }

    [Theory]
    [InlineData("livre", true)]
    [InlineData("preso", false)]
    [InlineData("dependente", false)]
    public void Who_is_held_or_cared_for_neither_opens_a_shop_nor_leaves(string state, bool may)
    {
        var (world, npc) = Loose();
        long now = world.CurrentDate.TotalHours;
        if (state == "preso")
            (world.Crime!.Court ??= new CourtLedger()).Custody.Add(new Custody { Npc = npc.Id.Value, Kind = CustodyKind.Sentence, City = npc.City.Value, StartTick = now, UntilTick = now + 720 });
        if (state == "dependente") world.HouseholdCareBook.EnsureElder(npc.Id.Value, now).Dependent = true;

        Assert.Equal(may, VentureSystem.Grown(world).Contains(npc));
        Assert.Equal(may, EmigrationSystem.MayLeave(world, world.FamilyRules.Pressure!.Emigration!, npc, world.CurrentDate));
    }
}
