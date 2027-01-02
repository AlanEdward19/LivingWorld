using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Emergencies;

/// <summary>#1369: de onde vêm as emergências. Uma vez por dia, cada pessoa que já está numa situação-limite (fome em casa, parcela atrasada, bolso vazio, luto fundo) pode chegar ao ato, pelo
/// temperamento e pelo medo de ser presa; um sorteio por pessoa, e a conta cara só para quem o sorteio cai abaixo do teto. O resto do dia são eventos: sem cena, nada roda.</summary>
[LivingCapability("EMERGENCY", Events = [], Consumers = ["crime.justice", "cognition.memory", "player.offers"])]
public sealed class EmergencySystem : ISimulationSystem
{
    public const string SystemName = "emergency";
    internal const string Go = "go", Arrive = "at", Beat = "beat", Help = "help", Plane = "plane", Unmask = "unmask";

    /// <summary>Até quanto o aperto, o corpo e o temperamento podem multiplicar a chance: acima disso o sorteio já decidiu.</summary>
    private const double Ceiling = 12;

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.EmergencyRules is not { } rules) return;
        long now = ctx.CurrentTick;
        int hpd = world.Calendar.HoursPerDay;
        double days = world.Calendar.HoursPerYear / (double)hpd;
        var rng = ctx.OneShot($"emergency-day-{now / hpd}");
        var means = Means(world);
        double crime = world.CrimeOn ? Math.Max(rules.HoldupPerYear, rules.RobberyPerYear) * Ceiling / days : 0, ledge = rules.LedgePerYear / days, shaken = ledge * 1.5; // o teto de quem é menos estável
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            double u = rng.NextDouble(), v = rng.NextDouble();
            if (u >= crime && v >= shaken || npc.ControllerId is not null || npc.AgeYears(world.CurrentDate) < 18 || world.IsHeld(npc.Id)) continue;
            if (u < crime && Need(world, npc, now, npc.City is { } home ? means.GetValueOrDefault(home.Value) * rules.FarBelowMean : 0) is var (press, cause) && press > 0)
            {
                bool debt = cause is Debt or Trade;
                double yearly = (debt ? rules.RobberyPerYear : rules.HoldupPerYear) * press
                    * Hard(npc) * Violence.Propensity(world, world.CrimeRules!.Violence, npc, now) * Math.Max(0, 1 - CrimeSystem.DeterrenceOf(world, npc, now));
                if (u < yearly / days)
                {
                    // #1426: o caráter e a família pesam de verdade; o mascarado fora da lei já escolheu essa vida
                    if (cause != Trade && u >= yearly / days * Conscience.Yields(world, npc, cause == Hunger, now, lacksNothing: press < 1))
                    {
                        Conscience.AskOwn(world, ctx, npc);
                        continue;
                    }
                    bool till = false;
                    if (debt) // #1426: o caixa ou a rua, pelo que cada um promete depois do risco; se nada compensa, hoje não
                    {
                        var (inShop, street) = Tills.Hopes(world, rules, npc);
                        if (inShop <= 0 && street <= 0) continue;
                        till = street <= 0 || inShop > 0 && rng.NextDouble() * (inShop + street) < inShop;
                    }
                    int hour = till ? 10 + (int)(rng.NextDouble() * 7) : 17 + (int)(rng.NextDouble() * 6); // o caixa, no meio do expediente; a rua, ao escurecer
                    ctx.ScheduleEvent(now - now % hpd + (hour * hpd / 24 <= now % hpd ? hpd : 0) + hour * hpd / 24, SystemName, $"{Go}|{(till ? EmergencyScene.Robbery : EmergencyScene.Holdup)}|{npc.Id.Value}|{cause}");
                    continue;
                }
            }
            if (v >= shaken) continue;
            double grief = PsycheMechanic.AffectOf(world, npc, now).Grief;
            if (grief < rules.LedgeGrief || v >= ledge * (grief - rules.LedgeGrief) / Math.Max(0.01, 1 - rules.LedgeGrief) * (1.5 - npc.Personality.EmotionalStability / 100.0)) continue;
            ctx.ScheduleEvent(now + 1 + (long)(rng.NextDouble() * (hpd - 1)), SystemName, $"{Go}|{EmergencyScene.Ledge}|{npc.Id.Value}|{Grief}");
        }
        Flights.Daily(world, ctx, rules);
    }

    internal const string Hunger = "a fome em casa", Trade = "a vida fora da lei que escolheu", Debt = "a dívida que não conseguiu pagar", Poor = "a falta de dinheiro", Grief = "um luto que não passa";

    /// <summary>O quanto a pessoa se importa pouco com os outros: de quase nada (altruísta) a uma vez e meia.</summary>
    private static double Hard(Npc npc) => Math.Max(0.05, 1.5 - npc.Personality.Altruism / 66.0);

    /// <summary>O que aperta esta pessoa a ponto de tomar dos outros, e quanto; zero = nada, e ela não assalta ninguém.</summary>
    /// <param name="far">Quanto no bolso já é ter muito menos que os outros da cidade.</param>
    internal static (double Press, string Cause) Need(WorldState world, Npc npc, long now, double far = 0)
    {
        if (CrimeSystem.FamilyHunger(world, npc, now) > 0) return (3, Hunger);
        if (world.Credit?.Loans.Find(l => l.Borrower == npc.Id.Value && l.Balance > 0 && l.Missed > 0) is not null || Organizations.Loansharks.Pressing(world, npc.Id.Value) > 0) return (2.5, Debt);
        if (world.DoubleLives is not null && world.DoubleLifeOf(npc.Id.Value) is { Side: HiddenLife.Outlaw }) return (4, Trade); // #1505: o assalto é o ofício do mascarado
        return CrimeSystem.IsPoor(world, npc) ? (1, Poor) : npc.Wallet.Amount < far && npc.Employer is null ? (0.6, Poor) : (0, "");
    }

    /// <summary>O que um adulto de cada cidade tem no bolso, em média.</summary>
    private static Dictionary<Guid, double> Means(WorldState world)
    {
        var sums = new Dictionary<Guid, (double Coin, int Many)>();
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.City is { } city && npc.AgeYears(world.CurrentDate) >= 18)
            {
                var (coin, many) = sums.GetValueOrDefault(city.Value);
                sums[city.Value] = (coin + npc.Wallet.Amount, many + 1);
            }
        return sums.ToDictionary(p => p.Key, p => p.Value.Coin / p.Value.Many);
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (world.EmergencyRules is not { } rules || evt.Payload?.Split('|') is not { Length: >= 2 } p) return;
        long now = evt.TargetMs;
        switch (p[0])
        {
            case Go when p.Length == 4 && world.FindNpc(new NpcId(long.Parse(p[2]))) is { IsAlive: true } npc && Scenes.Free(world, npc):
                if (p[1] == EmergencyScene.Ledge) Ledges.Start(world, ctx, rules, npc, p[3], now);
                else Holdups.Start(world, ctx, rules, npc, p[1], p[3], now);
                break;
            case Arrive when world.Emergencies!.Find(long.Parse(p[1])) is { Stage: EmergencyScene.Coming } scene:
                if (scene.Kind == EmergencyScene.Ledge) Ledges.Up(world, ctx, rules, scene, now);
                else Holdups.Begin(world, ctx, rules, scene, now);
                break;
            case Beat when world.Emergencies!.Find(long.Parse(p[1])) is { } scene:
                if (scene.Aircraft) Flights.Step(world, ctx, rules, scene, now);
                else if (scene.Kind == EmergencyScene.Ledge) Ledges.Step(world, ctx, rules, scene, now);
                else if (scene.Kind == EmergencyScene.Fall) Ledges.Fallen(world, ctx, scene, now);
                else Holdups.Step(world, ctx, rules, scene, now);
                break;
            case Help when p.Length == 3 && world.Emergencies!.Find(long.Parse(p[1])) is { } scene && world.FindNpc(new NpcId(long.Parse(p[2]))) is { IsAlive: true } helper:
                Helpers.Arrived(world, ctx, rules, scene, helper, now);
                break;
            case Unmask when world.FindNpc(new NpcId(long.Parse(p[1]))) is { IsAlive: true } robber && DoubleLife.Masked(world, robber):
                if (robber.ControllerId is null) DoubleLife.Disguise(world, ctx, robber, false);
                if (DoubleLife.Masked(world, robber)) ctx.ScheduleEventAtMs(now + Holdups.MaskedMs, SystemName, $"{Unmask}|{robber.Id.Value}"); // conduzido, ou preso à forma: tenta de novo depois
                break;
            case Plane:
                Flights.TakeOff(world, ctx, rules, p[1], now);
                break;
        }
    }
}
