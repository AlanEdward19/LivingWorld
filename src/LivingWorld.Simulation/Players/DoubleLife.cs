using System.Text.Json.Serialization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#1369: quem desconfia de quem ele é, ou já sabe, como o jogador o lê.</summary>
public sealed record SecretKnowerView(long Id, string Name, int Percent, bool Keeps);

/// <summary>#1369: a vida dupla como o jogador a lê: o nome do mascarado, se está com a máscara, quantos o veem neste instante sem saber quem é, quem sabe ou desconfia e a fama do nome.</summary>
public sealed record SecretView(string Persona, bool Masked, int Watchers, IReadOnlyList<SecretKnowerView> Known,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Nearest = null, string? Side = null, int Good = 0, int Bad = 0);

/// <summary>#1369: a identidade secreta, em qualquer mundo e para qualquer pessoa, com poder ou sem. Em casa se prepara um nome e uma máscara (<see cref="HiddenLife"/>); uma forma de poder com <c>Persona</c> no dado já é
/// uma. Quem o vê mascarado fala do mascarado, não da pessoa: o crime não leva a ela, nem a fama. Quem o vê usar o poder de cara limpa, ou trocar de roupa, passa a saber; quem o conhece bem e o vê mascarado de perto desconfia,
/// um pouco por dia; preso em flagrante, a máscara cai. Quem sabe guarda o segredo se gosta dele ou confia; senão conta, uma pessoa por dia, a quem mais gosta. A família de casa sabe desde sempre.</summary>
public static class DoubleLife
{
    public const string Kind = "persona", MaskVerb = "mask", UnmaskVerb = "unmask", ConfessVerb = "confess";

    internal const string Event = "secret";
    private const string See = "see", Tell = "tell";

    public const int MaxName = 30;

    /// <summary>Até onde (células) o rosto e o jeito se reconhecem, quanto o convívio denuncia por dia, no máximo, e o quanto pesa ouvir dizer.</summary>
    private const int FaceCells = 5, MostPerDay = 30, Hearsay = 50;

    /// <summary>De quanto gostar ou confiar basta para guardar o segredo.</summary>
    private const double Fond = 20, Trusts = 30;

    /// <summary>De quanto em quanto se confere quem olha: com o poder à mostra (voando, um carro nas mãos) e só andando de máscara.</summary>
    private const long LookMs = 2000, WalkLookMs = 60_000;

    private static readonly string[] VigilantNames = ["Sentinela", "Vigia", "Falcão"], OutlawNames = ["Vulto", "Corvo", "Lobo"];

    /// <summary>A forma de poder com que ele se esconde, ou nulo.</summary>
    private static PowerFormDescriptor? FormOf(WorldState world, Npc npc)
    {
        if (!world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { } carrier) return null;
        foreach (var (_, form) in PowerForms.All(world, carrier)) if (form.Persona is not null) return form;
        return null;
    }

    /// <summary>Como chamam o mascarado, ou nulo para quem só tem uma vida.</summary>
    public static string? NameOf(WorldState world, Npc npc) => world.DoubleLifeOf(npc.Id.Value)?.Name ?? FormOf(world, npc)?.Persona;

    /// <summary>Está com a cara do outro agora?</summary>
    public static bool Masked(WorldState world, Npc npc) => world.DoubleLives is not null && world.DoubleLifeOf(npc.Id.Value) is { Masked: true }
        || world.Extraordinary.Enabled && world.CarrierOf(npc.Id) is { Runtime.FormId: not null } carrier && PowerEffects.ActiveForm(world, carrier)?.Persona is not null;

    private static bool AtHome(Npc other, Npc npc) => other.Household is { } home && npc.Household == home;

    /// <summary>Sabe quem ele é: viu, soube, ou mora com ele.</summary>
    public static bool Knows(WorldState world, Npc npc, Npc other) => AtHome(other, npc) || world.DoubleLifeOf(npc.Id.Value) is { } life && (life.Public is not null && Read(life, other) || Of(world, npc, other.Id.Value) is { Percent: >= 100 });

    /// <summary>#1566: mora onde o jornal o disse, ou leu ou ouviu a notícia de fora.</summary>
    private static bool Read(HiddenLife life, Npc other)
    {
        if (life.Public!.Contains(other.City.Value)) return true;
        if (other.Psyche?.Heard is { } heard)
            for (int i = 0; i < heard.Count; i++) if (heard[i].What == LivingWorld.Domain.History.WorldEventKind.NewsPublished && heard[i].Who == life.Npc && heard[i].Tick >= life.PublicTick) return true;
        return false;
    }

    private static SecretKnower? Of(WorldState world, Npc npc, long id)
    {
        if (world.DoubleLifeOf(npc.Id.Value)?.Knowers is { } all)
            for (int i = 0; i < all.Count; i++) if (all[i].Npc == id) return all[i];
        return null;
    }

    /// <summary>Quem olha vê o mascarado e não sabe quem é?</summary>
    internal static bool Fools(WorldState world, Npc observer, Npc npc) => Masked(world, npc) && !Knows(world, npc, observer);

    /// <summary>A vida dupla gravada; quem só a tem pela forma de poder ganha o registro na primeira vez que é preciso.</summary>
    private static HiddenLife LifeOf(WorldState world, Npc npc) => world.DoubleLifeOf(npc.Id.Value) ?? new HiddenLife(npc.Id.Value, NameOf(world, npc) ?? npc.Name, HiddenLife.Vigilant);

    // --- preparar, vestir, tirar ---

    /// <summary>Por que este nome não serve, ou nulo.</summary>
    public static string? NameProblem(string? name) => name is null ? null : name.Trim().Length is < 2 or > MaxName || name.Any(c => char.IsControl(c) || c == '|') ? $"o nome tem de 2 a {MaxName} letras" : null;

    /// <summary>Passa a ter outra vida. Sem nome escolhido, o povo lhe dá um, com o nome da cidade.</summary>
    internal static void Begin(WorldState world, Npc npc, string side, string? name)
    {
        string[] some = side == HiddenLife.Outlaw ? OutlawNames : VigilantNames;
        string called = string.IsNullOrWhiteSpace(name) ? $"{some[npc.Id.Value % some.Length]} de {world.Cities.FirstOrDefault(c => c.Id == npc.City)?.Name ?? "longe"}" : name.Trim();
        world.SetDoubleLife(LifeOf(world, npc) with { Name = called, Side = side == HiddenLife.Outlaw ? HiddenLife.Outlaw : HiddenLife.Vigilant });
    }

    internal static void Offers(WorldState world, Npc npc, CellCoord at, BuildingId? inside, Household? household, List<InteractionOffer> offers)
    {
        if (npc.AgeYears(world.CurrentDate) < 12 || FormOf(world, npc) is not null) return; // a forma de poder já é a máscara dele
        if (world.DoubleLifeOf(npc.Id.Value) is { } life)
            offers.Add(Of(life.Name, [life.Masked ? new(UnmaskVerb, "Tirar a máscara", 0, null, false) : new(MaskVerb, "Vestir a máscara", 0, null, false)]));
        else if (household is not null && inside is not null && household.Dwelling == inside)
            offers.Add(Of("Vida dupla", [new(HiddenLife.Vigilant, "Virar vigilante mascarado", 0, null, false), new(HiddenLife.Outlaw, "Virar vilão mascarado", 0, null, false)]));

        InteractionOffer Of(string label, IReadOnlyList<OfferUse> uses) => new(Kind, npc.Id.Value, label, [.. uses.Select(u => u.Id)], at.X, at.Y, []) { Uses = uses };
    }

    /// <summary>O verbo do começo aceita o nome depois de dois-pontos: <c>vigilant:Nome</c>.</summary>
    internal static Result<string> Apply(WorldState world, TickContext ctx, Npc npc, string verb)
    {
        string[] asked = verb.Split(':', 2);
        if (asked[0] is HiddenLife.Vigilant or HiddenLife.Outlaw)
        {
            if (NameProblem(asked.Length > 1 && asked[1].Length > 0 ? asked[1] : null) is { } wrong) return Result<string>.Fail($"interact: {wrong}");
            Begin(world, npc, asked[0], asked.Length > 1 ? asked[1] : null);
            return Result<string>.Ok($"Agora existe {world.DoubleLifeOf(npc.Id.Value)!.Name}");
        }
        Wear(world, ctx, npc, asked[0] == MaskVerb);
        return Result<string>.Ok(asked[0] == MaskVerb ? $"Você é {world.DoubleLifeOf(npc.Id.Value)!.Name}" : $"Você voltou a ser {npc.Name}");
    }

    /// <summary>Veste ou tira a máscara: quem vê a troca sabe quem é.</summary>
    internal static void Wear(WorldState world, TickContext ctx, Npc npc, bool on)
    {
        if (world.DoubleLifeOf(npc.Id.Value) is not { } life || life.Masked == on) return;
        Seen(world, ctx, npc, changing: true);
        world.SetDoubleLife(LifeOf(world, npc) with { Masked = on });
        if (on) Look(world, ctx, npc);
    }

    /// <summary>#1505: some atrás do outro nome, ou volta a ser quem é: com a forma de poder que traz o nome, se tem uma e pode vesti-la; senão, com a máscara.</summary>
    internal static void Disguise(WorldState world, TickContext ctx, Npc npc, bool on)
    {
        if (world.Extraordinary.Enabled && world.CarrierOf(npc.Id) is { } carrier)
        {
            if (!on && carrier.Runtime?.FormId is { } worn && PowerForms.All(world, carrier).Any(f => f.Form.Id == worn && f.Form.Persona is not null) && !PowerWeakness.HoldsForm(carrier)) PowerForms.Leave(world, ctx, npc, "vontade");
            if (on && PowerForms.All(world, carrier).Select(f => f.Form).FirstOrDefault(f => f.Persona is not null && PowerForms.Refusal(world, ctx, npc, f.Id) is null) is { } suit
                && PowerForms.Switch(world, ctx, npc, suit.Id).IsSuccess) return;
        }
        Wear(world, ctx, npc, on);
    }

    // --- ser visto ---

    /// <summary>Alguém pode estar olhando: quem vê aprende, desconfia ou só fala do mascarado.</summary>
    /// <param name="changing">Trocou de roupa agora: quem viu a troca sabe, com máscara ou sem.</param>
    internal static void Seen(WorldState world, TickContext ctx, Npc npc, bool changing = false, PowerDescriptor? power = null)
    {
        if (NameOf(world, npc) is not { } name) return;
        bool masked = Masked(world, npc) && !changing;
        long day = ctx.CurrentTick / world.Calendar.HoursPerDay;
        foreach (var other in PowerWitness.Watching(world, npc))
        {
            if (other.Id == npc.Id || Knows(world, npc, other) || !HighSpeed.Follows(world, other, npc)) continue;
            if (changing && npc.ControllerId is null && world.Press is not null && !CaughtChanging(world, ctx, npc, other)) continue;
            if (!masked)
            {
                if (!changing && world.Press is not null && !Acquainted(world, npc, other)) continue; // #1566: um estranho guarda um rosto, não um nome
                Learn(world, ctx, npc, other, changing ? $"viu {npc.Name} virar {name}" : $"viu {npc.Name} fazer o que ninguém faz");
                continue;
            }
            if (Of(world, npc, other.Id.Value)?.Day == day) continue;
            if (power is not null) Admire(world, ctx, other, power);
            Suspect(world, ctx, npc, other, Resemblance(world, npc, other), day);
        }
        if (Showing(world, npc) && (world.DoubleLifeOf(npc.Id.Value)?.LookMs ?? 0) <= ctx.CurrentMs) Look(world, ctx, npc);
    }

    /// <summary>#1566: quem tem jornal atrás de si procura um canto para trocar de roupa. Quem é cuidadoso quase nunca é flagrado; o afobado, mais. O corpo que o jogador conduz escolhe o próprio canto.</summary>
    private static bool CaughtChanging(WorldState world, TickContext ctx, Npc npc, Npc other) =>
        ctx.OneShot($"caught-changing-{npc.Id.Value}-{other.Id.Value}-{ctx.CurrentMs}").NextDouble() < 0.002 + 0.01 * (1 - npc.Personality.Conscientiousness / 100.0);

    /// <summary>#1566: conhece esta pessoa de verdade, e não só de vista: mora com ela, ou já se formou algo entre os dois.</summary>
    internal static bool Acquainted(WorldState world, Npc npc, Npc other) =>
        AtHome(other, npc) || world.Relationships.TryGetValue(new RelationshipKey(other.Id, npc.Id), out var tie) && (Math.Abs(tie.Affection) >= 10 || Math.Abs(tie.Trust) >= 10);

    /// <summary>#1566: soube por si (viu, juntou, ou ouviu dele mesmo), e não pela boca de outro.</summary>
    internal static bool SawIt(WorldState world, Npc npc, long id)
    {
        foreach (var known in Knowers(world, npc)) if (known.Npc == id) return known.Percent >= 100 && (known.From is null || known.From == npc.Id.Value);
        return world.FindNpc(new NpcId(id)) is { } other && AtHome(other, npc);
    }

    private static bool Exerts(WorldState world, Npc npc) => PowerMobility.Aloft(world, npc) || CarLift.HomeOfHeld(world, npc) is not null;

    private static bool Showing(WorldState world, Npc npc) => Exerts(world, npc) || Masked(world, npc);

    /// <summary>Quanto (0 a 30) o jeito, a voz e o rosto de perto denunciam a quem convive com ele; à noite, metade.</summary>
    private static int Resemblance(WorldState world, Npc npc, Npc other)
    {
        var a = PlayerGround.PoseOf(world, npc);
        var b = PlayerGround.PoseOf(world, other);
        if (Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) > FaceCells || PowerMobility.HeightM(world, npc) > 4) return 0;
        if (!world.Relationships.TryGetValue(new RelationshipKey(other.Id, npc.Id), out var tie)) return 0;
        double close = Math.Clamp(Math.Max(tie.Affection, tie.Trust), 0, 100) / 100, dark = PowerSun.IsNight(world, world.CurrentDate.TotalMilliseconds) ? 0.5 : 1;
        return (int)Math.Round(MostPerDay * close * dark);
    }

    /// <summary>A admiração (ou o medo) vai para o mascarado: a pessoa não leva a fama nem a culpa.</summary>
    private static void Admire(WorldState world, TickContext ctx, Npc other, PowerDescriptor power)
    {
        if (PowerWitness.RuleFor(world, other.Culture.Id, power) is not { Reaction: var felt }) return;
        PsycheMechanic.Experience(world, other, LifeEventKind.SawPower, -1, ctx.CurrentTick, felt.Strength / 100.0, felt.Kind switch
        {
            PowerReactionKind.Awe => new LifeEventImpact(60, Joy: 0.4),
            PowerReactionKind.Fear => new LifeEventImpact(60, Fear: 0.6),
            _ => new LifeEventImpact(60, Fear: 0.2, Anger: 0.5),
        });
    }

    /// <summary>Fez, à vista de alguém e mascarado, algo bom ou mau: a fama é do nome.</summary>
    internal static void Deed(WorldState world, Npc npc, bool good)
    {
        if (!Masked(world, npc)) return;
        var life = LifeOf(world, npc);
        world.SetDoubleLife(good ? life with { Good = life.Good + 1 } : life with { Bad = life.Bad + 1 });
    }

    /// <summary>#1566: o jornal contou o que o mascarado fez: a fama da máscara anda sem ele estar com ela.</summary>
    internal static void Renown(WorldState world, Npc npc, bool good)
    {
        if (NameOf(world, npc) is null) return;
        var life = LifeOf(world, npc);
        world.SetDoubleLife(good ? life with { Good = life.Good + 1 } : life with { Bad = life.Bad + 1 });
    }

    /// <summary>Um crime de quem está mascarado: pego em flagrante, a máscara cai para quem está ali; senão, quem viu só viu o mascarado. Devolve se a vítima ainda pode dizer quem foi.</summary>
    internal static bool Crime(WorldState world, TickContext ctx, Npc offender, Npc? victim, bool caught, bool victimKnows)
    {
        if (!Masked(world, offender)) return victimKnows;
        if (caught) foreach (var other in PowerWitness.Watching(world, offender).Where(o => !Knows(world, offender, o)).ToList()) Learn(world, ctx, offender, other, $"viu cair a máscara de {NameOf(world, offender)}: era {offender.Name}");
        else Seen(world, ctx, offender);
        Deed(world, offender, good: false);
        return victimKnows && victim is not null && Knows(world, offender, victim);
    }

    // --- desconfiar, saber, contar ---

    /// <summary>#1566: juntou mais uma pista sobre quem ele é. Devolve se agora sabe.</summary>
    internal static bool Clue(WorldState world, TickContext ctx, Npc npc, Npc other, int more, long? from)
    {
        if (Knows(world, npc, other)) return true;
        int percent = (Of(world, npc, other.Id.Value)?.Percent ?? 0) + more;
        if (percent < 100) Keep(world, npc, new SecretKnower(other.Id.Value, percent, ctx.CurrentTick / world.Calendar.HoursPerDay));
        else Learn(world, ctx, npc, other, $"juntou as pistas sobre {NameOf(world, npc)}", keep: true, from);
        return percent >= 100;
    }

    /// <summary>#1566: o nome saiu publicado: ali deixa de ser segredo. É uma marca por cidade, e não a lista de quem leu.</summary>
    internal static void Publish(WorldState world, Npc npc, Guid city, long tick)
    {
        var life = LifeOf(world, npc);
        world.SetDoubleLife(life with { Public = [.. (life.Public ?? []).Where(c => c != city).Append(city).Order()], PublicTick = life.Public is null ? tick : life.PublicTick, Knowers = life.Knowers is { } knowers ? [.. knowers.Select(k => k with { Tells = false })] : null });
    }

    /// <summary>De quem esta pessoa soube, e quem mais sabe.</summary>
    internal static IReadOnlyList<SecretKnower> Knowers(WorldState world, Npc npc) => world.DoubleLifeOf(npc.Id.Value)?.Knowers ?? [];

    private static void Suspect(WorldState world, TickContext ctx, Npc npc, Npc other, int more, long day, long? from = null)
    {
        var had = Of(world, npc, other.Id.Value);
        int percent = (had?.Percent ?? 0) + more;
        if (percent >= 100) Learn(world, ctx, npc, other, $"juntou os fatos sobre {npc.Name}", from: from);
        else if (more > 0) Keep(world, npc, new SecretKnower(other.Id.Value, percent, day) { Tells = had?.Tells == true });
    }

    internal static bool Loyal(WorldState world, Npc npc, Npc other) =>
        AtHome(other, npc) || world.Relationships.TryGetValue(new RelationshipKey(other.Id, npc.Id), out var tie) && (tie.Affection >= Fond || tie.Trust >= Trusts);

    /// <summary>Agora sabe. Guarda se gosta dele ou confia; senão começa a contar, e o que o mascarado fez de mau passa a pesar no nome da pessoa.</summary>
    /// <param name="keep">Se guarda, quando quem pergunta já decidiu (o repórter, quem comprou); nulo = pelo que sente.</param>
    /// <param name="from">#1566: de quem soube, para um dia se descobrir de onde vazou.</param>
    internal static void Learn(WorldState world, TickContext ctx, Npc npc, Npc other, string how, bool? keep = null, long? from = null)
    {
        bool keeps = keep ?? Loyal(world, npc, other);
        Keep(world, npc, new SecretKnower(other.Id.Value, 100, ctx.CurrentTick / world.Calendar.HoursPerDay) { Tells = !keeps, From = from });
        Remember(other, npc, $"{other.Name} {how}: agora sabe o segredo");
        Remember(npc, other, $"{other.Name} descobriu o segredo de {npc.Name}");
        if (keeps) return;
        if (world.CrimeOn && LifeOf(world, npc).Bad is > 0 and var bad) Justice.AddInfamy(world, npc.Id.Value, Math.Min(20, bad * 5), violent: false, ctx.CurrentTick);
        Next(world, ctx, npc, other);

        void Remember(Npc who, Npc about, string what) => world.AddNpcMemory(who.Id, MemoryCategory.Episodic, what, 80, ctx.CurrentTick, [about.Id], who.CurrentLocation,
            LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.None, about.Id);
    }

    private static void Keep(WorldState world, Npc npc, SecretKnower knower)
    {
        var life = LifeOf(world, npc);
        world.SetDoubleLife(life with { Knowers = [.. (life.Knowers ?? []).Where(k => k.Npc != knower.Npc).Append(knower).OrderBy(k => k.Npc)] });
    }

    /// <summary>Dá para contar o segredo a esta pessoa agora?</summary>
    internal static bool Confides(WorldState world, Npc npc, Npc other) =>
        NameOf(world, npc) is not null && !Knows(world, npc, other) && other.CurrentAction != ActionType.Sleep && other.AgeYears(world.CurrentDate) >= 6;

    /// <summary>Conta quem é. A confiança dada aproxima os dois; quem não gosta dele pode passar adiante.</summary>
    internal static void Confess(WorldState world, TickContext ctx, Npc npc, Npc other)
    {
        foreach (var (a, b) in new[] { (npc, other), (other, npc) })
        {
            var tie = world.GetOrCreateRelationship(new RelationshipKey(a.Id, b.Id), ctx.CurrentTick);
            tie.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
            tie.MarkContact(ctx.CurrentTick);
        }
        Learn(world, ctx, npc, other, $"ouviu de {npc.Name} a verdade sobre {NameOf(world, npc)}");
        PsycheMechanic.Experience(world, npc, LifeEventKind.AidReceived, other.Id.Value, ctx.CurrentTick);
    }

    // --- o que corre depois ---

    private static void Look(WorldState world, TickContext ctx, Npc npc)
    {
        long due = ctx.CurrentMs + (Exerts(world, npc) ? LookMs : WalkLookMs);
        world.SetDoubleLife(LifeOf(world, npc) with { LookMs = due });
        ctx.ScheduleEventAtMs(due, PowerRealtimeSystem.SystemName, $"{Event}|{npc.Id.Value}|{due}|{See}");
    }

    /// <summary>Quem não guarda segredo conta a mais uma pessoa entre seis horas e um dia depois.</summary>
    private static void Next(WorldState world, TickContext ctx, Npc npc, Npc teller)
    {
        long due = ctx.CurrentMs + (long)((6 + ctx.OneShot($"secret-when-{npc.Id.Value}-{teller.Id.Value}-{ctx.CurrentMs}").NextDouble() * 18) * WorldMillis.PerHour);
        ctx.ScheduleEventAtMs(due, PowerRealtimeSystem.SystemName, $"{Event}|{npc.Id.Value}|{due}|{Tell}|{teller.Id.Value}");
    }

    internal static void OnDue(WorldState world, TickContext ctx, Npc npc, long due, string[] parts)
    {
        if (world.DoubleLifeOf(npc.Id.Value) is not { } life) return;
        if (parts is [_, _, _, See])
        {
            if (life.LookMs != due) return;
            world.SetDoubleLife(life with { LookMs = null });
            if (Showing(world, npc)) Seen(world, ctx, npc);
            return;
        }
        if (parts is not [_, _, _, Tell, var who] || !long.TryParse(who, out long id) || Of(world, npc, id) is not { Tells: true } known || world.FindNpc(new NpcId(id)) is not { IsAlive: true } teller) return;
        if (Loyal(world, npc, teller)) // passou a gostar dele: cala
        {
            Keep(world, npc, known with { Tells = false });
            return;
        }
        Npc? closest = null;
        double most = double.MinValue;
        foreach (var other in world.AliveNpcIndex.LivingIn(teller.City))
        {
            if (other.Id == teller.Id || other.Id == npc.Id || Knows(world, npc, other) || !world.Relationships.TryGetValue(new RelationshipKey(teller.Id, other.Id), out var tie)) continue;
            if (tie.Affection > most) (closest, most) = (other, tie.Affection);
        }
        if (closest is null) return; // não tem mais a quem contar
        Suspect(world, ctx, npc, closest, Hearsay, ctx.CurrentTick / world.Calendar.HoursPerDay, world.Press is null ? null : teller.Id.Value);
        Next(world, ctx, npc, teller);
    }

    /// <summary>A vida dupla como o jogador a lê; nulo para quem só tem uma vida.</summary>
    public static SecretView? View(WorldState world, Npc npc)
    {
        if (NameOf(world, npc) is not { } name) return null;
        var life = LifeOf(world, npc);
        var watching = PowerWitness.Watching(world, npc).Where(o => o.Id != npc.Id && !Knows(world, npc, o)).ToList();
        var at = PlayerGround.PoseOf(world, npc);
        var nearest = watching.MinBy(o => PlayerGround.PoseOf(world, o) is var there ? Math.Max(Math.Abs(there.X - at.X), Math.Abs(there.Y - at.Y)) : 0);
        var known = (life.Knowers ?? []).Select(k => world.FindNpc(new NpcId(k.Npc)) is { IsAlive: true } who ? new SecretKnowerView(k.Npc, who.Name, k.Percent, !k.Tells) : null)
            .OfType<SecretKnowerView>().OrderByDescending(k => k.Percent).ThenBy(k => k.Id).ToList();
        return new SecretView(name, Masked(world, npc), watching.Count, known, nearest?.Name, life.Side, life.Good, life.Bad);
    }
}
