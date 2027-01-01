using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>Uma interação social como o cliente a lê para quem está perto: id, nome, categoria, se vale agora e, se não, o motivo.</summary>
public sealed record SocialOption(string Id, string Name, string Category, string CategoryName, bool Available, string? Reason, int Seconds,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool CanCall = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? FreeAtText = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Odd = null); // #1462

/// <summary>A relação vista de quem pergunta: o que a outra pessoa sente (afeto e confiança, 0–100), o que quem pergunta sente, o estado do par, o humor dela
/// e a última coisa que aconteceu entre os dois (texto do catálogo, com o instante em ms de mundo).</summary>
public sealed record RelationView(
    string State, string StateLabel, int Affection, int Trust, int MineAffection, int MineTrust, string Mood, int MoodScore, string? Last, long? LastMs);

/// <summary>#259: o que a interação social fez ao ser pedida: <c>Accepted</c> falso é a recusa (com <c>Reason</c>); <c>Note</c> é a frase do catálogo.</summary>
public sealed record SocialStart(bool Accepted, string Note, string? Reason);

/// <summary>O que a pessoa vive agora, para o corpo e para quem a vê: o id e o nome da interação, a fase, o gesto, o outro e o papel (quem começou).</summary>
public sealed record SocialView(string Id, string Name, string Phase, string? Pose, long With, bool Initiator, string? PartnerPose = null);

/// <summary>#259 (S3 do sandbox): interações sociais entre duas pessoas, tudo pelo catálogo (<see cref="SocialCatalog"/>): o código só tem os mecanismos —
/// requisito, decisão de aceitar por termos pesados com o RNG semeado do mundo, os dois corpos ocupados (quem começou anda até ficar ao lado) e os efeitos nos
/// laços, nas necessidades e no humor, ao fim (interrompida, na fração vivida). Jogador→pessoa e pessoa→pessoa passam pelo mesmo <see cref="Start"/>. O
/// gesto e a virada de um para o outro são do cliente, que lê o <c>busy</c> da pose e o <c>social</c> do ocupante. Atividades conjuntas usam os usos de objeto
/// do catálogo com dois corpos (<see cref="SocialJoint"/>). Tudo em ms de mundo, sem estado por tick: eventos agendados (<see cref="BodyTaskSystem"/>).</summary>
public static partial class SocialInteractions
{
    /// <summary>O <c>Action</c> do <see cref="BodyTask"/> de uma interação social.</summary>
    public const string Action = "social";

    private const long SecondMs = 1000;
    private const long GiveUpMs = 20 * SecondMs;

    public static SocialCatalog? CatalogOf(WorldState world) => world.ObjectCatalog?.Social;

    public static bool Active(Npc npc) => npc.BodyTask is { Action: Action };

    // ---------------- leitura: relação, humor, estado ----------------

    /// <summary>A relação de <paramref name="from"/> por <paramref name="to"/>, se já existe.</summary>
    private static Relationship? Rel(WorldState world, Npc from, Npc to)
    {
        if (world.Relationships.TryGetValue(new RelationshipKey(from.Id, to.Id), out var r)) return r;
        return SpouseBaseline(world, from, to) is { } baseline ? Relationship.FromAxes(baseline.Trust, baseline.Affection, 0, 0, 0) : null; // leitura: nada é criado
    }

    /// <summary>O que um casal sente desde o começo (do catálogo) enquanto nenhum laço foi registrado entre eles; nulo para quem não é casal ou sem esse dado.</summary>
    private static (double Affection, double Trust)? SpouseBaseline(WorldState world, Npc from, Npc to) =>
        from.Spouse == to.Id && CatalogOf(world)?.Rules is { } rules && (rules.SpouseAffection > 0 || rules.SpouseTrust > 0) ? (rules.SpouseAffection, rules.SpouseTrust) : null;

    /// <summary>Ao começar o mundo: o casal ganha o laço que o catálogo diz que sentem (gravado, para não esfriar até zero sem convívio registrado). Sem catálogo social, nada.</summary>
    public static void SeedBond(WorldState world, Npc npc)
    {
        if (npc.Spouse is not { } id || world.FindNpc(id) is not { } spouse || npc.Id.Value > id.Value || SpouseBaseline(world, npc, spouse) is null) return;
        long hours = world.CurrentDate.TotalHours;
        Ensure(world, npc, spouse, hours);
        Ensure(world, spouse, npc, hours);
    }

    /// <summary>O laço de <paramref name="from"/> por <paramref name="to"/> para escrever: o que existe, ou um novo (de um casal, com o que o catálogo diz que sentem desde o começo).</summary>
    private static Relationship Ensure(WorldState world, Npc from, Npc to, long hours)
    {
        bool had = world.Relationships.ContainsKey(new RelationshipKey(from.Id, to.Id));
        var rel = world.GetOrCreateRelationship(new RelationshipKey(from.Id, to.Id), hours);
        if (!had && SpouseBaseline(world, from, to) is { } b)
        {
            rel.Shift(RelationshipAxis.Affection, b.Affection);
            rel.Shift(RelationshipAxis.Trust, b.Trust);
        }

        return rel;
    }

    /// <summary>A nota de humor (0–100) pelo catálogo: emoção líquida e as necessidades que pesam; a primeira faixa que a nota não passa dá o rótulo.</summary>
    public static (int Score, string Label) Mood(WorldState world, SocialCatalog catalog, Npc npc, long nowMs)
    {
        var mood = catalog.Mood;
        double valence = PsycheMechanic.AffectOf(world, npc, nowMs / WorldMillis.PerHour).Valence;
        double score = 50 + mood.ValenceWeight * valence;
        foreach (var term in mood.Needs)
            score += term.Weight * ((HomeLife.Value(world, npc, term.Need, nowMs) ?? 50) - 50) / 50.0;
        var emotion = MoodMechanic.EmotionOf(world, npc, nowMs);
        if (MoodMechanic.CatalogOf(world) is not null)
        {
            score += MoodMechanic.ScoreShift(world, npc, nowMs); // #262: os momentos pesam na nota (e na aceitação); #267: por curva suave e teto por emoção
            score = MoodMechanic.Band(emotion, score); // #267: a nota acompanha a emoção dominante
        }

        score = Math.Clamp(score, 0, 100);
        var picked = mood.Labels[^1];
        foreach (var l in mood.Labels)
            if (score < l.Below) { picked = l; break; }
        string label = picked.LabelFor(npc.Sex); // #534: "Tranquila", "Chateada" para a mulher, pelo dado
        return ((int)Math.Round(score, MidpointRounding.AwayFromZero), label);
    }

    /// <summary>#1426: o que se diz de quem levou um golpe há pouco; nulo para os outros e onde o dado não o declara. Só muda a palavra: a nota fica como está.</summary>
    private static MoodLabel? Shaken(WorldState world, Npc npc, long nowMs) =>
        CatalogOf(world)?.Mood is { Struck: { } struck } mood && npc.Combat is { LastIncomingDamage: > 0 } blow
        && nowMs - blow.LastIncomingAtMs is >= 0 and var since && since < mood.StruckMinutes * 60_000 ? struck : null;

    /// <summary>#1426: a palavra do humor, a mesma no painel, na ficha e na etiqueta sobre a cabeça: o golpe recente e, sem ele, a emoção que domina; nula sem catálogo de emoções.</summary>
    public static string? Said(WorldState world, Npc npc, long nowMs) =>
        Shaken(world, npc, nowMs)?.LabelFor(npc.Sex) ?? MoodMechanic.EmotionOf(world, npc, nowMs)?.NameFor(npc.Sex);

    /// <summary>O estado do par visto por <paramref name="viewer"/> (o que ele sente pela outra pessoa e o casamento): o primeiro estado do catálogo que casa; vazio se nenhum.</summary>
    public static RelationStateDef? StateOf(WorldState world, SocialCatalog catalog, Npc viewer, Npc other)
    {
        var rel = Rel(world, viewer, other);
        double affection = rel?.Affection ?? 0, trust = rel?.Trust ?? 0;
        bool spouse = viewer.Spouse == other.Id;
        foreach (var state in catalog.States)
        {
            if (state.Spouse && !spouse) continue;
            if (affection < state.AffectionMin || trust < state.TrustMin) continue;
            if (state.AffectionMax is { } max && affection > max) continue;
            return state;
        }

        return null;
    }

    /// <summary>A relação como o jogador a vê ao mirar <paramref name="other"/>: o que ela sente por <paramref name="viewer"/>, o que ele sente, o estado, o humor dela e a última interação.</summary>
    public static RelationView? RelationOf(WorldState world, Npc viewer, Npc other)
    {
        if (CatalogOf(world) is not { } catalog) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        var theirs = Rel(world, other, viewer);
        var mine = Rel(world, viewer, other);
        var state = StateOf(world, catalog, other, viewer);
        var (score, byScore) = Mood(world, catalog, other, now);
        string label = Said(world, other, now) ?? byScore;
        var last = theirs?.LastSocial is not null ? theirs : mine?.LastSocial is not null ? mine : null;
        string? text = last is null ? null : LastText(world, catalog, viewer, other, last);
        return new RelationView(state?.Id ?? "", state?.LabelFor(viewer.Sex, other.Sex) ?? "", Round(theirs?.Affection), Round(theirs?.Trust), Round(mine?.Affection), Round(mine?.Trust), label, score,
            text, last?.LastSocialMs);
    }

    private static int Round(double? v) => (int)Math.Round(v ?? 0, MidpointRounding.AwayFromZero);

    /// <summary>A frase do catálogo para o que aconteceu por último no par. <paramref name="rel"/> é o registro do lado de <paramref name="viewer"/> ou do outro.</summary>
    private static string? LastText(WorldState world, SocialCatalog catalog, Npc viewer, Npc other, Relationship rel)
    {
        if (catalog.Find(rel.LastSocial!) is not { } def) return null;
        bool viewerActed = Rel(world, viewer, other) is { } mine && ReferenceEquals(mine, rel) ? rel.LastSocialActor : !rel.LastSocialActor;
        var (actor, target) = viewerActed ? (viewer, other) : (other, viewer);
        return Format(rel.LastSocialAccepted ? def.AcceptedText ?? def.Name : def.RefusedText ?? def.Name, actor.Name, target.Name, Delta(def, rel.LastSocialAccepted), null);
    }

    private static int Delta(SocialInteractionDef def, bool accepted) =>
        (int)Math.Round((accepted ? def.Effects : def.OnRefuse ?? def.Effects).Target.Affection, MidpointRounding.AwayFromZero);

    /// <summary>Troca <c>{actor}</c>, <c>{target}</c>, <c>{delta}</c> (com sinal) e <c>{reason}</c> no texto do catálogo.</summary>
    internal static string Format(string text, string actor, string target, int delta, string? reason) =>
        text.Replace("{actor}", actor).Replace("{target}", target).Replace("{delta}", delta >= 0 ? "+" + delta : delta.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("{reason}", reason ?? "");

    private static string Text(SocialCatalog catalog, string key, Npc actor, Npc target, string fallback) =>
        Format(catalog.Rules.Texts.TryGetValue(key, out var t) ? t : fallback, actor.Name, target.Name, 0, null);

    // ---------------- disponibilidade (sem sorteio) ----------------

    /// <summary>#1367: a trava do motor para quem se deita junto na cama: vale também no save antigo e no pacote que não a declaram.</summary>
    private static bool Minor(WorldState world, Npc npc) => npc.AgeYears(world.CurrentDate) < LivingWorld.Domain.Invention.ChemistryRules.LegalAdultYears;

    private static bool Adult(WorldState world, SocialCatalog catalog, Npc npc) => npc.AgeYears(world.CurrentDate) >= catalog.Rules.AdultYears;

    /// <summary>#830: no passo fino, também quem ninguém conduz espera o próprio passo acabar e conversa (com <c>SelfCare</c>; mundo salvo antes segue como era).</summary>
    private static bool WaitsForStep(WorldState world) => world.FineTime && world.NeedsRules.SelfCare is not null;

    private static bool Busy(WorldState world, Npc npc, long nowMs, bool starts = false) =>
        PlayerTasks.Of(world, npc) is not null || (starts && (npc.ControllerId is not null || WaitsForStep(world)) ? PlayerInteractions.LongStep(npc, nowMs) : nowMs < npc.StepReadyAtMs) || npc.CurrentAction == ActionType.Travel
        || (npc.Fine is { } f && (f.HeadingX != 0 || f.HeadingY != 0) && npc.ControllerId is not null);

    /// <summary>#300: o par ainda está na pausa entre uma interação e outra (<see cref="SocialRules.CooldownMin"/>), a mesma da iniciativa.</summary>
    internal static bool CoolingDown(WorldState world, SocialCatalog catalog, Npc actor, Npc other, long nowMs) =>
        Rel(world, actor, other) is { LastSocial: not null } mine && nowMs - mine.LastSocialMs < catalog.Rules.CooldownMin * 60_000L;

    /// <summary>#300: o convite conjunto alcança quem está num passatempo por vontade que a atividade declara (<see cref="SocialJoint.Joins"/>): ele larga o uso ao aceitar (<see cref="ObjectUsage.YieldAuto"/>).</summary>
    internal static bool Joins(SocialInteractionDef def, Npc target) =>
        def.Joint?.Joins is { } joins && target.BodyTask is { Action: ObjectUsage.Action, Auto: true, Use: { } use } && joins.Contains(use);

    /// <summary>#261: o corpo está sentado, deitado ou usando um móvel (a ação do uso já começou): o uso não é uma ocupação que impeça conversar.</summary>
    public static bool Sitting(WorldState world, Npc npc, long nowMs) =>
        npc.CurrentAction != ActionType.Sleep && npc.BodyTask is { Action: ObjectUsage.Action, Doing: true } t && nowMs < t.UntilMs;

    /// <summary>Ocupado de verdade (anda, trabalha, outra interação): quem só usa um móvel não conta (<see cref="Sitting"/>). #604: o corpo conduzido que
    /// <paramref name="starts"/> a conversa não é barrado pelo passo curto em curso (a porta que acabou de cruzar): ela começa quando ele acaba.</summary>
    private static bool Occupied(WorldState world, Npc npc, long nowMs, bool starts = false) => !Sitting(world, npc, nowMs) && Busy(world, npc, nowMs, starts);

    /// <summary>#261: <paramref name="b"/> aparece para <paramref name="a"/> no menu social: mesma cidade, andar e prédio (ou os dois fora), a até
    /// <see cref="SocialRules.ApproachM"/> metros e sem parede no caminho em linha reta (a regra do chão do passo, <see cref="PlayerGround.TerrainRefusal"/>) ou com uma porta no caminho (rota curta).</summary>
    public static bool InSight(WorldState world, SocialCatalog catalog, Npc a, Npc b) => InSight(world, catalog, a, b, null);

    /// <summary>#583: com <paramref name="ground"/>, o chão já lido no andar de <paramref name="a"/> serve para as outras pessoas que ele olha no mesmo instante.</summary>
    private static bool InSight(WorldState world, SocialCatalog catalog, Npc a, Npc b, Dictionary<CellCoord, PlayerGround.Spot?>? ground)
    {
        if (a.City != b.City || !PlayerGround.SameLevel(a, b) || PlayerGround.InsideBuilding(world, a) != PlayerGround.InsideBuilding(world, b)) return false;
        var (ax, ay) = FineOf(world, a);
        var (bx, by) = FineOf(world, b);
        double perM = FinePose.PerCell / Math.Max(0.1, world.Players.CellM);
        double dx = bx - ax, dy = by - ay, len = Math.Sqrt(dx * dx + dy * dy);
        if (len > catalog.Rules.ApproachM * perM) return false;
        if (!HandReach.Level(world, a, b)) return false; // #1368: não se conversa com quem passa voando
        int floor = PlayerGround.FloorOf(a);
        var own = a.Interior?.Building;
        var cache = ground ?? [];
        PlayerGround.Spot? At(CellCoord c)
        {
            if (!cache.TryGetValue(c, out var spot)) cache[c] = spot = PlayerGround.At(world, c, floor);
            return spot;
        }

        var prev = new CellCoord((int)Math.Floor(ax / (double)FinePose.PerCell), (int)Math.Floor(ay / (double)FinePose.PerCell));
        int steps = Math.Max(1, (int)Math.Ceiling(len / (FinePose.PerCell / 4.0)));
        for (int i = 1; i <= steps; i++)
        {
            long x = ax + (long)Math.Round(dx * i / steps), y = ay + (long)Math.Round(dy * i / steps);
            var cell = new CellCoord((int)Math.Floor(x / (double)FinePose.PerCell), (int)Math.Floor(y / (double)FinePose.PerCell));
            if (cell == prev) continue;
            if (PlayerGround.TerrainRefusal(world, floor, own, prev, cell, At) is not null)
            {
                // parede no meio da reta: ainda aparece se a pessoa está ao alcance POR UMA PORTA (a rota do corpo até ela, em metros, cabe em 1,6× o alcance)
                var goal = new CellCoord((int)Math.Floor(bx / (double)FinePose.PerCell), (int)Math.Floor(by / (double)FinePose.PerCell));
                var start = new CellCoord((int)Math.Floor(ax / (double)FinePose.PerCell), (int)Math.Floor(ay / (double)FinePose.PerCell));
                return PlayerWalk.Reaches(world, a, floor, start, goal, At, catalog.Rules.ApproachM * 1.6);
            }

            prev = cell;
        }

        return true;
    }

    /// <summary>O motivo de a interação não valer agora entre <paramref name="actor"/> e <paramref name="target"/>; nulo se vale. Não sorteia nada.</summary>
    public static string? Unavailable(WorldState world, SocialCatalog catalog, SocialInteractionDef def, Npc actor, Npc target, long nowMs)
    {
        if ((PairRefusal(world, catalog, actor, target, nowMs) ?? DefRefusal(world, catalog, def, actor, target, nowMs)) is not { } no) return null;
        return no.Reason ?? Text(catalog, no.Key, actor, target, no.Fallback);
    }

    /// <summary>Uma recusa sem o texto montado: a frase própria da interação ou a chave do texto do catálogo.</summary>
    private readonly record struct Refusal(string Key, string Fallback, string? Reason = null);

    /// <summary>#583: o que barra o par em qualquer interação (longe, sem visão, ocupado, dormindo): uma conta por par, não por interação.</summary>
    private static Refusal? PairRefusal(WorldState world, SocialCatalog catalog, Npc actor, Npc target, long nowMs, Dictionary<CellCoord, PlayerGround.Spot?>? ground = null)
    {
        if (!actor.IsAlive || !target.IsAlive || actor.Id == target.Id) return new("far", "indisponível");
        if (!InSight(world, catalog, actor, target, ground)) return new("far", "longe demais");
        if (Occupied(world, actor, nowMs, starts: true)) return new("actorBusy", "você está no meio de outra coisa"); // #534: sem gênero na frase
        if (target.CurrentAction == ActionType.Sleep && PlayerTasks.Of(world, target) is null) return new("targetAsleep", "{target} está dormindo");
        if (Occupied(world, target, nowMs)) return new("targetBusy", "{target} não está disponível agora");
        return null;
    }

    /// <summary>O que barra só esta interação, com o par já livre (<see cref="PairRefusal"/>).</summary>
    private static Refusal? DefRefusal(WorldState world, SocialCatalog catalog, SocialInteractionDef def, Npc actor, Npc target, long nowMs)
    {
        // #261: o alvo sentado ou usando um móvel só conversa o que o catálogo declara compatível com o uso (quem começa levanta sozinho, como no Sims)
        if (!def.CompatibleWithUse && Sitting(world, target, nowMs) && !Joins(def, target)) return new("targetUsing", "{target} está usando um móvel agora");
        var req = def.Requires;
        if (def.Joint is { } lying && (Minor(world, actor) || Minor(world, target)) && SleepPlace.LiesTogether(world, lying.Use) || req.AdultsOnly && !(Adult(world, catalog, actor) && Adult(world, catalog, target))) return new("adults", "só entre adultos", req.Reason);
        var theirs = Rel(world, target, actor);
        if (req.States is { Count: > 0 } states && (StateOf(world, catalog, target, actor) is not { } state || !states.Contains(state.Id)))
            return new("state", "a relação de vocês não chega a isso", req.Reason);
        if ((theirs?.Affection ?? 0) < req.AffectionMin) return new("affection", "falta afeição", req.Reason);
        if ((theirs?.Trust ?? 0) < req.TrustMin) return new("trust", "falta confiança", req.Reason);
        if (def.Joint is { } joint && FindJoint(world, catalog, joint, actor, target) is null) return new("noPlace", "não há onde");
        return def.Gift is { } gift && SocialGifts.Refusal(world, gift, actor, target, nowMs) is { } no ? new("gift", no, no) : null; // #305: o dom
    }

    /// <summary>As interações do catálogo para <paramref name="other"/> ao alcance: as que valem e as que não (com o motivo), na ordem do catálogo.</summary>
    public static IReadOnlyList<SocialOption>? OptionsFor(WorldState world, Npc actor, Npc other)
    {
        if (CatalogOf(world) is not { } catalog) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        var list = new List<SocialOption>(catalog.Interactions.Count);
        foreach (var def in catalog.Interactions)
        {
            if (!SocialGifts.Fits(world, def, actor, other)) continue; // #305: nenhum dos dois tem o dom
            string? reason = Unavailable(world, catalog, def, actor, other, now);
            int seconds = def.Joint is { } j && JointMinutes(world, j.Use) is { } m ? m * 60 : def.DurationSec;
            bool canCall = reason is not null && catalog.Rules.Call is not null && !def.CompatibleWithUse && Sitting(world, other, now) && reason == Text(catalog, "targetUsing", actor, other, "");
            string? freeAt = canCall && PlayerTasks.Of(world, other) is { } busy ? LivingWorld.Simulation.Careers.CareerWork.When(world, busy.UntilMs) : null;
            list.Add(new SocialOption(def.Id, def.Name, def.Category, catalog.CategoryOf(def.Category)?.Name ?? def.Category, reason is null, reason, seconds, canCall, freeAt));
        }

        return list;
    }

    private static int? JointMinutes(WorldState world, string use) =>
        world.ObjectCatalog?.Objects.SelectMany(o => o.Uses ?? []).FirstOrDefault(u => u.Id == use)?.DurationMin;

    // ---------------- aceitação (sorteio do mundo) ----------------

    private static double ValueOf(WorldState world, SocialCatalog catalog, SocialInteractionDef? def, Npc actor, Npc target, string of, long nowMs)
    {
        var parts = of.Split('.');
        switch (parts[0])
        {
            case "relation":
                var rel = Rel(world, target, actor);
                return parts[1] switch { "affection" => rel?.Affection ?? 0, "trust" => rel?.Trust ?? 0, _ => rel?.Respect ?? 0 };
            case "mine": // #272: o que quem começa (o visitante) sente pelo alvo
                var mineRel = Rel(world, actor, target);
                return parts[1] == "affection" ? mineRel?.Affection ?? 0 : mineRel?.Trust ?? 0;
            case "actor" or "target":
                var who = parts[0] == "actor" ? actor : target;
                if (parts[1] == "faith") return FaithMechanic.LevelOf(world, who, nowMs) ?? 0; // #305
                if (parts[1] == "mood") return Mood(world, catalog, who, nowMs).Score;
                if (parts[1] == "moment") return MoodMechanic.Lives(who, parts[2], nowMs) ? 1 : 0; // #268: a briga que dura (o momento vive por dias)
                if (parts[1] == "need") return HomeLife.Value(world, who, parts[2], nowMs) ?? 50;
                if (parts[1] == "slack") return Math.Clamp(Rhythm.SlackHours(world, who, nowMs) ?? 1, -12, 1); // #393: a folga até o compromisso depois da noite inteira; só pesa quando aperta (1 h ou mais, ou sem compromisso: 1)
                return Trait(who.Personality, parts[2]);
            case "again": // #268: a última interação do par foi esta mesma, aceita, há menos de {minutos}
                var again = Rel(world, target, actor);
                return def is not null && again?.LastSocial == def.Id && again.LastSocialAccepted && nowMs - again.LastSocialMs <= int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) * 60_000L ? 1 : 0;
            default: // recent.{categoria}[.{minutos}]: a última interação do par foi dessa categoria, dentro do histórico (ou dos minutos)
                var last = Rel(world, target, actor);
                long window = parts.Length > 2 ? int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture) * 60_000L : catalog.Rules.HistoryHours * WorldMillis.PerHour;
                return last?.LastSocial is { } id && nowMs - last.LastSocialMs <= window
                    && catalog.Find(id)?.Category == parts[1] ? 1 : 0;
        }
    }

    public static double TraitOf(Personality p, string name) => Trait(p, name);

    internal static double Trait(Personality p, string name) => name switch
    {
        "extroversion" => p.Extroversion,
        "agreeableness" => p.Agreeableness,
        "conscientiousness" => p.Conscientiousness,
        "emotionalstability" => p.EmotionalStability,
        "openness" => p.Openness,
        "ambition" => p.Ambition,
        "loyalty" => p.Loyalty,
        "altruism" => p.Altruism,
        "impulsivity" => p.Impulsivity,
        _ => p.RiskAversion,
    };

    /// <summary>A chance (0–100) de <paramref name="target"/> aceitar e, se algum termo pesa contra, o motivo do que mais pesa (frase do catálogo).</summary>
    public static (double Chance, string? Reason) Evaluate(WorldState world, SocialCatalog catalog, SocialInteractionDef def, Npc actor, Npc target, long nowMs) =>
        Evaluate(world, catalog, def.Accept, def, actor, target, nowMs);

    private static (double Chance, string? Reason) Evaluate(WorldState world, SocialCatalog catalog, SocialAccept accept, SocialInteractionDef? def, Npc actor, Npc target, long nowMs)
    {
        var (chance, reason, _) = EvaluateWithCause(world, catalog, accept, def, actor, target, nowMs);
        return (chance, reason);
    }

    /// <summary>A mesma conta de <see cref="Evaluate(WorldState, SocialCatalog, SocialAccept, SocialInteractionDef?, Npc, Npc, long)"/> e o <b>código</b> do motivo: o <c>of</c> do termo que mais pesa contra e traz motivo dito (vazio: nenhum, vale o motivo geral).</summary>
    private static (double Chance, string? Reason, string Cause) EvaluateWithCause(WorldState world, SocialCatalog catalog, SocialAccept accept, SocialInteractionDef? def, Npc actor, Npc target, long nowMs)
    {
        double chance = accept.Base, worst = 0;
        string? reason = null;
        string cause = "";
        foreach (var term in accept.Terms)
        {
            double contribution = term.Weight * (ValueOf(world, catalog, def, actor, target, term.Of, nowMs) - term.From);
            chance += contribution;
            if (contribution < worst) { worst = contribution; reason = term.Reason ?? reason; if (term.Reason is not null) cause = term.Of; }
        }

        return (chance, Format(reason ?? accept.RefuseReason ?? "", actor.Name, target.Name, 0, null), cause);
    }

    // ---------------- chamar (#268) ----------------

    /// <summary>#268: <paramref name="actor"/> chama <paramref name="target"/>, que está usando um móvel (sentado, deitado): ele levanta se quiser, pela chance do dado (<c>Social.rules.call</c>, com os
    /// mesmos termos da aceitação: afeição, humor, necessidades); o jogador sempre atende, como em qualquer interação. Levantar solta o corpo (o que já subiu da necessidade fica). A recusa não é erro.</summary>
    public static Result<SocialStart> Call(WorldState world, TickContext ctx, Npc actor, Npc target)
    {
        if (CatalogOf(world) is not { } catalog || catalog.Rules.Call is not { } call) return Result<SocialStart>.Fail($"{PlayerCommands.NotFound} social: este mundo não tem chamar");
        long now = world.CurrentDate.TotalMilliseconds;
        SettleDue(world, ctx, target);
        if (!actor.IsAlive || !target.IsAlive || actor.Id == target.Id || !InSight(world, catalog, actor, target)) return Result<SocialStart>.Fail($"{PlayerCommands.Conflict} social: {Text(catalog, "far", actor, target, "longe demais")}");
        if (Occupied(world, actor, now, starts: true)) return Result<SocialStart>.Fail($"{PlayerCommands.Conflict} social: {Text(catalog, "actorBusy", actor, target, "você está no meio de outra coisa")}"); // #593: sem gênero, como o texto do catálogo
        if (!Sitting(world, target, now)) return Result<SocialStart>.Fail($"{PlayerCommands.Conflict} social: {target.Name} não está num móvel agora");
        var (chance, reason) = Evaluate(world, catalog, call, null, actor, target, now);
        bool accepted = target.ControllerId is not null || chance >= 100 || (chance > 0 && ctx.OneShot($"call-{actor.Id.Value}-{target.Id.Value}-{now}").NextDouble() * 100.0 < chance);
        if (!accepted)
        {
            string why = string.IsNullOrWhiteSpace(reason) ? "não quer levantar agora" : reason;
            return Result<SocialStart>.Ok(new SocialStart(false, Format(catalog.Rules.Texts.GetValueOrDefault("callRefused", "{target} não quer levantar agora: {reason}"), actor.Name, target.Name, 0, why), why));
        }

        ObjectUsage.Stop(world, ctx, target);
        return Result<SocialStart>.Ok(new SocialStart(true, Format(catalog.Rules.Texts.GetValueOrDefault("callAccepted", "{target} levantou para atender você"), actor.Name, target.Name, 0, null), null));
    }

    // ---------------- começar ----------------

    /// <summary>Pede a interação <paramref name="id"/> de <paramref name="actor"/> a <paramref name="target"/> (jogador ou NPC, o mesmo caminho): valida, o alvo aceita ou
    /// recusa pelo estado dele, e aceita ocupa os dois corpos. Recusa de validação é erro (409); recusa do alvo é sucesso com <see cref="SocialStart.Accepted"/> falso.</summary>
    public static Result<SocialStart> Start(WorldState world, TickContext ctx, Npc actor, Npc target, string id, long jointMs = 0)
    {
        if (CatalogOf(world) is not { } catalog || catalog.Find(id) is not { } def) return Result<SocialStart>.Fail($"{PlayerCommands.NotFound} social: interação desconhecida");
        long now = world.CurrentDate.TotalMilliseconds;
        SettleDue(world, ctx, actor);
        SettleDue(world, ctx, target);
        ObjectUsage.YieldAuto(world, ctx, actor); // #279: quem estava num passatempo por vontade larga para conversar
        ObjectUsage.YieldAuto(world, ctx, target);
        if (Unavailable(world, catalog, def, actor, target, now) is { } why) return Result<SocialStart>.Fail($"{PlayerCommands.Conflict} social: {why}");
        if (Doors.Behind(world, actor, target)) return Result<SocialStart>.Fail($"{PlayerCommands.Conflict} social: {target.Name} está lá dentro com a porta fechada"); // #325: ninguém entra no banheiro trancado para conversar
        bool actorSits = Sitting(world, actor, now), targetSits = Sitting(world, target, now);
        if (actorSits && !def.CompatibleWithUse && def.Joint is null) ObjectUsage.Stop(world, ctx, actor); // #261: levanta antes (como no Sims); a conversa leve não cancela o uso

        var (chance, reason) = Evaluate(world, catalog, def, actor, target, now);
        bool accepted = target.ControllerId is not null || chance >= 100
            || (chance > 0 && ctx.OneShot($"social-{actor.Id.Value}-{target.Id.Value}-{def.Id}-{now}").NextDouble() * 100.0 < chance);
        if (!accepted)
        {
            if (def.OnRefuse is { } refusal) ApplyEffects(world, refusal, actor, target, 1.0, now, def.Id);
            MarkPair(world, def, actor, target, now, accepted: false);
            MoodMechanic.OnSocial(world, def, actor, target, accepted: false, now); // #262
            string why2 = string.IsNullOrWhiteSpace(reason) ? Text(catalog, "refused", actor, target, "não quis") : reason;
            string refusedText = Format(def.RefusedText ?? "{target} recusou", actor.Name, target.Name, Delta(def, false), why2);
            return Result<SocialStart>.Ok(new SocialStart(false, refusedText.Contains(why2, StringComparison.Ordinal) ? refusedText : $"{refusedText}: {why2}", why2));
        }

        Illness.OnContact(world, ctx, actor, target, "talk", now); // #321: a conversa aceita é contato (o sorteio do contágio é deste evento, não por tick)
        LivingWorld.Simulation.Multiverse.LostInTime.Talked(world, actor, target); // #1167: quem caiu de outro tempo descobre que dia é
        if (def.Joint is { } joint) return StartJoint(world, ctx, catalog, def, joint, actor, target, now, jointMs: jointMs); // #393: jointMs > 0 encurta a atividade (o carinho da hora de deitar)

        if (def.CompatibleWithUse && actorSits) // #261: sentado, a conversa leve vale na hora e o uso segue (sem andar, sem gesto que tire o corpo do móvel)
        {
            ApplyEffects(world, def.Effects, actor, target, 1.0, now, def.Id);
            MarkPair(world, def, actor, target, now, accepted: true);
            return Result<SocialStart>.Ok(new SocialStart(true, Format(def.Name, actor.Name, target.Name, 0, null), null));
        }

        bool light = def.CompatibleWithUse && targetSits; // o alvo segue no uso dele; só quem começou anda até ele
        long start = world.FineTime && (actor.ControllerId is not null || WaitsForStep(world)) ? Math.Max(now, actor.StepReadyAtMs) : now; // #604, #830 (e o morador): o passo em curso acaba primeiro; a ida até a pessoa conta dali
        var mine = new BodyTask(Action, start, start + GiveUpMs) { Use = def.Id, Partner = target.Id.Value, Initiator = true, LastMs = start };
        var theirs = new BodyTask(Action, start, start + GiveUpMs) { Use = def.Id, Partner = actor.Id.Value };
        if (!light)
        {
            if (target.ControllerId is not null) PlayerCommands.TakeTheWheel(world, target);
            if (target.Fine is { } f) target.SetFine(f with { HeadingX = 0, HeadingY = 0, AtMs = now });
            target.SetBodyTask(theirs);
            target.Step(start + GiveUpMs, 0, now);
            ctx.ScheduleEventAtMs(start + GiveUpMs + 1, BodyTaskSystem.SystemName, Payload(target, start)); // #272: idem na caminhada
        }
        if (actor.ControllerId is not null) PlayerCommands.TakeTheWheel(world, actor);
        actor.SetBodyTask(mine);
        if (start == now && (actor.ControllerId is null || !world.FineTime))
        {
            PlaceBeside(world, actor, target);
            Arrive(world, ctx, actor, target, def, now);
        }
        else
        {
            actor.Step(start + GiveUpMs, 0, now);
            ctx.ScheduleEventAtMs(Math.Max(now + 1, start), BodyTaskSystem.SystemName, Payload(actor, start));
        }

        return Result<SocialStart>.Ok(new SocialStart(true, Format(def.Name, actor.Name, target.Name, 0, null), null));
    }

    internal static string Payload(Npc actor, long startedAtMs) => $"{actor.Id.Value}|{startedAtMs}|s";

    /// <summary>Onde o corpo de <paramref name="npc"/> fica, em milésimos de célula: o ponto fino se o tem na célula; senão o centro da célula.</summary>
    private static (long X, long Y) FineOf(WorldState world, Npc npc)
    {
        var cell = PlayerGround.PoseOf(world, npc);
        return npc.Fine is { } f && f.X / FinePose.PerCell == cell.X && f.Y / FinePose.PerCell == cell.Y && npc.ControllerId is not null
            ? (f.X, f.Y) : (cell.X * FinePose.PerCell + 500, cell.Y * FinePose.PerCell + 500);
    }

    /// <summary>O ponto de ficar ao lado de <paramref name="partner"/>, do lado de onde <paramref name="npc"/> vem, a 0,9 m (em milésimos de célula).</summary>
    private static (long X, long Y) StandPoint(WorldState world, Npc npc, Npc partner)
    {
        var (px, py) = FineOf(world, partner);
        var (ax, ay) = FineOf(world, npc);
        double dx = ax - px, dy = ay - py, len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1) (dx, dy, len) = (1, 0, 1);
        double stand = 0.9 / Math.Max(0.1, world.Players.CellM) * FinePose.PerCell;
        long sx = px + (long)Math.Round(dx / len * stand), sy = py + (long)Math.Round(dy / len * stand);
        var cell = PlayerGround.PoseOf(world, partner);
        return (Math.Clamp(sx, (cell.X - 1) * FinePose.PerCell + 40, (cell.X + 2) * FinePose.PerCell - 40),
            Math.Clamp(sy, (cell.Y - 1) * FinePose.PerCell + 40, (cell.Y + 2) * FinePose.PerCell - 40));
    }

    /// <summary>Põe <paramref name="npc"/> ao lado de <paramref name="partner"/> na hora (quem ninguém conduz, ou sem passo fino): dentro do prédio (numa célula livre ao lado) ou na rua (na mesma célula).</summary>
    internal static void PlaceBeside(WorldState world, Npc npc, Npc partner)
    {
        var cell = PlayerGround.PoseOf(world, partner);
        long hours = world.CurrentDate.TotalHours;
        if (npc.ControllerId is null) // #272: quem ninguém conduz e já está ao lado (a visita que entrou) fica onde está, em vez de se pôr em cima do outro
        {
            var here = PlayerGround.PoseOf(world, npc);
            if (here != cell && Math.Max(Math.Abs(here.X - cell.X), Math.Abs(here.Y - cell.Y)) == 1 && PlayerGround.SameLevel(npc, partner)
                && PlayerGround.InsideBuilding(world, npc) == PlayerGround.InsideBuilding(world, partner)) return;
        }

        if (npc.ControllerId is not null)
        {
            var (sx, sy) = StandPoint(world, npc, partner);
            npc.SetFine(new FinePose(sx, sy, 0, 0, world.CurrentDate.TotalMilliseconds));
            if (PlayerGround.PoseOf(world, npc) != cell && (int)Math.Floor(sx / (double)FinePose.PerCell) is var cx && (int)Math.Floor(sy / (double)FinePose.PerCell) is var cy)
                npc.MoveTo(new CellCoord(cx, cy), hours);
            return;
        }

        if (partner.Interior is { } inside)
        {
            var spot = SideCell(world, npc, partner, inside) ?? inside.LocalCell; // playtest 11: ao lado, numa célula livre (nunca dentro do chuveiro ou em cima do outro); sem lugar, a mesma
            if (npc.Interior is { } own && own.Building == inside.Building) npc.ChangeFloor(inside.Floor, spot); // #600: ao lado é no andar do outro
            else npc.EnterBuilding(inside.Building, inside.Floor, spot);
        }
        else if (npc.Interior is { Floor.Value: 0 } own && world.FindBuilding(own.Building) is { Position: { } origin } && PlayerGround.InsideBuilding(world, partner) == own.Building.Value)
        {
            // #336: o outro anda pela casa por célula (sem Interior) e quem puxa a conversa está num cômodo do mesmo prédio: vai até ele por dentro, ao lado, sem sair da casa nem se pôr em cima dele
            var at = new InteriorOccupancy(own.Building, own.Floor, new CellCoord(cell.X - origin.X, cell.Y - origin.Y));
            npc.MoveWithinBuilding(SideCell(world, npc, partner, at) ?? at.LocalCell);
        }
        else
        {
            if (npc.Wardrobe is not null && Behavior.Decision.BehaviorDecisionSystem.LeavesHome(world, npc, cell)) Wardrobe.Door(world, npc, world.CurrentDate.TotalMilliseconds, to: cell); // #388: ir à rua falar com alguém também é sair: no frio, o agasalho
            if (npc.Interior is not null) npc.ExitBuilding();
            if (npc.CurrentLocation != cell) npc.MoveTo(cell, hours);
        }
    }

    /// <summary>Os dois estão ao lado: a ação começa (<see cref="BodyTask.Doing"/>), os corpos ficam ocupados até o fim e o fim é agendado.</summary>
    private static void Arrive(WorldState world, TickContext ctx, Npc actor, Npc target, SocialInteractionDef def, long now)
    {
        long until = now + def.DurationSec * SecondMs;
        actor.SetBodyTask(new BodyTask(Action, now, until) { Use = def.Id, Partner = target.Id.Value, Initiator = true, Doing = true, LastMs = now });
        actor.Step(until, 0, now);
        Noise.FromTalk(world, ctx, actor, def, now, until); // #283: a conversa faz barulho, que pode acordar quem dorme na casa
        if (def.CompatibleWithUse && Sitting(world, target, now)) // #261: o alvo segue no móvel dele
        {
            ctx.ScheduleEventAtMs(until, BodyTaskSystem.SystemName, Payload(actor, now));
            return;
        }

        target.SetBodyTask(new BodyTask(Action, now, until) { Use = def.Id, Partner = actor.Id.Value, Doing = true, LastMs = now });
        target.Step(until, 0, now);
        ctx.ScheduleEventAtMs(until, BodyTaskSystem.SystemName, Payload(actor, now));
        ctx.ScheduleEventAtMs(until + 1, BodyTaskSystem.SystemName, Payload(target, now)); // #272: o prazo do alvo (se quem começou perdeu a tarefa, o alvo não fica preso)
    }

    // ---------------- o evento ----------------

    /// <summary>O evento da interação, no corpo de quem começou: a caminhada a cada tick fino ou o fim. Evento de uma tarefa que já acabou é velho e sai.</summary>
    public static void Step(WorldState world, TickContext ctx, Npc actor, long startedAtMs)
    {
        // #272: o evento do ALVO, depois do prazo: se ele ainda segura a tarefa, quem começou a largou sem soltá-lo (ficou horas "Conversando" com a bexiga a 0, sem ninguém o acordar). Solta e acorda.
        if (actor.BodyTask is { Action: Action, Initiator: false } held && held.StartedAtMs == startedAtMs)
        {
            if (world.CurrentDate.TotalMilliseconds >= held.UntilMs) Free(world, actor, world.CurrentDate.TotalMilliseconds);
            return;
        }

        if (actor.BodyTask is not { Action: Action, Use: { } id } task || task.StartedAtMs != startedAtMs || !task.Initiator) return;
        long now = world.CurrentDate.TotalMilliseconds;
        if (CatalogOf(world)?.Find(id) is not { } def || world.FindNpc(new NpcId(task.Partner)) is not { IsAlive: true } partner
            || !(partner.BodyTask is { Action: Action, Partner: var back } && back == actor.Id.Value
                || def.CompatibleWithUse && Sitting(world, partner, now))) // #261: o alvo que usa um móvel segue nele
        {
            Release(world, ctx, actor, now);
            return;
        }

        if (!HandReach.Level(world, actor, partner)) // #1368: um dos dois saiu do chão
        {
            Release(world, ctx, actor, now);
            return;
        }

        if (task.Doing)
        {
            if (now >= task.UntilMs) Complete(world, ctx, def, actor, partner, 1.0, now);
            else ctx.ScheduleEventAtMs(task.UntilMs, BodyTaskSystem.SystemName, Payload(actor, task.StartedAtMs));
            return;
        }

        if (actor.ControllerId is null) // #830: o morador esperou o próprio passo acabar; a ida dele é na hora, como sempre
        {
            PlaceBeside(world, actor, partner);
            Arrive(world, ctx, actor, partner, def, now);
            return;
        }

        Walk(world, ctx, def, actor, partner, task, now);
    }

    /// <summary>Quem chega ao fim e a decisão da hora vê o evento ainda por correr: assenta agora, para nada ser perdido.</summary>
    public static void SettleDue(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.BodyTask is not { Action: Action, Doing: true } task || world.CurrentDate.TotalMilliseconds < task.UntilMs) return;
        var actor = task.Initiator ? npc : world.FindNpc(new NpcId(task.Partner));
        if (actor?.BodyTask is { Action: Action, Initiator: true } own) Step(world, ctx, actor, own.StartedAtMs);
    }

    private static void Walk(WorldState world, TickContext ctx, SocialInteractionDef def, Npc actor, Npc partner, BodyTask task, long now)
    {
        var cell = PlayerGround.PoseOf(world, actor);
        var (px, py) = FineOf(world, partner);
        var (ax, ay) = FineOf(world, actor);
        double dx = ax - px, dy = ay - py;
        double perM = FinePose.PerCell / Math.Max(0.1, world.Players.CellM);
        double reach = (CatalogOf(world)?.Rules.ReachM ?? 1.4) * perM, close = 0.55 * perM; // ao lado: nem longe demais, nem em cima do outro
        bool tooClose = dx * dx + dy * dy < close * close;
        if (!tooClose && dx * dx + dy * dy <= reach * reach)
        {
            actor.SetFine(new FinePose(ax, ay, 0, 0, now));
            Arrive(world, ctx, actor, partner, def, now);
            return;
        }

        var (sx, sy) = StandPoint(world, actor, partner);
        var pose = actor.Fine is { } f && f.X / FinePose.PerCell == cell.X && f.Y / FinePose.PerCell == cell.Y ? f : new FinePose(ax, ay, 0, 0, now);
        long elapsed = Math.Clamp(now - Math.Max(task.LastMs, pose.AtMs), 0, 4L * Math.Max(1, world.TickDeltaMs));
        var moved = PlayerWalk.Approach(world, ctx, actor, pose, sx, sy, elapsed);
        actor.SetFine(moved.Pose with { AtMs = now, HeadingX = moved.Arrived ? 0 : moved.Pose.HeadingX, HeadingY = moved.Arrived ? 0 : moved.Pose.HeadingY });
        if (moved.Arrived || (moved.Blocked && tooClose)) // sem lugar para se afastar (parede): faz ali mesmo
        {
            Arrive(world, ctx, actor, partner, def, now);
            return;
        }

        if (moved.Blocked && now - task.StartedAtMs > GiveUpMs / 4 || now - task.StartedAtMs > GiveUpMs)
        {
            actor.SetFine(moved.Pose with { HeadingX = 0, HeadingY = 0, AtMs = now });
            Release(world, ctx, actor, now);
            return;
        }

        actor.SetBodyTask(task with { LastMs = now });
        ctx.ScheduleEventAtMs(now + Math.Max(1, world.TickDeltaMs), BodyTaskSystem.SystemName, Payload(actor, task.StartedAtMs));
    }

    private static void Complete(WorldState world, TickContext ctx, SocialInteractionDef def, Npc actor, Npc partner, double fraction, long now)
    {
        if (fraction >= 1 && !SocialGifts.Give(world, ctx, def, actor, partner)) { Release(world, ctx, actor, now); return; } // #305: o dom que já não valia não dá nada
        ApplyEffects(world, def.Effects, actor, partner, fraction, now, def.Id);
        MarkPair(world, def, actor, partner, now, accepted: true);
        MoodMechanic.OnSocial(world, def, actor, partner, accepted: true, now); // #262
        FaithMechanic.Practiced(world, actor, def.Id, now, fraction); // #305: rezar junto, a bênção
        FaithMechanic.Practiced(world, partner, def.Id, now, fraction);
        Release(world, ctx, actor, now);
    }

    /// <summary>Solta os dois corpos (a tarefa some e o passo volta a andar); quem ninguém conduz acorda para decidir.</summary>
    private static void Release(WorldState world, TickContext ctx, Npc actor, long now)
    {
        long partnerId = actor.BodyTask?.Partner ?? 0;
        Free(world, actor, now);
        if (partnerId != 0 && world.FindNpc(new NpcId(partnerId)) is { } partner && partner.BodyTask is { Action: Action }) Free(world, partner, now);
    }

    private static void Free(WorldState world, Npc npc, long now)
    {
        npc.SetBodyTask(null);
        npc.Step(now, 0, now);
        if (npc.Fine is { } pose) npc.SetFine(pose with { HeadingX = 0, HeadingY = 0, AtMs = now });
        if (npc.ControllerId is null || CriticalNeeds.FreeWill(world, npc)) PlayerCommands.WakeNow(world, npc); // #301: o corpo conduzido com livre-arbítrio também decide ao fim da conversa (como ao fim do uso, #279): ficava parado uma hora depois de um abraço
    }

    /// <summary>Interrompe (o jogador mexeu, apertou Espaço) a interação de <paramref name="npc"/>, de qualquer dos dois lados: vale a fração vivida (menos de um quarto, nada).</summary>
    public static BodyTask? Stop(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.BodyTask is not { Action: Action, Use: { } id } task) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        var actor = task.Initiator ? npc : world.FindNpc(new NpcId(task.Partner));
        var partner = task.Initiator ? world.FindNpc(new NpcId(task.Partner)) : npc;
        if (actor is not null && partner is not null && task.Doing && CatalogOf(world)?.Find(id) is { } def)
        {
            double fraction = Math.Clamp((now - task.StartedAtMs) / (double)Math.Max(1, task.UntilMs - task.StartedAtMs), 0, 1);
            if (fraction >= 0.25 && def.Gift is null) // #305: a bênção interrompida não alivia nem conta
            {
                ApplyEffects(world, def.Effects, actor, partner, fraction, now, def.Id);
                MarkPair(world, def, actor, partner, now, accepted: true);
                MoodMechanic.OnSocial(world, def, actor, partner, accepted: true, now); // #262
            }
        }

        Release(world, ctx, actor ?? npc, now);
        if (npc.BodyTask is not null) Free(world, npc, now);
        return task;
    }

    /// <summary>A leitura do corpo ocupado para o cliente: a interação, a fase, o gesto do papel dele, e o outro. Nula se não é interação social.</summary>
    public static SocialView? ViewOf(WorldState world, BodyTask task)
    {
        if (task.Action != Action || task.Use is not { } id || CatalogOf(world)?.Find(id) is not { } def) return null;
        return new SocialView(id, def.Name, task.Doing ? "do" : "walk", task.Initiator ? def.Pose : def.TargetPose, task.Partner, task.Initiator, task.Initiator ? def.TargetPose : def.Pose);
    }

    // ---------------- efeitos ----------------

    /// <summary>Aplica os efeitos dos dois lados na fração <paramref name="fraction"/> (1 = por inteiro): laços (o que cada um sente pelo outro), necessidades, emoções e a marca na memória.</summary>
    public static void ApplyEffects(WorldState world, SocialEffects effects, Npc actor, Npc target, double fraction, long nowMs, string id)
    {
        ApplySide(world, effects.Actor, actor, target, fraction, nowMs);
        ApplySide(world, effects.Target, target, actor, fraction, nowMs);
        // #258: o estado de cada um (higiene baixa) pesa no laço de quem convive com ele, também entre NPCs
        HomeLife.WeighBond(world, actor, target, nowMs);
        HomeLife.WeighBond(world, target, actor, nowMs);
    }

    private static void ApplySide(WorldState world, SocialSide side, Npc who, Npc other, double fraction, long nowMs)
    {
        long hours = nowMs / WorldMillis.PerHour;
        if (side.Affection != 0 || side.Trust != 0 || side.Respect != 0)
        {
            var rel = Ensure(world, who, other, hours);
            if (side.Affection != 0) rel.Shift(RelationshipAxis.Affection, side.Affection * fraction);
            if (side.Trust != 0) rel.Shift(RelationshipAxis.Trust, side.Trust * fraction);
            if (side.Respect != 0) rel.Shift(RelationshipAxis.Respect, side.Respect * fraction);
        }

        if (side.Needs is { } needs)
            foreach (var shift in needs)
                HomeLife.Add(world, who, shift.Need, shift.Amount * fraction, nowMs);
        if (side.Mood is { Count: > 0 } || side.Salience > 0)
        {
            double Get(string key) => side.Mood is { } m && m.TryGetValue(key, out var v) ? v : 0;
            var impact = new LifeEventImpact(side.Salience, Grief: Get("grief"), Fear: Get("fear"), Anger: Get("anger"), Joy: Get("joy"), Shame: Get("shame"));
            PsycheMechanic.Experience(world, who, LifeEventKind.Social, other.Id.Value, hours, fraction, impact);
        }
    }

    /// <summary>Registra no par (os dois lados) a última interação, o contato e a quem coube começar.</summary>
    private static void MarkPair(WorldState world, SocialInteractionDef def, Npc actor, Npc target, long nowMs, bool accepted)
    {
        long hours = nowMs / WorldMillis.PerHour;
        var a = Ensure(world, actor, target, hours);
        var b = Ensure(world, target, actor, hours);
        a.NoteSocial(def.Id, nowMs, accepted, actor: true);
        b.NoteSocial(def.Id, nowMs, accepted, actor: false);
        if (!accepted) return;
        a.MarkContact(hours);
        b.MarkContact(hours);
    }

    // ---------------- atividade conjunta ----------------

    /// <summary>As duas peças da casa para a atividade: a do convite e a do convidado (índices da mobília); nulo se faltam ou estão ocupadas.</summary>
    private static (long Building, int PieceA, int PieceB)? FindJoint(WorldState world, SocialCatalog catalog, SocialJoint joint, Npc actor, Npc target)
    {
        if (world.ObjectCatalog is not { } objects || PlayerGround.InsideBuilding(world, actor) is not { } id || PlayerGround.InsideBuilding(world, target) != id) return null;
        if (world.FindBuilding(new BuildingId(id)) is not { Position: not null } building) return null;
        var pieces = HomeFurniture.Of(building, objects);
        int a = Pick(world, objects, pieces, id, joint.Use, -1, actor, target);
        if (a < 0) return null;
        int b = Pick(world, objects, pieces, id, joint.PartnerUse, a, actor, target);
        return b < 0 ? null : (id, a, b);
    }

    private static int Pick(WorldState world, ObjectCatalog objects, IReadOnlyList<HomePiece> pieces, long building, string use, int notPiece, Npc actor, Npc target)
    {
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Spot is null || objects.Find(pieces[i].Id) is not { Uses: { } uses } || uses.FirstOrDefault(u => u.Id == use) is not { } def) continue;
            if (i == notPiece && def.Occupies) continue;
            if (def.Occupies && (ObjectUsage.OccupiedBy(world, building, i, actor) is { } who && who.Id != target.Id || ObjectUsage.OccupiedBy(world, building, i, target) is { } other && other.Id != actor.Id)) continue;
            return i;
        }

        return -1;
    }

    /// <summary>#300: o próximo trecho de uma atividade a dois já aceita (a sessão de ver TV junto, entre um trecho e outro): os dois voltam aos usos conjuntos sem novo convite, sem sorteio e sem
    /// repetir os laços e o humor do começo. Falha se a atividade não vale agora (alguém longe, ocupado, sem lugar).</summary>
    public static Result<SocialStart> Continue(WorldState world, TickContext ctx, Npc actor, Npc target, string id)
    {
        if (CatalogOf(world) is not { } catalog || catalog.Find(id) is not { Joint: { } joint } def) return Result<SocialStart>.Fail($"{PlayerCommands.NotFound} social: atividade conjunta desconhecida");
        long now = world.CurrentDate.TotalMilliseconds;
        SettleDue(world, ctx, actor);
        SettleDue(world, ctx, target);
        if (Unavailable(world, catalog, def, actor, target, now) is { } why) return Result<SocialStart>.Fail($"{PlayerCommands.Conflict} social: {why}");
        return StartJoint(world, ctx, catalog, def, joint, actor, target, now, fresh: false);
    }

    private static Result<SocialStart> StartJoint(WorldState world, TickContext ctx, SocialCatalog catalog, SocialInteractionDef def, SocialJoint joint, Npc actor, Npc target, long now, bool fresh = true, long jointMs = 0)
    {
        if (FindJoint(world, catalog, joint, actor, target) is not { } place) return Result<SocialStart>.Fail($"{PlayerCommands.Conflict} social: {Text(catalog, "noPlace", actor, target, "não há onde")}");
        var first = ObjectUsage.Begin(world, ctx, actor, place.Building, place.PieceA, joint.Use, jointMs);
        if (!first.IsSuccess) return Result<SocialStart>.Fail(first.Error!);
        var second = ObjectUsage.Begin(world, ctx, target, place.Building, place.PieceB, joint.PartnerUse, jointMs);
        if (!second.IsSuccess)
        {
            ObjectUsage.Stop(world, ctx, actor);
            return Result<SocialStart>.Fail(second.Error!);
        }

        if (fresh)
        {
            ApplyEffects(world, def.Effects, actor, target, 1.0, now, def.Id); // os laços e o humor da atividade valem ao começar; as necessidades do objeto sobem pelo uso, no tempo dele
            MarkPair(world, def, actor, target, now, accepted: true);
            MoodMechanic.OnSocial(world, def, actor, target, accepted: true, now); // #262
        }

        return Result<SocialStart>.Ok(new SocialStart(true, Format(def.Name, actor.Name, target.Name, 0, null), null));
    }
}
