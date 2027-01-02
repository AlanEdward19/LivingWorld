using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

public static partial class SocialInteractions
{
    /// <summary>Quem está ao alcance de uma conversa de <paramref name="npc"/>: na mesma cidade, no mesmo andar e, dentro de um prédio, no mesmo prédio; a até 3 células.</summary>
    [ThreadStatic] private static List<Npc>? aroundBuffer;

    /// <remarks>#279 (15c): a lista é o buffer da thread, reaproveitado a cada chamada (o ranking do plano a pede a cada despertar de quem está à toa): quem chama a lê e não a guarda.</remarks>
    private static List<Npc> Around(WorldState world, Npc npc)
    {
        var at = PlayerGround.PoseOf(world, npc);
        var near = aroundBuffer ??= [];
        near.Clear();
        bool insideKnown = false;
        long? inside = null;
        var alive = world.AliveNpcIndex.Alive;
        for (int i = 0; i < alive.Count; i++)
            if (InReach(world, npc, at, alive[i], ref insideKnown, ref inside)) near.Add(alive[i]);

        near.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
        return near;
    }

    /// <summary>#378: há alguém ao alcance de uma conversa (a mesma janela de <see cref="Around"/>: mesmo andar, mesmo prédio ou os dois fora, a até 3 células). É o que a pessoa vê de onde está.</summary>
    /// <remarks>#398: na vila de código todo despertar num lugar de ver gente pergunta isto; para no primeiro ao alcance, sem montar nem ordenar a lista.</remarks>
    internal static bool AnyoneInReach(WorldState world, Npc npc) => Scan(world, npc, null, null);

    /// <summary>#488: a companhia de quem espera gente: <paramref name="offShift"/>, há alguém ao alcance que fica e não está no turno; <paramref name="onShiftOnly"/>,
    /// não há, mas há quem fica no turno (quem trabalha some para dentro do posto ou sai na troca do turno, sem ser a partida de uma ida).</summary>
    /// <remarks>#496 (custo): primeiro só quem está fora do turno e parado (a lista de cada célula e prédio, sem o turno inteiro da lavoura); sem ninguém, o primeiro no turno.</remarks>
    internal static void StayingCompany(WorldState world, Npc npc, out bool offShift, out bool onShiftOnly)
    {
        offShift = Scan(world, npc, null, null, Mode.OffShift);
        onShiftOnly = !offShift && Scan(world, npc, null, null, Mode.OnShift);
    }

    /// <summary>Quem a varredura conta: <see cref="Any"/>, todos; <see cref="Staying"/>, quem não está de saída; <see cref="OffShift"/>, quem fica e está fora do turno;
    /// <see cref="OnShift"/>, quem está no turno; <see cref="Waiting"/>, quem pode estar esperando gente (acordado, fora do turno, parado, fora de casa).
    /// <see cref="OffShift"/> e <see cref="Waiting"/> olham só quem está fora do turno e parado (<see cref="AliveNpcIndex.IsOffShift"/>) de cada célula e prédio.</summary>
    private enum Mode { Any, Staying, OffShift, OnShift, Waiting }

    /// <summary>#488: há alguém ao alcance que fica, além de <paramref name="except"/> (quem está saindo dali).</summary>
    internal static bool AnyoneStayingInReachBut(WorldState world, Npc npc, Npc except) => Scan(world, npc, except, null, Mode.Staying);

    /// <summary>#488: quem está ao alcance de <paramref name="npc"/> (a janela de <see cref="AnyoneInReach"/>), em <paramref name="into"/> (limpa antes), por id.</summary>
    /// <remarks><paramref name="at"/>: a célula de onde ela olha (quem acabou de pôr o pé na estrada ainda olha da célula de onde sai). Só quem pode estar esperando gente (acordado, fora do turno, parado, fora de casa).
    /// #496 (custo): com <paramref name="places"/>, só quem está num lugar de ver gente ou no fim do passeio (<see cref="SocialOuting.AtPlace"/>), perguntado antes do alcance (poucos estão).
    /// Com <paramref name="maybeAlone"/>, só quem pode ficar sozinho quando <paramref name="npc"/> sair: quem tem ao lado outra pessoa parada e fora do turno (a mesma célula da rua ou perto, no mesmo
    /// andar do prédio) segue acompanhado (<see cref="AnyoneStayingInReachBut"/> diria sim), e nem se pergunta se espera gente.</remarks>
    internal static void InReachOf(WorldState world, Npc npc, LivingWorld.Domain.Geography.CellCoord at, List<Npc> into, LivingWorld.Simulation.Economy.Market.MarketIndex? places = null,
        bool maybeAlone = false)
    {
        into.Clear();
        Scan(world, npc, null, into, Mode.Waiting, at, places, maybeAlone);
        if (into.Count > 1) into.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
    }

    /// <summary>A varredura do alcance: sem <paramref name="into"/>, para no primeiro (fora <paramref name="except"/>); com ela, junta todos.</summary>
    private static bool Scan(WorldState world, Npc npc, Npc? except, List<Npc>? into, Mode mode = Mode.Any, LivingWorld.Domain.Geography.CellCoord? from = null,
        LivingWorld.Simulation.Economy.Market.MarketIndex? places = null, bool maybeAlone = false)
    {
        var at = from ?? PlayerGround.PoseOf(world, npc);
        bool insideKnown = false;
        long? inside = null;
        var index = world.AliveNpcIndex;
        bool offShiftOnly = mode is Mode.OffShift or Mode.Waiting;
        bool placeKnown = false, placeMay = false;
        LivingWorld.Domain.Geography.CellCoord placeCell = default;
        bool Hit(Npc o, ref bool known, ref long? within, LivingWorld.Domain.Cities.Buildings.Building? placed = null)
        {
            if (o == except) return false;
            var action = o.CurrentAction;
            switch (mode)
            {
                case Mode.Staying when action == ActionType.Travel:
                case Mode.OffShift when action is ActionType.Travel or ActionType.Work:
                case Mode.OnShift when action != ActionType.Work:
                // quem fica esperando gente está acordado, fora do turno, parado e fora de casa (#496: a casa antes do alcance, a conta barata primeiro)
                case Mode.Waiting when action is ActionType.Sleep or ActionType.Work or ActionType.Travel:
                    return false;
            }
            if (mode == Mode.Waiting)
            {
                if (places is not null)
                {
                    // #496 (custo): o lugar de ver gente antes da casa e do alcance, e antes dele o que a célula já diz (sem casa de ninguém nem mercado ali, só o largo da cidade
                    // da pessoa ou o fim do passeio dela serve): a maioria de quem está por perto e fora de casa não espera gente
                    var here = o.CurrentLocation;
                    if (!placeKnown || here != placeCell)
                        (placeCell, placeKnown, placeMay) = (here, true, world.MayBeHomeAt(here) || places.IsMarketAt(here));
                    if (!placeMay && !(o.CurrentIntent == ActionType.Socialize && o.IntentTarget is not null) && !(world.FindCity(o.City) is { } city && city.Location == here)) return false;
                    if (SocialOuting.AtHome(world, o) || !SocialOuting.AtPlace(world, o, here, places, out _)) return false;
                }
                else if (SocialOuting.AtHome(world, o)) return false;
            }
            if (placed is null ? !InReach(world, npc, at, o, ref known, ref within) : !InReachInside(world, npc, o, placed, ref known, ref within)) return false;
            if (into is null) return true;
            into.Add(o);
            return false;
        }
        if (world.FineTime)
        {
            var alive = index.Alive;
            for (int i = 0; i < alive.Count; i++)
                if (Hit(alive[i], ref insideKnown, ref inside)) return true;
            return into is { Count: > 0 };
        }
        // #353 (custo): de hora em hora, quem está fora de prédio está na própria célula (InReach): só as células a até 3 da pose; quem está dentro de um, a pose sai
        // da planta, pela lista dos que estão dentro. A resposta é a da varredura de todos os vivos (a pergunta é "há alguém", sem ordem).
        // #496 (custo): as células com gente vêm dos blocos de 8×8 que a janela toca (até 4), não de 49 perguntas por célula
        var groups = index.InteriorGroups(); // antes das células: liga o acompanhamento de quem entra e sai de prédio (as listas de fora de cada célula)
        // #525 (custo): o que a célula já decide vem antes de olhar a multidão dela (o turno inteiro da lavoura numa célula, varrido por cada um que parte ou chega, crescia com o
        // quadrado da população). Quem está na rua está no térreo: de um andar de cima ninguém ali está ao alcance; e com um dos dois em cômodo ou no posto, InReach exige o mesmo prédio
        bool sameBuilding = npc.Interior is not null || npc.CurrentAction == ActionType.Work || mode == Mode.OnShift;
        bool street = PlayerGround.FloorOf(npc) == 0;
        LivingWorld.Domain.Geography.CellCoord? square = mode == Mode.Waiting && places is not null ? LivingWorld.Simulation.Extraordinary.Study.StudySquare.Of(world, npc) : null;
        for (int by = AliveNpcIndex.BlockOf(at.Y - 3), byEnd = AliveNpcIndex.BlockOf(at.Y + 3); street && by <= byEnd; by++)
            for (int bx = AliveNpcIndex.BlockOf(at.X - 3), bxEnd = AliveNpcIndex.BlockOf(at.X + 3); bx <= bxEnd; bx++)
            {
                var cells = index.OccupiedInBlock(bx, by);
                for (int c = 0; c < cells.Count; c++)
                {
                    var occupied = cells[c];
                    var cell = occupied.Cell;
                    if (Math.Abs(cell.X - at.X) > 3 || Math.Abs(cell.Y - at.Y) > 3) continue;
                    // #496: só quem está fora de prédio (quem está dentro vem pelo grupo); quem fica fora do turno tem a lista dele (o turno da lavoura inteiro não)
                    var bucket = offShiftOnly ? occupied.OutsideOffShift : occupied.Outside;
                    if (bucket.Count == 0) continue;
                    if (maybeAlone && TwoStaying(bucket, npc)) continue;
                    if (sameBuilding)
                    {
                        if (!insideKnown) (inside, insideKnown) = (PlayerGround.InsideBuilding(world, npc), true);
                        if (PlayerGround.BuildingIdAt(world, cell) != inside) continue;
                    }
                    // #525 (custo): sem casa nem mercado na célula e fora do largo da cidade de quem parte (a de quem está ao alcance é a mesma), só o fim de um passeio serve
                    bool outingOnly = places is not null && mode == Mode.Waiting && cell != square && !world.MayBeHomeAt(cell) && !places.IsMarketAt(cell);
                    for (int i = 0; i < bucket.Count; i++)
                    {
                        var o = bucket[i];
                        if (outingOnly && (o.IntentTarget is null || o.CurrentIntent != ActionType.Socialize)) continue;
                        if (Hit(o, ref insideKnown, ref inside)) return true;
                    }
                }
            }
        var bounds = index.InteriorBounds();
        long stamp = world.BuildingsStamp;
        bool Group(int g, ref bool known, ref long? within)
        {
            // #496 (custo): o prédio em que todos estão longe (pela extensão guardada das poses de quem está dentro, com a origem desta marca) nem se olha um a um
            ref var extent = ref bounds[g];
            if (extent.Stamp == stamp && extent.AllFartherThan(at, 3)) return false;
            var group = groups[g];
            var people = group.People;
            if (people.Count == 0) return false;
            if (group.OriginStamp != stamp || group.Origin is null) group.Refresh(world, stamp);
            if (group.Origin is { } origin)
            {
                // a pose de quem está dentro (PlayerGround.PoseOf): a origem do prédio mais a célula local; longe disso, InReach diria não
                if (extent.Stamp != stamp)
                {
                    extent = group.BoundsAt(origin, stamp);
                    if (extent.AllFartherThan(at, 3)) return false;
                }
                if (offShiftOnly) people = group.OffShift; // #496: quem fica fora do turno, entre os de dentro
                for (int i = 0; i < people.Count; i++)
                {
                    var local = people[i].Interior!.LocalCell;
                    if (Math.Max(Math.Abs(origin.X + local.X - at.X), Math.Abs(origin.Y + local.Y - at.Y)) <= 3
                        && !(maybeAlone && HasCompanyInside(people, people[i], npc))
                        && Hit(people[i], ref known, ref within, group.Structure)) return true;
                }
            }
            else
            {
                if (offShiftOnly) people = group.OffShift;
                for (int i = 0; i < people.Count; i++)
                    if (Hit(people[i], ref known, ref within)) return true;
            }
            return false;
        }
        // #496 (custo): quem pergunta de dentro de um cômodo só alcança quem está no mesmo prédio (InReach); de fora, já sabido o prédio em que está, só quem está nele
        // (quem tem Interior está, para InReach, no prédio dele ou na rua)
        long? only = npc.Interior is { } mine ? mine.Building.Value : insideKnown ? inside : null;
        if (only is { } building)
        {
            int slot = index.InteriorSlotOf(building);
            return slot >= 0 && Group(slot, ref insideKnown, ref inside) || into is { Count: > 0 };
        }
        // #496 (custo): os prédios com origem conhecida vêm pela região de quem pergunta (o grupo está em toda região que as poses possíveis de quem está dentro, alargadas em 3,
        // tocam); os sem origem, todos
        index.PlaceGroups(world);
        var unplaced = index.UnplacedGroups();
        for (int u = 0; u < unplaced.Count; u++)
            if (Group(unplaced[u].Slot, ref insideKnown, ref inside)) return true;
        var near = index.GroupsNear(at);
        for (int p = 0; p < near.Count; p++)
            if (Group(near[p].Slot, ref insideKnown, ref inside)) return true;
        return into is { Count: > 0 };
    }

    /// <summary>#496 (custo): há duas pessoas da cidade de <paramref name="leaver"/>, além dela, paradas e fora do turno na mesma célula da rua (<paramref name="offShift"/>): cada uma é a companhia
    /// da outra, e a partida não deixa ninguém dali sozinho. Olha até achar a segunda.</summary>
    private static bool TwoStaying(List<Npc> offShift, Npc leaver)
    {
        int found = 0;
        for (int i = 0; i < offShift.Count; i++)
            if (offShift[i] != leaver && offShift[i].City == leaver.City && ++found == 2) return true;
        return false;
    }

    /// <summary>#496 (custo): <paramref name="who"/> tem outra pessoa parada e fora do turno, além de <paramref name="leaver"/>, a até 3 células no mesmo andar do prédio
    /// (<paramref name="offShift"/>: os de dentro dele).</summary>
    private static bool HasCompanyInside(List<Npc> offShift, Npc who, Npc leaver)
    {
        var mine = who.Interior!;
        for (int i = 0; i < offShift.Count; i++)
        {
            var other = offShift[i];
            if (other == who || other == leaver || other.City != who.City) continue;
            var theirs = other.Interior!;
            if (theirs.Floor == mine.Floor && Math.Max(Math.Abs(theirs.LocalCell.X - mine.LocalCell.X), Math.Abs(theirs.LocalCell.Y - mine.LocalCell.Y)) <= 3) return true;
        }
        return false;
    }

    /// <summary>#496 (custo): <see cref="InReach"/> de quem está dentro de <paramref name="building"/> (com posição: a pose é a origem mais a célula local, já a até 3 de quem
    /// pergunta), sem reler o prédio: a mesma resposta.</summary>
    private static bool InReachInside(WorldState world, Npc npc, Npc o, LivingWorld.Domain.Cities.Buildings.Building building, ref bool insideKnown, ref long? inside)
    {
        if (o.Id == npc.Id || o.City != npc.City || AwayOnCall(world, o)) return false;
        if (!PlayerGround.SameLevel(npc, o)) return false;
        var theirs = o.Interior!;
        if (npc.Interior is { } mine) return theirs.Building == mine.Building;
        // um com Interior e o outro sem: "dentro" é o prédio de cada um (PlayerGround.InsideBuilding)
        if (!insideKnown) (inside, insideKnown) = (PlayerGround.InsideBuilding(world, npc), true);
        long? theirsInside = theirs.Floor.Value > 0 || LivingWorld.Simulation.Cities.BuildingLayoutCache.Of(building).CoversGround(theirs.LocalCell) ? theirs.Building.Value : null;
        return theirsInside == inside;
    }

    /// <summary>#491: quem trabalha e está fora do mapa num chamado de fora (o corpo segue na célula do posto) não é companhia de ninguém. Só quem está na ação de trabalho paga a consulta.</summary>
    private static bool AwayOnCall(WorldState world, Npc o) => o.CurrentAction == ActionType.Work && world.Careers is not null && LivingWorld.Simulation.Careers.OutsideCall.Out(world, o);

    internal static bool InReach(WorldState world, Npc npc, LivingWorld.Domain.Geography.CellCoord at, Npc o, ref bool insideKnown, ref long? inside)
    {
        if (o.Id == npc.Id || o.City != npc.City || AwayOnCall(world, o)) return false;
        // #353: quem está fora de prédio e não anda no passo fino está na própria célula (a pose de PlayerGround.PoseOf): a distância decide antes
        // do resto, a mesma resposta sem as contas de andar e de pose de quem está longe
        if (o.Interior is null && !(world.FineTime && o.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Travel)
            && Math.Max(Math.Abs(o.CurrentLocation.X - at.X), Math.Abs(o.CurrentLocation.Y - at.Y)) > 3) return false;
        if (!PlayerGround.SameLevel(npc, o)) return false;
        if (npc.Interior is { } mine && o.Interior is { } theirs && theirs.Building != mine.Building) return false;
        var there = PlayerGround.PoseOf(world, o);
        if (Math.Max(Math.Abs(there.X - at.X), Math.Abs(there.Y - at.Y)) > 3) return false;
        // #259/#336: um anda pela casa por célula (sem Interior no térreo: o corpo do jogador, quem acabou de chegar, quem come ou lava a louça no térreo) e o outro está num cômodo (com
        // Interior): "dentro" é o prédio de cada um (a regra do InSight), para jogador e NPC. Antes, entre dois NPCs valia o campo Interior e o casal na mesma sala não se falava
        // #431: e os dois sem Interior quando um deles está no posto (quem trabalha no balcão da loja está no prédio pela célula, sem cômodo): o ofício na loja ao lado do largo não é companhia
        // de quem espera na rua
        // #468: no passo fino, sempre: quem está em casa, no térreo, a até 3 células do largo não é companhia através da parede (as casas do bairro antigo ficavam longe dele)
        if ((o.Interior is null) != (npc.Interior is null) || o.Interior is null && (world.FineTime || o.CurrentAction == ActionType.Work || npc.CurrentAction == ActionType.Work))
        {
            if (!insideKnown) (inside, insideKnown) = (PlayerGround.InsideBuilding(world, npc), true);
            if (PlayerGround.InsideBuilding(world, o) != inside) return false;
        }
        return HandReach.Level(world, npc, o); // #1368
    }

    /// <summary>#259: quem ninguém conduz procura companhia: com a necessidade do catálogo (<see cref="SocialRules.InitiateNeed"/>) abaixo do limite, à toa, escolhe entre as
    /// pessoas ao alcance e as interações com <see cref="SocialInteractionDef.Initiative"/> a de maior utilidade (peso × afeto que sente × falta de companhia + um
    /// desempate do RNG do mundo) e a pede pelo mesmo <see cref="Start"/> do jogador. Pausa entre uma e outra no par (<see cref="SocialRules.CooldownMin"/>).
    /// Verdadeiro se começou uma (aceita ou recusada).</summary>
    public static bool TryInitiate(WorldState world, TickContext ctx, Npc npc, bool freeWillBody = false)
    {
        if (CatalogOf(world) is not { } catalog || npc.ControllerId is not null && !freeWillBody || !npc.IsAlive) return false; // #279: o corpo do jogador com livre-arbítrio ligado também puxa conversa (o plano do dia o chama)
        long now = world.CurrentDate.TotalMilliseconds;
        SettleDue(world, ctx, npc);
        if (Busy(world, npc, now, starts: true) || npc.CurrentAction == ActionType.Sleep || !Adult(world, catalog, npc)) return false;
        if (SocialGifts.TryInitiate(world, ctx, npc, catalog, now)) return true; // #305: um doente e um dom ao alcance vêm antes da conversa
        if (Pick(world, ctx, npc, catalog, now) is not { } pick || !Start(world, ctx, npc, pick.With, pick.Def.Id).IsSuccess) return false;
        if (pick.Def.Initiative!.OncePerDay)
        {
            world.CareersLedger().MarkHabitDone(npc.Id.Value, pick.Def.InvitedKey, now / DayMs(world), now);
            world.CareersChanged();
        }

        return true;
    }

    /// <summary>#279 (P1-e): com quem e o quê a pessoa puxaria conversa agora (a de maior utilidade ao alcance), sem começar. O mesmo cálculo de <see cref="TryInitiate"/>: o ranking do passatempo e a iniciativa social não divergem.</summary>
    internal static (SocialInteractionDef Def, Npc With)? Pick(WorldState world, TickContext ctx, Npc npc, SocialCatalog catalog, long now)
    {
        var rules = catalog.Rules;
        bool lonely = (HomeLife.Value(world, npc, rules.InitiateNeed, now) ?? 100) < rules.InitiateBelow;
        if (!lonely && !MoodMechanic.HasSocialWish(world, npc, now)) return null; // #279 (15c): todos agem pelo que querem (um desejo aberto de abraçar, elogiar, conversar), não só por solidão: o ranking do plano e a iniciativa leem o mesmo
        // #583: a vontade é da pessoa, não do par: só as interações de que ela tem falta (ou desejo) agora entram na conta de cada candidato
        int many = catalog.Interactions.Count, wanted = 0;
        double? faith = null;
        Span<(int At, double Level, bool Wish)> wants = many <= 64 ? stackalloc (int, double, bool)[many] : new (int, double, bool)[many];
        for (int k = 0; k < many; k++)
        {
            if (catalog.Interactions[k] is not { Initiative: { } init } def) continue;
            double below = init.Below ?? rules.InitiateBelow, level = HomeLife.Value(world, npc, init.Need ?? rules.InitiateNeed, now) ?? below;
            bool wish = MoodMechanic.WishesInteraction(world, npc, def.Id, null, now);
            if (level >= below && !wish) continue;
            if (init.FaithMin > 0 && (faith ??= FaithMechanic.LevelOf(world, npc, now) ?? 0) < init.FaithMin // #305: só quem crê chama para rezar
                || init.OncePerDay && world.Careers?.HabitDoneOf(npc.Id.Value, def.InvitedKey)?.Day == now / DayMs(world)) continue;
            wants[wanted++] = (k, level, wish);
        }

        if (wanted == 0) return null;
        var candidates = Around(world, npc);
        if (candidates.Count == 0) return null;

        var rng = ctx.OneShot($"social-pick-{npc.Id.Value}-{now}");
        Dictionary<string, double>? biases = null; // #262: o peso do humor por categoria, uma conta por categoria e não por par
        Dictionary<LivingWorld.Domain.Geography.CellCoord, PlayerGround.Spot?>? ground = null; // #583: o chão em volta é o mesmo para todos os candidatos
        SocialInteractionDef? best = null;
        Npc? bestWith = null;
        double bestScore = 0;
        foreach (var other in candidates)
        {
            var mine = Rel(world, npc, other);
            if (mine?.LastSocial is not null && now - mine.LastSocialMs < rules.CooldownMin * 60_000L) continue;
            double affection = mine?.Affection ?? 0;
            bool? free = null; // #583: a visão e a ocupação são do par: uma conta por candidato, e só se alguma interação chega a precisar dela
            for (int k = 0; k < wanted; k++)
            {
                var (at, level, wish) = wants[k];
                var def = catalog.Interactions[at];
                if (def.Initiative is not { } init || (other.ControllerId is not null && !init.ToPlayer) || affection < init.AffectionMin) continue;
                if (init.FaithMin > 0 && BodyCare.Waits(world, other)) continue; // #1187: rezar é escolha do personagem próprio; ele começa pelo menu
                double below = init.Below ?? rules.InitiateBelow;
                bool wished = wish && MoodMechanic.WishesInteraction(world, npc, def.Id, other.Id.Value, now);
                if (level >= below && !wished) continue;
                if (!(free ??= PairRefusal(world, catalog, npc, other, now, ground ??= []) is null)) break;
                if (DefRefusal(world, catalog, def, npc, other, now) is not null) continue;
                double score = init.Weight * (1 + affection / 100.0) * (1 + Math.Max(0, below - level) / Math.Max(1, below)) * Bias(world, npc, def.Category, now, ref biases) * (wished ? 3 : 1) + rng.NextDouble() * 0.25; // #262: o humor muda o que ele puxa
                if (score > bestScore) (bestScore, best, bestWith) = (score, def, other);
            }
        }

        return best is not null && bestWith is not null ? (best, bestWith) : null;
    }

    private static long DayMs(WorldState world) => world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;

    private const string BedtimeKey = "bedtime:", BedtimeWaitKey = "bedtime-wait:";

    /// <summary>#475: o fim da espera de quem propôs o carinho e espera o outro (<see cref="SocialBedtime.WaitMin"/>): a hora de olhar de novo e deitar sozinho. Sem ela, com o sono já abaixo da linha o
    /// despertar ia para uma hora depois (como a desistência no largo, #410): a Marina (semente 5, dia 3) esperou de pé das 21:15 às 22:45 com o sono a 28, e o pior sono às 6 h caiu de 94 a 88. <c>long.MaxValue</c>: nada.</summary>
    public static long BedtimeWaitEndMs(WorldState world, Npc npc, long nowMs)
    {
        if (CatalogOf(world) is not { } catalog || npc.CurrentAction == ActionType.Sleep || world.Careers is not { } ledger) return long.MaxValue;
        long dayMs = world.Calendar.HoursPerDay * (long)WorldMillis.PerHour, night = (nowMs - dayMs / 2) / dayMs, next = long.MaxValue;
        foreach (var def in catalog.Interactions)
            if (def.Initiative is { Bedtime: { WaitMin: > 0 } bed } && ledger.HabitDoneOf(npc.Id.Value, BedtimeWaitKey + def.Id) is { } wait && wait.Day == night
                && ledger.HabitDoneOf(npc.Id.Value, BedtimeKey + def.Id)?.Day != night && wait.AtMs + (long)(bed.WaitMin * 60_000L) is var end && end > nowMs)
                next = Math.Min(next, end);
        return next;
    }

    /// <summary>#369: quem vai para a cama em casa (ainda acordado) propõe a interação de <see cref="SocialInitiative.Bedtime"/> (o carinho na cama) a quem dorme com ele, acordado no
    /// mesmo prédio: a vontade é decidida uma vez por noite (base e termos do dado, do ponto de vista de quem propõe, sorteada pelo RNG do mundo com a chave da noite) e o outro aceita ou
    /// recusa pelo mesmo <see cref="Start"/> do jogador (consentimento, humor, sono dele, a briga). Com o outro ocupado em casa (banho, vaso, pijama, louça) a pessoa espera de pé até
    /// <see cref="SocialBedtime.WaitMin"/> e então deita sozinha; dormindo ou fora de casa, a noite fica sem proposta. A mesma regra para quem ninguém conduz e para o corpo do
    /// jogador no livre-arbítrio; o corpo conduzido só é chamado se o dado permite (<see cref="SocialInitiative.ToPlayer"/>). Verdadeiro se começou a interação ou se espera o outro.</summary>
    public static bool TryBedtime(WorldState world, TickContext ctx, Npc npc)
    {
        if (CatalogOf(world) is not { } catalog || !npc.IsAlive || npc.CurrentAction == ActionType.Sleep || PlayerGround.InsideBuilding(world, npc) is not { } home) return false;
        long now = world.CurrentDate.TotalMilliseconds;
        long dayMs = world.Calendar.HoursPerDay * (long)WorldMillis.PerHour, night = (now - dayMs / 2) / dayMs; // a noite vai do meio-dia ao meio-dia: deitar depois da meia-noite é a mesma noite
        if (world.Careers?.RhythmOf(npc.Id.Value) is { SleptMs: > 0 } slept && slept.SleptMs <= now && Rhythm.WakeTargetMs(world, npc, slept.SleptMs) == Rhythm.WakeTargetMs(world, npc, now))
            return false; // já deitou esta noite: quem volta à cama de madrugada (o vaso, o barulho) não acorda o outro para o carinho
        foreach (var def in catalog.Interactions)
        {
            if (def.Initiative is not { Bedtime: { } bed } init || (HomeLife.Value(world, npc, init.Need ?? catalog.Rules.InitiateNeed, now) ?? 0) >= bed.Below) continue; // só quem deita cansado
            string key = BedtimeKey + def.Id;
            if (world.Careers?.HabitDoneOf(npc.Id.Value, key) is { } done && done.Day == night) continue;
            var targets = world.RelationshipTargetsOf(npc.Id);
            Npc? with = null;
            double best = double.MinValue;
            for (int i = 0; i < targets.Count; i++) // quem dorme com ele: o estado da relação (cônjuge) e o afeto do dado, acordado no mesmo prédio
            {
                if (world.FindNpc(targets[i]) is not { IsAlive: true } other || (other.ControllerId is not null && !init.ToPlayer) || other.CurrentAction is ActionType.Sleep or ActionType.Travel
                    || PlayerGround.InsideBuilding(world, other) != home) continue;
                double affection = Rel(world, npc, other)?.Affection ?? 0;
                if (affection < init.AffectionMin || affection <= best || def.Requires.States is { Count: > 0 } states && (StateOf(world, catalog, other, npc) is not { } state || !states.Contains(state.Id))) continue;
                (with, best) = (other, affection);
            }

            if (with is null) continue;
            if (Rel(world, npc, with) is { LastSocial: { } last } pair && last == def.Id && (pair.LastSocialMs - dayMs / 2) / dayMs == night) // já houve esta noite (pedida pelo outro ou pelo jogador): não se repete
            {
                world.CareersLedger().MarkHabitDone(npc.Id.Value, key, night, now);
                world.CareersChanged();
                continue;
            }

            var (chance, _) = Evaluate(world, catalog, bed.Will, def, npc, with, now);
            bool wants = chance >= 100 || chance > 0 && ctx.OneShot($"bedtime-{npc.Id.Value}-{def.Id}-{night}").NextDouble() * 100.0 < chance;
            if (wants && Unavailable(world, catalog, def, npc, with, now) is not null)
            {
                var ledger = world.CareersLedger();
                if (world.Careers?.HabitDoneOf(npc.Id.Value, BedtimeWaitKey + def.Id) is not { } wait || wait.Day != night) { ledger.MarkHabitDone(npc.Id.Value, BedtimeWaitKey + def.Id, night, now); world.CareersChanged(); return true; }
                if (now - wait.AtMs < bed.WaitMin * 60_000L) return true; // espera o outro sair do banho ou trocar de roupa
            }

            world.CareersLedger().MarkHabitDone(npc.Id.Value, key, night, now);
            world.CareersChanged();
            if (wants && Unavailable(world, catalog, def, npc, with, now) is null && Start(world, ctx, npc, with, def.Id, BedtimeMs(world, bed, npc, with, now)) is { IsSuccess: true, Value.Accepted: true }) return true; // recusado, deita sozinho agora
        }

        return false;
    }

    /// <summary>#393: quanto dura o carinho da hora de deitar: <see cref="SocialBedtime.DurationMin"/>, ou a folga até o compromisso da manhã (a menor dos dois) se for menor, nunca menos que
    /// <see cref="SocialBedtime.ShortMin"/>; 0 (o tempo do uso) sem duração no dado.</summary>
    private static long BedtimeMs(WorldState world, SocialBedtime bed, Npc a, Npc b, long now)
    {
        if (bed.DurationMin <= 0) return 0;
        double slackMin = Math.Min(Rhythm.SlackHours(world, a, now) ?? double.MaxValue, Rhythm.SlackHours(world, b, now) ?? double.MaxValue) * 60;
        return (long)(Math.Clamp(slackMin, bed.ShortMin, bed.DurationMin) * 60_000);
    }

    private static double Bias(WorldState world, Npc npc, string category, long now, ref Dictionary<string, double>? cache)
    {
        if (MoodMechanic.CatalogOf(world) is null) return 1;
        cache ??= [];
        if (!cache.TryGetValue(category, out var bias)) cache[category] = bias = MoodMechanic.SocialBias(world, npc, category, now);
        return bias;
    }

    /// <summary>A pausa até a próxima sondagem de iniciativa (ms), para o despertar de quem ninguém conduz; <see cref="long.MaxValue"/> sem catálogo social.</summary>
    public static long NextCheckMs(WorldState world, Npc npc, long nowMs) =>
        CatalogOf(world) is { } catalog && npc.ControllerId is null ? nowMs + catalog.Rules.CheckEveryMin * 60_000L : long.MaxValue;

    /// <summary>O que aconteceu por último a <paramref name="npc"/> que ele deva ver: a interação mais recente de um par com ele dentro de <paramref name="withinMs"/>, em texto
    /// do catálogo e o instante, para o aviso curto do jogador (a que ele mesmo pediu inclusive: o efeito só chega ao fim).</summary>
    public static SocialEvent? LastFor(WorldState world, Npc npc, long withinMs)
    {
        if (CatalogOf(world) is not { } catalog) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        SocialEvent? best = null;
        var targets = world.RelationshipTargetsOf(npc.Id);
        for (int i = 0; i < targets.Count; i++)
        {
            if (world.Relationships.TryGetValue(new LivingWorld.Domain.Population.Family.RelationshipKey(npc.Id, targets[i]), out var mine) is false || mine.LastSocial is null
                || now - mine.LastSocialMs > withinMs || world.FindNpc(targets[i]) is not { IsAlive: true } other) continue;
            if (best is { } b && b.AtMs >= mine.LastSocialMs) continue;
            if (catalog.Find(mine.LastSocial) is not { } def || LastText(world, catalog, npc, other, mine) is not { } text) continue;
            best = new SocialEvent(text, mine.LastSocialMs, other.Id.Value, Delta(def, mine.LastSocialAccepted), mine.LastSocialAccepted);
        }

        return best;
    }
}

/// <summary>#259: a última interação social de um corpo, para o aviso do jogador: o texto do catálogo, quando (ms de mundo), com quem, o ganho de afeto e se foi aceita.</summary>
public sealed record SocialEvent(string Text, long AtMs, long With, int Delta, bool Accepted);
