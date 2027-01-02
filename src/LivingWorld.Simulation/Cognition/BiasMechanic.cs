using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;

namespace LivingWorld.Simulation.Cognition;

/// <summary>#163: o que os vieses pesam nesta decisão, já calculado para a pessoa. O valor padrão não pesa nada.
/// <see cref="PeerActions"/>: quantos da casa, ali, fazem cada ação (4 bits por ação); <see cref="Company"/>, quantos são.</summary>
public readonly record struct BiasSnapshot(
    float PatienceGap = 0, float LossGap = 0, ActionType HabitAction = default, float HabitPull = 0,
    ulong PeerActions = 0, int Company = 0, float MarketDanger = 0)
{
    public double Patience => 1 + PatienceGap;

    /// <summary>A fração da casa que está ali fazendo <paramref name="action"/>.</summary>
    public double PeersDoing(ActionType action) => Company == 0 ? 0 : (double)(PeerActions >> (4 * (int)action) & 15) / Company;
}

/// <summary>#163: os vieses da decisão (<see cref="BiasRules"/>), lidos do que a pessoa é, faz e sabe. Só <see cref="Began"/>,
/// <see cref="SawPrice"/> e <see cref="TellPrice"/> escrevem, na própria pessoa. A verdade do mercado só entra em <see cref="SawPrice"/>
/// (quem está lá) e no braço de controle <see cref="PriceSource.Truth"/>.</summary>
internal static class BiasMechanic
{
    public static BiasRules RulesOf(WorldState world) => world.NeedsRules.Psyche.BiasesOrDefault;

    /// <summary>As regras que pesam em <paramref name="npc"/>: em ordem do jogador (também a de ficar parado) não há viés, a escolha e o dinheiro são de quem
    /// conduz; o corpo que ele devolveu ao motor vive como um igual sem jogador. O que se faz e se vê ainda vira hábito e preço sabido.</summary>
    public static BiasRules RulesOf(WorldState world, Npc npc) => npc.ControlledAction is null ? RulesOf(world) : BiasRules.Disabled;

    public static BiasSnapshot SnapshotOf(WorldState world, Npc npc, long tick, double marketDanger)
    {
        var rules = RulesOf(world, npc);
        if (ReferenceEquals(rules, BiasRules.Disabled)) return default;
        int hpd = world.Calendar.HoursPerDay;
        var (habit, strength) = npc.Habits == 0 || rules.HabitPoints == 0 ? (0, 0)
            : Habit.At(npc.Habits, Habit.PeriodOf(tick, hpd), tick / hpd, rules.HabitHalfLifeDays);
        ulong peers = 0;
        int company = 0;
        if (rules.PeerPoints > 0 && npc.Household is { } home && world.FindHousehold(home) is { } household)
        {
            var members = household.Members;
            for (int i = 0; i < members.Count && company < 15; i++)
            {
                if (members[i] == npc.Id || world.FindNpc(members[i]) is not { IsAlive: true, CurrentAction: { } doing } other
                    || other.CurrentLocation != npc.CurrentLocation) continue;
                peers += 1UL << (4 * (int)doing);
                company++;
            }
        }
        return new BiasSnapshot((float)(PatienceOf(world, npc, rules) - 1), (float)(rules.LossRatioOf(npc.Personality) - 1),
            (ActionType)habit, (float)strength, peers, company, (float)marketDanger);
    }

    // ---------------- desconto do futuro ----------------

    /// <summary>Paciência da pessoa agora (1 = a mediana): idade, temperamento e o aperto da carteira.</summary>
    public static double PatienceOf(WorldState world, Npc npc) => PatienceOf(world, npc, RulesOf(world, npc));

    private static double PatienceOf(WorldState world, Npc npc, BiasRules rules, bool impulseOnly = false)
    {
        if (rules.FutureDiscount == 0) return 1;
        return rules.PatienceOf(npc.Personality, npc.AgeYears(world.CurrentDate),
            world.EconomyRules.Enabled && rules.PovertyMeals > 0 ? 1 - npc.Wallet.Amount / (double)rules.PovertyMeals : 0, impulseOnly);
    }

    /// <summary>O dia do pagamento de quem não guarda: parte do salário, e do que já estava guardado, vai no mesmo dia para uma banca da cidade (paga a rodada, e o
    /// convívio sobe). A maioria não toca numa reserva de alguns salários; quem não segura o dinheiro (<see cref="PersonalityRules.RecklessnessOf"/>) tem reserva menor, ou
    /// nenhuma, e pode ficar sem o que comer. A moeda muda de mão, nada se cria.</summary>
    public static void OnPayday(WorldState world, Npc npc, long wage, long tick)
    {
        var rules = RulesOf(world, npc);
        if (rules.FutureDiscount == 0 || (rules.PaydaySplurge == 0 && rules.SavingsSplurge == 0)) return;
        var traits = world.NeedsRules.Psyche.PersonalityOrDefault;
        double gap = 1 - PatienceOf(world, npc, rules, traits.ImpulsiveSplurge);
        if (gap <= 0) return;
        double reckless = traits.RecklessnessOf(npc.Personality);
        double free = Math.Max(0, npc.Wallet.Amount - wage * rules.SavingsKeepWages * (1 - reckless));
        double want = (wage * rules.PaydaySplurge + Math.Max(0, free - wage) * rules.SavingsSplurge) * gap / (1 - rules.MinPatience);
        want = Math.Max(want, reckless * reckless * reckless * Math.Min(free, wage * traits.RecklessWagesPerPayday));
        long spend = Math.Min((long)want, npc.Wallet.Amount - (long)(rules.PovertyMeals * (1 - reckless)));
        if (spend <= 0 || TavernOf(world, npc.City) is not { } tavern || !npc.TryDebitWallet(new Money(spend)).IsSuccess) return;
        tavern.CreditTreasury(new Money(spend));
        world.PurchaseTally.PaydaySplurge += spend;
        npc.SetSocial(Math.Min(100, npc.SocialAt(tick) + rules.PaydaySocial), tick);
    }

    /// <summary>A banca de menor id da cidade.</summary>
    private static Workplace? TavernOf(WorldState world, CityId city)
    {
        Workplace? found = null;
        foreach (var w in world.Workplaces)
            if (!w.Closed && w.City == city && world.EconomyCatalog.MarketLocationTypeIds.Contains(w.LocationType.Id)
                && (found is null || w.Id.Value < found.Id.Value)) found = w;
        return found;
    }

    // ---------------- aversão à perda ----------------

    /// <summary>Quanto sobra da vontade de arriscar (abrir negócio, emprestar, partir): 1 na mediana, menos em quem sente mais a perda.</summary>
    public static double DareOf(WorldState world, Npc npc) => 1 / RulesOf(world, npc).LossRatioOf(npc.Personality);

    // ---------------- hábito ----------------

    /// <summary>A pessoa começou uma ação: o hábito daquela parte do dia aprende. Viagem é meio, não hábito.</summary>
    public static void Began(WorldState world, Npc npc, ActionType action, long tick)
    {
        if (action is ActionType.Travel or ActionType.UsePower or ActionType.Steal or ActionType.Cry) return;
        var rules = RulesOf(world);
        if (rules.HabitPoints == 0) return;
        int hpd = world.Calendar.HoursPerDay;
        npc.SetHabits(Habit.Did(npc.Habits, (int)action, Habit.PeriodOf(tick, hpd), tick / hpd, rules.HabitGain, rules.HabitHalfLifeDays));
    }

    // ---------------- imitação ----------------

    /// <summary>Fração (0–1) dos vínculos próximos (a casa e quem ela quer bem) que <paramref name="did"/>; −1 sem vínculo próximo. No que é da casa
    /// inteira (<paramref name="outside"/>), só conta quem mora em outra: a própria casa nunca seria exemplo do que lhe falta.</summary>
    public static double ShareOfPeers(WorldState world, Npc npc, Func<Npc, bool> did, bool outside = false) =>
        ShareOfPeers(world, npc, did, static (_, other, did) => did(other), outside);

    private static double ShareOfPeers<T>(WorldState world, Npc npc, T what, Func<WorldState, Npc, T, bool> did, bool outside = false)
    {
        var rules = RulesOf(world, npc);
        int known = 0, doing = 0;
        var seen = _seen ??= [];
        seen.Clear();
        seen.Add(npc.Id);
        if (npc.Household is { } home && world.FindHousehold(home) is { } household)
            foreach (var member in household.Members)
                if (outside) seen.Add(member);
                else Look(member);
        if (world.RelationshipsFrom(npc.Id) is { } relations)
        {
            var targets = world.RelationshipTargetsOf(npc.Id);
            for (int i = 0; i < relations.Count && known < rules.PeerLimit; i++)
                if (relations[i].Affection >= rules.PeerAffection) Look(targets[i]);
        }
        return known == 0 ? -1 : (double)doing / known;

        void Look(NpcId id)
        {
            if (known >= rules.PeerLimit || !seen.Add(id) || world.FindNpc(id) is not { } other
                || (!other.IsAlive && !other.Emigrated) || other.AgeYears(world.CurrentDate) < 14) return;
            known++;
            if (did(world, other, what)) doing++;
        }
    }

    [ThreadStatic] private static HashSet<NpcId>? _seen; // só rascunho de quem já se contou: nada passa de uma pergunta à outra

    /// <summary>Fator da vontade pela imitação: ninguém dos seus fez = 1 − peso/2; todos fizeram = 1 + peso. Sem vínculo, 1.</summary>
    public static double PeerPull(WorldState world, Npc npc, Func<Npc, bool> did, bool outside = false) =>
        PeerPull(world, npc, did, static (_, other, did) => did(other), outside);

    /// <summary>A mesma conta com o que se procura à parte: a escolha de emprego a faz a cada despertar, e a função que o captura custava um objeto por vez.</summary>
    public static double PeerPull<T>(WorldState world, Npc npc, T what, Func<WorldState, Npc, T, bool> did, bool outside = false)
    {
        double weight = RulesOf(world, npc).PeerWeight;
        if (weight == 0) return 1;
        double share = ShareOfPeers(world, npc, what, did, outside);
        return share < 0 ? 1 : 1 + weight * (1.5 * share - 0.5);
    }

    // ---------------- crença: preço ----------------

    /// <summary>A banca aonde ela vai: entre as que vendem comida, a que ela acredita custar menos no total (o que leva mais a caminhada,
    /// no valor da hora dela). Só muda a mais perto quando ela conhece o preço das duas; fome ou sede crítica vai à mais perto.</summary>
    public static Workplace? MarketOf(WorldState world, Npc npc, Household? household, CellCoord from, Workplace? nearest, MarketIndex markets)
    {
        if (markets.Count < 2 || nearest is null || household is null || nearest.Location == from) return nearest;
        var rules = RulesOf(world, npc);
        if (rules.Prices == PriceSource.Nearest || (rules.Prices == PriceSource.Belief && npc.Psyche?.Prices is null)) return nearest;
        long tick = world.CurrentDate.TotalHours;
        if (npc.HungerAt(tick) < CriticalNeed || npc.ThirstAt(tick) < CriticalNeed) return nearest;
        if (PriceKnown(world, npc, rules, nearest, tick) is not { } nearPrice) return nearest;
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        double units = Math.Max(1, household.Members.Count) * (double)BehaviorDecisionSystem.PurchaseDaysOfSupply;
        double hour = HourValue(world, npc);
        var best = nearest;
        double bestCost = nearPrice * units + TripCost(world, from, nearest, hour);
        for (int i = 0; i < markets.Count; i++)
        {
            var market = markets[i];
            if (market == nearest || market.City != nearest.City || market.Stock.GetValueOrDefault(food) <= 0
                || PriceKnown(world, npc, rules, market, tick) is not { } price || price >= nearPrice) continue;
            double cost = price * units + TripCost(world, from, market, hour);
            if (cost < bestCost) (best, bestCost) = (market, cost);
        }
        return best;
    }

    private const int CriticalNeed = 30;

    private static double TripCost(WorldState world, CellCoord from, Workplace market, double hour) =>
        2 * hour * LivingWorld.Simulation.Cities.Streets.StreetRoutes.Ticks(world, from, market.Location);

    /// <summary>O que vale uma hora dela: o salário do ofício (ou a média) pelas horas de um mês de trabalho.</summary>
    private static double HourValue(WorldState world, Npc npc)
    {
        var wages = world.EconomyRules.WageByProfession;
        if (wages.Count == 0) return 0;
        double month = wages.TryGetValue(npc.Profession.Id, out long own) ? own : wages.Values.Average();
        return month / (world.Calendar.DaysPerMonth * 8.0);
    }

    /// <summary>O preço da comida que a pessoa acredita que a banca cobra; nulo se não sabe.</summary>
    private static double? PriceKnown(WorldState world, Npc npc, BiasRules rules, Workplace market, long tick)
    {
        if (rules.Prices == PriceSource.Truth) return PriceAt(world, market);
        if (npc.Psyche?.Prices is not { } known) return null;
        long oldest = tick - (long)rules.PriceMemoryDays * world.Calendar.HoursPerDay;
        for (int i = known.Count - 1; i >= 0; i--)
        {
            var latest = known[i];
            if (latest.Market != market.Id.Value || latest.SeenTick < oldest) continue;
            // Learn keeps the two versions adjacent. A visit leaves just one.
            if (i == 0) return latest.Price;
            var other = known[i - 1];
            if (other.Market != latest.Market || other.SeenTick < oldest) return latest.Price;
            double first = TrustWeight(world, npc, latest.From);
            double second = TrustWeight(world, npc, other.From);
            return (latest.Price * first + other.Price * second) / (first + second);
        }
        return null;
    }

    private static double TrustWeight(WorldState world, Npc listener, long source) =>
        world.Relationships.TryGetValue(new RelationshipKey(listener.Id, new NpcId(source)), out var bond)
            ? 1 + 3 * Math.Clamp(bond.Trust, 0, 100) / 100
            : 2.5;

    private static long? PriceAt(WorldState world, Workplace market) =>
        market.Prices.TryGetValue(new ResourceType(world.EconomyRules.FoodResourceId), out long price) && price > 0 ? price : null;

    /// <summary>Quem está na banca vê o preço. Só se guarda onde há com o que comparar (mais de uma banca).</summary>
    public static void SawPrice(WorldState world, Npc npc, Workplace market, MarketIndex markets)
    {
        if (markets.Count < 2) return;
        var rules = RulesOf(world);
        if (rules.Prices != PriceSource.Belief || PriceAt(world, market) is not { } price) return;
        Learn(npc, rules, new KnownPrice(market.Id.Value, price, world.CurrentDate.TotalHours, Knowledge.Nobody));
    }

    /// <summary>Na conversa, quem fala conta o preço mais novo que o outro não tem (ou tem mais velho), com o erro de quem repete.</summary>
    public static bool TellPrice(WorldState world, Npc teller, Npc hearer, long tick)
    {
        if (teller.Psyche?.Prices is not { } known) return false;
        var rules = RulesOf(world);
        if (rules.Prices != PriceSource.Belief) return false;
        KnownPrice? news = null;
        for (int i = 0; i < known.Count; i++) // por índice: o foreach de IReadOnlyList aloca o enumerador
        {
            var price = known[i];
            // Uma cotação em disputa não vira um novo boato: espera a próxima ida à banca.
            if (i + 1 < known.Count && known[i + 1].Market == price.Market)
            {
                i++;
                continue;
            }
            if (price.From == hearer.Id.Value || news?.SeenTick >= price.SeenTick) continue;
            var heardAt = SeenAt(hearer, price.Market);
            if (heardAt >= price.SeenTick && (price.From != Knowledge.Nobody || !CouldDispute(world, hearer, price, teller.Id.Value, rules))) continue;
            news = price;
        }
        if (news is not { } told) return false;
        double error = rules.HeardPriceError * (2 * world.Rng.DrawFor("price-heard",
            unchecked((teller.Id.Value * 1_000_003L + hearer.Id.Value) * 1_000_003L + tick)) - 1);
        var heard = told with { Price = Math.Max(1, (long)Math.Round(told.Price * (1 + error))), From = teller.Id.Value };
        var dispute = told.From == Knowledge.Nobody ? DisputedVersion(world, hearer, heard, rules) : null;
        if (dispute is null && SeenAt(hearer, heard.Market) >= heard.SeenTick) return false;
        Learn(hearer, rules, heard, dispute);
        return true;
    }

    // A diferença tem de exceder o erro plausível de duas transmissões.
    private static bool Disagrees(long a, long b, BiasRules rules) =>
        Math.Abs((double)a - b) > Math.Max(1, 2 * rules.HeardPriceError * Math.Max(a, b));

    private static bool CouldDispute(WorldState world, Npc hearer, in KnownPrice told, long teller, BiasRules rules)
    {
        if (hearer.Psyche?.Prices is not { } known) return false;
        int quotes = 0;
        bool disagrees = false;
        for (int i = 0; i < known.Count; i++)
        {
            var price = known[i];
            if (price.Market != told.Market) continue;
            if (++quotes > 1 || price.From == Knowledge.Nobody || price.From == teller) return false;
            disagrees = WithinDay(world, price, told) && Disagrees(price.Price, told.Price, rules);
        }
        return disagrees && rules.PriceCapacity >= 2;
    }

    private static KnownPrice? DisputedVersion(WorldState world, Npc hearer, in KnownPrice heard, BiasRules rules)
    {
        if (rules.PriceCapacity < 2 || hearer.Psyche?.Prices is not { } known) return null;
        for (int i = known.Count - 1; i >= 0; i--)
        {
            var previous = known[i];
            if (previous.Market != heard.Market || previous.From == heard.From || previous.From == Knowledge.Nobody) continue;
            if (WithinDay(world, previous, heard) && Disagrees(previous.Price, heard.Price, rules))
                return previous;
        }
        return null;
    }

    private static bool WithinDay(WorldState world, in KnownPrice a, in KnownPrice b) =>
        Math.Abs(a.SeenTick - b.SeenTick) < world.Calendar.HoursPerDay;

    private static long? SeenAt(Npc npc, long market)
    {
        if (npc.Psyche?.Prices is { } known)
            for (int i = known.Count - 1; i >= 0; i--) if (known[i].Market == market) return known[i].SeenTick;
        return null;
    }

    private static void Learn(Npc npc, BiasRules rules, KnownPrice price, KnownPrice? dispute = null)
    {
        var psyche = npc.Psyche ?? PsycheState.Empty;
        var kept = new List<KnownPrice>(rules.PriceCapacity + 1);
        if (psyche.Prices is { } had)
            for (int i = 0; i < had.Count; i++) if (had[i].Market != price.Market) kept.Add(had[i]);
        if (dispute is { } earlier)
        {
            if (earlier.SeenTick > price.SeenTick) (earlier, price) = (price, earlier);
            kept.Add(earlier);
        }
        kept.Add(price);
        while (kept.Count > rules.PriceCapacity)
        {
            int oldest = 0;
            for (int i = 1; i < kept.Count; i++) if (kept[i].SeenTick < kept[oldest].SeenTick) oldest = i;
            kept.RemoveAt(oldest);
        }
        npc.SetPsyche(psyche with { Prices = kept.ToArray() });
    }

    // ---------------- crença: vaga ----------------

    /// <summary>A pessoa sabe desta vaga: fica perto de casa, alguém da casa ou que ela conhece trabalha lá, ou ela a achou perguntando hoje.</summary>
    public static bool KnowsOpening(WorldState world, Npc npc, Workplace workplace)
    {
        var rules = RulesOf(world, npc);
        if (!rules.JobsByBelief) return true;
        var home = npc.Household is { } h ? world.FindHousehold(h) : null;
        var from = home is { IsHomeless: false } ? home.Location : npc.CurrentLocation;
        if (Math.Max(Math.Abs(from.X - workplace.Location.X), Math.Abs(from.Y - workplace.Location.Y)) <= rules.JobSightCells) return true;
        foreach (var worker in workplace.Employees)
            if (home?.Members.Contains(worker) == true || world.Relationships.ContainsKey(new RelationshipKey(npc.Id, worker))) return true;
        return world.Rng.DrawFor("job-asked", unchecked((npc.Id.Value * 1_000_003L + workplace.Id.Value) * 1_000_003L
            + world.CurrentDate.TotalHours / world.Calendar.HoursPerDay)) < rules.JobAskChance;
    }
}
