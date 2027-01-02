using System.Runtime.CompilerServices;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>Um momento como a pessoa o vive agora: o nome já com quem causou, o peso total, quantas vezes empilhou e quanto falta (nulo = dura enquanto a condição valer).</summary>
public sealed record MomentView(string Id, string Name, string Emotion, double Weight, int Count, long? RemainingMs, string? Cause);

/// <summary>Um desejo ativo para o cliente: o texto já escrito (com o nome do alvo), o alvo, quando surgiu, quando expira e quantos pontos vale.</summary>
public sealed record WishView(string Id, string Text, long Other, /* id real, −1 sem alvo */ long SinceMs, long ExpiresMs, int Points);

/// <summary>#262: o humor da pessoa lido do motor: a nota e o rótulo (a mesma que pesa na aceitação social), a emoção dominante (nome, ícone e o rosto que o boneco desenha),
/// os momentos com causa e tempo, a aspiração com o próximo marco e os desejos. Só leitura.</summary>
public sealed record MoodView(
    int Score, string? Label, string Emotion, string EmotionName, string Icon, string? Face, string? Color, IReadOnlyList<MomentView> Moments,
    string? Aspiration, string? AspirationName, int Points, int Done, string? NextMilestone, int? NextMilestonePoints, IReadOnlyList<WishView> Wishes, IReadOnlyList<WishDone> Recent,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Reason = null);

/// <summary>#262: o mecanismo genérico de humor. Momentos nascem de gatilhos do catálogo (uso de objeto, ação, interação social, fato da vida) ou valem enquanto uma condição de
/// estado vale (sem guardar nada); somam à nota de humor (que a aceitação social já lê), dão a emoção dominante (rosto e postura), mudam o rendimento dos usos e a vontade de
/// iniciar interações. Desejos curtos nascem do estado e da aspiração (escolhida pela personalidade) e, cumpridos, dão pontos e um momento. Tudo determinístico (RNG semeado do
/// mundo, tempo de mundo), preguiçoso (expira na leitura, sem passo por tick) e no snapshot. O código não conhece nenhum momento, emoção ou desejo pelo nome.</summary>
public static class MoodMechanic
{
    private sealed record Index(MomentDef[] States, MomentDef[] Events);

    private static readonly ConditionalWeakTable<MoodCatalog, Index> Indexes = new();

    private static Index IndexOf(MoodCatalog c) => Indexes.GetValue(c, static m => new Index(
        m.Moments.Where(x => x.Trigger.Kind == "state").ToArray(), m.Moments.Where(x => x.Trigger.Kind != "state").ToArray()));

    public static MoodCatalog? CatalogOf(WorldState world) => world.ObjectCatalog?.Moods;

    // ---------------- gatilhos ----------------

    /// <summary>O uso do catálogo terminou por inteiro (<paramref name="useId"/>): dá os momentos do gatilho e cumpre os desejos que ele atende.</summary>
    /// <param name="share">#267: que fração do tempo do catálogo o uso durou de fato (1 = inteiro): comer à mesa com a barriga cheia dura um minuto e não rende momento nem desejo (<c>minShare</c>).</param>
    public static void OnUse(WorldState world, Npc npc, string useId, long ms, double share = 1)
    {
        if (CatalogOf(world) is not { } catalog) return;
        foreach (var def in IndexOf(catalog).Events)
            if (def.Trigger is { Kind: "use" } t && t.Use == useId && share >= (t.MinShare ?? 0)) Add(world, catalog, npc, def, ms, 0);
        Fulfill(world, catalog, npc, ms, w => w.Kind == "use" && w.Use == useId && share >= (w.MinShare ?? 0), other: 0);
    }

    /// <summary>#424: o uso terminou numa peça gasta ou quebrada cujo dado (<c>Wear</c>) dá o momento <paramref name="momentId"/> (gatilho <c>wear</c>: o banho frio do chuveiro queimado).</summary>
    public static void OnWear(WorldState world, Npc npc, string momentId, long ms)
    {
        if (CatalogOf(world) is { } catalog && catalog.Moment(momentId) is { Trigger.Kind: "wear" } def) Add(world, catalog, npc, def, ms, 0);
    }

    /// <summary>Uma ação do motor concluída (dormir, comer): momentos e desejos pelo nome da ação.</summary>
    public static void OnAction(WorldState world, Npc npc, ActionType action, long ms, double bed = 0)
    {
        if (CatalogOf(world) is { } catalog) OnAction(world, catalog, npc, action, ms, bed);
    }

    // #153: à parte, para o mundo sem catálogo não criar o objeto da captura a cada ação concluída
    private static void OnAction(WorldState world, MoodCatalog catalog, Npc npc, ActionType action, long ms, double bed)
    {
        string name = action.ToString();
        foreach (var def in IndexOf(catalog).Events)
            if (def.Trigger is { Kind: "action" } t && t.Action == name && bed >= (t.MinBed ?? 0)) Add(world, catalog, npc, def, ms, 0);
        Fulfill(world, catalog, npc, ms, w => w.Kind == "action" && w.Action == name, other: 0);
    }

    /// <summary>Uma interação social do catálogo acabou aceita ou foi recusada: cada lado ganha os momentos do papel dele, com a outra pessoa como causa; só a aceita cumpre desejos.</summary>
    public static void OnSocial(WorldState world, SocialInteractionDef social, Npc actor, Npc target, bool accepted, long ms)
    {
        if (CatalogOf(world) is not { } catalog) return;
        string result = accepted ? "accepted" : "refused";
        foreach (var def in IndexOf(catalog).Events)
        {
            if (def.Trigger is not { Kind: "social" } t || t.Result != result) continue;
            if (t.Interaction is not null && t.Interaction != social.Id) continue;
            if (t.Category is not null && t.Category != social.Category) continue;
            if (t.Side is null or "both" or "actor" && Lives(actor, t.Needs, ms)) Add(world, catalog, actor, def, ms, target.Id.Value + 1); // quem causou, como id + 1 (0 = ninguém; o primeiro NPC tem id 0)
            if (t.Side is null or "both" or "target" && Lives(target, t.Needs, ms)) Add(world, catalog, target, def, ms, actor.Id.Value + 1);
        }

        if (!accepted) return;
        bool Matches(WishFulfill w) => w.Kind == "social" && (w.Interaction is null || w.Interaction == social.Id) && (w.Category is null || w.Category == social.Category)
            && (w.Interaction is not null || w.Category is not null);
        Fulfill(world, catalog, actor, ms, Matches, target.Id.Value + 1);
        Fulfill(world, catalog, target, ms, Matches, actor.Id.Value + 1);
    }

    /// <summary>#268: <paramref name="npc"/> vive o momento <paramref name="needs"/> agora? Sem exigência (<c>null</c>) vale sempre.</summary>
    internal static bool Lives(Npc npc, string? needs, long ms)
    {
        if (needs is null) return true;
        if (npc.Moods is not { } state) return false;
        foreach (var m in state.Moments)
            if (m.Id == needs && m.UntilMs > ms) return true;
        return false;
    }

    /// <summary>Um fato da vida (<see cref="LifeEventKind"/>) viveu: os momentos do gatilho <c>life</c>.</summary>
    public static void OnLife(WorldState world, Npc npc, LifeEventKind kind, long other)
    {
        if (kind == LifeEventKind.Social || CatalogOf(world) is not { } catalog) return;
        string name = kind.ToString();
        long ms = world.CurrentDate.TotalMilliseconds;
        foreach (var def in IndexOf(catalog).Events)
            if (def.Trigger is { Kind: "life" } t && t.Life == name) Add(world, catalog, npc, def, ms, other != 0 ? other + 1 : 0);
    }

    // ---------------- momentos ----------------

    /// <summary>#267: quantas repetições seguidas (com o momento ainda vivo) o <c>falloff</c> conta.</summary>
    private const int MaxRepeats = 6;

    /// <summary>#267: o peso do momento com <paramref name="count"/> ocorrências: empilha (soma) ou, com <c>falloff</c> menor que 1, cada repetição vale esse tanto da anterior.</summary>
    internal static double WeightOf(MomentDef def, int count) =>
        def.Stack ? def.Weight * count : def.Falloff < 1 && count > 1 ? def.Weight * Repeated(def.Falloff, count - 1) : def.Weight;

    /// <summary>Potência inteira só com multiplicação (a <c>Math.Pow</c> da plataforma não entra no estado do mundo).</summary>
    private static double Repeated(double factor, int times)
    {
        double value = 1;
        for (int i = 0; i < times; i++) value *= factor;
        return value;
    }

    /// <summary>Quantas vezes os efeitos do momento valem (só o que empilha multiplica; repetir com <c>falloff</c> não).</summary>
    private static int Times(MomentDef def, int count) => def.Stack ? count : 1;

    private static void Add(WorldState world, MoodCatalog catalog, Npc npc, MomentDef def, long ms, long other)
    {
        if (!npc.IsAlive) return;
        var state = npc.Moods ?? MoodState.Empty;
        var list = new List<MomentInstance>(state.Moments.Count + 1);
        bool found = false;
        long until = ms + def.DurationMin * 60_000L;
        foreach (var m in state.Moments)
        {
            if (m.UntilMs <= ms) continue;
            if (m.Id == def.Id)
            {
                found = true;
                int count = def.Stack ? Math.Min(Math.Max(2, def.MaxStack), m.Count + 1) : def.Falloff < 1 ? Math.Min(m.Count + 1, MaxRepeats) : 1; // #267: repetir o mesmo momento vale cada vez menos
                list.Add(new MomentInstance(def.Id, until, count, other != 0 ? other : m.Other));
            }
            else list.Add(m);
        }

        if (!found) list.Add(new MomentInstance(def.Id, until, 1, other));
        while (list.Count > catalog.Rules.MaxMoments)
        {
            int soonest = 0;
            for (int i = 1; i < list.Count; i++)
                if (list[i].UntilMs < list[soonest].UntilMs) soonest = i;
            list.RemoveAt(soonest);
        }

        list.Sort(static (a, b) => string.CompareOrdinal(a.Id, b.Id));
        npc.SetMoods(state with { Moments = list });
    }

    /// <summary>#279: o momento <paramref name="id"/> está vivo agora (de evento ainda dentro do prazo, ou de estado cuja condição vale)? Sem montar a lista de momentos (o plano pergunta a cada despertar).</summary>
    public static bool HasMoment(WorldState world, Npc npc, string id, long ms)
    {
        if (CatalogOf(world) is not { } catalog) return false;
        if (npc.Moods is { } state)
            foreach (var m in state.Moments)
                if (m.Id == id && m.UntilMs > ms && catalog.Moment(m.Id) is not null) return true;
        foreach (var def in IndexOf(catalog).States)
            if (def.Id == id && StateHolds(world, npc, def.Trigger, ms)) return true;
        return false;
    }

    /// <summary>Os momentos de agora: os de evento ainda vivos e os de estado cuja condição vale. Vazio sem catálogo.</summary>
    public static IReadOnlyList<MomentView> Moments(WorldState world, Npc npc, long ms)
    {
        if (CatalogOf(world) is not { } catalog) return [];
        var list = new List<MomentView>();
        if (npc.Moods is { } state)
            foreach (var m in state.Moments)
            {
                if (m.UntilMs <= ms || catalog.Moment(m.Id) is not { } def) continue;
                list.Add(ViewOf(world, npc.Sex, def, m.Count, m.UntilMs - ms, m.Other));
            }

        foreach (var def in IndexOf(catalog).States)
            if (StateHolds(world, npc, def.Trigger, ms)) list.Add(ViewOf(world, npc.Sex, def, 1, null, 0));
        list.Sort(static (a, b) => Math.Abs(b.Weight).CompareTo(Math.Abs(a.Weight)) is var c and not 0 ? c : string.CompareOrdinal(a.Id, b.Id));
        return list;
    }

    private static MomentView ViewOf(WorldState world, Sex sex, MomentDef def, int count, long? remaining, long other)
    {
        string? cause = null;
        string name = def.NameFor(sex); // #534: "Aliviada", "Elogiada por {other}" para a mulher, pelo dado
        if (name.Contains("{other}", StringComparison.Ordinal))
        {
            cause = other != 0 && world.FindNpc(new NpcId(other - 1)) is { } who ? who.Name : "alguém";
            name = name.Replace("{other}", cause, StringComparison.Ordinal);
        }

        return new MomentView(def.Id, name, def.Emotion, WeightOf(def, count), count, remaining, cause);
    }

    private static bool StateHolds(WorldState world, Npc npc, MomentTrigger t, long ms)
    {
        double? value = t.Ambient is not null ? RoomBeauty.Ambient(world, npc, t.Ambient) : t.Symptom is not null ? BodySymptoms.Intensity(world, npc, t.Symptom, ms)
            : t.Clothes is not null ? Wardrobe.Measure(world, npc, t.Clothes, ms) : t.Need is null ? null : HomeLife.Value(world, npc, t.Need, ms); // #264: ambiente = o cômodo onde está; #320: o sintoma de agora; #316: a roupa vestida
        if (value is not { } v) return false;
        return (t.Below is null || v < t.Below) && (t.Above is null || v >= t.Above);
    }

    /// <summary>A soma dos pesos dos momentos de agora (para a nota de humor); 0 sem catálogo. #267: com <c>emotionCap</c>, a soma de cada emoção tem teto (felicidade não empilha sem fim).</summary>
    public static double Sum(WorldState world, Npc npc, long ms)
    {
        if (CatalogOf(world) is not { } catalog) return 0;
        double cap = catalog.Rules.EmotionCap;
        if (cap <= 0)
        {
            double plain = 0;
            if (npc.Moods is { } live)
                foreach (var m in live.Moments)
                    if (m.UntilMs > ms && catalog.Moment(m.Id) is { } def) plain += WeightOf(def, m.Count);
            foreach (var def in IndexOf(catalog).States)
                if (StateHolds(world, npc, def.Trigger, ms)) plain += def.Weight;
            return plain;
        }

        var per = catalog.Emotions.Count <= 32 ? stackalloc double[catalog.Emotions.Count] : new double[catalog.Emotions.Count];
        double rest = 0; // emoção que o catálogo não lista: sem teto
        if (npc.Moods is { } state)
            foreach (var m in state.Moments)
                if (m.UntilMs > ms && catalog.Moment(m.Id) is { } def) Put(catalog, per, ref rest, def, WeightOf(def, m.Count));
        foreach (var def in IndexOf(catalog).States)
            if (StateHolds(world, npc, def.Trigger, ms)) Put(catalog, per, ref rest, def, def.Weight);
        double sum = rest;
        for (int i = 0; i < per.Length; i++) sum += Math.Clamp(per[i], -cap, cap);
        return sum;
    }

    private static void Put(MoodCatalog catalog, Span<double> per, ref double rest, MomentDef def, double weight)
    {
        for (int i = 0; i < catalog.Emotions.Count; i++)
            if (catalog.Emotions[i].Id == def.Emotion) { per[i] += weight; return; }
        rest += weight;
    }

    /// <summary>#267: a nota de humor acompanha a emoção dominante: cada emoção pode pedir uma faixa (<c>scoreMin</c>/<c>scoreMax</c>), então "Irritado" não convive com "Radiante 100".</summary>
    public static double Band(WorldState world, Npc npc, long ms, double score) => Band(EmotionOf(world, npc, ms), score);

    internal static double Band(MoodEmotion? emotion, double score)
    {
        if (emotion is null) return score;
        if (emotion.ScoreMax is { } max) score = Math.Min(score, max);
        if (emotion.ScoreMin is { } min) score = Math.Max(score, min);
        return score;
    }

    /// <summary>#267: os pontos que os momentos de agora movem a nota: linear, ou, com <c>scoreSwing</c>, por uma curva suave que nunca passa dessa amplitude.</summary>
    public static double ScoreShift(WorldState world, Npc npc, long ms)
    {
        if (CatalogOf(world) is not { } catalog) return 0;
        double raw = catalog.Rules.ScorePerWeight * Sum(world, npc, ms), swing = catalog.Rules.ScoreSwing;
        if (swing <= 0) return raw;
        double e = DeterministicMath.Exp(2 * Math.Clamp(raw / swing, -20, 20)); // tanh x = (e^2x - 1) / (e^2x + 1), sem a libm da plataforma
        return swing * (e - 1) / (e + 1);
    }

    // ---------------- emoção dominante ----------------

    /// <summary>A emoção dominante: a de maior força entre os momentos (|peso| × vezes) e a emoção da psique ligada (<c>psyche</c> × peso da psique); nula se nada passa do mínimo
    /// e o catálogo não tem emoção de calma.</summary>
    public static MoodEmotion? EmotionOf(WorldState world, Npc npc, long ms)
    {
        if (CatalogOf(world) is not { } catalog) return null;
        if (catalog.Emotions.Count == 0) return null;
        var strength = new double[catalog.Emotions.Count];
        if (npc.Moods is { } state)
            foreach (var m in state.Moments)
                if (m.UntilMs > ms && catalog.Moment(m.Id) is { } def) Strengthen(catalog, strength, def, m.Count);
        foreach (var def in IndexOf(catalog).States)
            if (StateHolds(world, npc, def.Trigger, ms)) Strengthen(catalog, strength, def, 1);
        if (npc.Psyche is not null)
        {
            var affect = PsycheMechanic.AffectOf(world, npc, ms / WorldMillis.PerHour);
            for (int i = 0; i < catalog.Emotions.Count; i++)
                if (catalog.Emotions[i].Psyche is { } p && Enum.TryParse<Emotion>(p, true, out var e)) strength[i] += catalog.Rules.PsycheWeight * affect.Of(e);
        }

        int best = -1;
        double top = catalog.Rules.EmotionMin;
        for (int i = 0; i < strength.Length; i++)
            if (strength[i] >= top && (best < 0 || strength[i] > strength[best])) (best, top) = (i, strength[i]);
        return best >= 0 ? catalog.Emotions[best] : catalog.Rules.Calm is { } calm ? catalog.Emotion(calm) : null;
    }

    private static void Strengthen(MoodCatalog catalog, double[] strength, MomentDef def, int count)
    {
        for (int i = 0; i < catalog.Emotions.Count; i++)
            if (catalog.Emotions[i].Id == def.Emotion) { strength[i] += Math.Abs(WeightOf(def, count)); return; }
    }

    /// <summary>O rosto que o boneco desenha pelo humor (emoção da psique que o cliente sabe mostrar), ou nulo. Só quando a psique não manda nenhuma.</summary>
    public static string? FaceOf(WorldState world, Npc npc, long ms) => CatalogOf(world) is null ? null : EmotionOf(world, npc, ms)?.Face;

    // ---------------- efeitos ----------------

    /// <summary>O quanto os momentos de agora multiplicam o que um uso de objeto entrega (1 = nada).</summary>
    public static double UseRate(WorldState world, Npc npc, long ms)
    {
        if (CatalogOf(world) is not { } catalog) return 1;
        double rate = 1;
        if (npc.Moods is { } state)
            foreach (var m in state.Moments)
                if (m.UntilMs > ms && catalog.Moment(m.Id) is { Effects: { } fx }) for (int k = 0; k < Times(catalog.Moment(m.Id)!, m.Count); k++) rate *= fx.UseRate;
        foreach (var def in IndexOf(catalog).States)
            if (def.Effects is { } fx && StateHolds(world, npc, def.Trigger, ms)) rate *= fx.UseRate;
        return Math.Clamp(rate, 0.5, 2);
    }

    /// <summary>O quanto os momentos de agora multiplicam a vontade de iniciar interações da <paramref name="category"/> (1 = nada).</summary>
    public static double SocialBias(WorldState world, Npc npc, string category, long ms)
    {
        if (CatalogOf(world) is not { } catalog) return 1;
        double bias = 1;
        if (npc.Moods is { } state)
            foreach (var m in state.Moments)
                if (m.UntilMs > ms && catalog.Moment(m.Id) is { Effects.SocialBias: { } map } && map.TryGetValue(category, out var f)) for (int k = 0; k < Times(catalog.Moment(m.Id)!, m.Count); k++) bias *= f;
        foreach (var def in IndexOf(catalog).States)
            if (def.Effects?.SocialBias is { } map && map.TryGetValue(category, out var f) && StateHolds(world, npc, def.Trigger, ms)) bias *= f;
        return Math.Clamp(bias, 0.1, 5);
    }

    // ---------------- aspiração e desejos ----------------

    /// <summary>A aspiração da pessoa: a que mais combina com a personalidade (soma de peso × (traço − 50)/50; empate pela ordem do catálogo). Sem estado guardado.</summary>
    public static AspirationDef? AspirationOf(WorldState world, Npc npc)
    {
        if (CatalogOf(world) is not { Aspirations.Count: > 0 } catalog) return null;
        // a conta só muda se a personalidade (imutável: trocá-la cria outro registro) ou o catálogo mudam: lembra o resultado
        if (Chosen.TryGetValue(npc, out var cached) && ReferenceEquals(cached.Personality, npc.Personality) && ReferenceEquals(cached.Catalog, catalog)) return cached.Aspiration;
        AspirationDef? best = null;
        double top = double.NegativeInfinity;
        foreach (var a in catalog.Aspirations)
        {
            double score = 0;
            foreach (var (trait, weight) in a.Affinity) score += weight * (SocialInteractions.TraitOf(npc.Personality, trait) - 50) / 50.0;
            if (score > top) (top, best) = (score, a);
        }

        Chosen.Remove(npc);
        Chosen.Add(npc, new Choice(npc.Personality, catalog, best));
        return best;
    }

    private sealed record Choice(Personality Personality, MoodCatalog Catalog, AspirationDef? Aspiration);

    private static readonly ConditionalWeakTable<Npc, Choice> Chosen = new();

    /// <summary>De hora em hora (só quem tem necessidades do catálogo): tira o que venceu, cumpre desejos de estado, deixa expirar os velhos e sorteia os que faltam.</summary>
    public static void Hourly(WorldState world, Npc npc, long ms)
    {
        if (CatalogOf(world) is not { } catalog || !npc.IsAlive) return;
        // quem ninguém conduz é revisto a cada poucas horas (a conta é a mesma para todos; só o instante muda): o que venceu já não aparece na leitura, então atrasar o
        // descarte e o sorteio não muda nada que se veja; o corpo do jogador é revisto a toda hora
        if (npc.ControllerId is null && (ms / WorldMillis.PerHour + npc.Id.Value) % RefillEveryHours != 0) return;
        Prune(world, catalog, npc, ms);
        if (npc.Moods is { } state)
            foreach (var wish in state.Wishes) // só quem tem desejo de estado paga a conta
                if (catalog.Wish(wish.Id) is { Fulfill: { Kind: "state", Need: { } need, Above: { } above } } && (HomeLife.Value(world, npc, need, ms) ?? 0) >= above)
                {
                    Complete(world, catalog, npc, wish, catalog.Wish(wish.Id)!, ms);
                    break;
                }

        Refill(world, catalog, npc, ms);
    }

    private static void Prune(WorldState world, MoodCatalog catalog, Npc npc, long ms)
    {
        if (npc.Moods is not { } state) return;
        long life = catalog.Rules.WishHours * WorldMillis.PerHour;
        bool stale = false;
        foreach (var m in state.Moments)
            if (m.UntilMs <= ms) { stale = true; break; }
        if (!stale)
            foreach (var w in state.Wishes)
                if (Gone(world, catalog, npc, w, ms, life)) { stale = true; break; }
        if (!stale) return; // nada venceu: nada é alocado nem escrito
        var moments = state.Moments.Where(m => m.UntilMs > ms).ToList();
        var wishes = state.Wishes.Where(w => !Gone(world, catalog, npc, w, ms, life)).ToList();
        npc.SetMoods(state with { Moments = moments, Wishes = wishes });
    }

    private static bool Gone(WorldState world, MoodCatalog catalog, Npc npc, WishInstance w, long ms, long life) =>
        ms - w.SinceMs >= life || catalog.Wish(w.Id) is not { } def || Lapsed(world, npc, def, ms) || (w.Other != 0 && world.FindNpc(new NpcId(w.Other - 1)) is not { IsAlive: true });

    /// <summary>#318: o desejo <c>onlyWhile</c> cujo estado de origem passou ("dormir abraçado" de quem já descansou) não se cumpre nem puxa interação; some na próxima poda.</summary>
    private static bool Lapsed(WorldState world, Npc npc, WishDef def, long ms) => def.OnlyWhile && !WhenHolds(world, npc, def.When, ms);

    private static void Refill(WorldState world, MoodCatalog catalog, Npc npc, long ms)
    {
        var state = npc.Moods ?? MoodState.Empty;
        int free = catalog.Rules.WishSlots - state.Wishes.Count;
        if (free <= 0 || catalog.Wishes.Count == 0) return;
        long hour = ms / WorldMillis.PerHour;
        List<(WishDef Def, long Other, double Weight)>? pool = null;
        AspirationDef? aspiration = null;
        bool aspirationRead = false;
        foreach (var w in catalog.Wishes)
        {
            if (!WhenHolds(world, npc, w.When, ms) || Has(state, w.Id)) continue;
            long other = 0;
            if (w.Target is not null && (other = TargetOf(world, npc, w.Target, hour)) == 0) continue;
            if (!aspirationRead) { aspiration = AspirationOf(world, npc); aspirationRead = true; }
            double weight = w.Weight * (aspiration is not null && w.Aspirations?.Contains(aspiration.Id) == true ? catalog.Rules.AspirationBoost : 1);
            if (weight > 0) (pool ??= []).Add((w, other, weight));
        }

        if (pool is null) return; // nada pede nada agora: sem sorteio, sem escrita
        if (catalog.Rules.WishDailyPool > 0)
        {
            var today = DailyWishes(world, catalog, npc, ms);
            pool.RemoveAll(p => !today.Contains(p.Def.Id) || ColdDown(catalog, state, p.Def.Id, ms));
            if (pool.Count == 0) return;
        }

        var rng = world.Rng.OneShot($"wish-{npc.Id.Value}-{hour}");
        var wishes = state.Wishes.ToList();
        for (int slot = 0; slot < free && pool.Count > 0; slot++)
        {
            double pick = rng.NextDouble() * pool.Sum(p => p.Weight);
            int at = pool.Count - 1;
            for (int i = 0; i < pool.Count; i++)
            {
                pick -= pool[i].Weight;
                if (pick < 0) { at = i; break; }
            }

            wishes.Add(new WishInstance(pool[at].Def.Id, pool[at].Other, ms));
            pool.RemoveAt(at);
        }

        npc.SetMoods(state with { Wishes = wishes.OrderBy(w => w.SinceMs).ThenBy(w => w.Id, StringComparer.Ordinal).ToList() });
    }

    /// <summary>#267: os desejos do catálogo que valem hoje para a pessoa: <c>wishDailyPool</c> deles, embaralhados pelo RNG do mundo com o dia e a pessoa (desejos novos a cada dia).</summary>
    internal static HashSet<string> DailyWishes(WorldState world, MoodCatalog catalog, Npc npc, long ms)
    {
        long day = ms / ((long)world.Calendar.HoursPerDay * WorldMillis.PerHour);
        var rng = world.Rng.OneShot($"wishday-{npc.Id.Value}-{day}");
        var ids = catalog.Wishes.Select(w => w.Id).ToList();
        for (int i = ids.Count - 1; i > 0; i--)
        {
            int j = (int)(rng.NextDouble() * (i + 1));
            (ids[i], ids[j]) = (ids[j], ids[i]);
        }

        return ids.Take(catalog.Rules.WishDailyPool).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>#267: o desejo foi cumprido há menos que <c>wishCooldownHours</c>: ainda não volta.</summary>
    private static bool ColdDown(MoodCatalog catalog, MoodState state, string id, long ms)
    {
        if (catalog.Rules.WishCooldownHours <= 0 || state.Recent is not { } recent) return false;
        foreach (var done in recent)
            if (done.Id == id && ms - done.AtMs < catalog.Rules.WishCooldownHours * WorldMillis.PerHour) return true;
        return false;
    }

    /// <summary>Horas entre uma tentativa de sortear desejos e a seguinte para quem ninguém conduz (a conta é a mesma para todos; só o instante muda).</summary>
    private const int RefillEveryHours = 4;

    private static bool Has(MoodState state, string id)
    {
        foreach (var w in state.Wishes)
            if (w.Id == id) return true;
        return false;
    }

    private static bool WhenHolds(WorldState world, Npc npc, WishWhen? when, long ms)
    {
        if (when is null) return true;
        if (when.Spouse is { } wantSpouse && wantSpouse != (npc.Spouse is { } s && world.FindNpc(s) is { IsAlive: true })) return false;
        if (when.Need is null) return true;
        if (HomeLife.Value(world, npc, when.Need, ms) is not { } v) return false;
        return (when.Below is null || v < when.Below) && (when.Above is null || v >= when.Above);
    }

    private static long TargetOf(WorldState world, Npc npc, string target, long hour)
    {
        if (target == "spouse") return npc.Spouse is { } s && world.FindNpc(s) is { IsAlive: true, City: var c } && c == npc.City ? s.Value + 1 : 0;
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home) return 0;
        int count = 0;
        foreach (var id in home.Members)
            if (id != npc.Id && world.FindNpc(id) is { IsAlive: true }) count++;
        if (count == 0) return 0;
        long want = (npc.Id.Value + hour) % count, seen = 0, best = 0;
        foreach (var id in home.Members.OrderBy(m => m.Value)) // quem, entre os da casa, gira com a hora (determinístico)
            if (id != npc.Id && world.FindNpc(id) is { IsAlive: true } && seen++ == want) { best = id.Value + 1; break; }
        return best;
    }

    /// <summary>#279: há um desejo vivo que se cumpre por uma interação social (abraçar, elogiar, conversar)?</summary>
    internal static bool HasSocialWish(WorldState world, Npc npc, long ms)
    {
        if (CatalogOf(world) is not { } catalog || npc.Moods is not { Wishes.Count: > 0 } state) return false;
        foreach (var w in state.Wishes)
            if (ms - w.SinceMs < catalog.Rules.WishHours * WorldMillis.PerHour && catalog.Wish(w.Id) is { Fulfill.Kind: "social" } def && !Lapsed(world, npc, def, ms)) return true;
        return false;
    }

    /// <summary>#279: um desejo vivo se cumpre com esta interação, com esta pessoa (ou com qualquer uma, se o desejo não tem alvo)? <paramref name="otherNpc"/> nulo: com alguém, seja quem for.</summary>
    internal static bool WishesInteraction(WorldState world, Npc npc, string interaction, long? otherNpc, long ms)
    {
        if (CatalogOf(world) is not { } catalog || npc.Moods is not { Wishes.Count: > 0 } state) return false;
        for (int i = 0; i < state.Wishes.Count; i++) // #583: por índice: a iniciativa pergunta por par e por interação, e o foreach da interface aloca a cada vez
            if (state.Wishes[i] is var w && ms - w.SinceMs < catalog.Rules.WishHours * WorldMillis.PerHour && (w.Other == 0 || otherNpc is not { } id || w.Other == id + 1) && catalog.Wish(w.Id) is { Fulfill: { Kind: "social" } f } def && f.Interaction == interaction && !Lapsed(world, npc, def, ms)) return true;
        return false;
    }

    /// <summary>Cumpre os desejos ativos cujo critério <paramref name="matches"/> atende; <paramref name="other"/> é a pessoa do fato (0 = sem pessoa): um desejo com alvo só vale com ela.</summary>
    private static void Fulfill(WorldState world, MoodCatalog catalog, Npc npc, long ms, Func<WishFulfill, bool> matches, long other)
    {
        if (npc.Moods is not { Wishes.Count: > 0 } state) return;
        foreach (var w in state.Wishes)
        {
            if (ms - w.SinceMs >= catalog.Rules.WishHours * WorldMillis.PerHour || catalog.Wish(w.Id) is not { } def || !matches(def.Fulfill) || Lapsed(world, npc, def, ms)) continue; // desejo vencido (ou passado, #318) não se cumpre
            if (w.Other != 0 && w.Other != other) continue;
            Complete(world, catalog, npc, w, def, ms);
            return; // um por fato; o próximo fato cumpre o seguinte
        }
    }

    private static void Complete(WorldState world, MoodCatalog catalog, Npc npc, WishInstance wish, WishDef def, long ms)
    {
        var state = npc.Moods!;
        int gain = def.Points > 0 ? def.Points : catalog.Rules.WishPoints;
        var recent = new List<WishDone> { new(def.Id, WishText(world, npc.Sex, def, wish.Other), ms, gain) };
        int before = state.Points, after = before + gain;
        if (AspirationOf(world, npc) is { } aspiration)
            foreach (var m in aspiration.Milestones)
                if (before < m.Points && after >= m.Points)
                {
                    recent.Add(new WishDone("milestone", m.NameFor(npc.Sex), ms, 0, true));
                    if (m.Moment is not null && catalog.Moment(m.Moment) is { } md) Add(world, catalog, npc, md, ms, 0);
                }

        state = npc.Moods ?? state;
        recent.AddRange(state.Recent ?? []);
        npc.SetMoods(state with { Wishes = state.Wishes.Where(x => x != wish).ToList(), Points = after, Done = state.Done + 1, Recent = recent.Take(8).ToList() });
        string? reward = def.Reward ?? catalog.Rules.RewardMoment;
        if (reward is not null && catalog.Moment(reward) is { } rd) Add(world, catalog, npc, rd, ms, wish.Other);
    }

    private static string WishText(WorldState world, Sex sex, WishDef def, long other) =>
        def.TextFor(sex).Replace("{other}", other != 0 && world.FindNpc(new NpcId(other - 1)) is { } who ? who.Name : "alguém", StringComparison.Ordinal);

    /// <summary>Os desejos ativos para o cliente (<c>Other</c>: o id real do alvo, −1 sem alvo), em ordem de surgimento.</summary>
    public static IReadOnlyList<WishView> Wishes(WorldState world, Npc npc, long ms)
    {
        if (CatalogOf(world) is not { } catalog || npc.Moods is not { Wishes.Count: > 0 } state) return [];
        var list = new List<WishView>(state.Wishes.Count);
        foreach (var w in state.Wishes)
            if (catalog.Wish(w.Id) is { } def && ms - w.SinceMs < catalog.Rules.WishHours * WorldMillis.PerHour)
                list.Add(new WishView(def.Id, WishText(world, npc.Sex, def, w.Other), w.Other - 1, w.SinceMs, w.SinceMs + catalog.Rules.WishHours * WorldMillis.PerHour, def.Points > 0 ? def.Points : catalog.Rules.WishPoints));
        return list;
    }

    /// <summary>O humor completo da pessoa para a ficha; nulo sem catálogo de humor.</summary>
    public static MoodView? ViewOf(WorldState world, Npc npc, long ms)
    {
        if (CatalogOf(world) is not { } catalog) return null;
        var emotion = EmotionOf(world, npc, ms);
        var shaken = SocialInteractions.Shaken(world, npc, ms);
        var look = shaken is null ? null : world.ObjectCatalog?.Social?.Mood?.StruckLook;
        int score;
        string? label = null;
        if (world.ObjectCatalog?.Social is { } social) (score, label) = SocialInteractions.Mood(world, social, npc, ms);
        else score = (int)Math.Round(Math.Clamp(Band(world, npc, ms, 50 + ScoreShift(world, npc, ms)), 0, 100));
        var aspiration = AspirationOf(world, npc);
        int points = npc.Moods?.Points ?? 0;
        var next = aspiration?.Milestones.Where(m => m.Points > points).OrderBy(m => m.Points).FirstOrDefault();
        var moments = Moments(world, npc, ms);
        // #534: a emoção, os momentos, o marco e os desejos no gênero da pessoa, pelo dado ("Tranquila", "Sábia da casa")
        return new MoodView(score, shaken?.LabelFor(npc.Sex) ?? label, emotion?.Id ?? "", shaken?.LabelFor(npc.Sex) ?? emotion?.NameFor(npc.Sex) ?? "", look?.Icon ?? emotion?.Icon ?? "", look?.Face ?? emotion?.Face, look?.Color ?? emotion?.Color, moments,
            aspiration?.Id, aspiration?.Name, points, npc.Moods?.Done ?? 0, next?.NameFor(npc.Sex), next?.Points, Wishes(world, npc, ms), npc.Moods?.Recent ?? [],
            shaken is null ? ReasonOf(world, catalog, npc, emotion, score, moments, ms) : null); // #1426: o golpe é a causa: a fome não explica quem acabou de apanhar
    }

    /// <summary>#273: a causa principal do humor, lida do motor (o cliente não a inventa): o momento mais pesado da emoção dominante; senão o mais pesado do lado da nota (ruim: negativo); senão a necessidade mais baixa
    /// abaixo de <c>NeedReasonBelow</c>, no texto de <c>NeedReason</c> do dado ("{need} baixa ({value}%)"). Nulo se nada explica.</summary>
    private static string? ReasonOf(WorldState world, MoodCatalog catalog, Npc npc, MoodEmotion? emotion, int score, IReadOnlyList<MomentView> moments, long ms)
    {
        bool bad = score < 50;
        MomentView? best = null;
        foreach (var m in moments) // já em ordem do mais pesado
            if (emotion is not null && m.Emotion == emotion.Id && m.Weight != 0) { best = m; break; }
        best ??= moments.FirstOrDefault(m => m.Weight != 0 && (m.Weight < 0) == bad);
        if (best is not null) return best.Name;
        if (bad && PullingDown(world, catalog, npc, emotion, ms) is { } pulled) return pulled;
        if (catalog.Rules.NeedReason is not { } text || HomeLife.Catalog(world) is not { } needs) return null;
        NeedDef? low = null;
        double lowest = catalog.Rules.NeedReasonBelow;
        foreach (var def in needs.Needs)
            if ((HomeLife.Value(world, npc, def.Id, ms) ?? 100) is var v && v < lowest) { lowest = v; low = def; }
        if (low is not null) return text.Replace("{need}", low.Name, StringComparison.Ordinal).Replace("{value}", ((int)Math.Round(lowest)).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        return LowestNeedReason(world, catalog, needs, npc, ms);
    }

    /// <summary>#275: o que mais puxa a nota para baixo, pelas mesmas parcelas da nota (<see cref="SocialInteractions.Mood"/>): a psique (peso da valência) ou uma necessidade (peso × (nível − 50) / 50). Se é a psique, o texto <c>PsycheReason</c>
    /// do dado com o nome da emoção; se é uma necessidade, o texto de <c>NeedReason</c> com o nome e o nível dela. Nulo sem dado, sem catálogo social ou sem parcela negativa.</summary>
    private static string? PullingDown(WorldState world, MoodCatalog catalog, Npc npc, MoodEmotion? emotion, long ms)
    {
        if (world.ObjectCatalog?.Social?.Mood is not { } mood || HomeLife.Catalog(world) is not { } needs) return null;
        double psyche = mood.ValenceWeight * PsycheMechanic.AffectOf(world, npc, ms / WorldMillis.PerHour).Valence;
        double worst = 0;
        string? needId = null;
        foreach (var term in mood.Needs)
            if (term.Weight * ((HomeLife.Value(world, npc, term.Need, ms) ?? 50) - 50) / 50.0 is var c && c < worst) { worst = c; needId = term.Need; }
        if (psyche < 0 && psyche <= worst && catalog.Rules.PsycheReason is { } psycheText)
            return psycheText.Replace("{emotion}", emotion?.NameFor(npc.Sex) ?? "", StringComparison.Ordinal).Trim();
        if (needId is not null && catalog.Rules.NeedReason is { } text && needs.Find(needId) is { } def && HomeLife.Value(world, npc, needId, ms) is { } level)
            return text.Replace("{need}", def.Name, StringComparison.Ordinal).Replace("{value}", ((int)Math.Round(level)).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        return null;
    }

    /// <summary>#274: nada pesa no momento e nenhuma necessidade passou da linha: a causa é a necessidade mais baixa de todas (as de sempre e as do catálogo), do texto de <c>NeedReasonLowest</c>. Nulo só sem texto no dado ou sem nenhuma necessidade.</summary>
    private static string? LowestNeedReason(WorldState world, MoodCatalog catalog, NeedCatalog needs, Npc npc, long ms)
    {
        if (catalog.Rules.NeedReasonLowest is not { } text) return null;
        string? name = null;
        double lowest = double.MaxValue;
        foreach (var id in NeedIds.Builtin.Concat(needs.Needs.Select(n => n.Id)))
        {
            if (HomeLife.Value(world, npc, id, ms) is not { } v || v >= lowest) continue;
            string? label = needs.Find(id)?.Name ?? (catalog.Rules.NeedNames is { } names && names.TryGetValue(id, out var given) ? given : null);
            if (label is null) continue;
            (lowest, name) = (v, label);
        }

        return name is null ? null : text.Replace("{need}", name, StringComparison.Ordinal).Replace("{value}", ((int)Math.Round(lowest)).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }
}
