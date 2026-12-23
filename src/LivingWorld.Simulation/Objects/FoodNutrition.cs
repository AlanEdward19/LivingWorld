using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>#505: a dieta de quem olha a despensa: a qualidade (0 a 100) e se está pobre (abaixo da linha do dado: menos energia, a saúde desce devagar).</summary>
public sealed record DietView(int Quality, bool Poor);

/// <summary>#505 (AD-365): o que se come mexe com o corpo pelo tipo, tudo em dado (<c>Spoilage.items[].kinds[]</c>: <c>sate</c>, <c>fun</c>, <c>diet</c>; o bloco <c>Spoilage.diet</c>). O prato do doce
/// enche menos (a fome sobe mais devagar na refeição e o lanche dá menos; a refeição até encher dura mais e pode acabar antes de encher) e dá diversão; a carne, o peixe e o ovo seguram a fome
/// (a saciedade acima de 1 vai para a reserva, que volta à fome hora a hora: a fome cai mais devagar). A dieta da pessoa é a média móvel diária do valor do que comeu; abaixo da linha do dado, o
/// teto da saúde cai (<see cref="LivingWorld.Simulation.Health.PhysiologySystem"/>: a saúde desce devagar até ele, sem matar) e o sono cai mais rápido acordado (menos energia). A mesma regra para o jogador e para o NPC.
/// Sem o dado, nada (o prato é o de antes).</summary>
public static class FoodNutrition
{
    private const long HourMs = WorldMillis.PerHour;

    private static long Day(WorldState world, long ms) => ms / (world.Calendar.HoursPerDay * HourMs);

    /// <summary>O prato em curso (<see cref="FoodSpoilage.Take"/>): soma, unidade por unidade, a saciedade, o valor na dieta e a diversão do que ela come.</summary>
    internal sealed class Plate(WorldState world, SpoilageRules rules)
    {
        private readonly SpoilItem? _kinds = Cravings.KindsItem(world);
        private double _sate, _diet, _fun, _units;

        public void Add(SpoilItem item, string? kind, long units)
        {
            if (units <= 0) return;
            var k = kind is null ? null : _kinds?.Kind(kind); // a refeição herda o tipo do que foi para a panela (a carne cozida segue carne)
            _units += units;
            _sate += units * (k?.Sate ?? 1);
            _diet += units * (k?.Diet ?? item.Diet ?? rules.Diet?.Base ?? 1);
            _fun += units * (k?.Fun ?? 0);
        }

        public void Done(Npc npc, ObjectUseDef use, long ms)
        {
            if (_units > 0) Ate(world, rules, npc, use, _units, _sate / _units, _diet, _fun, ms);
            else Finished(world, npc); // nada com tipo no prato: a saciedade é a de sempre
        }
    }

    /// <summary>Ela comeu: o dia da dieta soma o que comeu, o prato em curso leva a saciedade dele (o uso que a pessoa faz agora) e o doce dá a diversão.</summary>
    private static void Ate(WorldState world, SpoilageRules rules, Npc npc, ObjectUseDef use, double units, double sate, double diet, double fun, long ms)
    {
        var ledger = world.FoodLedger();
        var state = ledger.DietOf(npc.Id.Value) ?? ledger.AddDiet(npc.Id.Value, rules.Diet?.Start ?? 1);
        Roll(world, rules, state, ms);
        if (rules.Diet is not null)
        {
            state.DaySum += diet;
            state.DayUnits += units;
        }

        state.Sate = sate;
        state.SateUse = use.Id;
        world.FoodChanged();
        if (fun > 0) HomeLife.Add(world, npc, "fun", fun, ms);
    }

    /// <summary>#349: comeu fora: uma refeição que vale <paramref name="diet"/> na dieta do dia (a saciedade é a que o lugar dá).</summary>
    internal static void AteOut(WorldState world, Npc npc, double diet, long ms)
    {
        if (FoodSpoilage.RulesOf(world) is not { Nourishes: true, Diet: not null } rules) return;
        var ledger = world.FoodLedger();
        var state = ledger.DietOf(npc.Id.Value) ?? ledger.AddDiet(npc.Id.Value, rules.Diet.Start);
        Roll(world, rules, state, ms);
        state.DaySum += diet;
        state.DayUnits += 1;
        world.FoodChanged();
    }

    /// <summary>O prato acabou (o uso chegou ao fim): a saciedade dele não vale mais para o próximo uso igual (o rótulo da roda e a refeição seguinte começam do zero).</summary>
    public static void Finished(WorldState world, Npc npc)
    {
        if (world.Food?.Diets is null || world.Food.DietOf(npc.Id.Value) is not { SateUse: not null } state) return;
        state.SateUse = null;
        state.Sate = 0;
        world.FoodChanged();
    }

    /// <summary>O dia virou: o que a pessoa comeu no dia que passou entra na média móvel (a constante <c>days</c> do dado); dia sem nada comido não mexe na dieta (a fome tem a regra dela).</summary>
    private static bool Roll(WorldState world, SpoilageRules rules, DietState state, long ms)
    {
        long day = Day(world, ms) + 1;
        if (state.Day == day) return false;
        if (state.DayUnits > 0 && rules.Diet is { } d) state.Quality += (state.DaySum / state.DayUnits - state.Quality) / d.Days;
        state.Day = day;
        state.DaySum = 0;
        state.DayUnits = 0;
        return true;
    }

    /// <summary>O fator da fome que o uso <paramref name="use"/> dá a esta pessoa agora: a saciedade do prato que ela começou nele, abaixo de 1 (o doce enche menos); 1 para todo o resto. Só lê o mundo.</summary>
    public static double HungerFactor(WorldState world, Npc npc, ObjectUseDef use) =>
        world.Food?.Diets is not null && use.Consumes is { Count: > 0 } && world.Food.DietOf(npc.Id.Value) is { SateUse: { } id, Sate: > 0 and < 1 } d && id == use.Id ? d.Sate : 1;

    /// <summary>A fome que o uso dá neste trecho (<paramref name="gain"/>, já com o humor e a peça): pela saciedade do prato. Abaixo de 1 dá menos; acima, a parte além de 1 vai para a reserva (até
    /// <c>diet.bankMax</c>) e volta à fome nas horas seguintes. Só dentro do tick.</summary>
    public static double Sating(WorldState world, Npc npc, ObjectUseDef use, double gain)
    {
        if (gain <= 0 || world.Food?.Diets is null || use.Consumes is not { Count: > 0 } || world.Food.DietOf(npc.Id.Value) is not { SateUse: { } id } d || id != use.Id) return gain;
        if (d.Sate is > 0 and < 1) return gain * d.Sate;
        if (d.Sate > 1 && FoodSpoilage.RulesOf(world)?.Diet is { BankMax: > 0 } rules && d.Bank < rules.BankMax)
        {
            d.Bank = Math.Min(rules.BankMax, d.Bank + gain * (d.Sate - 1));
            world.FoodChanged();
        }

        return gain;
    }

    /// <summary>De hora em hora: a reserva da saciedade volta à fome (até <c>release</c> da queda da fome dela nesta hora: a fome cai mais devagar depois da carne), o dia da dieta vira, e quem está
    /// acordado com a dieta pobre cansa mais (o sono cai <c>tired</c> pela fração da pobreza).</summary>
    internal static void Hourly(WorldState world, SpoilageRules rules, long nowMs)
    {
        if (world.Food?.Diets is not { Count: > 0 } diets) return;
        bool changed = false;
        foreach (var state in diets)
        {
            if (world.FindNpc(new NpcId(state.Npc)) is not { IsAlive: true } npc) continue;
            changed |= Roll(world, rules, state, nowMs);
            if (state.Bank > 0 && rules.Diet is { } bank)
            {
                double step = Math.Min(state.Bank, npc.HungerNeed.DecayRatePerHour * bank.Release);
                if (step <= 1e-9) step = state.Bank;
                double room = 100 - (HomeLife.Value(world, npc, "hunger", nowMs) ?? 100);
                if (room > 0) HomeLife.Add(world, npc, "hunger", Math.Min(step, room), nowMs);
                state.Bank = state.Bank - step < 1e-6 ? 0 : state.Bank - step;
                changed = true;
            }

            if (rules.Diet is { Tired: > 0 } d && d.Poor(state.Quality) is > 0 and var poor && npc.CurrentAction != ActionType.Sleep)
                HomeLife.Add(world, npc, "sleep", -d.Tired * poor, nowMs);
        }

        if (changed) world.FoodChanged();
    }

    /// <summary>Quanto a dieta pobre tira do teto da saúde da pessoa (<c>diet.health</c> pela fração da pobreza); 0 sem o dado. Lido uma vez por dia pela fisiologia.</summary>
    public static double HealthPenalty(WorldState world, Npc npc) =>
        world.Food?.Diets is not null && world.Food.DietOf(npc.Id.Value) is { } state && FoodSpoilage.RulesOf(world)?.Diet is { Health: > 0 } d ? d.Health * d.Poor(state.Quality) : 0;

    /// <summary>A qualidade da dieta da pessoa (0 a 1), ou nula sem o dado ou antes de ela comer.</summary>
    public static double? Quality(WorldState world, Npc npc) =>
        FoodSpoilage.RulesOf(world)?.Diet is not null && world.Food?.DietOf(npc.Id.Value) is { } state ? state.Quality : null;

    /// <summary>A dieta para o painel da casa (o jogador sente e vê o que come).</summary>
    public static DietView? ViewOf(WorldState world, Npc npc) =>
        FoodSpoilage.RulesOf(world)?.Diet is { } d && world.Food?.DietOf(npc.Id.Value) is { } state
            ? new DietView((int)Math.Round(state.Quality * 100, MidpointRounding.AwayFromZero), d.Poor(state.Quality) > 0) : null;
}
