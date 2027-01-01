using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: como o povo começa (quem é, o que já sabe e a peça de cada um) e como quem fica sem a peça arranja outra.</summary>
internal static class StudyKits
{
    private const int AdultYears = 18;

    /// <summary>Este objeto é peça de cada um do povo, e não um só no mundo?</summary>
    internal static bool Owns(WorldState world, string artifact) => StudyPeople.Rules(world)?.Kits.Any(k => k.Artifact == artifact) == true;

    /// <summary>Uma vez, com a gente já no mundo: marca as casas do povo (se ninguém nasceu marcado), dá o que cada um já estudou e a peça de cada um.</summary>
    internal static void Start(WorldState world, TickContext ctx)
    {
        if (StudyPeople.Rules(world) is not { } rules || world.PowerStudy is { Started: true } || world.Households.All(h => h.IsEmpty)) return;
        StudyPeople.Book(world).Started = true;
        world.TouchPowerStudy();
        if (rules.Folk.Share > 0 && StudyPeople.All(world, rules).Count == 0)
            foreach (var home in world.Households.Where(h => !h.IsEmpty).OrderBy(h => h.Id.Value).ToList())
                if (ctx.OneShot($"study-folk-{home.Id.Value}").NextDouble() * 1000 < rules.Folk.Share)
                    foreach (var member in home.Members.OrderBy(m => m.Value).Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive))
                        ExtraordinaryStateSystem.Hold(world, member, [rules.Folk.Power], ctx.CurrentTick);
        var folk = StudyPeople.All(world, rules);
        foreach (var npc in folk)
        {
            int age = npc.AgeYears(world.CurrentDate);
            if (age < AdultYears && !Raised(world, rules, npc)) continue; // nasceu de gente de fora: começa sem saber nada
            var page = StudyPeople.Edit(world, npc.Id);
            var known = new List<string>();
            foreach (var spell in rules.Spells)
                if ((!StudyCouncils.Forbidden(rules.Society, spell.Power) || StudyPeople.Has(world, npc.Id, spell.Power)) && Start(spell.FromAgeYears, age, spell.Power, rules.Folk.StartPerYear)) known.Add(spell.Power);
            foreach (var brew in rules.Brews) Start(brew.FromAgeYears, age, brew.Id, rules.Folk.StartPerYear);
            if (known.Count > 0) ExtraordinaryStateSystem.Hold(world, npc, known, ctx.CurrentTick);

            bool Start(int from, int years, string what, int perYear)
            {
                if (years < from) return false;
                double talent = 0.7 + 0.6 * ctx.OneShot($"study-start-{npc.Id.Value}-{what}").NextDouble();
                double studied = perYear * (years - from + 0.5);
                page.Skill[what] = Math.Max(page.Skill.GetValueOrDefault(what), Math.Clamp((int)(950 * studied / (studied + 400) * talent), 0, 950)); // os primeiros anos ensinam mais
                return true;
            }
        }
        if (Outfits(world))
            foreach (var npc in folk)
                foreach (var kit in rules.Kits)
                    if (Lacks(world, npc, kit) && !Newcomer(world, rules, npc, kit) && Wants(world, ctx, npc, kit)) PowerArtifacts.Give(world, ctx, npc, kit.Artifact, opening: true);
        if (rules.Society?.Robes is { } robes)
            foreach (var npc in folk)
                if (Lacks(world, npc, StudyRobes.Kit(rules)!) && !Newcomer(world, rules, npc, StudyRobes.Kit(rules)!)) StudyRobes.Hand(world, ctx, robes, npc, opening: true);
        StudySocietyLife.Start(world, ctx, rules, folk);
    }

    /// <summary>Fez a idade agora, foi criado por gente de fora e não sabe feitiço nenhum: a carta chega hoje, e a peça ainda está na loja.</summary>
    private static bool Newcomer(WorldState world, PowerStudyRules rules, Npc npc, StudyKit kit) =>
        npc.AgeYears(world.CurrentDate) <= Math.Min(kit.FromAgeYears, AdultYears - 1) && !Raised(world, rules, npc) && !rules.Spells.Any(s => StudyPeople.Has(world, npc.Id, s.Power));

    /// <summary>Alguém do povo o criou.</summary>
    private static bool Raised(WorldState world, PowerStudyRules rules, Npc npc) =>
        npc.MotherId is { } m && StudyPeople.Has(world, m, rules.Folk.Power) || npc.FatherId is { } f && StudyPeople.Has(world, f, rules.Folk.Power);

    private static bool Outfits(WorldState world) => world.Extraordinary.Origins is { Artifacts.Count: > 0 } && PowerArtifacts.Problem(world) is null;

    /// <summary>Tem idade e está sem a peça (a de uma por casa, só quem manda na casa a leva).</summary>
    internal static bool Lacks(WorldState world, Npc npc, StudyKit kit)
    {
        if (npc.AgeYears(world.CurrentDate) < kit.FromAgeYears) return false;
        if (StudyRobes.Is(StudyPeople.Rules(world)!, kit)) return !StudyRobes.Has(world, npc);
        if (PowerArtifacts.Bears(world, npc.Id, kit.Artifact)) return false;
        if (!kit.PerHome) return true;
        return npc.Household is { } h && world.FindHousehold(h) is { } home && !home.Members.Any(m => PowerArtifacts.Bears(world, m, kit.Artifact))
            && !home.Members.Any(m => m.Value < npc.Id.Value && world.FindNpc(m) is { IsAlive: true } other && other.AgeYears(world.CurrentDate) >= kit.FromAgeYears && StudyPeople.Has(world, m, StudyPeople.Rules(world)!.Folk.Power));
    }

    /// <summary>É de quem chega a ter uma (<see cref="StudyKit.SharePm"/>)? O sorteio é da pessoa (ou da casa) e da peça, sempre o mesmo.</summary>
    private static bool Wants(WorldState world, TickContext ctx, Npc npc, StudyKit kit) =>
        kit.SharePm >= 1000 || ctx.OneShot($"study-share-{kit.Artifact}-{(kit.PerHome ? npc.Household?.Value ?? 0 : npc.Id.Value)}").NextDouble() * 1000 < kit.SharePm;

    /// <summary>Todo dia: quem fez a idade, perdeu ou gastou a peça compra outra, se a família paga. Quem um jogador conduz compra quando quiser (<see cref="StudyWheel"/>).</summary>
    internal static void Daily(WorldState world, TickContext ctx, PowerStudyRules rules)
    {
        bool outfits = Outfits(world);
        foreach (var npc in StudyPeople.All(world, rules))
            foreach (var kit in All(rules))
                if (npc.ControllerId is null && (outfits || StudyRobes.Is(rules, kit)) && Lacks(world, npc, kit) && Wants(world, ctx, npc, kit)) Buy(world, ctx, npc, kit);
    }

    /// <summary>As peças de todos e a veste.</summary>
    internal static IEnumerable<StudyKit> All(PowerStudyRules rules) => StudyRobes.Kit(rules) is { } robe ? rules.Kits.Append(robe) : rules.Kits;

    /// <summary>A loja que vende a peça; nula se não há nenhuma.</summary>
    internal static LivingWorld.Domain.Economy.Workplace? ShopOf(WorldState world, StudyKit kit) => world.Workplaces.Where(w => !w.Closed && w.LocationType.Id == kit.Shop).OrderBy(w => w.Id.Value).FirstOrDefault();

    /// <summary>Quem paga: o adulto, por si; pelo menor de idade, quem na casa tem mais e pode (nunca outro que um jogador conduz); se ninguém pode, ele mesmo.</summary>
    internal static Npc Payer(WorldState world, Npc npc, StudyKit kit)
    {
        if (npc.AgeYears(world.CurrentDate) >= AdultYears || npc.Household is not { } h || world.FindHousehold(h) is not { } home) return npc;
        int fee = StudySocietyLife.Rules(world)?.Coin?.FeePm ?? 0;
        return home.Members.Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive && n.ControllerId is null && n.Wallet.Amount * (1000 - fee) >= kit.Price * 1000L)
            .OrderByDescending(n => n.Wallet.Amount).ThenBy(n => n.Id.Value).FirstOrDefault() ?? npc;
    }

    /// <summary>Paga e leva; o motivo, se não dá. Menor de idade: paga o adulto da casa que tem mais.</summary>
    internal static string? Buy(WorldState world, TickContext ctx, Npc npc, StudyKit kit)
    {
        if (npc.Household is null) return "sem casa, não há onde guardar"; // a peça é da casa (como todo objeto), e quem a leva é a pessoa
        if (StudyCrafts.Missing(world, kit.Artifact) is { } none) return none;
        if (kit.Price > 0)
        {
            var shop = ShopOf(world, kit);
            var payer = Payer(world, npc, kit);
            var price = new Money(kit.Price);
            if (StudySocietyLife.Rules(world)?.Coin is { } coin)
            {
                if (!StudyMoney.Pay(world, coin, payer, kit.Price * coin.PerCoin, shop)) return $"custa {StudyMoney.Text(coin, kit.Price * coin.PerCoin)}, e falta dinheiro{(payer.ControllerId is null ? "" : " do povo: troque o seu antes")}";
            }
            else if (!payer.TryDebitWallet(price).IsSuccess) return $"custa {kit.Price} moedas, e falta dinheiro";
            else if (shop is not null) shop.CreditTreasury(price);
            else world.FindActiveCity(npc.City)?.CreditTreasury(price); // sem loja no mundo, a encomenda vem de fora
        }
        string? part = StudyCrafts.Take(world, ctx, kit.Artifact, npc.Id.Value);
        if (StudyPeople.Rules(world) is { Society.Robes: { } robes } rules && StudyRobes.Is(rules, kit))
        {
            StudyRobes.Hand(world, ctx, robes, npc, opening: false);
            return null;
        }
        PowerArtifacts.Give(world, ctx, npc, kit.Artifact, opening: false);
        if (StudySocietyLife.Rules(world) is { } society) StudyWands.Choose(world, ctx, society, npc, kit.Artifact == society.Wands?.Artifact ? part : null); // é na loja que ela escolhe o dono
        return null;
    }

    /// <summary>A forma que mostra a peça: a vassoura enquanto voa com ela; a varinha na mão de quem joga, em aula ou de quem acabou de lançar.</summary>
    public static string? LookOf(WorldState world, Npc npc)
    {
        if (world.PowerStudy is null || StudyPeople.Rules(world) is not { Kits.Count: > 0 } rules || !StudyPeople.Folk(world, rules, npc) || npc.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Sleep) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        string? air = PowerMobility.AirOf(world, npc)?.PowerId;
        var page = StudyPeople.Of(world, npc.Id);
        foreach (var kit in rules.Kits)
        {
            if (kit.Look.Length == 0 || kit.Ride != (air is not null && Rides(world, kit, air)) || !PowerArtifacts.Bears(world, npc.Id, kit.Artifact)) continue;
            if (kit.Ride || air is null && !(page?.DisarmedUntilMs > now) && (npc.ControllerId is not null || page is { CastAtMs: > 0 } && now - page.CastAtMs < 60_000)) return kit.Look;
        }
        return null;
    }

    private static bool Rides(WorldState world, StudyKit kit, string power) => world.Extraordinary.Origins?.Artifacts.FirstOrDefault(a => a.Id == kit.Artifact)?.Powers.Contains(power) == true;
}
