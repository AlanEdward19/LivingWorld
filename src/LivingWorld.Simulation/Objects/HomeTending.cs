using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#258: a casa que a pessoa mantém sozinha, só por usos do catálogo (nada escrito por objeto): a luz que se liga ao escurecer (#274: apagar é do <see cref="RoomLighting"/>) e a refeição que se prepara antes de comer. O NPC que ninguém conduz usa os mesmos objetos que o jogador (<see cref="ObjectUsage"/>);
/// o que cada objeto faz (<see cref="ObjectUseDef.Toggle"/>, <see cref="ObjectUseDef.Produces"/>) é dado do cenário.</summary>
public static class HomeTending
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ObjectCatalog, object> Applicable = new();

    /// <summary>O catálogo do mundo tem algum uso que liga a luz ou produz algo (senão a pessoa não tem o que manter e a decisão nem olha a casa). Em cache por catálogo.</summary>
    public static bool Applies(WorldState world) =>
        world.ObjectCatalog is { } catalog
        && (bool)Applicable.GetValue(catalog, static c => (object)c.Objects.Any(o => o.Uses?.Any(u => u.Toggle is not null || u.Produces is not null) == true));

    /// <summary>Depois do pôr e antes do nascer do sol do dia (a luz do tempo do motor); sem o tempo, nunca. É a mesma conta do cliente (<c>IsNight</c>).</summary>
    public static bool IsDark(WorldState world) => IsDarkAt(world, world.CurrentDate.TotalHours * LivingWorld.Domain.Shared.WorldMillis.PerHour); // hora cheia, como sempre (o mundo grande não muda)

    /// <summary>#280: a mesma conta num instante qualquer (ms) do dia, com a duração do dia de hoje: quem decide pelo que vai ser escuro (ficar deitada ou levantar) não depende do relógio da hora em que olha.</summary>
    public static bool IsDarkAt(WorldState world, long ms)
    {
        if (world.Weather is not { Day: >= 0 } ledger) return false;
        double hour = ms / (double)LivingWorld.Domain.Shared.WorldMillis.PerHour % world.Calendar.HoursPerDay * 24.0 / world.Calendar.HoursPerDay;
        double half = ledger.DaylightMinutes / 120.0;
        return hour < 12 - half || hour >= 12 + half;
    }

    /// <summary>#280: o próximo nascer do sol a partir de <paramref name="ms"/> (o fim da noite pela luz do motor, a duração de hoje); nulo sem o tempo ou se já é de dia.</summary>
    public static long? NextSunriseMs(WorldState world, long ms)
    {
        if (world.Weather is not { Day: >= 0 } ledger || !IsDarkAt(world, ms)) return null;
        int hpd = world.Calendar.HoursPerDay;
        double hourMs = LivingWorld.Domain.Shared.WorldMillis.PerHour;
        double dayMs = hpd * hourMs;
        double inDay = ms % dayMs;
        double sunrise = (12 - ledger.DaylightMinutes / 120.0) * hpd / 24.0 * hourMs;
        long start = ms - (long)inDay;
        return inDay < sunrise ? start + (long)sunrise : start + (long)dayMs + (long)sunrise;
    }

    /// <summary>O uso do objeto que liga (<paramref name="on"/>) ou desliga a luz dele; nulo se o objeto não tem esse uso.</summary>
    public static ObjectUseDef? LightUse(ObjectDescriptor descriptor, bool on) =>
        descriptor.Uses?.FirstOrDefault(u => u.Toggle == (on ? ObjectToggles.LightOn : ObjectToggles.LightOff));

    /// <summary>Quem ninguém conduz, em casa e com o corpo livre, mantém a casa: apaga as luzes ao ir dormir ou sair, acende a do cômodo em que está ao
    /// escurecer e, na hora da refeição sem urgência, prepara a refeição quando a despensa não a tem. Verdadeiro se começou um uso. Quem tem algo urgente não passa por aqui (a decisão não chama).</summary>
    public static bool TryTend(WorldState world, TickContext ctx, Npc npc, ActionType candidate, bool leaving)
    {
        if (npc.ControllerId is not null || world.ObjectCatalog is not { } catalog || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return false;
        if (HomeLife.HomeOf(world, npc) is not { } home || npc.CurrentLocation != household.Location) return false;
        if (candidate == ActionType.Sleep && npc.CurrentAction == ActionType.Sleep && npc.SleepRecoverPerHour > 0) return false; // playtest 7: quem já dorme não levanta para apagar a luz (a noite inteira)
        if (candidate != ActionType.Sleep && !leaving && npc.BodyTask is null && (Cravings.TryIndulge(world, ctx, npc, world.CurrentDate.TotalMilliseconds) // #420: o desejo em casa
            || Groceries.CravingRun(world, ctx, npc, world.CurrentDate.TotalMilliseconds))) return true; // #420: o parceiro sai pelo desejo dela
        bool lights = IsDark(world) && candidate != ActionType.Sleep && !leaving; // #274: apagar é do motor (RoomLighting: de dia, sem ninguém acordado no cômodo); aqui só se acende, vendo-se o gesto
        bool cooks = candidate == ActionType.Eat;
        bool craving = false;
        var forHer = !cooks && candidate != ActionType.Sleep && !leaving ? PregnancyBody.CooksFor(world, npc, world.CurrentDate.TotalMilliseconds, out craving) : null; // #323: o parceiro cozinha para a gestante com fome; #420: ou o desejo dela
        cooks |= forHer is not null;
        if (!lights && !cooks) return false;
        ObjectUsage.SettleDue(world, ctx, npc);
        if (PlayerTasks.Of(world, npc) is not null) return false;
        var pieces = HomeFurniture.Of(home, catalog);
        bool dark = IsDark(world);
        bool wantOn = dark;
        string? here = null;
        if (wantOn && npc.Interior is { } inside && inside.Building == home.Id && BuildingRooms.Of(home, catalog).RoomAt(inside.Floor.Value, inside.LocalCell) is { } room) here = room.Kind;
        int bestCook = cooks ? BestCook(catalog, pieces) : -1; // #273: com dois fogões, cozinha no que rende mais refeição
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Spot is not { } spot || catalog.Find(pieces[i].Id) is not { Uses: { } } descriptor) continue;
            bool lit = world.LightIsOn(home.Id.Value, i);
            if (lights && wantOn && !lit && LightUse(descriptor, true) is { } turnOn && (here is null || HomeFurniture.RoomOf(home, catalog, spot) == here)
                && ObjectUsage.Begin(world, ctx, npc, home.Id.Value, i, turnOn.Id).IsSuccess) return true;
            if (cooks && i == bestCook && descriptor.Uses!.FirstOrDefault(u => u.Produces is { Count: > 0 } && IsMeal(catalog, u.Produces[0].Resource)
                    && (craving || FoodSpoilage.UsableStock(world, npc, household, u.Produces[0].Resource, world.CurrentDate.TotalMilliseconds) < 1)) is { } cook // #322: a sobra estragada não conta: cozinha de novo; #420: o desejo dela se cozinha mesmo com outra pronta
                && ObjectUsage.Begin(world, ctx, npc, home.Id.Value, i, cook.Id).IsSuccess)
            {
                if (forHer is not null) PregnancyBody.Cooked(world, npc, forHer, world.CurrentDate.TotalMilliseconds, craving);
                return true;
            }
        }

        return false;
    }

    /// <summary>#273: a peça da casa cujo uso de cozinhar rende mais refeição (a soma do que produz; empate: a primeira). -1 sem fogão.</summary>
    private static int BestCook(ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces)
    {
        int best = -1;
        long most = 0;
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Spot is null || catalog.Find(pieces[i].Id) is not { Uses: { } uses }) continue;
            foreach (var u in uses)
                if (u.Produces is { Count: > 0 } && IsMeal(catalog, u.Produces[0].Resource) && u.Produces.Sum(x => x.Quantity) is var made && made > most) { most = made; best = i; }
        }

        return best;
    }

    /// <summary>O recurso do catálogo que sacia a fome (descritor de recurso com efeito <c>hunger</c>): a refeição pronta, por oposição à comida crua.</summary>
    public static bool IsMeal(ObjectCatalog catalog, int resourceId) =>
        catalog.ForResource(resourceId) is { Effects: { } effects } && effects.Any(e => e.Target == ObjectEffectTargets.Hunger && e.Magnitude > 0);
}
