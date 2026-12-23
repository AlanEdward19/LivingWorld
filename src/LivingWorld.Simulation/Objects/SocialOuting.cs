using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;

namespace LivingWorld.Simulation.Objects;

/// <summary>#378 (AD-317): a saída para ver gente (o largo, o mercado) pelo que a pessoa sabe, não pela verdade do mundo. De casa ela não vê o largo: vai pelo costume que aprendeu (o lugar que achou
/// vazio àquela hora pesa menos); chegando, olha em volta (<see cref="SocialInteractions.AnyoneInReach"/>: o mesmo alcance da conversa) e, sem ninguém por <c>aloneGiveUpMin</c>, desiste e volta para casa,
/// lembrando o lugar vazio. Mesma regra para jogador e NPC: vale para todo corpo que o motor decide. #398 (AD-319): a vila de código (sem catálogo <c>Social</c>) usa os mesmos números de
/// <c>StreetRules.SightOuting</c>, e lá a casa do conhecido também é um lugar de ver gente (a ida atrás de companhia vai pelo costume lembrado dela). Sem regra, nada muda.</summary>
public static class SocialOuting
{
    /// <summary>O dado do catálogo <c>Social</c> quando o mundo o tem (o bloco ausente desliga); sem catálogo, o da vila de código (#398).</summary>
    public static OutingRules? RulesOf(WorldState world) => world.ObjectCatalog?.Social is { } social ? social.Rules.Outing : world.StreetRules.SightOuting;

    /// <summary>#508 (AD-363): quem está em casa e seria chamado de volta antes de a saída valer a pena (<c>worthMin</c>): uma necessidade que a casa atende cruzaria a linha urgente
    /// (<see cref="HomeLife.UrgentHomeServes"/>) ou a hora do hábito / de antes do turno chamaria para casa (<see cref="HomePlan.CallsHome"/>), as mesmas regras que chamam quem está fora (AD-355), olhadas no
    /// fim da saída. Aí não sai: cuida em casa e sai depois. Antes o Seu Tomás ia ao largo com a bexiga a 42 e voltava dez minutos depois para o vaso, e de novo para o café.
    /// #961: também a antecipação do turno que se cumpre no meio da saída (olhada no último instante antes de ir para o posto, não só no fim), os hábitos de quem ainda está na cama, a hora de dormir e o frio que
    /// a porta não vê (<see cref="Wardrobe.ColdCallsBack"/>). Antes o Marcos ia ao largo ao se levantar e voltava em cinco minutos para o vaso de antes do turno da noite.</summary>
    public static bool CalledBackSoon(WorldState world, Npc npc, long nowMs)
    {
        if (RulesOf(world) is not { WorthMin: > 0 } rules || npc.ExtraNeeds is null || npc.Household is not { } hh || world.FindHousehold(hh) is not { IsHomeless: false } home
            || npc.CurrentLocation != home.Location) return false;
        long end = nowMs + rules.WorthMin * 60_000L;
        return HomeLife.UrgentHomeServes(world, npc, end) || HomePlan.CallsHome(world, npc, end, awake: true)
            || HomePlan.NextCommitment(world, npc, nowMs) is { } next && next.Leave > nowMs && next.Leave <= end && HomePlan.CallsHome(world, npc, next.Leave - 1, awake: true)
            || Rhythm.WantsBed(world, npc, end)
            || npc.Wardrobe is not null && Wardrobe.ColdCallsBack(world, npc, nowMs, end);
    }

    /// <summary>A célula é um lugar de ver gente: o largo da cidade da pessoa, um mercado ou (#398: no mundo sem visitas pela campainha, onde se entra na casa do outro) a casa de
    /// alguém de quem ela gosta (o lugar, não a casa dela).</summary>
    internal static bool IsGatheringPlace(WorldState world, Npc npc, CellCoord cell, MarketIndex marketIndex)
    {
        if (world.FindCity(npc.City) is { } city && city.Location == cell) return true;
        if (marketIndex.IsMarketAt(cell)) return true;
        return !LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.DoorbellVisits(world) && KnownHome(world, npc, cell);
    }

    /// <summary>#488 (AD-354): a partida acorda quem fica (<c>StreetRules.CompanyLeavingWakes</c>), de hora em hora: o achado e a medida são da vila de código; no passo fino o despertar é
    /// em minutos e o olhar de cada despertar já vê a partida, e a regra lá só mexia em noites e despensas de outras medidas, sem ganho na espera sozinha.</summary>
    internal static bool LeavingWakes(WorldState world) => world.StreetRules.CompanyLeavingWakes && !world.FineTime;

    /// <summary>#398: o instante em que quem espera sem ninguém ao alcance no lugar de ver gente desiste (o começo da espera mais <c>aloneGiveUpMin</c>), para o despertar da hora cheia
    /// (<see cref="LivingWorld.Simulation.Behavior.Needs.NpcWakeScheduler.ComputeNextWakeTick"/>): sem isto, na vila de código a conversa de 3 h começada sozinha só acabava no fim da ação. Nulo: não está
    /// esperando. Só lê (seguro no reagendamento em paralelo).</summary>
    internal static long? GiveUpDueMs(WorldState world, Npc npc)
    {
        if (world.Careers?.OutingsSeen is not { Count: > 0 } list || RulesOf(world) is not { } rules) return null;
        return Find(list, npc.Id.Value, npc.CurrentLocation) is { AloneSinceMs: > 0 } seen && seen.GaveUpMs < seen.AloneSinceMs
            ? seen.AloneSinceMs + rules.AloneGiveUpMin * 60_000L : null;
    }

    /// <summary>#297 (AD-327): a célula é o destino da saída de folga ou da ida atrás de companhia que a trouxe (o intento <c>Socialize</c> guarda "x,y" na saída): o passeio curto (#242) que para
    /// numa célula qualquer também é sair para ver gente, e quem chega lá e não vê ninguém não fica o bloco inteiro parado (Dona Lúcia, 155 min ao lado do largo na semente 277). Com o catálogo
    /// <c>Social</c> (o sandbox) e, #441 (AD-350), na vila de código (#398) por <c>StreetRules.SightAtOutingDestination</c>.</summary>
    private static bool WentOutTo(Npc npc, CellCoord here)
    {
        if (npc.CurrentIntent != LivingWorld.Domain.Behavior.ActionType.Socialize || npc.IntentTarget is not { } t) return false;
        int comma = t.IndexOf(',');
        return comma > 0 && int.TryParse(t.AsSpan(0, comma), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int x) && x == here.X
            && int.TryParse(t.AsSpan(comma + 1), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int y) && y == here.Y;
    }

    /// <summary>#398: a célula é a casa de alguém vivo de quem a pessoa gosta (afeto acima de zero), o mesmo conhecido que a ida atrás de companhia e a folga procuram.</summary>
    private static bool KnownHome(WorldState world, Npc npc, CellCoord cell)
    {
        if (!world.MayBeHomeAt(cell)) return false; // #353: a célula sem casa de ninguém dispensa a volta pelas relações
        var targets = world.RelationshipTargetsOf(npc.Id);
        if (targets.Count == 0) return false;
        var owned = world.RelationshipsFrom(npc.Id);
        for (int i = 0; i < targets.Count; i++)
            if (owned![i].Affection > 0 && world.FindNpc(targets[i]) is { IsAlive: true, Household: { } fh }
                && world.FindHousehold(fh) is { IsHomeless: false } friendHome && friendHome.Location == cell)
                return true;
        return false;
    }

    /// <summary>O olhar em volta de quem o motor decide, a cada despertar (escreve; a escolha só lê): num lugar de ver gente, longe de casa, conta desde quando não há ninguém ao alcance e, passado
    /// <c>aloneGiveUpMin</c>, desiste (lembra o lugar vazio àquela hora); vendo alguém, esquece que estava vazio. Fora dele, o "desde quando" de antes se apaga.</summary>
    /// <returns>#353: está no lugar de ver gente e viu alguém ao alcance (quem chegou junto pode sair ainda nesta hora: o passo de hora em hora olha de novo na seguinte). #441: no fim do passeio, não.</returns>
    internal static bool Look(WorldState world, Npc npc, long nowMs, MarketIndex marketIndex)
    {
        if (RulesOf(world) is not { } rules) return false;
        var here = npc.CurrentLocation;
        bool atPlace = WaitingAt(world, npc, here, marketIndex, out bool wentOut);
        var list = world.Careers?.OutingsSeen;
        bool changed = false;
        if (list is not null)
        {
            long forget = rules.EmptyMemoryHours * (long)WorldMillis.PerHour;
            // a lista vem ordenada por pessoa (Insert): só o trecho dela (#398: na vila de código todo despertar passa aqui; varrer a lista toda custava por NPC)
            int from = FirstOf(list, npc.Id.Value);
            int to = from;
            while (to < list.Count && list[to].Npc == npc.Id.Value) to++;
            for (int i = to - 1; i >= from; i--)
            {
                var seen = list[i];
                if (seen.AloneSinceMs > 0 && (!atPlace || seen.X != here.X || seen.Y != here.Y)) { seen.AloneSinceMs = 0; changed = true; } // saiu de lá: a espera acabou
                if (seen.AloneSinceMs == 0 && (seen.GaveUpMs == 0 || nowMs - seen.GaveUpMs >= forget)) { list.RemoveAt(i); changed = true; }
            }
        }

        bool someone = false, onShiftOnly = false;
        if (atPlace)
        {
            // #488: quem está de saída (a caminho de outro lugar) não é companhia para esperar: de hora em hora o colega que sai do posto segue nele na hora da ida, e no passo fino quem só passa
            if (LeavingWakes(world))
            {
                SocialInteractions.StayingCompany(world, npc, out bool offShift, out onShiftOnly);
                someone = offShift || onShiftOnly;
            }
            else someone = SocialInteractions.AnyoneInReach(world, npc);
            var seen = Find(world.Careers?.OutingsSeen, npc.Id.Value, here);
            if (someone)
            {
                if (seen is not null) { seen.AloneSinceMs = 0; seen.GaveUpMs = 0; changed = true; } // viu gente: o lugar não é vazio a essa hora
            }
            else if (seen is null)
            {
                Insert(world.CareersLedger(), new OutingSeen { Npc = npc.Id.Value, X = here.X, Y = here.Y, AloneSinceMs = nowMs });
                changed = true;
            }
            else if (seen.AloneSinceMs == 0) { seen.AloneSinceMs = nowMs; changed = true; }
            else if (nowMs - seen.AloneSinceMs >= rules.AloneGiveUpMin * 60_000L && seen.GaveUpMs < seen.AloneSinceMs) { seen.GaveUpMs = nowMs; changed = true; world.InventionTally.OutingsGaveUp++; } // desistiu
        }

        if (world.Careers?.OutingsSeen is { Count: 0 }) world.Careers.OutingsSeen = null;
        if (changed) world.CareersChanged();
        if (changed && world.Careers?.OutingsSeen is null) world.TrimCareers(); // #398: o livro só de lembranças (a vila de código) que esvaziou volta a nulo, como o snapshot o restaura
        // #441: o olhar de novo na hora seguinte (#353) é de quem espera gente no lugar de ver gente; quem achou companhia no fim do passeio fica com ela até o despertar seguinte.
        // #488: quem sai acorda quem fica (Left), então o olhar de hora em hora sobra só para a companhia que está no turno: ela some para dentro do posto ou sai na troca sem ser a partida de uma ida
        return someone && !wentOut && (!LeavingWakes(world) || onShiftOnly);
    }

    /// <summary>A pessoa está em <paramref name="here"/> esperando gente: acordada, fora do turno e de casa, num lugar de ver gente ou (#441) no fim do passeio que a trouxe
    /// (<paramref name="wentOut"/>; na vila de código por <c>StreetRules.SightAtOutingDestination</c>). Só lê.</summary>
    private static bool WaitingAt(WorldState world, Npc npc, CellCoord here, MarketIndex marketIndex, out bool wentOut)
    {
        wentOut = false;
        if (npc.CurrentAction is LivingWorld.Domain.Behavior.ActionType.Sleep or LivingWorld.Domain.Behavior.ActionType.Work || AtHomeIn(world, npc, here)) return false;
        return AtPlace(world, npc, here, marketIndex, out wentOut);
    }

    /// <summary>A segunda metade de <see cref="WaitingAt"/>: <paramref name="here"/> é lugar de ver gente para ela ou o fim do passeio que a trouxe. Só lê.</summary>
    internal static bool AtPlace(WorldState world, Npc npc, CellCoord here, MarketIndex marketIndex, out bool wentOut)
    {
        wentOut = false;
        if (IsGatheringPlace(world, npc, here, marketIndex)) return true;
        // #441: o fim do passeio (o destino da saída que não é lugar de ver gente) também conta, na vila de código por StreetRules.SightAtOutingDestination
        wentOut = (world.ObjectCatalog?.Social is not null || world.StreetRules.SightAtOutingDestination) && WentOutTo(npc, here);
        return wentOut;
    }

    /// <summary>A pessoa está em casa (a célula da casa dela, com casa): quem está em casa não espera gente. Só lê.</summary>
    internal static bool AtHome(WorldState world, Npc npc) => AtHomeIn(world, npc, npc.CurrentLocation);

    private static bool AtHomeIn(WorldState world, Npc npc, CellCoord here) =>
        npc.Household is { } hh && world.FindHousehold(hh) is { IsHomeless: false } home && home.Location == here;

    [ThreadStatic] private static List<Npc>? leftBehind;

    /// <summary>#488 (AD-354): <paramref name="leaver"/> sai de onde está para <paramref name="to"/>. Quem esperava gente ali (<see cref="WaitingAt"/>, parado) e o tinha como a única companhia ao
    /// alcance passa a esperar sozinho a partir de agora, e o despertar dele vem na hora da desistência (<see cref="GiveUpDueMs"/>), não no seguinte de antes: a partida acorda quem fica, um evento,
    /// sem olhar de hora em hora (o olhar de novo de #353, que no fim do passeio subia a catraca de despertares sem efeito, AD-350). Mesma regra para jogador e NPC. Escreve; chame na saída,
    /// antes de a pessoa mudar de célula. <paramref name="to"/> nulo: o destino da ida da decisão, pedido só se alguém esperava ali.</summary>
    internal static void Left(WorldState world, Npc leaver, CellCoord? to, long nowMs, MarketIndex marketIndex)
    {
        if (!LeavingWakes(world) || RulesOf(world) is not { } rules || to == leaver.CurrentLocation) return;
        var around = leftBehind ??= [];
        SocialInteractions.InReachOf(world, leaver, leaver.Interior is null ? leaver.CurrentLocation : LivingWorld.Simulation.Players.PlayerGround.PoseOf(world, leaver), around, marketIndex, maybeAlone: true);
        long due = nowMs + rules.AloneGiveUpMin * 60_000L;
        bool resolved = to is not null;
        for (int i = 0; i < around.Count; i++)
        {
            var stays = around[i];
            var here = stays.CurrentLocation;
            // InReachOf já deixou só quem espera gente ali (WaitingAt: acordado, fora do turno, parado, fora de casa, no lugar; #496: o lugar antes do alcance) e pode ficar sozinho
            // sem destino dado (a saída da decisão), ele se pede só agora: quase sempre ninguém espera ali, e o destino custa o caminho
            if (!resolved) { to = LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.TravelDestinationOf(world, leaver, marketIndex); resolved = true; }
            if (to is not { } dest || dest == leaver.CurrentLocation) break;
            if (Math.Max(Math.Abs(dest.X - here.X), Math.Abs(dest.Y - here.Y)) <= 3 // vai para perto: segue ao alcance
                || SocialInteractions.AnyoneStayingInReachBut(world, stays, leaver)) continue;
            var seen = Find(world.Careers?.OutingsSeen, stays.Id.Value, here);
            if (seen is null) Insert(world.CareersLedger(), new OutingSeen { Npc = stays.Id.Value, X = here.X, Y = here.Y, AloneSinceMs = nowMs });
            else if (seen.AloneSinceMs == 0) seen.AloneSinceMs = nowMs;
            else continue;
            world.CareersChanged();
            // o despertar marcado antes da desistência fica; sem despertar marcado, a pessoa está no lote desta hora e se reagenda pela desistência ao decidir
            if (world.FineTime)
            {
                if (world.PendingWakeMsOf(stays.Id.Value) is { } pendingMs && pendingMs > due)
                {
                    world.ReplaceNpcWakeAtMs(stays.Id.Value, due);
                    world.WakeCounters.ForgetCause(stays.Id.Value);
                }
            }
            else if (world.PendingWakeTickOf(stays.Id.Value) is { } pendingTick)
            {
                long tick = Math.Max(world.CurrentDate.TotalHours + 1, WorldMillis.ToHourCeiling(due));
                if (pendingTick > tick)
                {
                    world.ReplaceNpcWake(stays.Id.Value, tick);
                    world.WakeCounters.ForgetCause(stays.Id.Value);
                }
            }
        }
        around.Clear();
    }

    /// <summary>Quem está no lugar de ver gente e já desistiu dele nesta espera: volta para casa (só lê).</summary>
    internal static bool GaveUpHere(WorldState world, Npc npc)
    {
        if (RulesOf(world) is null) return false;
        return Find(world.Careers?.OutingsSeen, npc.Id.Value, npc.CurrentLocation) is { AloneSinceMs: > 0 } seen && seen.GaveUpMs >= seen.AloneSinceMs;
    }

    /// <summary>O peso da vontade de ir a <paramref name="cell"/> agora pelo que a pessoa lembra: <c>emptyFactor</c> se ela achou o lugar vazio a até <c>emptyHourSpan</c> horas desta hora do dia,
    /// dentro de <c>emptyMemoryHours</c>; 1 sem lembrança (ou sem o dado). Só lê.</summary>
    internal static double Belief(WorldState world, Npc npc, CellCoord cell, long nowMs)
    {
        if (RulesOf(world) is not { } rules || Find(world.Careers?.OutingsSeen, npc.Id.Value, cell) is not { GaveUpMs: > 0 } seen) return 1;
        if (nowMs - seen.GaveUpMs >= rules.EmptyMemoryHours * (long)WorldMillis.PerHour) return 1;
        // #495: o lugar que ela acabou de achar vazio (há menos de emptyHourSpan horas) ela não procura de novo: o sorteio da folga vale o bloco todo, e o peso baixo ainda caía no mesmo lugar a cada volta
        // para casa (o Seu Tomás ia ao largo vazio, esperava a desistência, voltava e ia de novo, das 6 h às 8 h)
        if (nowMs - seen.GaveUpMs < rules.EmptyHourSpan * (long)WorldMillis.PerHour) return 0;
        long day = world.Calendar.HoursPerDay;
        long a = nowMs / WorldMillis.PerHour % day, b = seen.GaveUpMs / WorldMillis.PerHour % day;
        long gap = Math.Abs(a - b);
        return Math.Min(gap, day - gap) <= rules.EmptyHourSpan ? rules.EmptyFactor : 1;
    }

    private static OutingSeen? Find(List<OutingSeen>? list, long npc, CellCoord cell)
    {
        if (list is null) return null;
        for (int i = FirstOf(list, npc); i < list.Count && list[i].Npc == npc; i++)
            if (list[i].X == cell.X && list[i].Y == cell.Y) return list[i];
        return null;
    }

    /// <summary>O primeiro índice da pessoa na lista ordenada por pessoa (ou onde ela entraria): busca binária.</summary>
    private static int FirstOf(List<OutingSeen> list, long npc)
    {
        int lo = 0, hi = list.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (list[mid].Npc < npc) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private static void Insert(CareerLedger ledger, OutingSeen seen)
    {
        var list = ledger.OutingsSeen ??= [];
        int at = 0;
        while (at < list.Count && (list[at].Npc < seen.Npc || list[at].Npc == seen.Npc && (list[at].X < seen.X || list[at].X == seen.X && list[at].Y < seen.Y))) at++;
        list.Insert(at, seen);
    }
}
